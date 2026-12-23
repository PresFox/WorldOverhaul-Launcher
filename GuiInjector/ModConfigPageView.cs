using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using System.Globalization;

namespace WorldOverhaul.Injector;

internal sealed class ModConfigPageView : UserControl
{
    internal ModConfigDocument Document { get; }
    internal SettingsAutosave Autosave { get; }
    internal bool HasUnsavedChanges => Document.IsDirty || invalid.Count != 0;
    private readonly TextBlock status = new() { Name = "ModConfigStatus", TextWrapping = TextWrapping.Wrap, IsVisible = false };
    private readonly HashSet<string> invalid = new(StringComparer.OrdinalIgnoreCase);
    private readonly Action saveDocument;

    internal ModConfigPageView(ModConfigDocument document, Action? saveDocument = null, bool scrollContent = true)
    {
        Document = document;
        this.saveDocument = saveDocument ?? document.Save;
        Autosave = new SettingsAutosave(TrySave);
        var rows = new StackPanel { Spacing = 16, Margin = new Thickness(20) };
        StackPanel section = rows;
        rows.Children.Add(status);
        foreach (var item in document.Descriptor.Items) {
            if (item.Kind == "HEADER") {
                rows.Children.Add(new TextBlock { Text = item.Text, FontSize = 26, FontWeight = FontWeight.Bold, TextWrapping = TextWrapping.Wrap });
            } else if (item.Kind == "SECTION") {
                section = new StackPanel { Spacing = 12, Margin = new Thickness(12) };
                section.Children.Add(new TextBlock { Text = item.Text, FontSize = 20, FontWeight = FontWeight.SemiBold });
                rows.Children.Add(new Border { Child = section, BorderBrush = Brushes.Gray, BorderThickness = new Thickness(1) });
            } else if (item.Field is {} field) section.Children.Add(Field(field));
        }
        Content = scrollContent ? new ScrollViewer { Content = rows } : rows;
    }

    private void SetStatus(string? message, bool error = false)
    {
        status.Text = message;
        status.IsVisible = message != null;
        if (error) status.Foreground = Brushes.DarkRed;
        else status.ClearValue(TextBlock.ForegroundProperty);
    }

    private void QueueSave()
    {
        SetStatus(invalid.Count != 0 ? "Correct the edited values to save your changes."
            : Document.IsDirty ? "Saving changes…" : null, invalid.Count != 0);
        Autosave.Schedule();
    }

