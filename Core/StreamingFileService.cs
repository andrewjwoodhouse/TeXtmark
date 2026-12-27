using System.Text;

namespace ModE.Core;

public sealed record LoadedDocument(
    string FilePath,
    Encoding Encoding,
    LineEndingStyle LineEnding,
    DocumentMode Mode,
    bool IsLargeFile,
    long FileSizeBytes,
    string? Text,
    List<string>? Lines,
    int WordCount,
    int CharCount,
    int LineCount);

/// <summary>
/// Async streaming file loader and crash-safe atomic writer designed to handle
/// multi-megabyte files without UI freezes, LOH string amplification, or partial writes.
/// </summary>
public static class StreamingFileService
{
    /// <summary>
    /// Files at or above 1 MiB automatically engage the virtualized Large File Editor.
    /// </summary>
    public const long LargeFileThresholdBytes = 1024 * 1024;

    private const int StreamBufferSize = 131072; // 128 KB

    private static readonly string[] BinarySizeUnits = ["Bytes", "KiB", "MiB", "GiB"];

    /// <summary>
    /// Formats a byte count using binary IEC units (Bytes, KiB, MiB, GiB).
    /// </summary>
    public static string FormatFileSize(long bytes)
    {
        if (bytes <= 0)
        {
            return "0 Bytes";
        }

        if (bytes < 1024)
        {
            return bytes == 1 ? "1 Byte" : $"{bytes:N0} Bytes";
        }

        double value = bytes;
        int unitIndex = 0;
        while (value >= 1024.0 && unitIndex < BinarySizeUnits.Length - 1)
        {
            value /= 1024.0;
            unitIndex++;
        }

        if (unitIndex < BinarySizeUnits.Length - 1 && Math.Round(value, 2) >= 1024.0)
        {
            value /= 1024.0;
            unitIndex++;
        }

        return $"{value:N2} {BinarySizeUnits[unitIndex]}";
    }

    /// <summary>
    /// Calculates the exact serialized byte size for standard-mode editor text.
    /// </summary>
    public static long EstimateSerializedByteCount(string editorText, LineEndingStyle style, Encoding encoding)
    {
        long total = encoding.GetPreamble().Length;
        if (string.IsNullOrEmpty(editorText))
        {
            return total;
        }

        total += encoding.GetByteCount(editorText);

        if (style == LineEndingStyle.UnixLf)
        {
            int crlfCount = 0;
            ReadOnlySpan<char> span = editorText.AsSpan();
            for (int i = 0; i < span.Length - 1; i++)
            {
                if (span[i] == '\r' && span[i + 1] == '\n')
                {
                    crlfCount++;
                    i++;
                }
            }

            if (crlfCount > 0)
            {
                total -= (long)crlfCount * encoding.GetByteCount("\r");
            }
        }

        return Math.Max(0, total);
    }

    public static long GetMaxSafeFileSizeBytes()
    {
        long available = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;
        long quarterRam = available > 0 ? available / 4 : 256L * 1024 * 1024;
        return Math.Clamp(quarterRam, 128L * 1024 * 1024, 512L * 1024 * 1024);
    }

    public static Task<LoadedDocument> LoadFileAsync(string path, CancellationToken cancellationToken = default)
    {
        return Task.Run(() => LoadFileCore(path, cancellationToken), cancellationToken);
    }

