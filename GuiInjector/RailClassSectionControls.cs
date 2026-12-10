using System.Globalization;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Platform.Storage;

namespace WorldOverhaul.Injector;

internal sealed partial class RailClassSectionControls(
    Window owner, RailClassLibrary library, RailClassDraft draft, string gameRoot,
    Action changed, Action<string> showError, Action<string?>? setTramPole = null) : IDisposable
{
    private readonly Dictionary<string, string> selectedParts = new();
    private readonly Dictionary<string, string> selectedSubmaterials = new();
    private string? tramReference;
    private bool disposed;
    private PendingParameters? pendingParameters;

    private sealed record PendingParameters(Func<bool> IsDirty, Action Store);

    internal bool HasPendingChanges => pendingParameters?.IsDirty() == true;

    internal bool FlushPending()
    {
        if (!HasPendingChanges) return true;
        try
        {
            pendingParameters!.Store();
            showError("");
            changed();
            return true;
        }
        catch (Exception ex)
        {
            showError(ex.Message);
            return false;
        }
    }

    internal (Control Assets, Control Settings) Show(string section, string era = "default")
    {
        var (key, label) = section switch
        {
            "ballast" => ("BALLAST_MATERIAL", "Ballast material"),
            "rail" => ("RAIL_MATERIAL", "Rail material"),
            "sleeper_model" => ("SLEEPER_MODEL", "Sleeper model"),
            "sleeper_material" => ("SLEEPER_MATERIAL", "Sleeper material"),
            "wire" => ("WIRE_MATERIAL", "Wire material"),
            "catenary" => ("CATANARY_SET", "Catenary set"),
            "signals" => ("SIGNAL_MODEL", "Signal set"),
            "tram" => ("TRAM_POLES", "Tram pole set"),
            _ => throw new ArgumentOutOfRangeException(nameof(section))
        };
        var settings = new StackPanel { Spacing = 10 };
        AddProfileFields(settings, key);
        var specialFields = new StackPanel { Spacing = 8 };
        settings.Children.Add(specialFields);
        var assets = new StackPanel { Spacing = 8 };
        RenderAssets();
        return (assets, settings);

        void RenderAssets()
        {
            assets.Children.Clear();
            specialFields.Children.Clear();
            pendingParameters = null;
            try
            {
                bool global = key == "TRAM_POLES";
                string? current = global ? tramReference : draft.Settings.GetValueOrDefault(key);
                string? defaultRef = draft.Assets.DefaultReference(key);
                var options = new List<Choice>();
                options.AddRange(draft.Assets.Options(key).Select(option => new Choice(option.Reference, option.Name)));
                if (!global)
                {
                    string? defaultName = options.FirstOrDefault(x => x.Value.Equals(defaultRef, StringComparison.OrdinalIgnoreCase))?.Label;
                    options.Insert(0, new("", defaultName == null ? "Default" : "Default (" + defaultName + ")"));
                }
                if (!string.IsNullOrEmpty(current) && !options.Any(x => x.Value.Equals(current, StringComparison.OrdinalIgnoreCase)))
                    options.Add(new(current, current));
                var selected = options.FirstOrDefault(x => x.Value.Equals(current ?? (global ? defaultRef : ""), StringComparison.OrdinalIgnoreCase))
                    ?? options.FirstOrDefault();
                var picker = Picker("RailClass_" + key, label, options, selected);
                bool restoringChoice = false;
                assets.Children.Add(Field(label, picker));
                if (global)
                    assets.Children.Add(Hint("Tram pole catalogue edits apply wherever this set is used."));
                var body = new StackPanel { Spacing = 8 };
                assets.Children.Add(body);
                picker.SelectionChanged += (_, _) =>
                {
                    if (restoringChoice || picker.SelectedItem is not Choice choice) return;
                    bool hadPendingChanges = HasPendingChanges;
                    if (!FlushPending())
                    {
                        restoringChoice = true;
                        picker.SelectedItem = selected;
                        restoringChoice = false;
                        return;
                    }
                    selected = choice;
                    if (global)
                    {
                        tramReference = choice.Value;
                        setTramPole?.Invoke(choice.Value);
                    }
                    else
                    {
                        SetProfile(key, choice.Value);
                        changed();
                    }
                    if (hadPendingChanges) RenderAssets();
                    else RenderTargets(choice);
                };
                if (global) setTramPole?.Invoke(selected?.Value);
                RenderTargets(selected);

                void RenderTargets(Choice? choice)
                {
                    body.Children.Clear();
                    specialFields.Children.Clear();
                    pendingParameters = null;
                    string? reference = choice is { Value.Length: > 0 } ? choice.Value : defaultRef;
                    if (string.IsNullOrEmpty(reference)) return;
                    try
                    {
                        var targets = draft.Assets.Targets(key, reference, era);
                        if (targets.Count == 0)
                        {
                            body.Children.Add(Hint("No editable assets are available for this set."));
                            return;
                        }
                        var active = targets.FirstOrDefault(target => target.Label == selectedParts.GetValueOrDefault(key)) ?? targets[0];
                        var targetBody = new StackPanel { Spacing = 8 };
                        if (targets.Count > 1)
                        {
                            string partLabel = key == "SIGNAL_MODEL" ? "Signal type" : "Material variant";
                            var part = Picker("RailClassAssetPart", partLabel, targets.Select(x => x.Label).ToArray(), active.Label);
                            part.SelectionChanged += (_, _) =>
                            {
                                if (part.SelectedItem is not string slot || slot == selectedParts.GetValueOrDefault(key)) return;
                                bool hadPendingChanges = HasPendingChanges;
                                if (!FlushPending())
                                {
                                    part.SelectedItem = selectedParts.GetValueOrDefault(key);
                                    return;
                                }
                                selectedParts[key] = slot;
                                if (hadPendingChanges) RenderAssets();
                                else RenderTarget(targets.First(target => target.Label == slot));
                            };
                            body.Children.Add(Field(partLabel, part));
                        }
                        body.Children.Add(targetBody);
                        RenderTarget(active);

                        void RenderTarget(RailClassAssetTarget target)
                        {
                            selectedParts[key] = target.Label;
                            targetBody.Children.Clear();
                            specialFields.Children.Clear();
                            pendingParameters = null;
                            try
                            {
                                AddAppearance(targetBody, key, target, RenderAssets);
                                AddSpecialFields(specialFields, key, target, RenderAssets);
                            }
                            catch (Exception ex) { targetBody.Children.Add(Hint(ex.Message)); }
                        }
                    }
                    catch (Exception ex) { body.Children.Add(Hint(ex.Message)); }
                }
            }
            catch (Exception ex) { assets.Children.Add(Hint(ex.Message)); }
        }
    }

    private void AddProfileFields(StackPanel root, string key)
    {
        (string Key, string Label)[] fields = key switch
        {
            "BALLAST_MATERIAL" => [("BALLAST_HEIGHT", "Ballast height (m)"), ("BALLAST_EDGE_HEIGHT", "Ballast edge height (m)")],
            "RAIL_MATERIAL" => [("RAIL_BASE_HEIGHT", "Rail base height (m)"), ("RAIL_PROFILE_HEIGHT", "Rail profile height (m)"),
                ("RAIL_PROFILE_HALF_WIDTH", "Rail profile half-width (m)")],
            "SLEEPER_MODEL" => [("SLEEPER_HEIGHT", "Sleeper height (m)"), ("SLEEPER_DISTANCE", "Sleeper spacing (m)")],
            "CATANARY_SET" => [("CATANARY_DISTANCE", "Catenary spacing (m)"), ("CATENARY_OFFSET", "Catenary offset (m)")],
            _ => []
        };
        foreach (var field in fields)
        {
            var number = Number("RailClass_" + field.Key, ParseNumber(draft.Settings.GetValueOrDefault(field.Key)));
            number.ValueChanged += (_, _) =>
            {
                SetProfile(field.Key, number.Value?.ToString(CultureInfo.InvariantCulture));
                changed();
            };
            root.Children.Add(Field(field.Label, number));
        }
        if (key == "RAIL_MATERIAL")
        {
            string previous = draft.Settings.GetValueOrDefault("RAIL_TEXTURE", "");
            var options = library.Choices("RAIL_TEXTURE").Append(previous).Where(value => value.Length > 0)
                .Distinct().Order().Select(value => new Choice(value, value)).Prepend(new("", "Default")).ToArray();
            var picker = Picker("RailClass_RAIL_TEXTURE", "Flat rail texture", options, options.First(value => value.Value == previous));
            picker.SelectionChanged += (_, _) =>
            {
                SetProfile("RAIL_TEXTURE", (picker.SelectedItem as Choice)?.Value);
                changed();
            };
            root.Children.Add(Field("Flat rail texture", picker));
        }
    }

    private void SetProfile(string key, string? value)
    {
        if (string.IsNullOrEmpty(value)) draft.Settings.Remove(key);
        else draft.Settings[key] = value;
    }

    private static decimal? ParseNumber(string? value) => decimal.TryParse(value, NumberStyles.Float,
        CultureInfo.InvariantCulture, out decimal number) ? number : null;

    private static NumericUpDown Number(string name, decimal? value) => new()
    {
        Name = name, Value = value, Increment = 0.1m, FormatString = "0.###",
        HorizontalAlignment = HorizontalAlignment.Stretch
    };

    private static ComboBox Picker<T>(string name, string label, IEnumerable<T> options, T? selected)
    {
        var list = new ComboBox { Name = name, ItemsSource = options, SelectedItem = selected,
            HorizontalAlignment = HorizontalAlignment.Stretch };
        AutomationProperties.SetName(list, label);
        return list;
    }

    private static StackPanel Field(string label, Control input) => new() { Spacing = 4, Children = { Hint(label), input } };
    private static TextBlock Hint(string text) => new() { Text = text, TextWrapping = Avalonia.Media.TextWrapping.Wrap };

    private static TextBlock FileLabel(string? path)
    {
        var label = Hint(string.IsNullOrEmpty(path) ? "—" : Path.GetFileName(path.Replace('\\', '/')));
        if (!string.IsNullOrEmpty(path)) ToolTip.SetTip(label, path);
        return label;
    }

    private async Task Run(Action redraw, Func<Task<bool>> edit)
    {
        try
        {
            bool hadPendingChanges = HasPendingChanges;
            if (disposed || !FlushPending()) return;
            bool edited = await edit();
            if (disposed) return;
            if (edited || hadPendingChanges) redraw();
            if (!edited) return;
            showError("");
            changed();
        }
        catch (Exception ex) { if (!disposed) showError(ex.Message); }
    }

    private RailClassAssetTarget CurrentTarget(RailClassAssetTarget target)
    {
        string reference = draft.Settings.GetValueOrDefault(target.Key, target.Reference);
        return reference.Equals(target.Reference, StringComparison.OrdinalIgnoreCase) ? target :
            draft.Assets.Targets(target.Key, reference, target.Era).Single(part => part.Role == target.Role);
    }

    private async Task<string?> PickTexture(string title, bool ddsOnly = false)
    {
        string[] patterns = ddsOnly ? ["*.dds"] : ["*.dds", "*.png", "*.jpg", "*.jpeg"];
        var result = await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title,
            FileTypeFilter = [new FilePickerFileType(ddsOnly ? "DDS textures" : "Texture files") { Patterns = patterns }]
        });
        return disposed ? null : result.FirstOrDefault()?.TryGetLocalPath();
    }

    private sealed record Choice(string Value, string Label)
    {
        public override string ToString() => Label;
    }

    public void Dispose() => disposed = true;
}
