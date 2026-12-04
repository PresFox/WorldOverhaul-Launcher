using System.Text;
using System.Text.RegularExpressions;

namespace WorldOverhaul.Injector;

// This is the permanent lock list: removing a name restores that tool on the next map load.
internal sealed class CoreToolLockerState
{
    private sealed record Line(string Text, string Ending, string? Name, string? Comment);
    private readonly List<Line> lines = [];
    private readonly string preamble;
    internal IReadOnlyList<string> Names { get; }

    internal CoreToolLockerState(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (text.Contains('\0')) throw new InvalidDataException("Tool locker state contains NUL.");
        preamble = text.StartsWith('\uFEFF') ? "\uFEFF" : "";
        if (preamble.Length != 0) text = text[1..];
        var names = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        bool versionFound = false;
        foreach (Match match in Regex.Matches(text, @"([^\r\n]*)(\r\n|\r|\n|$)"))
        {
            if (match.Length == 0) continue;
            string content = match.Groups[1].Value, ending = match.Groups[2].Value;
            string trimmed = content.Trim();
            string? name = null, comment = null;
            if (Regex.IsMatch(trimmed, @"^\$FORMAT_VERSION(?:\s|$)"))
            {
                if (versionFound) throw new InvalidDataException("Tool locker format version may appear only once.");
                var version = Regex.Match(trimmed, @"^\$FORMAT_VERSION\s+1\s*(?:[#;].*)?$");
                if (!version.Success) throw new InvalidDataException("Only tool locker format version 1 is supported.");
                versionFound = true;
            }
            else if (trimmed.Length != 0 && !trimmed.StartsWith('$') && !trimmed.StartsWith('#')
                && !trimmed.StartsWith(';') && !trimmed.StartsWith("//", StringComparison.Ordinal))
            {
                // Unknown directives and unrecognised lines remain untouched rather than becoming editable tools.
                var entry = Regex.Match(content, @"^\s*(?<name>[^\s$#;]+)\s*(?<comment>[#;].*)?$");
                if (entry.Success)
                {
                    name = entry.Groups["name"].Value;
                    comment = entry.Groups["comment"].Success ? entry.Groups["comment"].Value : null;
                    if (seen.Add(name)) names.Add(name);
                }
            }
            lines.Add(new(content, ending, name, comment));
        }
        if (!versionFound) throw new InvalidDataException("Tool locker state is missing $FORMAT_VERSION 1.");
        Names = names.AsReadOnly();
    }

    internal string Remove(IEnumerable<string> names)
    {
        ArgumentNullException.ThrowIfNull(names);
        var removed = new HashSet<string>(names, StringComparer.Ordinal);
        var result = new StringBuilder(preamble);
        foreach (var line in lines)
        {
            if (line.Name == null || !removed.Contains(line.Name))
                result.Append(line.Text).Append(line.Ending);
            else if (line.Comment != null)
                result.Append(line.Comment).Append(line.Ending);
        }
        return result.ToString();
    }
}
