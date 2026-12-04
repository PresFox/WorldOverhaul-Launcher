using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace WorldOverhaul.Injector;

// Display the authored Core ranges, never Core's compiled fallback years.
// Parse and validate only eraOn, old, mid and late using Core's quoted-value
// contract. Unrelated settings, including legitimate empty values, do not affect
// the timeline. This reader never rewrites the shared Core configuration.
internal sealed record CoreEraRanges(int? OldBefore, int? MidFirst, int? MidLast, int? LateFrom, string? Error)
{
    internal static CoreEraRanges Read(string runtime)
    {
        string path = Path.Combine(runtime, "config/core/settings.ini");
        try
        {
            if (!File.Exists(path)) return Unavailable("Core settings.ini is missing.");
            if (new FileInfo(path).Length > 2 * 1024 * 1024) return Unavailable("Core settings.ini is too large.");
            return Parse(File.ReadAllText(path, new UTF8Encoding(false, true)));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or DecoderFallbackException)
        { return Unavailable("Cannot read Core settings.ini: " + e.Message); }
    }

    internal static CoreEraRanges Parse(string text)
    {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        int number = 0;
        foreach (string line in text.TrimStart('\uFEFF').Split('\n'))
        {
            number++;
            string row = line.Trim(' ', '\t', '\r');
            if (row.Length == 0 || row.StartsWith('#')) continue;
            // Recognise a whole era key before requiring Name=Value, so a malformed
            // era line still reports an error while other components' keys are ignored.
            if (!Regex.IsMatch(row, @"^(?:eraOn|old|mid|late)(?=[\t =\0]|$)", RegexOptions.IgnoreCase)) continue;
            if (row.Contains('\0')) return Unavailable($"Core settings.ini line {number}: era setting contains NUL characters.");
            int equal = row.IndexOf('=');
            if (equal <= 0) return Unavailable($"Core settings.ini line {number}: expected Name=Value.");
            string key = row[..equal].Trim(' ', '\t', '\r'), value = row[(equal + 1)..].Trim(' ', '\t', '\r');
            if (!Regex.IsMatch(key, "^[A-Za-z0-9_.]+$")) return Unavailable($"Core settings.ini line {number}: invalid setting name.");
            if (value.Length == 0) return Unavailable($"Core settings.ini line {number}: missing setting value.");
            if (value.StartsWith('"'))
            {
                if (value.Length < 2 || !value.EndsWith('"')) return Unavailable($"Core settings.ini line {number}: unterminated quote.");
                value = value[1..^1];
            }
            if (value.Contains('"')) return Unavailable($"Core settings.ini line {number}: unexpected quote.");
            if (!values.TryAdd(key, value)) return Unavailable("Core settings.ini has a duplicate setting: " + key + ".");
        }
        if (values.TryGetValue("eraOn", out string? enabled) && enabled.ToLowerInvariant() is not ("0" or "1" or "false" or "true"))
            return Unavailable("eraOn must be 0, 1, false or true.");
        if (!values.TryGetValue("old", out string? old) || !values.TryGetValue("mid", out string? mid) || !values.TryGetValue("late", out string? late))
            return Unavailable("Core settings.ini must define old, mid and late year ranges.");
        static bool Year(string s, out int value) { value = 0; return Regex.IsMatch(s, "^-?[0-9]+$") && int.TryParse(s, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out value); }
        // Assign separately: short-circuit parsing must leave no partial display range.
        if (!old.StartsWith("BEFORE_", StringComparison.OrdinalIgnoreCase) || !Year(old[7..], out int oldBefore))
            return Unavailable("Old requires BEFORE_<year>.");
        string[] span = mid.Split('_');
        if (span.Length != 2 || !Year(span[0], out int first) || !Year(span[1], out int last))
            return Unavailable("Mid requires <first year>_<last year>.");
        if (!late.StartsWith("FROM_", StringComparison.OrdinalIgnoreCase) || !Year(late[5..], out int from))
            return Unavailable("Late requires FROM_<year>.");
        if (first > last || oldBefore != first || (long)last + 1 != from)
            return Unavailable("Era ranges must be ordered and meet without gaps or overlaps.");
        return new(oldBefore, first, last, from, null);
    }

    internal string Badge(string era) => Error != null ? Name(era) + " · Years unavailable" : era switch
    {
        "old" => "Old · Before " + OldBefore!.Value.ToString(CultureInfo.InvariantCulture),
        "mid" => "Mid · " + MidFirst!.Value.ToString(CultureInfo.InvariantCulture) + "–" + MidLast!.Value.ToString(CultureInfo.InvariantCulture),
        "late" => "Late · " + LateFrom!.Value.ToString(CultureInfo.InvariantCulture) + " onward",
        _ => throw new ArgumentException("Unknown era.", nameof(era))
    };
    private static string Name(string era) => era switch { "old" => "Old", "mid" => "Mid", "late" => "Late", _ => throw new ArgumentException("Unknown era.", nameof(era)) };
    private static CoreEraRanges Unavailable(string reason) => new(null, null, null, null, reason);
}
