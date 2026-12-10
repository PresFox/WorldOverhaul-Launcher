using System.Text.Json.Nodes;
using Avalonia;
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
    readonly bool modelHelp;
    readonly Button? editButton;
    readonly Func<string?>? textureEditIssue;
    readonly DispatcherTimer refreshTimer = new() { Interval = TimeSpan.FromMilliseconds(140) };
    readonly ComboBox selector = new() { Name="CatalogueSubmaterial", MinHeight=28, FontSize=13,
        Padding=new Thickness(7,2), MaxWidth=290, HorizontalAlignment=HorizontalAlignment.Stretch };
    readonly ContentControl values = new() { HorizontalContentAlignment=HorizontalAlignment.Stretch };
    Dictionary<string,string> materials = new(StringComparer.Ordinal);
    CatalogueMaterialSelection? current;
    string? selectedName;
    CatalogueMaterialSliders? activeSliders;

    internal CatalogueModelMaterialControls(Func<CatalogueMaterialSelection?> selection,Action changed,
        bool modelHelp = false, Control? materialFiles = null,
        Action<string>? editTexture = null, Func<string?>? textureEditIssue = null)
    {
        this.selection = selection;
        this.changed = changed;
        this.modelHelp = modelHelp;
        this.textureEditIssue = textureEditIssue;
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        VerticalContentAlignment = VerticalAlignment.Stretch;
        refreshTimer.Tick += (_,_) => FlushPending();
        AutomationProperties.SetName(selector,"Submaterial");
        var picker = new Grid { ColumnDefinitions=new("Auto,*"), ColumnSpacing=8, Margin=new(12,0,12,6),
            HorizontalAlignment=HorizontalAlignment.Left };
        picker.Children.Add(new TextBlock { Text="Submaterial", FontSize=13, VerticalAlignment=VerticalAlignment.Center });
        Grid.SetColumn(selector,1);
        selector.MinWidth=148;
        picker.Children.Add(selector);
        var body = new StackPanel();
        if (materialFiles != null) body.Children.Add(materialFiles);
        body.Children.Add(picker);
        body.Children.Add(values);
        if (editTexture != null)
            editButton = CatalogueAppearanceTable.ActionButton("EditCatalogueTexture", "Edit texture", () =>
            {
                if (!IsEffectivelyEnabled || TextureIssue() != null || selectedName == null) return;
                FlushPending();
                editTexture(selectedName);
            });
        Content=CatalogueAppearanceTable.ScrollableSection("Material settings",body,editButton);
        selector.SelectionChanged+=(_,_)=>{
            if(current!=null && selector.SelectedItem is string name && name!=selectedName) ShowMaterial(name);
        };
        ShowEmpty("Choose a model with a material to adjust its appearance.");
    }

    internal CatalogueModelMaterialControls(RoadContentDraft draft,Action changed, Control? materialFiles = null,
        Action<string>? editTexture = null, Func<string?>? textureEditIssue = null)
        : this(() => string.IsNullOrEmpty(draft.MaterialPath) ? null : new(draft.Active.Data,draft.Active.MaterialRole,
            draft.MaterialPath,RoadContentLibrary.ReadAuthoredMaterial(draft.MaterialPath)),changed,
            modelHelp:true,materialFiles:materialFiles,editTexture:editTexture,textureEditIssue:textureEditIssue) { }

    static TextBlock Hint(string text) => new() { Text=text, TextWrapping=TextWrapping.Wrap, Margin=new(12,2,12,8) };

    void ShowEmpty(string message)
    {
        selector.ItemsSource=Array.Empty<string>();
        selector.IsEnabled=false;
        if (modelHelp) CatalogueModelHelp.DisabledReason(selector, message);
        activeSliders=null;
        values.Content=Hint(message);
        UpdateTextureButton(message);
    }

    string? TextureIssue() => textureEditIssue?.Invoke() ?? (current == null || !File.Exists(current.Path)
        ? "Choose a material to edit its textures."
        : selectedName == null || !materials.ContainsKey(selectedName) ? "Select a submaterial to edit its textures." : null);

    void UpdateTextureButton(string? unavailable = null)
    {
        if (editButton == null) return;
        string? reason = unavailable ?? TextureIssue();
        editButton.IsEnabled = reason == null;
        CatalogueModelHelp.DisabledReason(editButton, reason);
    }

    internal void RefreshSelection()
    {
        try {
            var next = selection();
            if (next != null && next == current) { UpdateTextureButton(); return; }
            refreshTimer.Stop();
            current = null;
            activeSliders = null;
            if (next == null) { ShowEmpty("Choose a model with a material to adjust its appearance."); return; }
            materials = CatalogueMaterialBlocks.Read(next.Material);
            if (materials.Count == 0) { ShowEmpty("This file has no named submaterials."); return; }
            if (selectedName == null || !materials.ContainsKey(selectedName)) selectedName = materials.Keys.First();
            selector.ItemsSource=materials.Keys.ToArray();
            selector.SelectedItem=selectedName;
            selector.IsEnabled=true;
            if (modelHelp) CatalogueModelHelp.DisabledReason(selector,null);
            current=next;
            ShowMaterial(selectedName);
        } catch (Exception e) when (e is IOException or InvalidOperationException or ArgumentException or FormatException) {
            refreshTimer.Stop();
            activeSliders=null;
            current=null;
            ShowEmpty("Material controls unavailable. "+e.Message);
        }
    }

    void ShowMaterial(string name)
    {
        if(current==null || !materials.TryGetValue(name,out string? body))return;
        selectedName=name;
        UpdateTextureButton();
        activeSliders=null;
        try { values.Content=activeSliders=Controls(current,name,body); }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or ArgumentException or FormatException or InvalidDataException)
        { values.Content=Hint("Material controls unavailable. "+ex.Message); }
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
        },maps,title:null);
        sliders.Bump.IsEnabled=maps.ContainsKey(2);
        if (modelHelp && !sliders.Bump.IsEnabled)
            CatalogueModelHelp.DisabledReason(sliders.Bump, "Assign a bump texture to this submaterial to adjust its strength.");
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
