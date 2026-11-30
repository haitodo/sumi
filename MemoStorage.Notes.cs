using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;

namespace sumi;

[JsonSerializable(typeof(List<string>))]
internal partial class TagJsonContext : JsonSerializerContext { }

internal readonly record struct StoredDocument(string Rtf, string Theme);

public static partial class MemoStorage
{
    private const string MetadataColumns = "id, opened, pinned, title, char_count, open_tasks, just_do_it_tasks, tags";
    private static readonly SemaphoreSlim DocumentWriteGate = new(1, 1);

    // RichEdit can omit the ANSI charset for Western fonts even with an East Asian
    // document code page. Make it explicit so its own RTF reader decodes those runs correctly.
    [GeneratedRegex(@"(\{\\f[0-9]+\\f(?:nil|roman|swiss|modern|script|decor|tech|bidi))(?= )")]
    private static partial Regex FontWithoutCharset();

    private static SqliteConnection OpenDatabase()
    {
        var db = new SqliteConnection(ConnectionString);
        db.Open();
        return db;
    }

    internal static StoredDocument OpenLastNote()
    {
        LoadSettings();
        using var db = OpenDatabase();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "PRAGMA user_version";
        if ((long)cmd.ExecuteScalar()! == 0)
        {
            cmd.CommandText = "PRAGMA journal_mode=WAL";
            cmd.ExecuteNonQuery();
            using var transaction = db.BeginTransaction();
            cmd.Transaction = transaction;
            cmd.CommandText = """
                CREATE TABLE notes (
                    id INTEGER PRIMARY KEY AUTOINCREMENT, opened INTEGER NOT NULL,
                    pinned INTEGER NOT NULL DEFAULT 0, tags TEXT NOT NULL DEFAULT '[]',
                    title TEXT NOT NULL DEFAULT 'Untitled', char_count INTEGER NOT NULL DEFAULT 0,
                    is_blank INTEGER NOT NULL DEFAULT 1, open_tasks INTEGER NOT NULL DEFAULT 0,
                    just_do_it_tasks INTEGER NOT NULL DEFAULT 0
                );
                CREATE INDEX notes_opened ON notes(opened DESC);
                CREATE TABLE documents (
                    note_id INTEGER PRIMARY KEY REFERENCES notes(id) ON DELETE CASCADE,
                    plain TEXT NOT NULL, rtf TEXT NOT NULL, theme TEXT NOT NULL
                );
                CREATE TABLE task_lists (
                    note_id INTEGER PRIMARY KEY REFERENCES notes(id) ON DELETE CASCADE, json TEXT NOT NULL
                );
                PRAGMA user_version=1;
                """;
            cmd.ExecuteNonQuery();
            transaction.Commit();
            cmd.Transaction = null;
        }

        cmd.CommandText = $"SELECT {MetadataColumns} FROM notes WHERE id=$id";
        cmd.Parameters.AddWithValue("$id", LastNoteId);
        var note = ReadOne(cmd);
        if (note == null)
        {
            cmd.CommandText = $"SELECT {MetadataColumns} FROM notes ORDER BY opened DESC LIMIT 1";
            note = ReadOne(cmd);
        }
        CurrentNote = note ?? InsertNote(db);
        return ReadDocument(db, CurrentNote);
    }

    private static NoteData? ReadOne(SqliteCommand cmd)
    {
        using var row = cmd.ExecuteReader();
        return row.Read() ? ReadMetadata(row) : null;
    }

    private static NoteData ReadMetadata(SqliteDataReader row) => new()
    {
        Id = row.GetString(0),
        LastOpened = new DateTime(row.GetInt64(1), DateTimeKind.Utc),
        IsPinned = row.GetBoolean(2),
        Title = row.GetString(3),
        CharCount = row.GetInt32(4),
        UncompletedTaskCount = row.GetInt32(5),
        JustDoItTaskCount = row.GetInt32(6),
        Tags = ReadTags(row.GetString(7))
    };

    private static List<string> ReadTags(string json) =>
        json == "[]" ? new() : JsonSerializer.Deserialize(json, TagJsonContext.Default.ListString)!;

