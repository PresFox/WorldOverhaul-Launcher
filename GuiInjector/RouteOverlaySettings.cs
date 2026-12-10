using System.Globalization;
using System.Text.RegularExpressions;

namespace WorldOverhaul.Injector;

internal sealed class RouteOverlaySettings
{
    private const string ModeKey = "ROUTE_DEBUG";
    private const string HotkeyKey = "ROUTE_DEBUG_KEY";
    private const string StandstillKey = "ROUTE_DEBUG_STANDSTILL";
    private const string LightsKey = "ROUTE_DEBUG_LIGHTS";
    private const string TurnLinesKey = "ROUTE_DEBUG_TURN_LINES";

    // The native parser reads floating-point settings as float, while the controls use double.
    internal sealed record NumberSpec(string Key, double Minimum, double Maximum, double Default,
        double UiMinimum, double Step, bool MinimumExclusive = false, bool Integer = false);

    internal static IReadOnlyList<NumberSpec> Numbers { get; } = Array.AsReadOnly(new NumberSpec[]
    {
        new("ROUTE_DEBUG_RADIUS", 0, 5000, 250, 0.1, 0.1, MinimumExclusive: true),
        new("ROUTE_DEBUG_MAX_MARKERS", 1, 20000, 1500, 1, 1, Integer: true),
        new("ROUTE_DEBUG_LOOKAHEAD", 0, 1000, 120, 0.1, 0.1, MinimumExclusive: true),
        new("ROUTE_DEBUG_TRAIL", 0, 500, 60, 0, 1),
        new("ROUTE_DEBUG_MARKER_SIZE", 0, 10, 0.8, 0.1, 0.1, MinimumExclusive: true),
        new("ROUTE_DEBUG_STANDSTILL_STEP", 1, 60, 5, 1, 0.1),
        new("ROUTE_DEBUG_TURN_RADIUS", 0, 1000, 90, 0.1, 0.1, MinimumExclusive: true),
        new("ROUTE_DEBUG_MAX_TURN_MARKERS", 1, 20000, 5000, 1, 1, Integer: true),
    });

    private static readonly Dictionary<string, NumberSpec> NumberByKey = Numbers.ToDictionary(spec => spec.Key);
    private static readonly Regex Row = new(@"\A[ \t\r\v\f]*(?<key>[^ \t\r\v\f]+)[ \t\r\v\f]+(?<value>[^ \t\r\v\f]+)[ \t\r\v\f]*\z",
        RegexOptions.NonBacktracking);
    private static readonly Regex FloatToken = new(@"\A-?(?:[0-9]+(?:\.[0-9]*)?|\.[0-9]+)(?:E[+-]?[0-9]+)?\z",
        RegexOptions.NonBacktracking);

    private sealed record Entry(int Line, int Start, int Length, string Value);
    private Dictionary<string, Entry> entries;

    internal RouteOverlaySettings(string text)
    {
        entries = ReadEntries(text);
        Text = text;
    }

    internal string Text { get; private set; }
    internal string Mode => Read(ModeKey) is string value && IsMode(value) ? value : "OFF";
    internal string Key => Read(HotkeyKey) is string value && IsHotkey(value) ? value : "F9";

    internal bool Enabled(string key) => Read(key) switch
    {
        "ON" => true,
        "OFF" => false,
        _ => DefaultEnabled(AsciiUpper(key)),
    };

    internal double Number(string key)
    {
        NumberSpec spec = NumberByKey[AsciiUpper(key)];
        return Read(spec.Key) is string value && TryNumber(spec, value, out double number) ? number : spec.Default;
    }

    internal IReadOnlyList<string> InvalidKeys => entries
        .Where(pair => pair.Key.StartsWith('$') && ValueError(pair.Key[1..], pair.Value.Value) != null)
        .Select(pair => pair.Key[1..]).ToArray();

    internal void RepairInvalidValues()
    {
        foreach (string key in InvalidKeys)
        {
            string value = key switch
            {
                ModeKey => "OFF",
                HotkeyKey => "F9",
                StandstillKey or LightsKey or TurnLinesKey => DefaultEnabled(key) ? "ON" : "OFF",
                _ => NumberByKey[key].Default.ToString(CultureInfo.InvariantCulture),
            };
            Set(key, value);
        }
    }

    internal void Set(string key, string value)
    {
        key = AsciiUpper(key);
        if (key is not (ModeKey or HotkeyKey or StandstillKey or LightsKey or TurnLinesKey) && !NumberByKey.ContainsKey(key))
            throw new ArgumentException($"Unknown route overlay setting {key}.", nameof(key));

        value = AsciiUpper(value);
        if (ValueError(key, value) is string error)
            throw new InvalidDataException($"${key} {error}");

        string candidate;
        if (entries.TryGetValue("$" + key, out Entry? entry))
        {
            candidate = Text.Remove(entry.Start, entry.Length).Insert(entry.Start, value);
        }
        else
        {
            string newline = Text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
            bool endsWithNewline = Text.EndsWith('\n');
            string separator = Text is "" or "\uFEFF" || endsWithNewline ? "" : newline;
            candidate = Text + separator + "$" + key + " " + value + (endsWithNewline ? newline : "");
        }

        entries = ReadEntries(candidate);
        Text = candidate;
    }

