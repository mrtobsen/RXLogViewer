using System.IO;
using System.Text;
using RXLogViewer.Models;

namespace RXLogViewer.Services;

public sealed record FilePreviewSample(
    string FilePath,
    long FileSizeBytes,
    IReadOnlyList<string> Lines);

public sealed class LogFileService
{
    public static IReadOnlyList<string> AvailableEncodings { get; } = new[]
    {
        "Auto (UTF-8)",
        "UTF-8",
        "ISO-8859-1 (Latin-1)",
        "UTF-16 (Unicode)"
    };

    public static Encoding ResolveEncoding(string encodingName) => encodingName switch
    {
        "ISO-8859-1 (Latin-1)" => Encoding.Latin1,
        "UTF-16 (Unicode)" => Encoding.Unicode,
        "UTF-8" => new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
        _ => new UTF8Encoding(encoderShouldEmitUTF8Identifier: false)
    };

    /// <summary>
    /// Reads only the first lines of a log file quickly for the import preview dialog.
    /// Opens with FileShare.ReadWrite so active log files can be previewed safely.
    /// </summary>
    public async Task<FilePreviewSample> ReadPreviewLinesAsync(
        string filePath,
        string encodingName,
        int maxLines = 80,
        int maxBytes = 65536,
        CancellationToken ct = default)
    {
        return await Task.Run(() =>
        {
            var info = new FileInfo(filePath);
            var lines = new List<string>(Math.Min(maxLines, 64));
            var encoding = ResolveEncoding(encodingName);
            var detectBom = encodingName.StartsWith("Auto", StringComparison.OrdinalIgnoreCase);

            using var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream, encoding, detectEncodingFromByteOrderMarks: detectBom, bufferSize: 16384);

            while (lines.Count < maxLines && stream.Position < maxBytes)
            {
                ct.ThrowIfCancellationRequested();
                var line = reader.ReadLine();
                if (line is null)
                {
                    break;
                }

                lines.Add(line);
            }

            return new FilePreviewSample(filePath, info.Exists ? info.Length : 0, lines);
        }, ct);
    }

    /// <summary>
    /// Streams and parses the complete log file asynchronously with progress reporting and cancellation.
    /// </summary>
    public async Task<List<LogEntry>> ParseFileAsync(
        ImportConfiguration configuration,
        IProgress<ImportProgress>? progress = null,
        CancellationToken ct = default)
    {
        var (engine, validation) = LogParserEngine.TryCreate(configuration);
        if (engine is null || !validation.IsValid)
        {
            throw new InvalidOperationException(validation.ErrorMessage ?? "Parser konnte nicht erstellt werden.");
        }

        return await Task.Run(() =>
        {
            var entries = new List<LogEntry>(capacity: 2048);
            var session = engine.CreateSession();
            var encoding = ResolveEncoding(configuration.EncodingName);
            var detectBom = configuration.EncodingName.StartsWith("Auto", StringComparison.OrdinalIgnoreCase);

            using var stream = new FileStream(configuration.FilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var totalBytes = stream.Length;
            using var reader = new StreamReader(stream, encoding, detectEncodingFromByteOrderMarks: detectBom, bufferSize: 65536);

            var lineNumber = 0;
            string? line;
            while ((line = reader.ReadLine()) is not null)
            {
                ct.ThrowIfCancellationRequested();
                lineNumber++;

                var completed = session.ProcessLine(line, lineNumber);
                if (completed is not null)
                {
                    entries.Add(completed);
                }

                if (progress is not null && lineNumber % 1000 == 0)
                {
                    progress.Report(new ImportProgress(stream.Position, totalBytes, lineNumber, entries.Count));
                }
            }

            var tail = session.Flush();
            if (tail is not null)
            {
                entries.Add(tail);
            }

            progress?.Report(new ImportProgress(totalBytes, totalBytes, lineNumber, entries.Count));
            return entries;
        }, ct);
    }
}