    private static LoadedDocument LoadFileCore(string path, CancellationToken ct)
    {
        var info = new FileInfo(path);
        if (!info.Exists)
        {
            throw new FileNotFoundException($"File not found: \"{path}\"", path);
        }

        long maxSafe = GetMaxSafeFileSizeBytes();
        if (info.Length > maxSafe)
        {
            throw new InvalidOperationException(
                $"This file is {FormatFileSize(info.Length)}, which exceeds the safe memory limit ({FormatFileSize(maxSafe)}) for in-memory editing.");
        }

        DocumentMode mode = LineEndingHelper.DetectDocumentMode(path);
        bool isLarge = info.Length >= LargeFileThresholdBytes;

        // Detect BOM/encoding and predominant line ending from the first 64 KB.
        (Encoding encoding, LineEndingStyle lineEnding) = DetectEncodingAndLineEnding(path);

        if (isLarge)
        {
            var lines = new List<string>(Math.Max(1024, (int)Math.Min(info.Length / 48, 2_000_000)));
            int wordCount = 0;
            int charCount = 0;

            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, StreamBufferSize, FileOptions.SequentialScan);
            using var reader = new StreamReader(fs, encoding, detectEncodingFromByteOrderMarks: true, bufferSize: StreamBufferSize);

            string? line;
            while ((line = reader.ReadLine()) is not null)
            {
                ct.ThrowIfCancellationRequested();
                lines.Add(line);
                CountLineStats(line, ref wordCount, ref charCount);
            }

            // Preserve a trailing empty line if the file ended with a newline.
            if (lines.Count == 0)
            {
                lines.Add(string.Empty);
            }
            else if (FileEndsWithNewline(path))
            {
                lines.Add(string.Empty);
            }

            // Add newline char count for consistency with normal mode.
            charCount += Math.Max(0, lines.Count - 1);

            return new LoadedDocument(
                FilePath: path,
                Encoding: encoding,
                LineEnding: lineEnding,
                Mode: mode,
                IsLargeFile: true,
                FileSizeBytes: info.Length,
                Text: null,
                Lines: lines,
                WordCount: wordCount,
                CharCount: charCount,
                LineCount: lines.Count);
        }

        // Standard files (< 1 MB): single-pass normalized read without triple string.Replace copies.
        var sb = new StringBuilder((int)Math.Min(info.Length + 256, int.MaxValue / 4));
        int words = 0;
        int chars = 0;
        int lineCount = 1;
        bool inWord = false;

