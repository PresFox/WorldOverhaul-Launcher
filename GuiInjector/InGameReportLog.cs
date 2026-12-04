using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace WorldOverhaul.Injector;

internal static class InGameReportLog
{
    internal const string SeverityName = "severity-2-and-higher.jsonl";
    internal const string TailName = "last-10000.jsonl";
    private const int TailLines = 10_000;
    private static readonly Encoding SourceEncoding = new UTF8Encoding(true, true);
    private static readonly JsonSerializerOptions JsonOptions = new() {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };
    private static readonly Regex ComponentDescription = new(
        @"\AComponent described: (?<id>[^\s]+) \(.*\) v(?<version>[^\s]+)\z",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    private readonly record struct LogRecord(string Sender, int SeverityNum, decimal StartupUs,
        decimal WorldUs, string Time, string SeverityText, string Message);

    internal static Dictionary<string, string> Write(ZipArchive archive, string? logPath, CancellationToken token, out string? sessionId)
    {
        sessionId = null;
        var versions = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        long lineCount = 0;
        token.ThrowIfCancellationRequested();
        if (logPath == null)
        {
            archive.CreateEntry(SeverityName);
            archive.CreateEntry(TailName);
            return versions;
        }
        // Keep the frozen snapshot open across both passes. This avoids holding the tail
        // in memory and lets each ZIP entry be written sequentially even for very large logs.
        using var source = new FileStream(logPath, FileMode.Open, FileAccess.Read, FileShare.Read);
        using (var reader = OpenReader(source))
        using (var destination = OpenEntry(archive, SeverityName))
        {
            while (reader.ReadLine() is { } line)
            {
                token.ThrowIfCancellationRequested();
                var record = Parse(line, ++lineCount);
                if (record.SeverityNum >= 2)
                    destination.WriteLine(JsonSerializer.Serialize(record, JsonOptions));

                if (record.Sender == "WorldOverhaulLoader" && record.Message.StartsWith("Component described: ", StringComparison.Ordinal))
                {
                    Match match = ComponentDescription.Match(record.Message);
                    if (match.Success)
                        versions[match.Groups["id"].Value] = match.Groups["version"].Value;
                }
                const string prefix = "Session ID ";
                if (record.Sender == "diagnostics" && record.Message.StartsWith(prefix, StringComparison.Ordinal))
                {
                    int end = record.Message.IndexOf(':', prefix.Length);
                    if (end > prefix.Length && InGameScreenshots.IsSessionId(record.Message[prefix.Length..end]))
                        sessionId = record.Message[prefix.Length..end];
                }
            }
        }

        source.Position = 0;
        using var tailReader = OpenReader(source);
        using var tail = OpenEntry(archive, TailName);
        long skip = Math.Max(0, lineCount - TailLines);
        for (long index = 0; index < lineCount; index++)
        {
            token.ThrowIfCancellationRequested();
            string line = tailReader.ReadLine() ?? throw new EndOfStreamException("The report log changed while reading its tail.");
            if (index >= skip)
                tail.WriteLine(JsonSerializer.Serialize(Parse(line, index + 1), JsonOptions));
        }
        return versions;
    }

    private static StreamReader OpenReader(Stream stream) =>
        new(stream, SourceEncoding, detectEncodingFromByteOrderMarks: false, bufferSize: 64 * 1024, leaveOpen: true);

    private static StreamWriter OpenEntry(ZipArchive archive, string name) =>
        new(archive.CreateEntry(name, CompressionLevel.Optimal).Open()) { NewLine = "\n" };

    private static LogRecord Parse(string line, long lineNumber)
    {
        string[] fields = line.Split('#', 7);
        const NumberStyles integer = NumberStyles.AllowLeadingSign;
        if (fields.Length != 7 ||
            !int.TryParse(fields[1], integer, CultureInfo.InvariantCulture, out int severity) ||
            !decimal.TryParse(fields[2], integer, CultureInfo.InvariantCulture, out decimal startup) ||
            !decimal.TryParse(fields[3], integer, CultureInfo.InvariantCulture, out decimal world))
            throw new InvalidDataException($"Invalid report log entry at line {lineNumber}. Expected seven fields with a numeric severity and microsecond timestamps.");
        return new(fields[0], severity, startup, world, fields[4], fields[5], fields[6]);
    }
}
