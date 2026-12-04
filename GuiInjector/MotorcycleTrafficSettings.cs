using System.Globalization;
using System.Text.RegularExpressions;

namespace WorldOverhaul.Injector;

internal enum MotorcycleAdjustmentMode
{
    Inherit,
    Percent,
    Fixed
}

internal readonly record struct MotorcycleAdjustment(MotorcycleAdjustmentMode Mode, double Amount)
{
    private static readonly Regex NumberToken = new(
        @"\A[+-]?(?:[0-9]+(?:\.[0-9]*)?|\.[0-9]+)(?:[eE][+-]?[0-9]+)?\z",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    internal static MotorcycleAdjustment FromToken(string? token, bool requireSign = false)
    {
        if (token is null && !requireSign) return new(MotorcycleAdjustmentMode.Inherit, 0);

        bool percent = token?.EndsWith('%') == true;
        string number = percent ? token![..^1] : token ?? "";
        if (!NumberToken.IsMatch(number) || (requireSign && number[0] is not ('+' or '-')) ||
            !double.TryParse(number, NumberStyles.Float, CultureInfo.InvariantCulture, out double amount) ||
            !double.IsFinite(amount))
            throw new InvalidDataException("Enter a signed change such as +0.5, -1, +60% or -50%.");

        return new(percent ? MotorcycleAdjustmentMode.Percent : MotorcycleAdjustmentMode.Fixed, amount);
    }

    internal string? ToToken()
    {
        if (Mode == MotorcycleAdjustmentMode.Inherit) return null;
        if (!double.IsFinite(Amount)) throw new InvalidDataException("Enter a finite motorcycle adjustment.");

        string sign = double.IsNegative(Amount) ? "" : "+";
        string suffix = Mode == MotorcycleAdjustmentMode.Percent ? "%" : "";
        return sign + Amount.ToString("R", CultureInfo.InvariantCulture) + suffix;
    }
}

internal sealed record MotorcycleTrafficField(
    string BaseKey, string Label, string Unit, string Description,
    double Minimum, double Maximum = double.PositiveInfinity, double DisplayScale = 1)
{
    internal string Key { get; } = "MOTORCYCLE_" + BaseKey;
}

internal readonly record struct MotorcycleTrafficValue(double Shared, double Requested, double Limited, double Effective)
{
    internal bool IsLimited => Requested != Limited;
}

internal sealed record MotorcycleTrafficPreview(
    bool UsesSharedProfile, IReadOnlyDictionary<string, MotorcycleTrafficValue> Values);

internal static class MotorcycleTrafficSettings
{
    internal static IReadOnlyList<MotorcycleTrafficField> Fields { get; } =
    [
        new("ACCELERATION", "Acceleration", "m/s²", "How quickly vehicles gain speed.", .1),
        new("COMFORTABLE_BRAKING", "Comfortable braking", "m/s²", "Normal deceleration.", .1),
        new("EMERGENCY_BRAKING", "Emergency braking", "m/s²", "Maximum braking.", .1),
        new("TIME_HEADWAY", "Following time", "s", "Time gap to the vehicle in front.", .5),
        new("MINIMUM_GAP", "Minimum gap", "m", "Standstill space between vehicles.", .5),
        new("POLITENESS", "Consideration for other drivers", "", "Higher values give more weight to the effect on nearby vehicles.", 0),
        new("SAFE_LANE_CHANGE_BRAKING", "Safe braking during lane changes", "m/s²", "Maximum braking imposed on a following vehicle when changing lanes.", .1),
        new("LANE_CHANGE_THRESHOLD", "Benefit needed to change lanes", "m/s²", "Higher values discourage changes with little benefit.", 0),
        new("KEEP_RIGHT_BIAS", "Keep-right preference", "m/s²", "Extra preference for the rightmost free lane.", 0),
        new("KEEP_RIGHT_CLEAR_DISTANCE", "Keep-right clear distance", "m", "Minimum clear distance ahead before moving back to the right.", 0),
        new("KEEP_RIGHT_CLEAR_HEADWAY", "Keep-right clear headway", "s", "Required time clearance ahead and behind, based on vehicle speeds.", 0),
        new("LANE_CHANGE_SECONDS", "Lane-change duration", "s", "Time taken to complete a lane change.", .5),
        new("LANE_CHANGE_COOLDOWN", "Time between lane changes", "s", "Minimum pause before another lane change.", 0),
        new("OVERTAKE_SLOW_RATIO", "Slow-vehicle speed threshold", "%", "Consider overtaking when the leader travels below this share of the vehicle’s target speed.", 0, 1, 100),
        new("OVERTAKE_DELAY", "Delay before overtaking", "s", "How long the leader must remain below the speed threshold.", 0),
        new("OVERTAKE_MIN_GAP", "Minimum overtaking gap", "m", "Base clearance required in the target lane, in addition to the time-based gaps.", .5),
        new("OVERTAKE_FRONT_HEADWAY", "Overtaking front headway", "s", "Extra space ahead based on the vehicle’s speed.", 0),
        new("OVERTAKE_REAR_HEADWAY", "Overtaking rear headway", "s", "Extra space behind based on the approaching vehicle’s speed.", 0)
    ];

    internal static MotorcycleTrafficPreview Evaluate(TrafficSettingsDraft draft,
        IReadOnlyDictionary<string, MotorcycleAdjustment>? edits = null)
    {
        var sharedValues = Fields.ToDictionary(field => field.BaseKey, field => draft.Number(field.BaseKey), StringComparer.Ordinal);
        var adjustments = Fields.ToDictionary(field => field.Key, field =>
            edits != null && edits.TryGetValue(field.Key, out var edited)
                ? edited : MotorcycleAdjustment.FromToken(draft.Motorcycle(field.Key)), StringComparer.Ordinal);
        return Evaluate(sharedValues, adjustments);
    }

    internal static MotorcycleTrafficPreview Evaluate(IReadOnlyDictionary<string, double> sharedValues,
        IReadOnlyDictionary<string, MotorcycleAdjustment> adjustments)
    {
        var values = new Dictionary<string, MotorcycleTrafficValue>(Fields.Count, StringComparer.Ordinal);
        foreach (var field in Fields)
        {
            double shared = sharedValues[field.BaseKey];
            var adjustment = adjustments.GetValueOrDefault(field.Key);
            double requested = adjustment.Mode switch
            {
                MotorcycleAdjustmentMode.Percent => shared * (1 + adjustment.Amount / 100),
                MotorcycleAdjustmentMode.Fixed => shared + adjustment.Amount,
                _ => shared
            };
            // The native floor can limit a reduction, but never pushes a value above its shared baseline.
            double limited = Math.Clamp(requested, Math.Min(shared, field.Minimum), field.Maximum);
            values.Add(field.Key, new(shared, requested, limited, limited));
        }

        double emergencyBraking = values["MOTORCYCLE_EMERGENCY_BRAKING"].Limited;
        bool usesSharedProfile = values["MOTORCYCLE_COMFORTABLE_BRAKING"].Limited > emergencyBraking ||
            values["MOTORCYCLE_SAFE_LANE_CHANGE_BRAKING"].Limited >= emergencyBraking ||
            values.Values.Any(value => !double.IsFinite(value.Limited));
        if (usesSharedProfile)
        {
            foreach (var field in Fields)
            {
                var value = values[field.Key];
                values[field.Key] = value with { Effective = value.Shared };
            }
        }

        return new(usesSharedProfile, values);
    }
}
