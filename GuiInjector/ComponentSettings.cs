using System.Text;
using System.Text.RegularExpressions;

namespace WorldOverhaul.Injector;

// Both Workshop readers compare setting names, never the player's values.
internal sealed class ComponentSettings
{
    private sealed class Section
    {
        internal readonly Dictionary<string,string> Lines = new(StringComparer.OrdinalIgnoreCase);
        internal int End;
    }

    private readonly Dictionary<string,Section> sections = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<(string Section,string Key,int Start,int End)> rows = [];
    private readonly string text;
    private readonly Encoding encoding;
    private readonly byte[] preamble;

    internal ComponentSettings(byte[] bytes, string path, bool defaults = false)
    {
        (encoding, preamble) = Configuration.DetectEncoding(bytes);
        try { text = encoding.GetString(bytes, preamble.Length, bytes.Length - preamble.Length); }
        catch (DecoderFallbackException error) { throw new InvalidDataException("Invalid settings encoding: " + path, error); }
        if (text.Contains('\0')) throw new InvalidDataException("Expected a text settings file: " + path);

        string section = "";
        var current = sections[section] = new Section();
        foreach (Match row in Regex.Matches(text, @"[^\r\n]+"))
        {
            string line = row.Value.Trim();
            if (line.Length == 0 || line[0] is '#' or ';' || line.StartsWith("//", StringComparison.Ordinal)) continue;
            if (line[0] == '[')
            {
                int close = line.IndexOf(']');
                if (close < 2 || line[1..close].Trim().Length == 0)
                    throw new InvalidDataException("Invalid settings section in " + path);
                current.End = row.Index;
                section = line[1..close].Trim();
                if (!sections.TryGetValue(section, out current!)) current = sections[section] = new Section();
                continue;
            }

            // The component settings files use key=value. Traffic and builder
            // settings use $TOKEN value, sometimes with several operands.
            int split = line[0] == '$' ? line.IndexOfAny([' ', '\t', '=']) : line.IndexOf('=');
            if (split <= 0)
            {
                if (defaults) throw new InvalidDataException("Expected key=value or $TOKEN value in " + path);
                continue; // Preserve unrecognised local lines verbatim.
            }
            string key = line[..split].TrimEnd();
            if (!current.Lines.TryAdd(key, row.Value) && defaults)
                throw new InvalidDataException($"Duplicate default setting '{key}' in {path}.");
            if (!defaults)
            {
                int end = row.Index + row.Length;
                if (end < text.Length && text[end] == '\r') end++;
                if (end < text.Length && text[end] == '\n') end++;
                rows.Add((section, key, row.Index, end));
            }
        }
        current.End = text.Length;
    }

    // Return null when there is nothing to write. Insert before the next
    // section so a missing key can never inherit a different section.
    internal byte[]? Merge(ComponentSettings defaults)
    {
        var removals = new Dictionary<int,int>();
        foreach (var row in rows)
            if (!defaults.sections.TryGetValue(row.Section, out var suppliedSection) || !suppliedSection.Lines.ContainsKey(row.Key))
                removals.Add(row.Start, row.End);
        var insertions = new SortedDictionary<int,List<string>>();
        var newSections = new List<string>();
        foreach (var (name, supplied) in defaults.sections)
        {
            if (!sections.TryGetValue(name, out var local))
            {
                if (supplied.Lines.Count == 0) continue;
                newSections.Add("[" + name + "]");
                newSections.AddRange(supplied.Lines.Values);
                continue;
            }
            foreach (var (key, line) in supplied.Lines)
            {
                if (local.Lines.ContainsKey(key)) continue;
                if (!insertions.TryGetValue(local.End, out var lines)) insertions[local.End] = lines = [];
                lines.Add(line);
            }
        }
        if (removals.Count == 0 && insertions.Count == 0 && newSections.Count == 0) return null;
        if (!insertions.TryGetValue(text.Length, out var tail)) insertions[text.Length] = tail = [];
        tail.AddRange(newSections);

        string newline = Regex.Match(text, @"\r\n|\r|\n").Value;
        if (newline.Length == 0) newline = defaults.text.Contains("\r\n") ? "\r\n" : "\n";
        var output = new StringBuilder();
        int start = 0;
        foreach (int end in insertions.Keys.Concat(removals.Keys).Distinct().Order())
        {
            output.Append(text, start, end - start);
            if (insertions.TryGetValue(end, out var lines) && lines.Count > 0)
            {
                if (output.Length > 0 && output[^1] is not ('\n' or '\r')) output.Append(newline);
                foreach (var line in lines) output.Append(line).Append(newline);
            }
            start = removals.GetValueOrDefault(end, end);
        }
        return [..preamble, ..encoding.GetBytes(output.ToString())];
    }
}