    internal void Validate()
    {
        foreach ((string key, Entry entry) in entries)
        {
            if (key.StartsWith('$') && ValueError(key[1..], entry.Value) is string error)
                throw LineError(entry.Line, $"{key} {error}");
        }
    }

    private bool DefaultEnabled(string key) => key switch
    {
        StandstillKey => true,
        LightsKey => Mode != "OFF",
        TurnLinesKey => false,
        _ => throw new ArgumentException($"Unknown route overlay toggle {key}.", nameof(key)),
    };

    private string? Read(string key) => entries.GetValueOrDefault("$" + AsciiUpper(key))?.Value;

    private static string? ValueError(string key, string value)
    {
        switch (key)
        {
            case ModeKey:
                return IsMode(value) ? null : "requires OFF, SELECTED or ALL.";
            case HotkeyKey:
                return IsHotkey(value) ? null : "requires F1–F24, a single letter or digit, or a hex key code from 0x01 to 0xFE.";
            case StandstillKey:
            case LightsKey:
            case TurnLinesKey:
                return value is "ON" or "OFF" ? null : "requires ON or OFF.";
        }

        if (!NumberByKey.TryGetValue(key, out NumberSpec? spec) || TryNumber(spec, value, out _))
            return null;

        string minimum = spec.Minimum.ToString(CultureInfo.InvariantCulture);
        string maximum = spec.Maximum.ToString(CultureInfo.InvariantCulture);
        if (spec.Integer)
            return $"requires a whole number from {minimum} to {maximum}.";
        return spec.MinimumExclusive
            ? $"requires a finite number above {minimum} and at most {maximum}."
            : $"requires a finite number from {minimum} to {maximum}.";
    }

    private static bool IsMode(string value) => value is "OFF" or "SELECTED" or "ALL";

    private static bool IsHotkey(string value)
    {
        if (value.Length == 1)
            return value[0] is >= 'A' and <= 'Z' or >= '0' and <= '9';
        if (value.Contains('\0'))
            return false;
        if (value.Length > 1 && value[0] == 'F')
            return int.TryParse(value.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out int function)
                && function is >= 1 and <= 24;
        return value.StartsWith("0X", StringComparison.Ordinal)
            && int.TryParse(value.AsSpan(2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out int code)
            && code is >= 1 and <= 0xFE;
    }

    private static bool TryNumber(NumberSpec spec, string value, out double number)
    {
        number = 0;
        if (spec.Integer)
        {
            if (value.Contains('\0') || !int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int parsed))
                return false;
            number = parsed;
        }
        else
        {
            if (!FloatToken.IsMatch(value) || !float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out float parsed)
                || !float.IsFinite(parsed))
                return false;

            // from_chars reports a range error when a nonzero mantissa underflows to zero.
            if (parsed == 0)
            {
                int exponent = value.IndexOf('E');
                ReadOnlySpan<char> mantissa = exponent < 0 ? value.AsSpan() : value.AsSpan(0, exponent);
                if (mantissa.IndexOfAnyInRange('1', '9') >= 0)
                    return false;
            }
            number = parsed;
        }

        return number <= spec.Maximum && (spec.MinimumExclusive ? number > spec.Minimum : number >= spec.Minimum);
    }

    private static Dictionary<string, Entry> ReadEntries(string text)
    {
        var result = new Dictionary<string, Entry>(StringComparer.Ordinal);
        int offset = text.StartsWith('\uFEFF') ? 1 : 0;
        int lineNumber = 1;
        while (offset < text.Length)
        {
            int newline = text.IndexOf('\n', offset);
            int end = newline < 0 ? text.Length : newline;
            string line = text[offset..end];
            string content = line.TrimStart(' ', '\t', '\r');
            if (content.Length != 0 && !content.StartsWith('#'))
            {
                Match row = Row.Match(line);
                if (!row.Success)
                    throw LineError(lineNumber, "Expected one token and one value.");
                string key = AsciiUpper(row.Groups["key"].Value);
                Group value = row.Groups["value"];
                if (!result.TryAdd(key, new Entry(lineNumber, offset + value.Index, value.Length, AsciiUpper(value.Value))))
                    throw LineError(lineNumber, $"Duplicate token {key}.");
            }

            offset = newline < 0 ? end : newline + 1;
            lineNumber++;
        }
        return result;
    }

    private static InvalidDataException LineError(int line, string message) => new($"route_debug.ini:{line}: {message}");

    private static string AsciiUpper(string value) => string.Create(value.Length, value, static (target, source) =>
    {
        for (int i = 0; i < source.Length; i++)
            target[i] = char.IsAsciiLetterLower(source[i]) ? (char)(source[i] - 'a' + 'A') : source[i];
    });
}
