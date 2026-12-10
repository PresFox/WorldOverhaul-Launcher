using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using System.Globalization;
using System.Numerics;
using System.Text.Json;
using System.Text.Json.Nodes;
using static WorldOverhaul.Injector.CatalogueEditorFields;

namespace WorldOverhaul.Injector;

internal sealed partial class RoadContentEditorDialog
{
    private static readonly IBrush LampCardPaper = Brush.Parse("#FCF9F1"), LampCardEdge = Brush.Parse("#C3BAA5"),
        SelectedLampPaper = Brush.Parse("#EEF8F9"), SelectedLampEdge = Brush.Parse("#167A91");
    private readonly List<Border> lampCards = [];
    private readonly Button? addLamp;

    private void RefreshLamps(int selectedIndex = -1)
    {
        var lamps = draft.ActiveData["lamps"] as JsonArray;
        viewer.SetEditorLamps(lamps?.Select(lamp => LightLamp.From(lamp!.AsObject())).ToArray() ?? [], selectedIndex);
    }

    private void HighlightLampCard(int selected)
    {
        for (int i = 0; i < lampCards.Count; i++)
        {
            var card = lampCards[i];
            bool active = i == selected;
            card.Classes.Set("selected", active);
            card.Background = active ? SelectedLampPaper : LampCardPaper;
            card.BorderBrush = active ? SelectedLampEdge : LampCardEdge;
        }
    }

    private void RefreshLampAppearance()
    {
        objectSettings.Children.Clear();
        lampCards.Clear();
        var lamps = draft.ActiveData["lamps"] as JsonArray;
        if (addLamp != null)
        {
            string? reason = draft.UsingMid ? InheritedAppearanceHelp : (lamps?.Count ?? 0) >= 64
                ? "Remove a lamp before adding another. An appearance can have up to 64 lamps." : null;
            addLamp.IsEnabled = reason == null;
            CatalogueModelHelp.DisabledReason(addLamp,reason);
        }
        if (lamps != null)
            for (int i = 0; i < lamps.Count; i++)
            {
                var card = LampCard(lamps[i]!.AsObject(), i);
                lampCards.Add(card);
                objectSettings.Children.Add(card);
            }
        HighlightLampCard(viewer.SelectedLampIndex);
    }

    private void AddLamp()
    {
        var lamps = draft.ActiveData["lamps"] as JsonArray;
        if (draft.UsingMid || (lamps?.Count ?? 0) >= 64) return;
        if (lamps == null) draft.ActiveData["lamps"] = lamps = new JsonArray();
        Vector3 position = Vector3.Clamp(viewer.ModelCenter + LightModelPlacement.MeshShift(draft.Active),
            new Vector3(-1000), new Vector3(1000));
        lamps.Add(new JsonObject { ["offset_x"] = (double)position.X, ["offset_y"] = (double)position.Y,
            ["offset_z"] = (double)position.Z, ["radius"] = 5, ["color"] = new JsonArray(255,255,255), ["strength"] = 1 });
        RefreshLamps(lamps.Count - 1);
        RefreshLampAppearance();
        lampCards[^1].BringIntoView();
    }

    private Border LampCard(JsonObject lamp, int index)
    {
        string prefix = "Lamp" + (index + 1);
        var title = TitleText("Lamp " + (index + 1));
        title.VerticalAlignment = VerticalAlignment.Center;
        var swatch = new Border { Name = prefix + "ColourSwatch", Width = 24, Height = 18, HorizontalAlignment = HorizontalAlignment.Left, BorderThickness = new(1),
            BorderBrush = LampCardEdge, CornerRadius = new(3), VerticalAlignment = VerticalAlignment.Center };
        void RefreshSwatch()
        {
            byte Channel(int n) => (byte)(lamp["color"]?[n]?.GetValue<int>() ?? 255);
            var colour = Color.FromRgb(Channel(0), Channel(1), Channel(2));
            swatch.Background = new SolidColorBrush(colour);
            AutomationProperties.SetName(swatch, $"Lamp colour, red {colour.R}, green {colour.G}, blue {colour.B}");
        }
        RefreshSwatch();
        var heading = new Grid { ColumnDefinitions = new("Auto,*,Auto"), ColumnSpacing = 8 };
        heading.Children.Add(title);
        Grid.SetColumn(swatch, 1);
        heading.Children.Add(swatch);
        var remove = Button("Remove", () =>
        {
            if (draft.UsingMid || lamp.Parent is not JsonArray lamps) return;
            lamps.RemoveAt(index);
            RefreshLamps(Math.Min(index, lamps.Count - 1));
            RefreshLampAppearance();
        }, "dangerAction");
        remove.Name = "RemoveLamp" + (index + 1);
        CatalogueModelHelp.DisabledReason(remove,draft.UsingMid ? InheritedAppearanceHelp : null);
        AutomationProperties.SetName(remove, "Remove lamp " + (index + 1));
        Grid.SetColumn(remove, 2);
        heading.Children.Add(remove);
        var fields = new UniformGrid { Columns = 4 };
        fields.SizeChanged += (_, e) => fields.Columns = e.NewSize.Width < 400 ? 2 : 4;

        void AddField(string suffix, string label, double initial, double min, double max, decimal step, Action<decimal> change)
        {
            var input = Number(prefix + suffix, initial, min, max);
            input.Increment = step;
            input.ShowButtonSpinner = true;
            if (step == 1) { input.ParsingNumberStyle = NumberStyles.Integer; input.FormatString = "0"; }
            input.ValueChanged += (_, _) =>
            {
                if (input.Value is not decimal value || draft.UsingMid || !ReferenceEquals(lamp.Parent, draft.ActiveData["lamps"])) return;
                change(value);
                RefreshLamps(index);
            };
            AutomationProperties.SetName(input, "Lamp " + (index + 1) + " " + label);
            var field = Field(label, input);
            field.Margin = new(0, 0, 5, 3);
            fields.Children.Add(field);
        }
        void NumberField(string suffix, string key, string label, double fallback, double min, double max) =>
            AddField(suffix, label, lamp[key]?.Deserialize<double>() ?? fallback, min, max, .1m,
                value => lamp[key] = (double)value);
        NumberField("X", "offset_x", "X (m)", 0, -1000, 1000);
        NumberField("Y", "offset_y", "Y · height (m)", 0, -1000, 1000);
        NumberField("Z", "offset_z", "Z (m)", 0, -1000, 1000);
        NumberField("Radius", "radius", "Radius (m)", 5, .01, 1000);
        string[] labels = ["Red", "Green", "Blue"];
        for (int i = 0; i < labels.Length; i++)
        {
            int channel = i;
            AddField("Colour" + i, labels[i], lamp["color"]?[i]?.GetValue<int>() ?? 255, 0, 255, 1, value =>
            {
                lamp["color"] ??= new JsonArray(255,255,255);
                lamp["color"]![channel] = (int)value;
                RefreshSwatch();
            });
        }
        NumberField("Strength", "strength", "Strength", 1, 1, 5);
        var card = new Border { Name = prefix + "Card", Padding = new(8), BorderThickness = new(1),
            CornerRadius = new(4), Child = new StackPanel { Spacing = 5, Children = { heading, fields } } };
        void Select()
        {
            if (viewer.SelectedLampIndex != index) viewer.SelectLamp(index);
        }
        card.AddHandler(InputElement.PointerPressedEvent, (_, _) => Select(), RoutingStrategies.Tunnel);
        card.AddHandler(InputElement.GotFocusEvent, (_, _) => Select(), RoutingStrategies.Bubble, handledEventsToo: true);
        return card;
    }
}
