using System.Globalization;
using System.Text.RegularExpressions;

namespace WorldOverhaul.Injector;

// Geometry-only width metadata from older launchers is not a cost multiplier.
internal static class RailBridgeWidthCosts
{
    const string MarkerName = "LAUNCHER_RAIL_BRIDGE_COST_WIDTH_SCALE";
    static readonly Regex Marker = new(@"(?m)^[ \t]*#[ \t]*" + MarkerName + @"\b[^\r\n]*(?:\r?\n|$)");
    static readonly Regex Resource = new(@"(?m)^[ \t]*\$COST_RESOURCE[ \t]+(?<resource>[^\s#]+)[ \t]+(?<amount>[^\s#]+)");

    internal static decimal RecordedScale(string text)
    {
        var matches = Marker.Matches(text);
        if (matches.Count == 0) return 1;
        string value = matches[0].Value.Trim().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Last();
        if (matches.Count != 1 || !decimal.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out decimal scale) || scale <= 0)
            throw new IOException("Invalid rail bridge construction width metadata.");
        return scale;
    }

    internal static string Resize(string text, double oldWidth, double newWidth)
    {
        if (!double.IsFinite(oldWidth) || !double.IsFinite(newWidth) || oldWidth <= 0 || newWidth <= 0)
            throw new IOException("Invalid rail bridge construction width.");
        decimal previous = RecordedScale(text);
        // NMF positions are floats; discard sub-micrometre readback noise.
        decimal before = decimal.Round((decimal)oldWidth, 6), after = decimal.Round((decimal)newWidth, 6);
        if (before <= 0 || after <= 0) throw new IOException("Bridge width is too small to price.");
        decimal next = decimal.Round(previous * after / before, 12);
        if (next <= 0) throw new IOException("Bridge construction scale is too small.");
        text = Marker.Replace(ScaleRecipe(text, next / previous), "");
        string newline = text.Contains("\r\n") ? "\r\n" : "\n";
        return text + (text.EndsWith('\n') ? "" : newline) + "# " + MarkerName + " " + next.ToString(CultureInfo.InvariantCulture) + newline;
    }

    // Keep manual quantities proportionally, undo only our width contribution.
    internal static string ResetType(string text) => Marker.Replace(ScaleRecipe(text, 1 / RecordedScale(text)), "");

    // RestoreRecipe retains the current marker but restores opening recipe rows.
    internal static string RestoreRecipeWidth(string restoredText, string openingRecipe) =>
        ScaleRecipe(restoredText, RecordedScale(restoredText) / RecordedScale(openingRecipe));

    static bool Track(string token) => token is "SOVIET_CONSTRUCTION_RAILWAY_LAYING" or "SOVIET_CONSTRUCTION_NGRAIL_LAYING";
    static bool Structure(string block) => InfrastructureDefinitions.Directives(block).Any(row => row.Key == "$SHOW" && row.Value is "2" or "3") ||
        (RoadText.Get(block, "PHASE") ?? "").ToUpperInvariant() is "SOVIET_CONSTRUCTION_BRICKS_LAYING" or "SOVIET_CONSTRUCTION_STEEL_LAYING" or
            "SOVIET_CONSTRUCTION_MAGLEV_STRUCTURE" or "SOVIET_CONSTRUCTION_MONORAIL_BEAM_LAYING";
    static bool SeparateStructure(string text) => ConstructionResourceEdits.Phases.Matches(text).Any(phase =>
        !Track((RoadText.Get(phase.Value, "PHASE") ?? "").ToUpperInvariant()) && Structure(phase.Value) &&
        InfrastructureDefinitions.Directives(phase.Value).Any(row => row.Key == "$COST_RESOURCE"));

    static bool Eligible(string block, bool separate)
    {
        string token = (RoadText.Get(block, "PHASE") ?? "").ToUpperInvariant();
        string basis = (RoadText.Get(block, "AMOUNT_BASIS") ?? "SEGMENT_LENGTH").ToUpperInvariant();
        return basis == "SEGMENT_LENGTH" && !(Track(token) && separate) &&
            token is not ("SOVIET_CONSTRUCTION_WIRE_LAYING" or "SOVIET_CONSTRUCTION_NGRAIL_WIRING" or "SOVIET_CONSTRUCTION_MAGLEV_MAGNETS") && Structure(block);
    }

    internal static string NormalizeDonorPhase(string phase, string recipe)
    {
        decimal appliedScale = RecordedScale(recipe);
        return appliedScale == 1 ? phase : ScaleRecipe(phase, 1 / appliedScale, SeparateStructure(recipe));
    }

    // Donor rows are authored at their original price. Apply the current width
    // adjustment once when inserting them, never to retained draft rows.
    internal static string ScaleDonorPhase(string phase, string currentRecipe)
    {
        decimal targetScale = RecordedScale(currentRecipe);
        return targetScale == 1 ? phase : ScaleRecipe(phase, targetScale, SeparateStructure(currentRecipe));
    }

    static string ScaleRecipe(string text, decimal ratio, bool? separateStructure = null)
    {
        if (ratio == 1) return text;
        bool separate = separateStructure ?? SeparateStructure(text);
        return ConstructionResourceEdits.Phases.Replace(text, phase => {
            string token = (RoadText.Get(phase.Value, "PHASE") ?? "").ToUpperInvariant();
            // Fixed and already geometric/count bases must not scale again.
            if (!Eligible(phase.Value, separate)) return phase.Value;
            bool guideway = token is "SOVIET_CONSTRUCTION_MAGLEV_STRUCTURE" or "SOVIET_CONSTRUCTION_MONORAIL_BEAM_LAYING";
            // Some installed bridges price deck, pillars and track in one
            // inseparable phase. Its structure channels identify that case.
            return Resource.Replace(phase.Value, row => {
                // Integrated power hardware is still priced per track length.
                if (guideway && row.Groups["resource"].Value.Equals("ecomponents", StringComparison.OrdinalIgnoreCase)) return row.Value;
                var number = row.Groups["amount"];
                if (!decimal.TryParse(number.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out decimal amount) || amount < 0)
                    throw new IOException("Invalid rail bridge construction resource amount.");
                string scaled = decimal.Round(amount * ratio, 12).ToString("0.############", CultureInfo.InvariantCulture);
                int index = number.Index - row.Index;
                return row.Value[..index] + scaled + row.Value[(index + number.Length)..];
            });
        });
    }
}
