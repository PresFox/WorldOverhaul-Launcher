using System.Globalization;

namespace WorldOverhaul.Injector;

internal sealed class BuilderSettingsDraft(string original)
{
    private readonly Dictionary<string, double> initial = new();
    private readonly Dictionary<string, double> changes = new();

    internal double Read(string key, double fallback)
    {
        var value = fallback;
        if (SettingsTokens.Read(original, key) is { } token &&
            (!double.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out value) ||
             !float.IsFinite((float)value)))
            throw new InvalidDataException($"Invalid number for ${key}.");
        initial.Add(key, value);
        return value;
    }

    internal void Set(string key, double value)
    {
        // Avoid introducing slider arithmetic noise or rewriting the author's original formatting.
        value = Math.Round(value, 6);
        if (value == initial[key]) changes.Remove(key);
        else changes[key] = value;
    }

    internal string Export()
    {
        var text = original;
        foreach (var (key, value) in changes)
        {
            if (!float.IsFinite((float)value)) throw new InvalidDataException($"Invalid number for ${key}.");
            text = SettingsTokens.Set(text, key, value.ToString("0.######", CultureInfo.InvariantCulture));
        }
        return text;
    }

    // Infrastructure's DotZoneOf at or inside the zoom reference distance.
    internal static (double Grab, double Release) CloseReach(double size, double grab, double release, double limit)
    {
        double actual = Math.Min(size * grab / 100, Math.Max(limit, size));
        return (actual, actual * release / grab);
    }
}
