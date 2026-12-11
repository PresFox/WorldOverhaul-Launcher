using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace WorldOverhaul.Injector;

internal sealed partial class ElectricityDefinitionModelCard
{
    async Task Choose()
    {
        if (choosing) return;
        choosing = true;
        var pickerImages = new List<Bitmap>();
        try
        {
            string? original = draft.Get("ELECTRICITY_MODEL");
            string? selected = original;
            bool originalEdited = false, editing = false;
            var dialog = new Window
            {
                Name = "ElectricityModelPicker", Title = "Choose electricity model", Width = 900, Height = 560,
                MinWidth = 480, MinHeight = 300, ShowInTaskbar = false, Icon = owner.Icon,
                WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = Brush.Parse("#F5EFE1")
            };
            var cards = MainWindow.CatalogueGrid();
            var tiles = new Dictionary<string, (Border Frame, TextBlock Mark)>(StringComparer.OrdinalIgnoreCase);
            var message = Text("", 13);
            var edit = PickerAction("Edit model", "EditElectricityModel");
            edit.IsVisible = UiAudience.CurrentMode >= LauncherMode.ContentEditor;
            UiAudience.SetMinimumMode(edit, LauncherMode.ContentEditor);
            var cancel = PickerAction("Cancel", "CancelElectricityModel", "secondaryAction");
            cancel.IsCancel = true;
            var apply = PickerAction("Select model", "SelectElectricityModel", "saveAction");
            apply.IsDefault = true;
            var footer = new Grid { ColumnDefinitions = new("Auto,*,Auto,Auto"), ColumnSpacing = 8 };
            footer.Children.Add(edit);
            Grid.SetColumn(cancel, 2); footer.Children.Add(cancel);
            Grid.SetColumn(apply, 3); footer.Children.Add(apply);
            var scroll = new ScrollViewer { Content = cards, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
            var body = new Grid { Margin = new(16), RowDefinitions = new("*,Auto,Auto"), RowSpacing = 8 };
            body.Children.Add(scroll);
            Grid.SetRow(message, 1); body.Children.Add(message);
            Grid.SetRow(footer, 2); body.Children.Add(footer);
            dialog.Content = body;

            void ShowMessage(string? text)
            {
                message.Text = text;
                message.IsVisible = !string.IsNullOrEmpty(text);
            }

            void UpdateSelection()
            {
                foreach (var (id, tile) in tiles)
                {
                    bool active = string.Equals(selected, id, StringComparison.OrdinalIgnoreCase);
                    tile.Frame.BorderBrush = Brush.Parse(active ? "#78501F" : "#B6B39F");
                    tile.Frame.Background = Brush.Parse(active ? "#EBDBB6" : "#FFFEF9");
                    tile.Mark.IsVisible = active;
                    AutomationProperties.SetHelpText(tile.Frame.Child!, active ? "Selected model" : "Choose this model");
                }
                apply.IsEnabled = !editing && selected != null && tiles.ContainsKey(selected);
                edit.IsEnabled = edit.IsVisible && apply.IsEnabled;
                cancel.IsEnabled = cards.IsEnabled = !editing;
            }

            void Reload()
            {
                cards.Children.Clear(); tiles.Clear(); DisposeImages(pickerImages);
                ShowMessage(null);
                if (UiAudience.CurrentMode == LauncherMode.ContentCreator)
                {
                    var create = MainWindow.CatalogueCreateCard(() => _ = OpenEditor(createNew: true));
                    AutomationProperties.SetName(create, "Create new electricity model");
                    cards.Children.Add(create);
                }
                try
                {
                    var options = DefinitionCatalogueReferences.Read(runtimeRoot, "electricity", "ELECTRICITY_MODEL", draft.Get("NETWORK_KIND"), draft.Text);
                    var files = CatalogueFiles.Read(runtimeRoot, "electricity");
                    foreach (var option in options)
                    {
                        var mark = new TextBlock { Text = "✓", Background = Brush.Parse("#78501F"), Foreground = Brushes.White,
                            Padding = new(5, 1), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top };
                        var content = new Grid { Children = { Describe(option.Id, pickerImages, files), mark } };
                        var button = new Button { Content = content, Tag = option.Id, Padding = new(7), BorderThickness = new(0),
                            Background = Brushes.Transparent, HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch,
                            HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Top };
                        AutomationProperties.SetName(button, option.Name);
                        var frame = new Border { CornerRadius = new(5), BorderThickness = new(2), Child = button };
                        tiles.Add(option.Id, (frame, mark));
                        cards.Children.Add(frame);
                        button.Click += (_, _) => { selected = option.Id; ShowMessage(null); UpdateSelection(); };
                    }
                    if (options.Count == 0) ShowMessage("No compatible electricity models are available.");
                }
                catch (Exception ex) when (Unavailable(ex)) { ShowMessage("Catalogue unavailable: " + ex.Message); }
                UpdateSelection();
            }

            async Task OpenEditor(bool createNew)
            {
                if (editing || (createNew ? UiAudience.CurrentMode != LauncherMode.ContentCreator : !edit.IsEnabled)) return;
                editing = true;
                UpdateSelection();
                try
                {
                    var library = new ElectricityContentLibrary(runtimeRoot);
                    var entry = createNew ? null : library.Load().Single(item => item.Id == selected);
                    string? category = entry?.Category ?? (draft.Flag("SUBCATEGORY_"), draft.Get("MAINTYPE")) switch
                    {
                        ("SUBCATEGORY_UNDERGROUND", _) or (_, "20") => "underground",
                        ("SUBCATEGORY_OVERHEAD", _) or (_, "10") => "overhead",
                        _ => null
                    };
                    if (await ElectricityPickerEditing.OpenAsync(dialog, library, runtimeRoot, entry, category) is not { } saved) return;
                    originalEdited |= string.Equals(original, saved, StringComparison.OrdinalIgnoreCase);
                    selected = saved;
                    Reload();
                }
                catch (Exception ex) when (Unavailable(ex)) { ShowMessage(ex.Message); }
                finally { editing = false; UpdateSelection(); }
            }

            edit.Click += async (_, _) => await OpenEditor(createNew: false);
            apply.Click += (_, _) => { if (apply.IsEnabled) dialog.Close(selected); };
            cancel.Click += (_, _) => dialog.Close();
            dialog.Closing += (_, e) => { if (editing) e.Cancel = true; };
            Reload();
            var confirmed = await dialog.ShowDialog<string?>(owner);
            if (confirmed != null && confirmed != original) selectModel(confirmed);
            else if (originalEdited && original != null) selectModel(original);
        }
        finally { DisposeImages(pickerImages); choosing = false; }
    }

    static Button PickerAction(string caption, string name, string? style = null)
    {
        var button = new Button { Content = caption, Name = name, MinHeight = 32, Padding = new(14, 6), Classes = { "editorAction" } };
        if (style != null) button.Classes.Add(style);
        return button;
    }
}