    private static List<NoteData> ReadCatalog()
    {
        using var db = OpenDatabase();
        using var cmd = db.CreateCommand();
        cmd.CommandText = $"SELECT {MetadataColumns} FROM notes";
        using var rows = cmd.ExecuteReader();
        var notes = new List<NoteData>();
        while (rows.Read())
            notes.Add(rows.GetString(0) == CurrentNoteId ? CurrentNote : ReadMetadata(rows));
        return notes;
    }

    private static StoredDocument ReadDocument(SqliteConnection db, NoteData note)
    {
        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT plain, rtf, theme FROM documents WHERE note_id=$id";
        cmd.Parameters.AddWithValue("$id", note.Id);
        using var row = cmd.ExecuteReader();
        if (!row.Read())
        {
            note.Content = string.Empty;
            return new(string.Empty, string.Empty);
        }
        note.Content = row.GetString(0);
        return new(row.GetString(1), row.GetString(2));
    }

    // 末尾の版を変えると、旧版で保存された RTF に現在のエディタ書式が適用される。
    internal static string EditorTheme => FormattableString.Invariant(
        $"{FontFamily}|{FontWeight}|{FontSize:R}|{LineSpacing:R}|{ParagraphSpacing:R}|2");

    public static string GetTitleFromContent(string content)
    {
        foreach (var line in content.AsSpan().EnumerateLines())
        {
            var title = line.Trim();
            if (!title.IsEmpty) return title.ToString();
        }
        return "Untitled";
    }

    internal static HashSet<string> FindBodyMatches(string query, CancellationToken cancellation = default)
    {
        using var db = OpenDatabase();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT note_id, plain FROM documents";
        using var rows = cmd.ExecuteReader();
        var ids = new HashSet<string>();
        while (rows.Read())
        {
            cancellation.ThrowIfCancellationRequested();
            if (rows.GetString(1).Contains(query, StringComparison.OrdinalIgnoreCase))
                ids.Add(rows.GetString(0));
        }
        return ids;
    }

    internal static string? FindOtherBlankNote()
    {
        using var db = OpenDatabase();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT id FROM notes WHERE is_blank AND id<>$id LIMIT 1";
        cmd.Parameters.AddWithValue("$id", CurrentNoteId);
        return cmd.ExecuteScalar()?.ToString();
    }

    private static bool WriteDocument(string id, string plain, string rtf, string theme)
    {
        try
        {
            using var db = OpenDatabase();
            using var transaction = db.BeginTransaction();
            using var cmd = db.CreateCommand();
            cmd.Transaction = transaction;
            cmd.CommandText = """
                UPDATE notes SET title=$title, char_count=$count, is_blank=$blank WHERE id=$id;
                INSERT INTO documents(note_id, plain, rtf, theme)
                    SELECT id, $plain, $rtf, $theme FROM notes WHERE id=$id
                    ON CONFLICT(note_id) DO UPDATE SET plain=excluded.plain, rtf=excluded.rtf, theme=excluded.theme;
                """;
            cmd.Parameters.AddWithValue("$id", id);
            cmd.Parameters.AddWithValue("$title", GetTitleFromContent(plain));
            cmd.Parameters.AddWithValue("$count", plain.Length);
            cmd.Parameters.AddWithValue("$blank", string.IsNullOrWhiteSpace(plain));
            cmd.Parameters.AddWithValue("$plain", plain);
            cmd.Parameters.AddWithValue("$rtf", FontWithoutCharset().Replace(rtf, @"$1\fcharset0"));
            cmd.Parameters.AddWithValue("$theme", theme);
            cmd.ExecuteNonQuery();
            transaction.Commit();
            return true;
        }
        catch (SqliteException ex)
        {
            Debug.WriteLine($"[Save document] {ex.Message}");
            return false;
        }
    }

    public static async Task<bool> SaveNoteTextAtomicAsync(string id, string plainText, string rtfText)
    {
        string theme = EditorTheme;
        await DocumentWriteGate.WaitAsync().ConfigureAwait(false);
        try
        {
            return await Task.Run(() => WriteDocument(id, plainText, rtfText, theme)).ConfigureAwait(false);
        }
        finally { DocumentWriteGate.Release(); }
    }

    public static bool SaveNoteTextSync(string id, string plainText, string rtfText)
    {
        DocumentWriteGate.Wait();
        try { return WriteDocument(id, plainText, rtfText, EditorTheme); }
        finally { DocumentWriteGate.Release(); }
    }

