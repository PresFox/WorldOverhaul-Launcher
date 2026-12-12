using System.Globalization;

namespace WorldOverhaul.Injector;

internal sealed partial class RailClassLibrary
{
    private static readonly string[] AdvancedGeometrySettings =
        ["BALLAST_HEIGHT", "BALLAST_EDGE_HEIGHT", "SLEEPER_HEIGHT", "RAIL_BASE_HEIGHT", "RAIL_PROFILE_HEIGHT", "RAIL_PROFILE_HALF_WIDTH"];
    private static readonly string[] AdvancedDynamicsSettings =
        ["ADHESION", "ROLLING_RESISTANCE", "AIR_DRAG", "CURVE_TOLERANCE", "SERVICE_BRAKE", "EMERGENCY_BRAKE",
            "STATION_SPEED", "STOP_RELEASE_SPEED", "GRADE_FORCE"];
    private static readonly char[] ProfileSeparators = [' ', '\t'];
    private const float MinimumNormalFloat = 1.17549435e-38f;

    internal static bool IsReadOnly(RailClassEntry entry) =>
        entry.Id.Replace("\"", "").Equals("METRO", StringComparison.OrdinalIgnoreCase);

    private static void RequireEditable(RailClassEntry? existing)
    {
        if (existing != null && IsReadOnly(existing))
            throw new InvalidDataException("The Metro rail class is read-only.");
    }

    private static string ApplyBasicAdvanced(string block, RailClassDraft draft, RailClassDraft candidate)
    {
        string profile = block;
        SetDimension("GAUGE", candidate.Gauge, draft.Gauge);
        SetDimension("TRACK_WIDTH", candidate.TrackWidth, draft.TrackWidth);
        candidate.Gauge = draft.Gauge;
        candidate.TrackWidth = draft.TrackWidth;

        candidate.VehicleGroup = SetNames("VEHICLE_GROUP", candidate.VehicleGroup, draft.VehicleGroup)!;
        candidate.ServiceGroup = SetNames("SERVICE_GROUP", candidate.ServiceGroup, draft.ServiceGroup)!;
        foreach (string key in new[] { "COMPATIBLE_CONNECTION", "UPGRADE_CATEGORY", "FORM_SUPPORT" })
        {
            string? value = SetNames(key, candidate.Settings.GetValueOrDefault(key), draft.Settings.GetValueOrDefault(key));
            if (value == null) candidate.Settings.Remove(key);
            else candidate.Settings[key] = value;
        }

        if (!SameNames(candidate.RequiredPhases, draft.RequiredPhases))
        {
            if (draft.RequiredPhases.Any(phase => !Token.IsMatch(phase)) ||
                draft.RequiredPhases.Distinct(StringComparer.OrdinalIgnoreCase).Count() != draft.RequiredPhases.Count)
                throw new InvalidDataException("Required phases must be unique valid tokens.");
            candidate.RequiredPhases = draft.RequiredPhases.Select(phase => phase.ToUpperInvariant()).ToList();
            profile = RewriteProfileValues(profile, "REQUIRED_PHASE", candidate.RequiredPhases);
        }

        foreach (string key in AdvancedGeometrySettings.Concat(AdvancedDynamicsSettings))
        {
            string? before = candidate.Settings.GetValueOrDefault(key);
            string? after = draft.Settings.GetValueOrDefault(key);
            if (after == before) continue;
            string[] arguments = ProfileArguments(after, key);
            if (arguments.Length == 0)
            {
                candidate.Settings.Remove(key);
                if (before != null) profile = RewriteProfileValues(profile, key, []);
                continue;
            }
            double[] values = ReadAdvancedNumbers(key, arguments);
            string[] previous = SplitProfileArguments(before);
            if (previous.Length == values.Length && previous.Select((argument, index) =>
                double.TryParse(argument, NumberStyles.Float, CultureInfo.InvariantCulture, out double number) &&
                number == values[index]).All(equal => equal)) continue;
            string value = string.Join(" ", values.Select(FormatNumber));
            candidate.Settings[key] = value;
            profile = RewriteProfileValues(profile, key, [value]);
        }
        return profile;

        void SetDimension(string key, double before, double after)
        {
            if (after.Equals(before)) return;
            if (!IsNativeNumber(after) || after <= 0)
                throw new InvalidDataException(key + " must be a positive finite number.");
            profile = RewriteProfileValues(profile, key, [FormatNumber(after)]);
        }

        string? SetNames(string key, string? before, string? after)
        {
            if (after == before) return before;
            string[] names = ProfileArguments(after, key);
            if (SameNames(SplitProfileArguments(before), names)) return before;
            if (key == "UPGRADE_CATEGORY")
            {
                if (names.Length > 1 || names.Length == 1 && !CatalogueReference.IsMatch(names[0]))
                    throw new InvalidDataException("Enter one upgrade category name.");
            }
            else if (key is "VEHICLE_GROUP" or "SERVICE_GROUP" || names.Length > 0)
                ValidateNames(string.Join(" ", names), key);
            if (key == "FORM_SUPPORT" && names.Any(name => name.ToUpperInvariant() is not ("SURFACE" or "BRIDGE" or "TUNNEL")))
                throw new InvalidDataException("Supported forms are SURFACE, BRIDGE and TUNNEL.");
            string? value = names.Length == 0 ? null : string.Join(" ", names).ToUpperInvariant();
            profile = RewriteProfileValues(profile, key, value == null ? [] : [value]);
            return value;
        }
    }

