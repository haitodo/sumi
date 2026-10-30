using System;
using System.Buffers;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace sumi
{
    /// <summary>
    /// RTF（リッチテキスト形式）の文字列からプレーンテキストを抽出するユーティリティクラスです。
    /// UIスレッドに依存しないため、バックグラウンドでのロード・検索インデックス生成に利用できます。
    /// </summary>
    [Obsolete("Use UI thread ITextDocument APIs for Rich Text editing operations. Use this only for background plain text extraction if necessary.", false)]
    public static class RtfToPlainTextConverter
    {
        // エンコーディングの取得オーバーヘッドを削減するためのスレッドセーフなキャッシュ
        private static readonly ConcurrentDictionary<int, Encoding> EncodingCache = new();

        private static Encoding GetCachedEncoding(int codePage)
        {
            return EncodingCache.GetOrAdd(codePage, cp =>
            {
                try
                {
                    return Encoding.GetEncoding(cp);
                }
                catch
                {
                    return Encoding.UTF8;
                }
            });
        }

        private static int HexVal(char c)
        {
            if (c >= '0' && c <= '9') return c - '0';
            if (c >= 'a' && c <= 'f') return c - 'a' + 10;
            if (c >= 'A' && c <= 'F') return c - 'A' + 10;
            return -1;
        }

        private static bool TryHexToByte(char c1, char c2, out byte result)
        {
            int h1 = HexVal(c1);
            int h2 = HexVal(c2);
            if (h1 >= 0 && h2 >= 0)
            {
                result = (byte)((h1 << 4) | h2);
                return true;
            }
            result = 0;
            return false;
        }

        public static string ConvertRtfToPlainText(string rtf)
        {
            if (string.IsNullOrEmpty(rtf)) return string.Empty;
            if (!rtf.StartsWith("{\\rtf", StringComparison.Ordinal)) return rtf; // RTF形式でない場合はプレーンテキストとして扱う

            ReadOnlySpan<char> span = rtf.AsSpan();
            var sb = new StringBuilder(rtf.Length / 2); // おおよそのバッファサイズ
            int len = span.Length;
            int i = 0;

            // 無視グループ（フォント情報、カラー情報、メタデータなど）の管理用スタック
            var ignoreStack = new Stack<bool>();
            bool currentIgnore = false;

            // Unicodeプレースホルダーの文字数カウント（デフォルトは1）
            int ucValue = 1;
            var ucStack = new Stack<int>();
            int codePage = 932; // デフォルトは Shift-JIS / CP932
            Span<byte> stackBuffer = stackalloc byte[64];

            while (i < len)
            {
                char c = span[i];

                if (c == '{')
                {
                    ignoreStack.Push(currentIgnore);
                    ucStack.Push(ucValue);
                    i++;
                }
                else if (c == '}')
                {
                    currentIgnore = ignoreStack.Count > 0 && ignoreStack.Pop();
                    ucValue = ucStack.Count > 0 ? ucStack.Pop() : 1;
                    i++;
                }
                else if (c == '\\')
                {
                    i++;
                    if (i >= len) break;
                    char next = span[i];

                    // 特殊なエスケープ（バックスラッシュ、波括弧）
                    if (next == '\\' || next == '{' || next == '}')
                    {
                        if (!currentIgnore)
                        {
                            sb.Append(next);
                        }
                        i++;
                    }
                    else
                    {
                        // コントロールワード（アルファベット）またはコントロールシンボル（記号）の読み込み
                        int start = i;
                        bool isSymbol = !char.IsLetter(span[i]);
                        ReadOnlySpan<char> word;
                        if (!isSymbol)
                        {
                            while (i < len && char.IsLetter(span[i]))
                            {
                                i++;
                            }
                            word = span.Slice(start, i - start);
                        }
                        else
                        {
                            word = span.Slice(start, 1);
                            i++;
                        }

                        // オプションのパラメータ読み込み（コントロールシンボルはパラメータを持たない）
                        bool hasParam = false;
                        int paramValue = 0;
                        if (!isSymbol && i < len && (span[i] == '-' || char.IsDigit(span[i])))
                        {
                            int paramStart = i;
                            if (span[i] == '-') i++;
                            while (i < len && char.IsDigit(span[i]))
                            {
                                i++;
                            }
                            if (int.TryParse(span.Slice(paramStart, i - paramStart), NumberStyles.Integer, CultureInfo.InvariantCulture, out int pVal))
                            {
                                paramValue = pVal;
                                hasParam = true;
                            }
                        }

                        // コントロールワード直後のスペース1文字は区切り文字として無視される
                        if (i < len && span[i] == ' ')
                        {
                            i++;
                        }

                        // コントロールワードに応じた処理（ReadOnlySpan<char> のパターンマッチで高速分岐）
                        switch (word)
                        {
                            case "fonttbl":
                            case "colortbl":
                            case "stylesheet":
                            case "info":
                            case "generator":
                            case "themeData":
                                currentIgnore = true;
                                break;

                            case "ansicpg":
                                if (hasParam)
                                {
                                    codePage = paramValue;
                                }
                                break;

                            case "par":
                            case "line":
                            case "row":
                                if (!currentIgnore)
                                {
                                    sb.AppendLine();
                                }
                                break;

                            case "cell":
                                if (!currentIgnore)
                                {
                                    sb.Append('\t'); // セルの区切りをタブ文字に変換
                                }
                                break;

                            case "uc":
                                if (hasParam)
                                {
                                    ucValue = paramValue;
                                }
                                break;

                            case "u":
                                if (!currentIgnore)
                                {
                                    // Unicode文字コードの復元（負数は16ビット符号付きとして扱うため、明示的にキャスト）
                                    char uniChar = (char)(ushort)(short)paramValue;
                                    sb.Append(uniChar);
                                }

                                // 指定された文字数分、直後のプレースホルダー文字（通常は '?'）をスキップする
                                for (int skip = 0; skip < ucValue && i < len; skip++)
                                {
                                    if (span[i] == '\\')
                                    {
                                        i++;
                                        if (i < len && span[i] == '\'')
                                        {
                                            i += 3; // \'hh をスキップ
                                        }
                                        else
                                        {
                                            i++; // 通常のエスケープ文字をスキップ
                                        }
                                    }
                                    else
                                    {
                                        i++;
                                    }
                                }
                                break;

                            case "'":
                                // 16進数文字コードエスケープ (\'hh)
                                byte[]? rentedBuffer = null;
                                int byteCount = 0;

                                if (i + 1 < len && TryHexToByte(span[i], span[i + 1], out byte firstByte))
                                {
                                    stackBuffer[byteCount++] = firstByte;
                                    i += 2;
                                }

                                // 後続する連続の \'hh を先読みして一括で取得（マルチバイト文字デコードのため）
                                while (i + 3 < len && span[i] == '\\' && span[i + 1] == '\'')
                                {
                                    if (TryHexToByte(span[i + 2], span[i + 3], out byte nextByte))
                                    {
                                        if (byteCount < stackBuffer.Length)
                                        {
                                            stackBuffer[byteCount++] = nextByte;
                                        }
                                        else
                                        {
                                            rentedBuffer ??= ArrayPool<byte>.Shared.Rent(256);
                                            if (byteCount == stackBuffer.Length)
                                            {
                                                stackBuffer.CopyTo(rentedBuffer);
                                            }
                                            if (byteCount < rentedBuffer.Length)
                                            {
                                                rentedBuffer[byteCount++] = nextByte;
                                            }
                                        }
                                        i += 4;
                                    }
                                    else
                                    {
                                        break;
                                    }
                                }

                                if (byteCount > 0 && !currentIgnore)
                                {
                                    ReadOnlySpan<byte> bytesToDecode = rentedBuffer != null
                                        ? rentedBuffer.AsSpan(0, byteCount)
                                        : stackBuffer.Slice(0, byteCount);

                                    try
                                    {
                                        Encoding encoding = GetCachedEncoding(codePage);
                                        string decoded = encoding.GetString(bytesToDecode);
                                        sb.Append(decoded);
                                    }
                                    catch
                                    {
                                        // 指定されたエンコーディングでのデコードに失敗した場合はそのまま各バイトを文字としてキャストしてフォールバック
                                        for (int bIdx = 0; bIdx < bytesToDecode.Length; bIdx++)
                                        {
                                            sb.Append((char)bytesToDecode[bIdx]);
                                        }
                                    }
                                }

                                if (rentedBuffer != null)
                                {
                                    ArrayPool<byte>.Shared.Return(rentedBuffer);
                                }
                                break;
                        }
                    }
                }
                else
                {
                    // RTF仕様に基づき、生の改行文字（\r, \n）はレイアウトやプレーンテキストに反映させず無視する
                    if (!currentIgnore && c != '\r' && c != '\n')
                    {
                        sb.Append(c);
                    }
                    i++;
                }
            }

            return sb.ToString();
        }
    }
}
