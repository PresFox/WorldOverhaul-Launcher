using System.IO.Compression;
using System.Text;
using System.Security.Cryptography;
namespace WorldOverhaul.Injector;
internal static class BugLogArchive
{
    internal const int MaxZipBytes = 10 * 1000 * 1000;
    internal static BugAttachment? Build(string gameRoot, out string summary, int limit = MaxZipBytes, string? loaderLogSnapshot = null)
    {
        var files = BugReportSubmission.LogFiles(gameRoot,loaderLogSnapshot);
        summary = "No log files were found";
        if (files.Count == 0) return null;
        string temp = Path.Combine(Path.GetTempPath(),"worldoverhaul-report-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        try {
            string data = Path.Combine(temp,"logs"); Directory.CreateDirectory(data);
            string? loader = null;
            var unavailable = new List<string>();
            foreach (var file in files) {
                string target = Path.Combine(data,file.Name);
                try {
                using var input = new FileStream(file.Path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite | FileShare.Delete);
                using var output = File.Create(target);
                // Snapshot only the bytes present when opened: a running game must not keep this loop alive.
                long remaining = input.Length; byte[] buffer = new byte[81920];
                while (remaining > 0) { int n = input.Read(buffer,0,(int)Math.Min(buffer.Length,remaining)); if (n == 0) break; output.Write(buffer,0,n); remaining -= n; }
                if (file.Name == "world_overhaul_loader.txt") loader = target;
                } catch (Exception ex) when (loaderLogSnapshot != null && file.Name != "world_overhaul_loader.txt" && ex is IOException or UnauthorizedAccessException) {
                    if (File.Exists(target)) File.Delete(target);
                    unavailable.Add(file.Name + " (unavailable while collecting the report)");
                }
            }
            if (loader != null) Split(loader,data);
            string zip = Path.Combine(temp,"game-logs.zip");
            void Pack(bool full) {
                File.WriteAllText(Path.Combine(data,"README.txt"),
                    "Original local logs are unchanged. errors.txt contains all Loader failure messages (category 2). parsing_errors.txt contains all definition and parsing failures (categories 6 and 7). performance.txt contains all performance messages (category 8). All three files include continuations and are never trimmed. components contains the last 500 messages per sender.\n" +
                    (full ? "Complete Loader log included.\n" : "Complete Loader log omitted to keep ZIP within 10 MB.\n") +
                    (unavailable.Count == 0 ? "" : "Unavailable logs: " + string.Join(", ",unavailable) + "\n"));
                if (File.Exists(zip)) File.Delete(zip);
                ZipFile.CreateFromDirectory(data,zip,CompressionLevel.SmallestSize,false);
            }
            Pack(true);
            bool omitted = false;
            if (new FileInfo(zip).Length > limit && loader != null) { File.Delete(loader); omitted = true; Pack(false); }
            if (new FileInfo(zip).Length > limit) throw new IOException("The log ZIP still exceeds 10 MB without the full Loader log. Your draft has been kept. Uncheck logs to submit, or contact the team to share the logs separately.");
            summary = "game-logs.zip: complete errors, parsing errors and performance messages, last 500 messages per component, available crash/injector/game logs" + (omitted ? "; full Loader log omitted (size limit)" : "; full Loader log included when available");
            if (unavailable.Count > 0) summary += "; unavailable: " + string.Join(", ",unavailable);
            return new("game-logs.zip",File.ReadAllBytes(zip),"application/zip");
        } finally { Directory.Delete(temp,true); }
    }
    private static void Split(string loader,string folder)
    {
        var recent = new Dictionary<string,Queue<string>>(StringComparer.Ordinal);
        Directory.CreateDirectory(Path.Combine(folder,"components"));
        using var errors = new StreamWriter(Path.Combine(folder,"errors.txt"),false,new UTF8Encoding(false));
        using var parsingErrors = new StreamWriter(Path.Combine(folder,"parsing_errors.txt"),false,new UTF8Encoding(false));
        using var performance = new StreamWriter(Path.Combine(folder,"performance.txt"),false,new UTF8Encoding(false));
        string sender = "unclassified"; bool error = false, parsingError = false, performanceMessage = false;
        foreach (string line in File.ReadLines(loader)) {
            var parts = line.Split('#',3);
            if (parts.Length == 3 && int.TryParse(parts[0],out int severity) && severity is >= 0 and <= 10) {
                sender = parts[1].Length == 0 ? "unclassified" : parts[1]; error = severity == 2;
                parsingError = severity is 6 or 7;
                performanceMessage = severity == 8;
                if (!recent.TryGetValue(sender,out var queue)) recent[sender] = queue = new();
                queue.Enqueue(line); if (queue.Count > 500) queue.Dequeue();
            } else {
                if (!recent.TryGetValue(sender,out var queue)) recent[sender] = queue = new();
                // Continuations belong to the preceding message, not a new component entry.
                if (queue.Count == 0) queue.Enqueue(line);
                else { var entries = queue.ToArray(); entries[^1] += "\n" + line; recent[sender] = new Queue<string>(entries); }
            }
            if (error) errors.WriteLine(line);
            if (parsingError) parsingErrors.WriteLine(line);
            if (performanceMessage) performance.WriteLine(line);
        }
        foreach (var (name,entries) in recent) {
            string safe = string.Concat(name.Take(64).Select(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' ? c : '_'));
            string hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(name)))[..8];
            File.WriteAllLines(Path.Combine(folder,"components",safe + "-" + hash + ".txt"),entries,new UTF8Encoding(false));
        }
    }
}
