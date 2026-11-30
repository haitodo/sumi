using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Data.Sqlite;

namespace sumi;

[JsonSerializable(typeof(List<TaskItem>))]
internal partial class TaskJsonContext : JsonSerializerContext { }

public static partial class MemoStorage
{
    private static readonly SemaphoreSlim TaskWriteGate = new(1, 1);
    public static Action<string>? TaskChangedAction { get; set; }

    public static void LoadTasksForNoteSync(NoteData note)
    {
        if (note.HasLoadedTasks) return;
        using var db = OpenDatabase();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT json FROM task_lists WHERE note_id=$id";
        cmd.Parameters.AddWithValue("$id", note.Id);
        if (cmd.ExecuteScalar() is string json)
        {
            var items = JsonSerializer.Deserialize(json, TaskJsonContext.Default.ListTaskItem)!;
            foreach (var item in items)
            {
                note.Tasks.Add(new TaskItemViewModel(item.Id, note.Id, item.Title, item.IsCompleted,
                    item.IsJustDoIt, item.CreatedAt, () => TaskChangedAction?.Invoke(note.Id)));
            }
        }
        note.HasLoadedTasks = true;
    }

    private static bool WriteTasks(string id, List<TaskItem> tasks)
    {
        try
        {
            using var db = OpenDatabase();
            using var transaction = db.BeginTransaction();
            using var cmd = db.CreateCommand();
            cmd.Transaction = transaction;
            cmd.CommandText = """
                UPDATE notes SET open_tasks=$open, just_do_it_tasks=$doit WHERE id=$id;
                INSERT INTO task_lists(note_id, json) SELECT id, $json FROM notes WHERE id=$id
                    ON CONFLICT(note_id) DO UPDATE SET json=excluded.json;
                """;
            cmd.Parameters.AddWithValue("$id", id);
            cmd.Parameters.AddWithValue("$open", tasks.Count(t => !t.IsCompleted));
            cmd.Parameters.AddWithValue("$doit", tasks.Count(t => t.IsJustDoIt));
            cmd.Parameters.AddWithValue("$json", JsonSerializer.Serialize(tasks, TaskJsonContext.Default.ListTaskItem));
            cmd.ExecuteNonQuery();
            transaction.Commit();
            return true;
        }
        catch (SqliteException ex)
        {
            Debug.WriteLine($"[Save tasks] {ex.Message}");
            return false;
        }
    }

    public static async Task<bool> SaveTasksAtomicAsync(string id, List<TaskItem> tasks)
    {
        await TaskWriteGate.WaitAsync().ConfigureAwait(false);
        try { return await Task.Run(() => WriteTasks(id, tasks)).ConfigureAwait(false); }
        finally { TaskWriteGate.Release(); }
    }

    public static bool SaveTasksSync(string id, List<TaskItem> tasks)
    {
        TaskWriteGate.Wait();
        try { return WriteTasks(id, tasks); }
        finally { TaskWriteGate.Release(); }
    }
}