        using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, StreamBufferSize, FileOptions.SequentialScan))
        using (var reader = new StreamReader(fs, encoding, detectEncodingFromByteOrderMarks: true, bufferSize: StreamBufferSize))
        {
            char[] buf = new char[32768];
            bool prevWasCr = false;
            int read;
            while ((read = reader.Read(buf, 0, buf.Length)) > 0)
            {
                ct.ThrowIfCancellationRequested();
                for (int i = 0; i < read; i++)
                {
                    char c = buf[i];
                    if (c == '\r')
                    {
                        sb.Append("\r\n");
                        lineCount++;
                        chars++;
                        inWord = false;
                        prevWasCr = true;
                        continue;
                    }

                    if (c == '\n')
                    {
                        if (prevWasCr)
                        {
                            prevWasCr = false;
                            continue;
                        }

                        sb.Append("\r\n");
                        lineCount++;
                        chars++;
                        inWord = false;
                        continue;
                    }

                    prevWasCr = false;
                    sb.Append(c);
                    chars++;
                    if (char.IsWhiteSpace(c))
                    {
                        inWord = false;
                    }
                    else if (!inWord)
                    {
                        inWord = true;
                        words++;
                    }
                }
            }
        }

        return new LoadedDocument(
            FilePath: path,
            Encoding: encoding,
            LineEnding: lineEnding,
            Mode: mode,
            IsLargeFile: false,
            FileSizeBytes: info.Length,
            Text: sb.ToString(),
            Lines: null,
            WordCount: words,
            CharCount: chars,
            LineCount: lineCount);
    }

    public static Task<long> SaveLinesAtomicAsync(
        string path,
        IReadOnlyList<string> lines,
        LineEndingStyle style,
        Encoding encoding,
        CancellationToken cancellationToken = default)
    {
        // Snapshot the line array references (O(lineCount) shallow copy of references, zero string copies)
        // so background streaming save is completely thread-safe.
        string[] snapshot = new string[lines.Count];
        for (int i = 0; i < lines.Count; i++)
        {
            snapshot[i] = lines[i];
        }

        return Task.Run(() =>
        {
            string tempPath = BuildTempPath(path);
            string newLine = style == LineEndingStyle.UnixLf ? "\n" : "\r\n";
            try
            {
                long bytesWritten;
                using (var fs = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None, StreamBufferSize))
                using (var writer = new StreamWriter(fs, encoding, StreamBufferSize))
                {
                    for (int i = 0; i < snapshot.Length; i++)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        if (i > 0)
                        {
                            writer.Write(newLine);
                        }

                        writer.Write(snapshot[i]);
                    }

                    writer.Flush();
                    fs.Flush(flushToDisk: false);
                    bytesWritten = fs.Length;
                }

                File.Move(tempPath, path, overwrite: true);
                return bytesWritten;
            }
            catch
            {
                TryDeleteTemp(tempPath);
                throw;
            }
        }, cancellationToken);
    }

    public static Task<long> SaveTextAtomicAsync(
        string path,
        string editorText,
        LineEndingStyle style,
        Encoding encoding,
        CancellationToken cancellationToken = default)
    {
        return Task.Run(() =>
        {
            string tempPath = BuildTempPath(path);
            try
            {
                long bytesWritten;
                using (var fs = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None, StreamBufferSize))
                using (var writer = new StreamWriter(fs, encoding, StreamBufferSize))
                {
                    if (style == LineEndingStyle.WindowsCrLf)
                    {
                        writer.Write(editorText);
                    }
                    else
                    {
                        // Stream directly stripping '\r' without allocating a full-file copy.
                        int len = editorText.Length;
                        int start = 0;
                        for (int i = 0; i < len; i++)
                        {
                            if ((i & 0xFFFF) == 0)
                            {
                                cancellationToken.ThrowIfCancellationRequested();
                            }

                            if (editorText[i] == '\r')
                            {
                                if (i > start)
                                {
                                    writer.Write(editorText.AsSpan(start, i - start));
                                }

                                if (i + 1 < len && editorText[i + 1] == '\n')
                                {
                                    start = i + 1; // Keep the upcoming '\n'
                                }
                                else
                                {
                                    writer.Write('\n');
                                    start = i + 1;
                                }
                            }
                        }

                        if (start < len)
                        {
                            writer.Write(editorText.AsSpan(start, len - start));
                        }
                    }

                    writer.Flush();
                    fs.Flush(flushToDisk: false);
                    bytesWritten = fs.Length;
                }

                File.Move(tempPath, path, overwrite: true);
                return bytesWritten;
            }
            catch
            {
                TryDeleteTemp(tempPath);
                throw;
            }
        }, cancellationToken);
    }

    private static (Encoding Encoding, LineEndingStyle LineEnding) DetectEncodingAndLineEnding(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 65536);
        using var reader = new StreamReader(fs, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false), detectEncodingFromByteOrderMarks: true, bufferSize: 65536);

        char[] sample = new char[65536];
        int read = reader.Read(sample, 0, sample.Length);
        Encoding detectedEncoding = reader.CurrentEncoding;

        int crlf = 0;
        int lf = 0;
        for (int i = 0; i < read; i++)
        {
            if (sample[i] == '\n')
            {
                if (i > 0 && sample[i - 1] == '\r')
                {
                    crlf++;
                }
                else
                {
                    lf++;
                }
            }
        }

        LineEndingStyle style = (lf > 0 && lf >= crlf)
            ? LineEndingStyle.UnixLf
            : LineEndingStyle.WindowsCrLf;

        return (detectedEncoding, style);
    }

    private static bool FileEndsWithNewline(string path)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            if (fs.Length == 0)
            {
                return false;
            }

            int checkBytes = (int)Math.Min(4, fs.Length);
            fs.Seek(-checkBytes, SeekOrigin.End);
            Span<byte> tail = stackalloc byte[4];
            int read = fs.Read(tail[..checkBytes]);
            return read > 0 && (tail[read - 1] == (byte)'\n' || tail[read - 1] == (byte)'\r'
                || (read >= 2 && tail[read - 2] == (byte)'\n' && tail[read - 1] == 0));
        }
        catch
        {
            return false;
        }
    }

    private static void CountLineStats(string line, ref int words, ref int chars)
    {
        chars += line.Length;
        bool inWord = false;
        for (int i = 0; i < line.Length; i++)
        {
            if (char.IsWhiteSpace(line[i]))
            {
                inWord = false;
            }
            else if (!inWord)
            {
                inWord = true;
                words++;
            }
        }
    }

    private static string BuildTempPath(string targetPath)
    {
        string? dir = Path.GetDirectoryName(targetPath);
        string file = Path.GetFileName(targetPath);
        string tempName = $".{file}.{Guid.NewGuid():N}.textmark-tmp";
        return string.IsNullOrEmpty(dir) ? tempName : Path.Combine(dir, tempName);
    }

    private static void TryDeleteTemp(string tempPath)
    {
        try
        {
            if (File.Exists(tempPath))
            {
                File.Delete(tempPath);
            }
        }
        catch
        {
            // Best-effort cleanup.
        }
    }
}

