using System.Globalization;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace WorldOverhaul.Injector;

public sealed partial class MainWindow
{
    internal static bool SharesUpgradeCategory(RailClassEntry entry, RailClassEntry? other) =>
        entry.Settings.TryGetValue("UPGRADE_CATEGORY", out var category) && !string.IsNullOrWhiteSpace(category) &&
        string.Equals(category, other?.Settings.GetValueOrDefault("UPGRADE_CATEGORY"), StringComparison.OrdinalIgnoreCase);

    internal static double? RailClassMaximumTrackSpeed(RailClassEntry entry)
    {
        string? value = SettingsTokens.Read(entry.Block, "MAX_TRACK_SPEED");
        return double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double speed)
            && double.IsFinite(speed) && speed > 0 ? speed : null;
    }

    internal static bool RailClassSupportsDefinition(RailClassEntry entry, DefinitionDraft draft)
    {
        string form = (draft.Get("FORM") ?? (draft.Family == "rail_bridges" ? "BRIDGE" : "SURFACE")).ToUpperInvariant();
        if (form is not ("SURFACE" or "BRIDGE" or "TUNNEL")) return false;
        string? support = SettingsTokens.Read(entry.Block, "FORM_SUPPORT") ?? entry.Settings.GetValueOrDefault("FORM_SUPPORT");
        // The native registry defaults an omitted FORM_SUPPORT to all three forms.
        return support == null || support.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .Contains(form, StringComparer.OrdinalIgnoreCase);
    }

    internal async Task<RailClassEntry?> ChooseDefinitionRailClassAsync(Window owner, DefinitionDraft draft,
        Func<IReadOnlyList<RailClassEntry>> load,
        string emptyMessage = "No rail classes are installed. Check rails/profiles/rail_classes.ini.")
    {
        var library = new RailClassLibrary(RuntimeRoot);
        string? currentId = draft.Get("RAIL_CLASS");
        RailClassEntry[] choices = [];
        RailClassEntry? selected = null;
        bool editing = false;
        var dialog = new Window {
            // Fit the four regular classes alongside the creator tile on the standard launcher window.
            Name = "RailClassPicker", Title = "Choose rail class", Width = Math.Min(1080, owner.ClientSize.Width), Height = 680,
            MinWidth = 480, MinHeight = 340, ShowInTaskbar = false, Icon = owner.Icon,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = Brush.Parse("#F5EFE1")
        };
        var body = new Grid { Margin = new(16), RowDefinitions = new("Auto,*,Auto,Auto"), RowSpacing = 10 };
        var toolbar = new StackPanel { Spacing = 6 };
        toolbar.Children.Add(CatalogueText("Choose a rail class", 20, "#2B342A", true));
        var search = AddCatalogueSearch(toolbar, new WrapPanel(), "", "Search rail classes by name or ID");
        search.Name = "RailClassSearch";
        body.Children.Add(toolbar);
        var cards = CatalogueGrid();
        var scroll = new ScrollViewer { Content = cards, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        Grid.SetRow(scroll, 1); body.Children.Add(scroll);
        var status = CatalogueText("", 13, "#546050"); status.Name = "RailClassPickerSelection";
        Grid.SetRow(status, 2); body.Children.Add(status);
        var cancel = EditorActionButton("Cancel", () => dialog.Close((RailClassEntry?)null));
        cancel.Name = "CancelRailClass"; cancel.IsCancel = true; cancel.Classes.Add("secondaryAction");
        var apply = EditorActionButton("Select rail class", () => { if (!editing && selected != null) dialog.Close(selected); });
        apply.Name = "SelectRailClass"; apply.IsDefault = true; apply.Classes.Add("saveAction");
        var edit = new Button { Name = "EditSelectedRailClass", Content = "Edit rail class", Classes = { "editorAction" } };
        UiAudience.SetMinimumMode(edit, LauncherMode.ContentEditor);
        var footer = new Grid { ColumnDefinitions = new("Auto,*,Auto,Auto"), ColumnSpacing = 8 };
        footer.Children.Add(edit);
        Grid.SetColumn(cancel, 2); footer.Children.Add(cancel);
        Grid.SetColumn(apply, 3); footer.Children.Add(apply);
        Grid.SetRow(footer, 3); body.Children.Add(footer);
        dialog.Content = body;
        var list = new CatalogueCardList<RailClassEntry>(cards, RailClassCreateCard());
        void Selection()
        {
            bool visibleSelection = selected != null && list.Find(selected) != null;
            apply.IsEnabled = !editing && visibleSelection;
            edit.IsEnabled = !editing && visibleSelection && !RailClassLibrary.IsReadOnly(selected!);
            status.Text = visibleSelection ? $"Selected: {selected!.Name} ({selected.Id})" : "Choose a compatible rail class.";
            if (visibleSelection && RailClassLibrary.IsReadOnly(selected!)) status.Text += " · View only";
            foreach (var entry in choices) {
                if (list.Find(entry) is not Button tile) continue;
                bool active = entry == selected;
                var frame = (Border)tile.Content!;
                frame.BorderBrush = Brush.Parse(active ? "#365F79" : "#B6B39F");
                frame.Background = Brush.Parse(active ? "#E3EFF5" : "#FFFEF9");
                AutomationProperties.SetHelpText(tile, active ? "Selected rail class" : "Choose this rail class");
            }
        }
        void Filter()
        {
            string query = search.Text?.Trim() ?? "";
            var matches = choices.Where(entry => entry.Name.Contains(query, StringComparison.CurrentCultureIgnoreCase) ||
                entry.Id.Contains(query, StringComparison.OrdinalIgnoreCase)).ToArray();
            list.Render(matches, Tile);
            scroll.Offset = default;
            Selection();
            if (matches.Length == 0) status.Text = choices.Length > 0 ? "No rail classes match this search." : emptyMessage;
        }
        Control Tile(RailClassEntry entry, List<Bitmap> images)
        {
            var groups = entry.VehicleGroup.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Select(RailGroupLabel).ToArray();
            var frame = RailClassCard(entry, groups, images);
            frame.BorderThickness = new(2);
            var tile = new Button {
                Name = "ClassPick_" + entry.Id, Content = frame, Padding = new(0), BorderThickness = new(0),
                Background = Brushes.Transparent, HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch
            };
            AutomationProperties.SetName(tile, entry.Name + " (" + entry.Id + ")");
            tile.Click += (_, _) => { selected = entry; Selection(); };
            return tile;
        }
        void Reload(string? highlight)
        {
            var existing = load();
            var current = existing.FirstOrDefault(entry => string.Equals(entry.Id, currentId, StringComparison.OrdinalIgnoreCase));
            choices = existing.Where(entry => string.IsNullOrWhiteSpace(currentId) || entry == current || SharesUpgradeCategory(entry, current))
                .OrderBy(entry => entry.Name, StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(entry => entry.Id, StringComparer.OrdinalIgnoreCase).ToArray();
            selected = choices.FirstOrDefault(entry => string.Equals(entry.Id, highlight, StringComparison.OrdinalIgnoreCase));
            Filter();
        }
        async Task EditSelected()
        {
            if (editing || !edit.IsEnabled || selected == null || busy || savingDefinition ||
                UiAudience.CurrentMode < LauncherMode.ContentEditor || RailClassLibrary.IsReadOnly(selected)) return;
            editing = true;
            Selection();
            string? notice = null;
            try
            {
                var entry = selected;
                if (!await OpenBasicRailClassEditor(library, entry, dialog)) return;
                try { Reload(entry.Id); }
                catch
                {
                    // The save succeeded but the list could not be rebuilt. A stale
                    // class must not be sent back to the definition in that case.
                    choices = [];
                    selected = null;
                    Filter();
                    throw;
                }
                notice = selected == null ? "Saved. The class no longer fits this definition." :
                    "Saved " + entry.Name + " (" + entry.Id + ").";
            }
            catch (Exception ex) { notice = ex.Message; }
            finally
            {
                editing = false;
                Selection();
                if (notice != null) status.Text = notice;
            }
        }
        try {
            edit.Click += async (_, _) => await EditSelected();
            dialog.Closing += (_, e) => { if (editing) e.Cancel = true; };
            search.TextChanged += (_, _) => Filter();
            Reload(currentId);
            if (choices.Length == 0) throw new IOException(emptyMessage);
            return await dialog.ShowDialog<RailClassEntry?>(owner);
        } finally { list.Release(); }
    }
}
