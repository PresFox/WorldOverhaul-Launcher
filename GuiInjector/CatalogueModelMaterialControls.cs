using System.Text.Json.Nodes;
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

    internal CatalogueModelMaterialControls(Func<CatalogueMaterialSelection?> selection,Action changed)
    {
        this.selection = selection;
        this.changed = changed;
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        refreshTimer.Tick += (_,_) => FlushPending();
        Content = Hint("Choose a material to adjust its appearance.");
    }

    internal CatalogueModelMaterialControls(RoadContentLibrary library,RoadContentDraft draft,Action changed)
        : this(() => string.IsNullOrEmpty(draft.MaterialPath) ? null : new(draft.Active.Data,draft.Active.MaterialRole,
            draft.MaterialPath,library.OriginalMaterialText(draft)),changed) { }

    static TextBlock Hint(string text) => new() { Text=text, TextWrapping=TextWrapping.Wrap };

    internal void RefreshSelection()
    {
        try {
            var next = selection();
            if (next == current) return;
            refreshTimer.Stop();
            current = next;
            if (next == null) { Content = Hint("Choose a material to adjust its appearance."); return; }
            var materials = CatalogueMaterialBlocks.Read(next.Material);
            if (materials.Count == 0) { Content = Hint("This file has no named submaterials."); return; }
            var panel = new StackPanel { Spacing=6 };
            if (selectedName == null || !materials.ContainsKey(selectedName)) selectedName = materials.Keys.First();
            var host = new ContentControl { HorizontalContentAlignment=HorizontalAlignment.Stretch };
            if (materials.Count > 1) {
                var selector = new ComboBox { Name="CatalogueSubmaterial",ItemsSource=materials.Keys.ToArray(),
                    SelectedItem=selectedName, HorizontalAlignment=HorizontalAlignment.Stretch };
                panel.Children.Add(Hint("Submaterial")); panel.Children.Add(selector);
                selector.SelectionChanged += (_,_) => {
                    if (selector.SelectedItem is not string name) return;
                    selectedName=name;
                    host.Content=Controls(next,name,materials[name]);
                };
            }
            host.Content=Controls(next,selectedName,materials[selectedName]);
            panel.Children.Add(host); Content=panel;
        } catch (Exception e) when (e is IOException or InvalidOperationException or ArgumentException or FormatException) {
            current=null;
            Content=Hint("Material controls unavailable. "+e.Message);
        }
    }

    Control Controls(CatalogueMaterialSelection source,string name,string body)
    {
        var saved=CatalogueMaterialTuning.Records(source.Appearance,source.Role)?[name] as JsonObject;
        double Value(string channel) => saved?[channel]?["strength"]?.GetValue<double>() ??
            CatalogueMaterialBlocks.ReadColour(body,channel).Take(3).Max();
        double diffuse=Math.Clamp(Value("diffuse"),0,2), specular=Math.Clamp(Value("specular"),0,2);
        double bump=saved?["normal_strength"]?.GetValue<double>() ?? 1;
        CatalogueMaterialSliders? sliders=null;
        sliders=new("Catalogue",diffuse,specular,bump,() => {
            if (sliders == null) return;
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
        });
        sliders.Bump.IsEnabled=CatalogueMaterialTuning.TextureLine.Matches(body).Any(line=>line.Groups["slot"].Value=="2");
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