    private static NoteData InsertNote(SqliteConnection db)
    {
        var now = DateTime.UtcNow;
        using var cmd = db.CreateCommand();
        cmd.CommandText = "INSERT INTO notes(opened) VALUES($opened) RETURNING id";
        cmd.Parameters.AddWithValue("$opened", now.Ticks);
        return new NoteData { Id = cmd.ExecuteScalar()!.ToString()!, LastOpened = now, Title = "Untitled" };
    }

    public static NoteData CreateNewNote()
    {
        using var db = OpenDatabase();
        var note = InsertNote(db);
        _notes?.Add(note);
        CurrentNote.Content = string.Empty;
        CurrentNote = note;
        return note;
    }

    public static void DeleteNote(string id)
    {
        using var db = OpenDatabase();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "DELETE FROM notes WHERE id=$id";
        cmd.Parameters.AddWithValue("$id", id);
        cmd.ExecuteNonQuery();
        _notes?.RemoveAll(n => n.Id == id);
    }

    internal static StoredDocument OpenNote(string id, bool updateLastOpened)
    {
        using var db = OpenDatabase();
        var note = _notes?.Find(n => n.Id == id);
        if (note == null)
        {
            using var cmd = db.CreateCommand();
            cmd.CommandText = $"SELECT {MetadataColumns} FROM notes WHERE id=$id";
            cmd.Parameters.AddWithValue("$id", id);
            note = ReadOne(cmd) ?? throw new InvalidOperationException($"Unknown note {id}");
        }
        var document = ReadDocument(db, note);
        if (updateLastOpened) SetLastOpened(db, note);
        CurrentNote.Content = string.Empty;
        CurrentNote = note;
        return document;
    }

    private static void SetLastOpened(SqliteConnection db, NoteData note)
    {
        var now = DateTime.UtcNow;
        using var cmd = db.CreateCommand();
        cmd.CommandText = "UPDATE notes SET opened=$opened WHERE id=$id";
        cmd.Parameters.AddWithValue("$id", note.Id);
        cmd.Parameters.AddWithValue("$opened", now.Ticks);
        cmd.ExecuteNonQuery();
        note.LastOpened = now;
    }

    internal static bool SaveLastOpened()
    {
        try
        {
            using var db = OpenDatabase();
            SetLastOpened(db, CurrentNote);
            return true;
        }
        catch (SqliteException ex)
        {
            Debug.WriteLine($"[Save last opened] {ex.Message}");
            return false;
        }
    }

    internal static void SaveNoteLabels(NoteData note)
    {
        using var db = OpenDatabase();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "UPDATE notes SET tags=$tags, pinned=$pinned WHERE id=$id";
        cmd.Parameters.AddWithValue("$id", note.Id);
        cmd.Parameters.AddWithValue("$pinned", note.IsPinned);
        cmd.Parameters.AddWithValue("$tags", JsonSerializer.Serialize(note.Tags, TagJsonContext.Default.ListString));
        cmd.ExecuteNonQuery();
    }

    internal static void DeleteTag(string tag)
    {
        var affected = Notes.FindAll(note => note.Tags.Contains(tag, StringComparer.OrdinalIgnoreCase));
        using var db = OpenDatabase();
        using var transaction = db.BeginTransaction();
        using var cmd = db.CreateCommand();
        cmd.Transaction = transaction;
        cmd.CommandText = "UPDATE notes SET tags=$tags WHERE id=$id";
        var id = cmd.Parameters.Add("$id", SqliteType.Integer);
        var tags = cmd.Parameters.Add("$tags", SqliteType.Text);
        foreach (var note in affected)
        {
            id.Value = note.NumericId;
            var remaining = note.Tags.FindAll(value => !string.Equals(value, tag, StringComparison.OrdinalIgnoreCase));
            tags.Value = JsonSerializer.Serialize(remaining, TagJsonContext.Default.ListString);
            cmd.ExecuteNonQuery();
        }
        transaction.Commit();
        foreach (var note in affected)
            note.Tags.RemoveAll(value => string.Equals(value, tag, StringComparison.OrdinalIgnoreCase));
    }
}
