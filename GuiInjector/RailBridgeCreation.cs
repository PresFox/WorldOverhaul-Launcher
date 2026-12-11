using System.Globalization;

namespace WorldOverhaul.Injector;

// Detached blank creation: only the normal validated Save publishes its assets.
internal static class RailBridgeCreation
{
    internal static DefinitionDraft New(DefinitionDraft draft, RailBridgeTypeEntry type, RailClassEntry railClass)
    {
        if (!draft.NewDefinition || draft.Family != "rail_bridges")
            throw new IOException("Choose a new rail bridge draft.");
        if (!MainWindow.RailClassSupportsDefinition(railClass, draft))
            throw new IOException("This rail class does not support bridges.");
        draft.Set("RAIL_CLASS", railClass.Id);
        double? speed = MainWindow.RailClassMaximumTrackSpeed(railClass);
        if (type.MaxSpeedKmh is {} limit) speed = speed is {} classSpeed ? Math.Min(classSpeed, limit) : limit;
        if (speed is {} maximum) draft.Set("MAX_SPEED", maximum.ToString("0.###", CultureInfo.InvariantCulture));

        // Use the installation's authored classification/power conventions for this
        // class. Structural assets and recipes are not copied from that definition.
        var example = InfrastructureDefinitions.Read(draft.Root, "rail_bridges")
            .FirstOrDefault(definition => InfrastructureEdit.Value(definition.Original, "RAIL_CLASS") == railClass.Id);
        if (example != null) {
            var source = new DefinitionDraft(draft.Root, "rail_bridges", example);
            if (source.Flag("CATEGORY_") is { Length: > 0 } category) draft.SetFlag("CATEGORY_", category);
            if (source.Flag("SUBCATEGORY_") is { Length: > 0 } subcategory) draft.SetFlag("SUBCATEGORY_", subcategory);
            if (source.Get("POWER_MODE") is {} power) draft.Set("POWER_MODE", power);
        }
        RailBridgeTypeApplication.Apply(draft, type);
        // Expose the class's required phases immediately in the ordinary cost
        // editor. Quantities remain for the author; do not invent a recipe.
        foreach (string phase in railClass.RequiredPhases.Distinct(StringComparer.Ordinal))
            draft.Text = ConstructionResourceEdits.AddPhase(draft.Text, phase);
        return draft;
    }
}
