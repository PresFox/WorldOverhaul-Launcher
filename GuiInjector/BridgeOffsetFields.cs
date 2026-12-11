using System.Globalization;
using Avalonia.Automation;
using Avalonia.Controls;
using static WorldOverhaul.Injector.CatalogueEditorFields;

namespace WorldOverhaul.Injector;

internal sealed class BridgeOffsetFields : StackPanel
{
    readonly Dictionary<string, string> errors = new();
    readonly List<Action> refresh = [];
    internal string? Issue => errors.Values.FirstOrDefault();

    internal BridgeOffsetFields(AssemblyDraft draft, Action<bool> changed)
    {
        Spacing = 8;
        Children.Add(Pair(
            Number("Deck", "Deck support depth (m)", "Distance down from the deck reference height to the top of each pillar.",
                () => draft.BridgeVerticalOffset("DECK_VERTICAL_OFFSET"), n => draft.SetBridgeVerticalOffset("DECK_VERTICAL_OFFSET", n)),
            Number("Surface", draft.Catalogue.Family == "rail_bridges" ? "Track vertical offset (m)" : "Road surface offset (m)",
                draft.Catalogue.Family == "rail_bridges" ? "Height of the railway course relative to the bridge deck." : "Height of the driving surface above the bridge models. Positive values raise the surface relative to the deck.",
                () => draft.BridgeVerticalOffset(draft.Catalogue.Family == "rail_bridges" ? "TRACK_VERTICAL_OFFSET" : "SURFACE_VERTICAL_OFFSET"),
                n => draft.SetBridgeVerticalOffset(draft.Catalogue.Family == "rail_bridges" ? "TRACK_VERTICAL_OFFSET" : "SURFACE_VERTICAL_OFFSET", n))));
        if (draft.Catalogue.Family == "road_bridges" && draft.BridgeRailingOffsets() != null)
            Children.Add(Pair(
                Number("Left", "Left railing offset (m)", "Position left of the deck centre. Enter zero or a negative distance.",
                    () => draft.BridgeRailingOffsets()?.Left, n => draft.SetBridgeRailingOffsets(n!.Value, draft.BridgeRailingOffsets()!.Value.Right)),
                Number("Right", "Right railing offset (m)", "Position right of the deck centre. Enter zero or a positive distance.",
                    () => draft.BridgeRailingOffsets()?.Right, n => draft.SetBridgeRailingOffsets(draft.BridgeRailingOffsets()!.Value.Left, n!.Value))));

        Control Number(string id, string caption, string help, Func<double?> read, Action<double?> write)
        {
            double? initial = read();
            var input = new TextBox { Name = "AssemblyOffset" + id, Watermark = initial == null ? "Automatic" : null,
                Text = initial?.ToString("G", CultureInfo.CurrentCulture) ?? "" };
            string previous = input.Text!;
            ToolTip.SetTip(input, help);
            AutomationProperties.SetHelpText(input, help);
            input.TextChanged += (_, _) =>
            {
                string text = (input.Text ?? "").Trim();
                if (previous == text) return;
                previous = text;
                try
                {
                    double? value = null;
                    if (text.Length != 0 || initial != null)
                    {
                        if (!double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out double n) &&
                            !double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out n))
                            throw new InvalidDataException("Enter a distance in metres.");
                        value = n;
                    }
                    bool adjust = value != read();
                    if (adjust) write(value);
                    errors.Remove(id);
                    AutomationProperties.SetHelpText(input, help);
                    changed(adjust);
                }
                catch (Exception ex) when (ex is IOException or InvalidDataException)
                {
                    errors[id] = caption + " · " + ex.Message;
                    AutomationProperties.SetHelpText(input, errors[id]);
                    changed(false);
                }
            };
            refresh.Add(() =>
            {
                if (errors.ContainsKey(id)) return;
                previous = read()?.ToString("G", CultureInfo.CurrentCulture) ?? "";
                input.Text = previous;
            });
            return Field(caption, input);
        }
    }

    internal void Refresh()
    {
        foreach (var field in refresh) field();
    }
}
