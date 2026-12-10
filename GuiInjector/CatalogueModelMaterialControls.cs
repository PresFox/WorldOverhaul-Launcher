using System.Text.Json.Nodes;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace WorldOverhaul.Injector;

internal sealed record CatalogueMaterialSelection(JsonObject Appearance,string Role,string Path,string Material);

/// <summary>Edits the selected material role for any catalogue model, including its individually named submaterials.</summary>
internal sealed class CatalogueModelMaterialControls : ContentControl, IDisposable
{
    readonly Func<CatalogueMaterialSelection?> selection;
    readonly Action changed;
    readonly DispatcherTimer refreshTimer = new() { Interval = TimeSpan.FromMilliseconds(140) };
    CatalogueMaterialSelection? current;
    string? selectedName;
    CatalogueMaterialSliders? activeSliders;

    internal CatalogueModelMaterialControls(Func<CatalogueMaterialSelection?> selection,Action changed)
    {
        this.selection = selection;
        this.changed = changed;
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        refreshTimer.Tick += (_,_) => FlushPending();
        Content = EmptySelection("Choose a model with a material to adjust its appearance.");
    }

    internal CatalogueModelMaterialControls(RoadContentDraft draft,Action changed)
        : this(() => string.IsNullOrEmpty(draft.MaterialPath) ? null : new(draft.Active.Data,draft.Active.MaterialRole,
            draft.MaterialPath,RoadContentLibrary.ReadAuthoredMaterial(draft.MaterialPath)),changed) { }

    static TextBlock Hint(string text) => new() { Text=text, TextWrapping=TextWrapping.Wrap };

    static ComboBox Selector(string[] names)
    {
        var selector = new ComboBox { Name="CatalogueSubmaterial", ItemsSource=names,
            IsEnabled=names.Length>0, HorizontalAlignment=HorizontalAlignment.Stretch };
        AutomationProperties.SetName(selector,"Submaterial");
        return selector;
    }

    static Control EmptySelection(string message) => new StackPanel { Spacing=6,
        Children={Hint("Submaterial"),Selector([]),Hint(message)} };

    internal void RefreshSelection()
    {
        try {
            var next = selection();
            if (next != null && next == current) return;
            refreshTimer.Stop();
            current = next;
            activeSliders = null;
            if (next == null) { Content = EmptySelection("Choose a model with a material to adjust its appearance."); return; }
            var materials = CatalogueMaterialBlocks.Read(next.Material);
            if (materials.Count == 0) { Content = EmptySelection("This file has no named submaterials."); return; }
            var panel = new StackPanel { Spacing=6 };
            if (selectedName == null || !materials.ContainsKey(selectedName)) selectedName = materials.Keys.First();
            var host = new ContentControl { HorizontalContentAlignment=HorizontalAlignment.Stretch };
            var selector = Selector(materials.Keys.ToArray());
            selector.SelectedItem=selectedName;
            panel.Children.Add(Hint("Submaterial")); panel.Children.Add(selector);
            void ShowMaterial(string name) {
                selectedName=name;
                activeSliders=null;
                try { host.Content=activeSliders=Controls(next,name,materials[name]); }
                catch (Exception ex) when (ex is IOException or InvalidOperationException or ArgumentException or FormatException or InvalidDataException)
                { host.Content=Hint("Material controls unavailable. "+ex.Message); }
            }
            selector.SelectionChanged += (_,_) => {
                if (ReferenceEquals(current,next) && selector.SelectedItem is string name && name!=selectedName)
                    ShowMaterial(name);
            };
            ShowMaterial(selectedName);
            panel.Children.Add(host); Content=panel;
        } catch (Exception e) when (e is IOException or InvalidOperationException or ArgumentException or FormatException) {
            refreshTimer.Stop();
            activeSliders=null;
            current=null;
            Content=EmptySelection("Material controls unavailable. "+e.Message);
        }
    }

    CatalogueMaterialSliders Controls(CatalogueMaterialSelection source,string name,string body)
    {
        var saved=CatalogueMaterialTuning.Records(source.Appearance,source.Role)?[name] as JsonObject;
        double Value(string channel) => saved?[channel]?["strength"]?.GetValue<double>() ??
            CatalogueMaterialBlocks.ReadColour(body,channel).Take(3).Max();
        double diffuse=Math.Clamp(Value("diffuse"),0,2), specular=Math.Clamp(Value("specular"),0,2);
        double bump=saved?["normal_strength"]?.GetValue<double>() ?? 1;
        var maps=new Dictionary<int,string>();
        foreach (System.Text.RegularExpressions.Match texture in CatalogueMaterialTuning.TextureLine.Matches(body)) {
            if (int.TryParse(texture.Groups["slot"].Value,out int slot))
                maps.TryAdd(slot,Path.GetFileName(texture.Groups["file"].Value.Trim().Trim('"').Replace('\\','/')));
        }
        CatalogueMaterialSliders? sliders=null;
        sliders=new("Catalogue",diffuse,specular,bump,() => {
            if (sliders == null || activeSliders != sliders || !IsEffectivelyEnabled) return;
            var record=CatalogueMaterialTuning.Edit(source.Appearance,source.Role,name);
            void SaveColour(string channel,double value,ref double previous) {
                if (previous == value) return;
                var colour=(record[channel] ??= new JsonObject()).AsObject();
                if (colour["tint"] == null) {
                    var tint=CatalogueMaterialBlocks.Tint(CatalogueMaterialBlocks.ReadColour(body,channel));
                    colour["tint"]=new JsonArray(tint.Select(x=>(JsonNode?)JsonValue.Create(x)).ToArray());
                }
                colour["strength"]=value;
                previous=value;
            }
            SaveColour("diffuse",sliders.Diffuse.Value,ref diffuse);
            SaveColour("specular",sliders.Specular.Value,ref specular);
            if (sliders.Bump.Value != bump) {
                bump=sliders.Bump.Value;
                record["normal_strength"]=bump;
            }
            refreshTimer.Stop(); refreshTimer.Start();
        },maps);
        sliders.Bump.IsEnabled=maps.ContainsKey(2);
        return sliders;
    }

    internal void FlushPending()
    {
        if (!refreshTimer.IsEnabled) return;
        refreshTimer.Stop();
        changed();
    }

    public void Dispose() => refreshTimer.Stop();
}