    private bool TrySave()
    {
        if (invalid.Count != 0) return false;
        if (!Document.IsDirty) return true;
        try {
            saveDocument();
            SetStatus("Settings saved.");
            return true;
        } catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or NotSupportedException) {
            SetStatus(e.Message, error: true);
            return false;
        }
    }

    private Control Field(ModConfigField f)
    {
        string? value = Document.Value(f.Key);
        var row = new StackPanel { Spacing = 5 };
        row.Children.Add(new TextBlock { Text = f.Label, TextWrapping = TextWrapping.Wrap });
        var explanation = new TextBlock { TextWrapping = TextWrapping.Wrap };
        void Explain(string? current) {
            string? error = Document.FieldError(f,current);
            explanation.Text = error == null ? "" : (current == null ? "" : $"Saved value: {current}. ") + error;
            explanation.IsVisible = error != null;
        }
        Explain(value);
        void RejectEdit(string error)
        {
            invalid.Add(f.Key);
            explanation.Text = error;
            explanation.IsVisible = true;
            QueueSave();
        }
        void Change(string next) {
            try { Document.Set(f.Key,next); }
            catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { RejectEdit(e.Message); return; }
            invalid.Remove(f.Key);
            explanation.IsVisible = false;
            QueueSave();
        }
        bool valid = Document.FieldError(f,value) == null;
        switch (f.Kind) {
            case "CHOICE": {
                var choices = new WrapPanel { Orientation = Orientation.Horizontal };
                var buttons = new List<Button>();
                void Select(Button button, bool selected) {
                    button.FontWeight = selected ? FontWeight.Bold : FontWeight.Normal;
                    if (selected) button.BorderBrush = Brush.Parse("#8C7547");
                    else button.ClearValue(Button.BorderBrushProperty);
                    button.BorderThickness = selected ? new Thickness(2) : new Thickness(1);
                }
                foreach (string option in f.Values) {
                    var button = new Button { Content = option, Name = "ModConfig_" + f.Key + "_" + buttons.Count, Classes = { "launcherAction" }, Margin = new Thickness(0,0,6,0) };
                    Select(button,value == option);
                    button.Click += (_,_) => { Change(option); foreach (var b in buttons) Select(b,ReferenceEquals(b,button)); };
                    buttons.Add(button); choices.Children.Add(button);
                }
                row.Children.Add(choices); break;
            }
            case "DROPDOWN": {
                var control = new ComboBox { Name = "ModConfig_" + f.Key, ItemsSource = f.Values, SelectedItem = valid ? value : null, PlaceholderText = "Select a value", MinWidth = 180 };
                control.SelectionChanged += (_,_) => { if (control.SelectedItem is string selected) Change(selected); };
                row.Children.Add(control); break;
            }
            case "TOGGLE": {
                bool guidance = Document.IsGuidanceSwitch(f);
                var control = new CheckBox { Name = "ModConfig_" + f.Key, IsThreeState = !guidance,
                    IsChecked = guidance ? value != "0" : valid ? value == f.Values[1] : null,
                    Content = guidance ? "Enabled" : $"{f.Values[0]} / {f.Values[1]}" };
                if (guidance) {
                    Avalonia.Automation.AutomationProperties.SetName(control, f.Label);
                    explanation.IsVisible = value != null && !valid;
                    explanation.Text = "DroneCam treats this unsupported value as enabled. Changing it saves 1 or 0.";
                }
                control.IsCheckedChanged += (_,_) => {
                    if (control.IsChecked is bool selected) Change(f.Values[selected ? 1 : 0]);
                    else RejectEdit("Choose on or off.");
                };
                row.Children.Add(control); break;
            }
            case "SLIDER": case "NUMBER": {
                decimal? number = valid ? decimal.Parse(value!,CultureInfo.InvariantCulture) : null;
                var numeric = new NumericUpDown { Name = "ModConfig_" + f.Key, Minimum = f.Minimum, Maximum = f.Maximum, Increment = f.Step, Value = number, Width = 180, HorizontalAlignment = HorizontalAlignment.Left };
                Slider? slider = null;
                bool syncing = false;
                if (f.Kind == "SLIDER") {
                    slider = new Slider { Name = "ModConfig_" + f.Key + "_Slider", Minimum = (double)f.Minimum, Maximum = (double)f.Maximum, TickFrequency = (double)f.Step, IsSnapToTickEnabled = true, Value = (double)(number ?? f.Minimum), IsVisible = valid };
                    slider.PropertyChanged += (_,e) => { if (!syncing && e.Property == Slider.ValueProperty) numeric.Value = (decimal)slider.Value; };
                    row.Children.Add(slider);
                }
                numeric.ValueChanged += (_,_) => {
                    if (numeric.Value is decimal n) {
                        Change(n.ToString(CultureInfo.InvariantCulture));
                        if (slider != null) { syncing = true; slider.Value = (double)n; slider.IsVisible = true; syncing = false; }
                    } else RejectEdit("Enter a value.");
                };
                void CheckTypedNumber(object? sender, AvaloniaPropertyChangedEventArgs args) {
                    if (args.Property != NumericUpDown.TextProperty) return;
                    if (decimal.TryParse(numeric.Text,numeric.ParsingNumberStyle,CultureInfo.CurrentCulture,out decimal typed))
                        Change(typed.ToString(CultureInfo.InvariantCulture));
                    else RejectEdit("Enter a number.");
                }
                // NumericUpDown keeps the last valid Value while invalid text is still being typed.
                numeric.Loaded += (_,_) => numeric.PropertyChanged += CheckTypedNumber;
                numeric.Unloaded += (_,_) => numeric.PropertyChanged -= CheckTypedNumber;
                row.Children.Add(numeric); break;
            }
            case "FILE": case "FOLDER": {
                var path=new TextBox{Name="ModConfig_"+f.Key,Text=value,Watermark="Not set"};
                path.TextChanged+=(_,_)=>Change(path.Text??"");
                var browse=new Button{Name="ModConfig_"+f.Key+"_Browse",Content=f.Kind=="FILE"?"Select file…":"Select folder…",Classes={"launcherAction"}};
                browse.Click+=async(_,_)=>{
                    var top=TopLevel.GetTopLevel(this);if(top==null)return;
                    try{
                        var start=await top.StorageProvider.TryGetFolderFromPathAsync(new Uri(Document.PickerRoot(f)));
                        string? chosen=null;
                        if(f.Kind=="FILE"){
                            var result=await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions{Title=f.Label,AllowMultiple=false,SuggestedStartLocation=start});
                            if(result.Count>0)chosen=result[0].TryGetLocalPath()??throw new IOException("Choose a local file.");
                        }else{
                            var result=await top.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions{Title=f.Label,AllowMultiple=false,SuggestedStartLocation=start});
                            if(result.Count>0)chosen=result[0].TryGetLocalPath()??throw new IOException("Choose a local folder.");
                        }
                        if(chosen!=null)path.Text=Document.RelativeSelection(f,chosen);
                    }catch(Exception e){explanation.Text=e.Message;explanation.IsVisible=true;}
                };
                row.Children.Add(path);row.Children.Add(browse);
                row.Children.Add(new TextBlock{Text="Relative to: "+Document.PickerRoot(f),TextWrapping=TextWrapping.Wrap});break;
            }
            case "TEXTBOX": {
                var control = new TextBox { Name = "ModConfig_" + f.Key, Text = value, Watermark = "Not set", AcceptsReturn = false };
                control.TextChanged += (_,_) => Change(control.Text ?? ""); row.Children.Add(control); break;
            }
        }
        var unset = new Button { Content = "Use component default", Name = "ModConfig_" + f.Key + "_Unset", Classes = { "launcherAction" } };
        unset.Click += (_,_) => {
            Document.Unset(f.Key); invalid.Remove(f.Key);
            var parent = row.Parent as Panel;
            if(parent != null) { int index=parent.Children.IndexOf(row); parent.Children[index]=Field(f); }
            QueueSave();
        };
        row.Children.Add(unset);
        row.Children.Add(explanation); return row;
    }
}