    private static bool IsNativeNumber(double value) => double.IsFinite(value) && Math.Abs(value) <= float.MaxValue &&
        (value == 0 || Math.Abs((float)value) >= MinimumNormalFloat);

    private static bool TryReadNativeNumber(string text, out double value)
    {
        if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) || !IsNativeNumber(value))
            return false;
        if (value != 0) return true;
        // A nonzero significand cannot be authored as zero after a parse underflow.
        foreach (char character in text)
        {
            if (character is 'e' or 'E') break;
            if (character is >= '1' and <= '9') return false;
        }
        return true;
    }

    private static string FormatNumber(double value) => value.ToString("R", CultureInfo.InvariantCulture);

    private static double[] ReadAdvancedNumbers(string key, string[] arguments)
    {
        bool validCount = key switch
        {
            "ROLLING_RESISTANCE" => arguments.Length == 2,
            "SERVICE_BRAKE" => arguments.Length is 1 or 2,
            _ => arguments.Length == 1
        };
        if (!validCount) throw new InvalidDataException(key + " has the wrong number of values.");

        var values = new double[arguments.Length];
        for (int index = 0; index < arguments.Length; index++)
        {
            if (!TryReadNativeNumber(arguments[index], out double value))
                throw new InvalidDataException("Enter a finite number for " + key + ".");
            bool valid = key switch
            {
                "RAIL_BASE_HEIGHT" => true,
                "BALLAST_HEIGHT" or "BALLAST_EDGE_HEIGHT" or "SLEEPER_HEIGHT" or "ROLLING_RESISTANCE" or "AIR_DRAG" or
                    "GRADE_FORCE" => value >= 0,
                "CURVE_TOLERANCE" => value is > 0 and <= 1,
                _ => value > 0
            };
            if (!valid) throw new InvalidDataException(key + " is outside its supported range.");
            values[index] = value;
        }
        return values;
    }

    private static string[] SplitProfileArguments(string? value) =>
        value?.Split(ProfileSeparators, StringSplitOptions.RemoveEmptyEntries) ?? [];

    private static string[] ProfileArguments(string? value, string key)
    {
        if (value?.Any(c => c != '\t' && char.IsControl(c)) == true)
            throw new InvalidDataException(key + " must be on one line.");
        return SplitProfileArguments(value);
    }

    private static bool SameNames(IEnumerable<string> first, IEnumerable<string> second) =>
        first.SequenceEqual(second, StringComparer.OrdinalIgnoreCase);

    private static string AppendProfileValues(string block, string key, IEnumerable<string> values)
    {
        var end = ProfileEnd.Match(block);
        string newline = end.Groups["ending"].Value;
        if (newline.Length == 0) newline = block[..end.Index].EndsWith("\r\n") ? "\r\n" : "\n";
        return block.Insert(end.Index, string.Concat(values.Select(value => "$" + key + " " + value + newline)));
    }

    private static string RewriteProfileValues(string block, string key, IReadOnlyList<string> values)
    {
        var entries = SettingsTokens.Entries(block, key);
        // Keep matching prefix and suffix rows when phases are inserted or removed in the middle.
        bool Matches(int entry, int value) => entries[entry].Groups[1].Value.Equals(values[value], StringComparison.OrdinalIgnoreCase);
        int first = 0;
        int oldEnd = entries.Count;
        int newEnd = values.Count;
        while (first < oldEnd && first < newEnd && Matches(first, first)) first++;
        while (first < oldEnd && first < newEnd && Matches(oldEnd - 1, newEnd - 1))
        {
            oldEnd--;
            newEnd--;
        }

        if (newEnd > oldEnd)
        {
            var extra = values.Skip(oldEnd).Take(newEnd - oldEnd);
            if (entries.Count == 0) block = AppendProfileValues(block, key, extra);
            else
            {
                int insertAt = oldEnd < entries.Count ? entries[oldEnd].Index : block.IndexOf('\n', entries[^1].Index) + 1;
                bool crlf = insertAt >= 2 && block[insertAt - 2] == '\r';
                string newline = crlf ? "\r\n" : "\n";
                block = block.Insert(insertAt, string.Concat(extra.Select(value => "$" + key + " " + value + newline)));
            }
        }
        for (int index = oldEnd - 1; index >= first; index--)
        {
            var row = entries[index];
            if (index >= newEnd) block = RemoveProfileValue(block, row);
            else if (!Matches(index, index))
            {
                var argument = row.Groups[1];
                string prefix = argument.Length == 0 && !char.IsWhiteSpace(block[argument.Index - 1]) ? " " : "";
                block = block.Remove(argument.Index, argument.Length).Insert(argument.Index, prefix + values[index]);
            }
        }
        return block;
    }

    private static void ValidateBasicNetwork(RailClassEntry previous, IReadOnlyList<RailClassEntry> profiles)
    {
        var edited = profiles.Single(profile => profile.Id == previous.Id);
        string[] oldVehicles = SplitProfileArguments(previous.VehicleGroup);
        string[] vehicles = SplitProfileArguments(edited.VehicleGroup);
        string[] services = SplitProfileArguments(edited.ServiceGroup);
        bool changedVehicles = !SameNames(oldVehicles, vehicles);
        bool changedServices = !SameNames(SplitProfileArguments(previous.ServiceGroup), services);
        if (changedVehicles || changedServices)
        {
            var running = profiles.SelectMany(profile => SplitProfileArguments(profile.VehicleGroup));
            var servicing = profiles.SelectMany(profile => SplitProfileArguments(profile.ServiceGroup));
            string? collision = vehicles.Intersect(servicing, StringComparer.OrdinalIgnoreCase).FirstOrDefault()
                ?? services.Intersect(running, StringComparer.OrdinalIgnoreCase).FirstOrDefault();
            if (collision != null)
                throw new InvalidDataException(collision + " is used as both a vehicle group and a service group.");
        }
        if (changedVehicles || (float)previous.Gauge != (float)edited.Gauge)
        {
            foreach (string group in vehicles.Union(oldVehicles, StringComparer.OrdinalIgnoreCase))
            {
                var members = profiles.Where(profile => SplitProfileArguments(profile.VehicleGroup)
                    .Contains(group, StringComparer.OrdinalIgnoreCase)).ToArray();
                var first = members.FirstOrDefault();
                if (first == null) continue;
                var mismatch = members.Skip(1).FirstOrDefault(profile => Math.Abs((float)profile.Gauge - (float)first.Gauge) > 0.001f);
                if (mismatch != null)
                    throw new InvalidDataException($"{first.Id} and {mismatch.Id} must use the same gauge in vehicle group {group} (within 0.001 m).");
            }
        }
    }

    private void ValidateBasicConnections(string previous, string candidate)
    {
        string[] ReadNames(string text) => SettingsTokens.Entries(text, "COMPATIBLE_CONNECTION")
            .SelectMany(entry => SplitProfileArguments(entry.Groups[1].Value)).ToArray();
        string[] names = ReadNames(candidate);
        if (SameNames(names, ReadNames(previous)) || names.Length == 0) return;
        var available = RailConnections();
        foreach (string name in names)
            if (!available.Contains(name, StringComparer.OrdinalIgnoreCase))
                throw new InvalidDataException("Unknown rail connection type: " + name);
    }
}
