using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using System.Globalization;

namespace WorldOverhaul.Injector;

// Add/Edit surface modal. Every edit stays in the draft and in these UI rows
// until Save succeeds; the owning page only reloads after ShowDialog(true).
// Texture handling never converts a file: an invalid pick is reported with the
// requirements so the user can convert it outside the launcher.
internal sealed class SurfaceEditorDialog : Window
{
    private sealed record PhaseChoice(string Token,string Name,int ShowChannel){public override string ToString()=>CultureInfo.InvariantCulture.TextInfo.ToTitleCase((Name.Length>0?Name:Token).Replace("SOVIET_CONSTRUCTION_","").Replace('_',' ').ToLowerInvariant());}

    private sealed class CostRow
    {
        internal readonly string Id,Label;
        internal readonly NumericUpDown Amount;
        private readonly double originalValue;
        private readonly decimal? originalAmount;
        internal double Value=>Amount.Value==originalAmount?originalValue:(double)(Amount.Value??0);
        internal readonly Border Container;
        internal Action<CostRow>? Removed;
        internal CostRow(SurfaceEditorDialog owner,string id,string label,double value,int phase)
        {
            Id=id;Label=label.Length>0?label:id;originalValue=value;
            Amount=new NumericUpDown{Minimum=0m,Maximum=1000000m,Increment=.01m,FormatString="0.############################",Value=value>0?(decimal)value:null,MinHeight=30,MinWidth=170,ShowButtonSpinner=true};
            originalAmount=Amount.Value;
            Amount.Name="SurfaceAmount_"+phase+"_"+id;
            AutomationProperties.SetName(Amount,Label);
            var remove=ConstructionCostPresentation.Button("Delete resource","RemoveSurfaceResource_"+phase+"_"+id,"resource");
            remove.Click+=(_,_)=>Removed?.Invoke(this);
            var body=new Grid{ColumnDefinitions=new("*,180,Auto"),ColumnSpacing=8};
            var material=new StackPanel{Orientation=Orientation.Horizontal,Spacing=10,VerticalAlignment=VerticalAlignment.Center};
            var resource=owner.resources.FirstOrDefault(item=>item.Id.Equals(id,StringComparison.OrdinalIgnoreCase));
            if(resource!=null&&File.Exists(resource.IconPath)) {
                try {using var stream=File.OpenRead(resource.IconPath);var icon=Bitmap.DecodeToWidth(stream,32);owner.previews.Add(icon);material.Children.Add(new Image{Source=icon,Width=32,Height=32});}
                catch(IOException){} catch(ArgumentException){}
            }
            material.Children.Add(new TextBlock{Text=Label,FontSize=14,VerticalAlignment=VerticalAlignment.Center,TextWrapping=TextWrapping.Wrap});
            body.Children.Add(material);
            Grid.SetColumn(Amount,1);body.Children.Add(Amount);
            Grid.SetColumn(remove,2);body.Children.Add(remove);
            Container=new Border{Classes={"panel"},Padding=new(4),Margin=new(0,0,5,2),Child=body};
            Container.Name="SurfaceCostRow_"+phase+"_"+id;
        }
    }

    // Avalonia refuses to set Name once a control has been styled, so every row is
    // created with its final name and indices only change by rebuilding a shifted row.
    private sealed class PhaseRow
    {
        private readonly SurfaceEditorDialog owner;
        private readonly TextBlock title;
        private readonly Button add,remove;
        private string token;
        private readonly Button change;
        internal readonly NumericUpDown Show;
        internal readonly Avalonia.Controls.Primitives.UniformGrid Costs=new(){Columns=2};
        internal readonly Border Container;
        internal readonly List<CostRow> Rows=[];
        internal readonly int Index;
        private readonly System.Text.Json.Nodes.JsonObject? originalMetadata;
        internal PhaseRow(SurfaceEditorDialog owner,SurfacePhaseDraft? seed,int index)
        {
            this.owner=owner;Index=index;originalMetadata=seed?.OriginalMetadata;
            token=seed?.Token??"";
            Show=new NumericUpDown{Minimum=0m,Maximum=255m,Value=(decimal)(seed?.ShowChannel??2)};
            change=ConstructionCostPresentation.Button("Change phase","ChangeSurfacePhase_"+index);
            change.Click+=async(_,_)=>{
                try {
                    var selected=await ConstructionPickers.Phase(owner,owner.library.GameRoot,token);
                    if(selected==null)return;
                    token=selected;
                    // Existing channels and phase metadata survive a token change.
                    SetTitle(Index);owner.RefreshValidation();
                }catch(Exception ex){owner.error.Text="The construction phase could not be changed: "+ex.Message;}
            };
            Show.ValueChanged+=(_,_)=>owner.RefreshValidation();
            title=new TextBlock{Text="Phase "+(index+1),FontSize=15,FontWeight=FontWeight.SemiBold,VerticalAlignment=VerticalAlignment.Center};
            add=ConstructionCostPresentation.Button("+ Add resource","AddSurfaceMaterial_"+index,"addResource");
            add.Click+=async(_,_)=>await AddMaterial();
            remove=ConstructionCostPresentation.Button("Delete phase","RemoveSurfacePhase_"+index,"danger");
            remove.Click+=(_,_)=>owner.RemovePhase(this);
            var head=new Grid{ColumnDefinitions=new("*,Auto,Auto,Auto"),ColumnSpacing=8};
            head.Children.Add(title);
            Grid.SetColumn(add,1);head.Children.Add(add);
            Grid.SetColumn(change,2);head.Children.Add(change);
            Grid.SetColumn(remove,3);head.Children.Add(remove);
            var body=new StackPanel{Spacing=8};
            body.Children.Add(head);
            Costs.Name="SurfacePhaseCosts_"+index;
            body.Children.Add(Costs);
            Container=new Border{Classes={"panel"},Padding=new(6),Margin=new(0),Child=body};
            Container.Name="SurfacePhase_"+index;
            if(seed!=null)foreach(var pair in seed.Cost.OrderBy(pair=>pair.Key,StringComparer.OrdinalIgnoreCase))Add(pair.Key,owner.Label(pair.Key),pair.Value);
        }
        internal string SelectedToken=>token;
        internal int ShowChannel=>(int)(Show.Value??2);
        internal void SetTitle(int index){var choice=owner.phaseChoices.FirstOrDefault(item=>item.Token.Equals(token,StringComparison.OrdinalIgnoreCase));title.Text=(index+1)+". "+(choice?.ToString()??token);}
        internal SurfacePhaseDraft Snapshot()=>new(){
            Token=SelectedToken,
            OriginalMetadata=originalMetadata,
            ShowChannel=ShowChannel,
            Cost=Rows.ToDictionary(row=>row.Id,row=>row.Value,StringComparer.OrdinalIgnoreCase)
        };
        internal void Add(string id,string label,double value)
        {
            var row=new CostRow(owner,id,label,value,Index);
            row.Removed=target=>{Rows.Remove(target);Costs.Children.Remove(target.Container);owner.Renumber();owner.RefreshValidation();};
            row.Amount.ValueChanged+=(_,_)=>owner.RefreshValidation();
            Rows.Add(row);Costs.Children.Add(row.Container);
        }
        internal async Task AddMaterial()
        {
            try {
                var used=Rows.Select(row=>row.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
                var resource=await ConstructionPickers.Resource(owner,owner.library.GameRoot,used);
                if(resource==null)return;
                Add(resource.Value.Id,owner.Label(resource.Value.Id),(double)resource.Value.Amount);
                owner.Renumber();
                owner.RefreshValidation();
            }catch(Exception ex){owner.error.Text="The resource could not be added: "+ex.Message;}
        }
    }

    private readonly SurfaceLibrary library;
    private readonly SurfaceDraft draft;
    private readonly NativeAssetPreview nativePreview;
    private readonly bool existing;
    private readonly PhaseChoice[] phaseChoices;
    private readonly IReadOnlyList<SurfaceResource> resources;
    private readonly string blankSpecularPath,blankBumpPath;
    private readonly List<Bitmap> previews=[];
    private readonly List<PhaseRow> phases=[];
    private readonly TextBox name,identifier,diffuse,specular,bump,source,blueprint;
    private readonly NumericUpDown renderChannel;
    private readonly TextBlock error,saveReason,diffuseHint,specularHint,bumpHint;
    private readonly Image diffusePreview;
    private readonly Image materialImage=new(){Name="SurfaceLitPreview",Width=160,Height=120,Stretch=Stretch.UniformToFill,ClipToBounds=true};
    private readonly SurfaceMaterialPreview materialRenderer=new();
    private Bitmap? materialBitmap,originalMaterialBitmap;
    private byte[]? originalMaterialPreview;
    private byte[]? catalogueMaterialPreview;
    private readonly Image originalMaterialImage=new(){Name="SurfaceOriginalPreview",Width=160,Height=120,Stretch=Stretch.UniformToFill,ClipToBounds=true};
    private readonly TextBlock oldPreviewLabel=new(){Name="SurfaceOldLabel",Text="Old",FontSize=13,FontWeight=FontWeight.SemiBold,IsVisible=false};
    private readonly TextBlock newPreviewLabel=new(){Name="SurfaceNewLabel",Text="New",FontSize=13,FontWeight=FontWeight.SemiBold,IsVisible=false};
    private readonly Slider diffuseStrength,specularStrength,ambientStrength,shininess;
    private readonly TextBlock materialError=new(){Name="SurfacePreviewError",FontSize=14,TextWrapping=TextWrapping.Wrap};
    private readonly StackPanel editContent;
    private readonly Button save,cancel,blankSpecular,blankBump,addPhase;
    private readonly StackPanel phaseList;
    private readonly List<SurfacePhaseDraft> originalRecipe;
    private readonly ComboBox priceEra=new(){Name="SurfaceCostEra",ItemsSource=new[]{"old","mid","late"},SelectedIndex=1,MinWidth=100};
    private readonly ContentControl constructionTotals=new(){Name="SurfaceConstructionTotals"};
    private readonly List<Bitmap> totalImages=[];
    private readonly string openSignature;
    private Bitmap? previewBitmap;
    private string previewSource="";
    private readonly string newSuffix=Random.Shared.Next(100,1000).ToString(CultureInfo.InvariantCulture);
    private bool ready,working,closeAllowed,renumbering;

    internal SurfaceEditorDialog(SurfaceLibrary library,SurfaceDraft draft,bool headless=false)
    {
        this.library=library;this.draft=draft;nativePreview=new(library.GameRoot,headless){Name="SurfaceNativePreview",Height=280};existing=draft.Existing!=null;
        WorldOverhaul.BuildingEditor.Viewport.NativeViewer.NativeViewerViewport.SetCloseEditorOnInitializationFailure(this,()=>{closeAllowed=true;Close(false);});
        Title=existing?"Edit surface":"Add surface";Name="SurfaceEditorDialog";
        Width=1040;Height=860;MinWidth=780;MinHeight=600;CanResize=true;
        WindowStartupLocation=WindowStartupLocation.CenterOwner;
        Background=Brush.Parse("#F0E9D8");FontSize=15;
        originalRecipe=draft.Phases.Select(ClonePhase).ToList();
        phaseChoices=SafePhaseChoices(library);
        resources=SafeResources(library);
        var blanks=BlankDefaults(library);blankSpecularPath=blanks.Specular;blankBumpPath=blanks.Bump;

        name=Box("SurfaceName",draft.Name,"e.g. Asphalt - worn lane");
        source=Box("SurfaceSource",draft.Source,"e.g. Native or creator name");
        identifier=Box("SurfaceIdentifier",draft.Id,"lowercase_identifier");
        identifier.IsReadOnly=existing;
        diffuse=Box("SurfaceDiffusePath",draft.DiffusePath,"Path to the diffuse .dds texture");
        specular=Box("SurfaceSpecularPath",draft.SpecularPath,"Path to the specular .dds texture");
        bump=Box("SurfaceBumpPath",draft.BumpPath,"Path to the bump .dds texture");
        blueprint=Box("SurfaceBlueprintPath",draft.BlueprintPath,"Optional blueprint DDS");
        diffuseHint=Hint("SurfaceDiffuseHint");
        specularHint=Hint("SurfaceSpecularHint");
        bumpHint=Hint("SurfaceBumpHint");
        diffusePreview=new Image{Name="SurfaceDiffusePreview",Width=150,Height=150,Stretch=Stretch.UniformToFill};
        phaseList=new StackPanel{Name="SurfacePhaseList",Spacing=5};
        renderChannel=new NumericUpDown{Name="SurfaceRenderChannel",Minimum=0m,Maximum=255m,Increment=1m,FormatString="0",Value=(decimal)draft.RenderChannel,MinHeight=30,MinWidth=90,ShowButtonSpinner=true};
        renderChannel.ValueChanged+=(_,_)=>RefreshValidation();
        saveReason=new TextBlock{Name="SurfaceSaveReason",FontSize=14,TextWrapping=TextWrapping.Wrap,Foreground=Brush.Parse("#9C352A")};
        error=new TextBlock{Name="SurfaceEditorError",FontSize=14,TextWrapping=TextWrapping.Wrap,Foreground=Brush.Parse("#9C352A")};
        blankSpecular=ResetButton("BlankSurfaceSpecular","Use standard blank",()=>specular.Text=blankSpecularPath);
        blankBump=ResetButton("BlankSurfaceBump","Use standard blank",()=>bump.Text=blankBumpPath);

        var header=new Grid{ColumnDefinitions=new("Auto,*"),ColumnSpacing=20};
        header.Children.Add(new TextBlock{Text=Title,FontSize=24,FontWeight=FontWeight.SemiBold,VerticalAlignment=VerticalAlignment.Center});
        var nameField=Labeled("Name",name);Grid.SetColumn(nameField,1);header.Children.Add(nameField);
        var textures=new StackPanel{Spacing=10};
        textures.Children.Add(new TextBlock{Text="Textures",FontSize=18,FontWeight=FontWeight.SemiBold});
        textures.Children.Add(TextureBlock("Diffuse · required","",diffuse,"BrowseSurfaceDiffuse",()=>Browse(diffuse),null,diffuseHint,null));
        textures.Children.Add(TextureBlock("Specular · optional","",specular,"BrowseSurfaceSpecular",()=>Browse(specular),blankSpecular,specularHint,null));
        textures.Children.Add(TextureBlock("Bump · optional","",bump,"BrowseSurfaceBump",()=>Browse(bump),blankBump,bumpHint,null));
        textures.Children.Add(TextureBlock("Blueprint · optional","",blueprint,"BrowseSurfaceBlueprint",()=>Browse(blueprint),ResetButton("ClearSurfaceBlueprint","None",()=>blueprint.Text=""),Hint("SurfaceBlueprintHint"),null));
        var requirements=new TextBlock{Name="SurfaceTextureRequirements",Text=library.TextureRequirementsFor(draft),FontSize=13,TextWrapping=TextWrapping.Wrap};
        ToolTip.SetTip(requirements,Requirements(library));textures.Children.Add(requirements);
        var lit=new StackPanel{Spacing=4};
        var comparison=new Grid{ColumnDefinitions=new("160,160"),ColumnSpacing=8,HorizontalAlignment=HorizontalAlignment.Center};
        StackPanel PreviewSide(Image image,TextBlock label)=>new(){Spacing=3,Children={
            new Border{Width=160,Height=120,Background=Brush.Parse("#303638"),Child=image,CornerRadius=new(3)},
            new Border{Height=18,Child=label}}};
        comparison.Children.Add(PreviewSide(originalMaterialImage,oldPreviewLabel));
        var newSide=PreviewSide(materialImage,newPreviewLabel);Grid.SetColumn(newSide,1);comparison.Children.Add(newSide);
        comparison.IsVisible=false;lit.Children.Add(comparison);lit.Children.Add(nativePreview);
        diffuseStrength=MaterialSlider(lit,"SurfaceDiffuseStrength","Diffuse",draft.DiffuseStrength,0,2,.01,true);
        specularStrength=MaterialSlider(lit,"SurfaceSpecularStrength","Reflection",draft.SpecularStrength,0,2,.01,true);
        ambientStrength=MaterialSlider(lit,"SurfaceAmbientStrength","Ambient",draft.AmbientStrength,0,2,.01,true);
        shininess=MaterialSlider(lit,"SurfaceShininess","Reflection sharpness",draft.SpecularPower,1,128,1,false);
        ToolTip.SetTip(shininess,"Higher values make sunlight reflections smaller and sharper. Lower values spread reflections over a wider area.");
        materialError.PropertyChanged+=(_,e)=>{if(e.Property==TextBlock.TextProperty)materialError.IsVisible=!string.IsNullOrEmpty(materialError.Text);};materialError.IsVisible=false;lit.Children.Add(materialError);
        var appearance=new Grid{ColumnDefinitions=new("*,*"),ColumnSpacing=20};appearance.Children.Add(textures);Grid.SetColumn(lit,1);appearance.Children.Add(lit);
        var construction=new StackPanel{Spacing=6};
        addPhase=ConstructionCostPresentation.Button("+ Add new phase","AddSurfacePhase","create");
        addPhase.Click+=async(_,_)=>{
            try {
                var token=await ConstructionPickers.Phase(this,library.GameRoot);
                if(token!=null)AddPhase(new SurfacePhaseDraft{Token=token,ShowChannel=phaseChoices.FirstOrDefault(choice=>choice.Token.Equals(token,StringComparison.OrdinalIgnoreCase))?.ShowChannel??2});
            }catch(Exception ex){error.Text="The construction phase could not be added: "+ex.Message;}
        };
        var constructionHead=new Grid{ColumnDefinitions=new("*,Auto")};
        constructionHead.Children.Add(new TextBlock{Text="Construction Phases",FontSize=18,FontWeight=FontWeight.SemiBold,VerticalAlignment=VerticalAlignment.Center});
        Grid.SetColumn(addPhase,1);constructionHead.Children.Add(addPhase);construction.Children.Add(constructionHead);
        construction.Children.Add(ConstructionCostPresentation.Info("SurfaceCostHelp","Surface amounts are per m²: road length × lane width. Explicit phase quantity bases remain separate. Include a positive workers amount before saving."));
        var resetRecipe=ConstructionCostPresentation.Button("Reset changes","ResetSurfaceConstruction","danger");
        resetRecipe.Click+=(_,_)=>{
            renumbering=true;
            try{phases.Clear();phaseList.Children.Clear();foreach(var phase in originalRecipe)AddPhase(ClonePhase(phase));}
            finally{renumbering=false;}
            RefreshValidation();
        };
        construction.Children.Add(new StackPanel{Orientation=Orientation.Horizontal,Spacing=10,Children={new TextBlock{Text="Price era",VerticalAlignment=VerticalAlignment.Center},priceEra,resetRecipe}});
        priceEra.SelectionChanged+=(_,_)=>RefreshValidation();
        construction.Children.Add(phaseList);
        construction.Children.Add(constructionTotals);
        var content=editContent=new StackPanel{Spacing=10,Margin=new(16)};
        content.Children.Add(header);
        content.Children.Add(new Border{Classes={"panel"},Padding=new(10),Margin=new(0),Child=appearance});
        content.Children.Add(new Border{Classes={"panel"},Padding=new(10),Margin=new(0),Child=construction});
        // Backing values are retained for metadata preservation; they are not editing controls.
        content.Children.Add(new StackPanel{IsVisible=false,Children={identifier,source,diffuse,specular,bump,renderChannel}});

        cancel=EditorButton("CancelSurface","Cancel",()=>Close(false),"secondaryAction");
        save=EditorButton("SaveSurface",existing?"Save changes":"Save surface",()=>_=SaveAsync(),"saveAction");
        var actions=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Spacing=9};
        actions.Children.Add(cancel);actions.Children.Add(save);

        var scroll=new ScrollViewer{Content=content,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        var footer=new Grid{Margin=new(16,4,16,12),ColumnDefinitions=new("*,Auto"),ColumnSpacing=12};
        footer.Children.Add(new StackPanel{Spacing=2,Children={saveReason,error}});
        Grid.SetColumn(actions,1);footer.Children.Add(actions);
        var root=new Grid{RowDefinitions=new("*,Auto"),RowSpacing=10};
        root.Children.Add(scroll);
        Grid.SetRow(footer,1);root.Children.Add(footer);
        Content=root;

        diffuse.TextChanged+=(_,_)=>{RefreshPreview();RefreshValidation();RefreshMaterialPreview();};
        specular.TextChanged+=(_,_)=>{RefreshValidation();RefreshMaterialPreview();};
        bump.TextChanged+=(_,_)=>{RefreshValidation();RefreshMaterialPreview();};
        blueprint.TextChanged+=(_,_)=>RefreshValidation();
        name.TextChanged+=(_,_)=>RefreshValidation();source.TextChanged+=(_,_)=>RefreshValidation();

        blankSpecular.IsEnabled=blankSpecularPath.Length>0;
        if(!blankSpecular.IsEnabled)ToolTip.SetTip(blankSpecular,"The standard blank specular map is not installed.");
        blankBump.IsEnabled=blankBumpPath.Length>0;
        if(!blankBump.IsEnabled)ToolTip.SetTip(blankBump,"The standard blank bump map is not installed.");

        foreach(var phase in draft.Phases)AddPhase(phase);

        Closing+=(_,args)=>{
            if(working){args.Cancel=true;return;}
            if(closeAllowed)return;
            if(!IsDirty()){closeAllowed=true;return;}
            args.Cancel=true;
            _=ConfirmAndCloseAsync();
        };
        Closed+=(_,_)=>{
            if(previewBitmap!=null){previews.Remove(previewBitmap);previewBitmap.Dispose();previewBitmap=null;}
            foreach(var bitmap in totalImages)bitmap.Dispose();
            foreach(var bitmap in previews)bitmap.Dispose();
            nativePreview.Dispose();previews.Clear();materialImage.Source=null;materialBitmap?.Dispose();originalMaterialImage.Source=null;originalMaterialBitmap?.Dispose();materialRenderer.Dispose();
        };

        ready=true;
        RefreshPreview();
        RefreshValidation();
        openSignature=Signature();
        RefreshMaterialPreview();
    }

    private static SurfacePhaseDraft ClonePhase(SurfacePhaseDraft phase)=>new(){Token=phase.Token,ShowChannel=phase.ShowChannel,OriginalMetadata=phase.OriginalMetadata?.DeepClone() as System.Text.Json.Nodes.JsonObject,Cost=new(phase.Cost,StringComparer.OrdinalIgnoreCase)};

    private void RefreshConstructionTotals()
    {
        constructionTotals.Content=null;
        foreach(var image in totalImages)image.Dispose();
        totalImages.Clear();
        constructionTotals.Content=new StackPanel {Spacing=8,Children={new TextBlock {Text="Total",FontWeight=FontWeight.Bold},ConstructionCostPresentation.Totals(draft.Phases.Select(phase=>new ConstructionCostPhase(
            phase.Token,phase.OriginalMetadata?["amount_basis"]?.ToString()??phase.OriginalMetadata?["basis"]?.ToString()??"SURFACE_AREA",
            phase.Cost.ToDictionary(cost=>cost.Key,cost=>(decimal)cost.Value,StringComparer.OrdinalIgnoreCase))),library.GameRoot,priceEra.SelectedItem?.ToString()??"mid",totalImages,defaultBasis:"SURFACE_AREA")}};
    }

    private void AddPhase(SurfacePhaseDraft? seed)
    {
        var row=new PhaseRow(this,seed,phases.Count);
        phases.Add(row);
        phaseList.Children.Add(row.Container);
        RefreshTitles();
        RefreshValidation();
    }

    private void RemovePhase(PhaseRow row)
    {
        if(!phases.Remove(row))return;
        phaseList.Children.Remove(row.Container);
        Renumber();
        RefreshValidation();
    }

    private void RefreshTitles(){for(int i=0;i<phases.Count;i++)phases[i].SetTitle(i);}

    // Names are frozen once a control is styled, so a shifted phase or cost row is
    // rebuilt from a snapshot instead of being renamed in place.
    internal void Renumber()
    {
        if(renumbering)return;
        if(phases.Select((row,index)=>row.Index!=index).Any(shifted=>shifted))
        {
            renumbering=true;
            try
            {
                var snapshot=phases.Select(row=>row.Snapshot()).ToList();
                phases.Clear();phaseList.Children.Clear();
                foreach(var seed in snapshot)AddPhase(seed);
            }
            finally{renumbering=false;}
        }
        else RefreshTitles();
        RefreshValidation();
    }

    internal string Label(string id)
    {
        var resource=resources.FirstOrDefault(item=>item.Id.Equals(id,StringComparison.OrdinalIgnoreCase));
        if(resource!=null)return resource.Name.Length>0?resource.Name:resource.Id;
        string friendly=CultureInfo.InvariantCulture.TextInfo.ToTitleCase(id.Replace('_',' ').ToLowerInvariant());
        return friendly.Length>0?friendly:id;
    }

    private void Sync()
    {
        if(!existing){
            string stem=System.Text.RegularExpressions.Regex.Replace((name.Text??"").ToLowerInvariant(),"[^a-z0-9]+","_").Trim('_');
            identifier.Text=stem.Length==0?"":stem[..Math.Min(stem.Length,48)]+"_"+newSuffix;
        }
        draft.Id=(identifier.Text??"").Trim();
        draft.Name=(name.Text??"").Trim();draft.Source=(source.Text??"").Trim();
        draft.DiffusePath=(diffuse.Text??"").Trim();
        draft.SpecularPath=(specular.Text??"").Trim();
        draft.BumpPath=(bump.Text??"").Trim();draft.BlueprintPath=(blueprint.Text??"").Trim();
        draft.RenderChannel=(int)(renderChannel.Value??0);
        draft.DiffuseStrength=diffuseStrength.Value;draft.SpecularStrength=specularStrength.Value;draft.AmbientStrength=ambientStrength.Value;draft.SpecularPower=shininess.Value;
        draft.Phases=phases.Select(row=>row.Snapshot()).ToList();
        if(!existing&&draft.Phases.Count>0)draft.RenderChannel=draft.Phases[^1].ShowChannel;
    }

    private void RefreshValidation()
    {
        if(!ready||working||renumbering)return;
        Sync();
        RefreshHints();
        RefreshConstructionTotals();
        string? problem=Problem();
        saveReason.Text=problem??"Ready to save.";
        saveReason.Foreground=Brush.Parse(problem==null?"#2F6B45":"#9C352A");
        save.IsEnabled=problem==null;
    }

    private string? Problem()
    {
        if(draft.Id.Length==0)return "Enter a name using at least one letter or number.";
        if(draft.Name.Length==0)return "Enter a name.";
        if(string.IsNullOrWhiteSpace(draft.Source)||draft.Source.Length>120||draft.Source.Any(char.IsControl))return "Enter a source of up to 120 characters.";
        if(draft.DiffusePath.Length==0)return "Choose a diffuse texture.";
        for(int i=0;i<phases.Count;i++)
        {
            var row=phases[i];
            if(row.SelectedToken.Length==0)return "Choose a construction phase for phase "+(i+1)+".";
            if(row.Rows.Count==0)return "Add at least one material to phase "+(i+1)+".";
            foreach(var cost in row.Rows)
                if(cost.Amount.Value is not decimal amount||amount<=0)return "Enter a positive amount for "+cost.Label+" in phase "+(i+1)+".";
        }
        if(!draft.Phases.Any(phase=>phase.Cost.Any(cost=>cost.Key.Equals("workers",StringComparison.OrdinalIgnoreCase)&&cost.Value>0)))return "Add a positive workers amount before saving.";
        try{return library.Validate(draft);}
        catch(Exception ex){return "Validation failed: "+ex.Message;}
    }

    private void RefreshHints()
    {
        SetHint(diffuseHint,TextureProblem(draft.DiffusePath,false),"Required. Power-of-two DDS; see the requirements above.");
        SetHint(specularHint,TextureProblem(draft.SpecularPath,true),"Optional. The installed blank map keeps the native specular response.");
        SetHint(bumpHint,TextureProblem(draft.BumpPath,true),"Optional. The installed blank map keeps the surface flat.");
    }

    private string? TextureProblem(string path,bool blankAllowed)
    {
        if(path.Length==0)return null;
        try
        {
            string? problem=library.ValidateDraftTexture(draft,path,blankAllowed);
            if(problem==null)return null;
            return problem+" If you have a PNG or JPG, ask the AI chat to convert it to a DDS with the requirements above.";
        }
        catch(Exception ex){return ex.Message;}
    }

    private static void SetHint(TextBlock hint,string? problem,string description)
    {
        if(problem==null){hint.Text=description;hint.Foreground=Brush.Parse("#706855");hint.IsVisible=false;return;}
        hint.Text=problem;hint.Foreground=Brush.Parse("#9C352A");hint.IsVisible=true;
    }

    private void RefreshPreview()
    {
        string path=(diffuse.Text??"").Trim();
        if(path.Equals(previewSource,StringComparison.OrdinalIgnoreCase))return;
        previewSource=path;
        if(previewBitmap!=null){previews.Remove(previewBitmap);previewBitmap.Dispose();previewBitmap=null;}
        diffusePreview.Source=null;
        if(path.Length==0||!File.Exists(path))return;
        try
        {
            // Only re-decodes when the path changes to an existing file, so typing
            // a path never decodes the texture once per keystroke.
            byte[] png=library.Preview(path);
            if(png.Length==0)return;
            var bitmap=new Bitmap(new MemoryStream(png));
            previewBitmap=bitmap;previews.Add(bitmap);diffusePreview.Source=bitmap;
        }
        catch(Exception){diffusePreview.Source=null;}
    }

    private string Signature()
    {
        Sync();
        string phases=string.Join(";",draft.Phases.Select(phase=>phase.Token+"|"+phase.ShowChannel.ToString(CultureInfo.InvariantCulture)+"|"+string.Join(",",phase.Cost.OrderBy(cost=>cost.Key,StringComparer.OrdinalIgnoreCase).Select(cost=>cost.Key+"="+cost.Value.ToString("R",CultureInfo.InvariantCulture)))));
        return string.Join("|",draft.Id,draft.Name,draft.Source,draft.DiffusePath,draft.SpecularPath,draft.BumpPath,draft.BlueprintPath,draft.RenderChannel.ToString(CultureInfo.InvariantCulture),phases,draft.DiffuseStrength.ToString("R",CultureInfo.InvariantCulture),draft.SpecularStrength.ToString("R",CultureInfo.InvariantCulture),draft.AmbientStrength.ToString("R",CultureInfo.InvariantCulture),draft.SpecularPower.ToString("R",CultureInfo.InvariantCulture));
    }

    private bool IsDirty(){try{return !Signature().Equals(openSignature,StringComparison.Ordinal);}catch(Exception){return true;}}

    private async Task ConfirmAndCloseAsync()
    {
        if(!await ConfirmDiscard())return;
        closeAllowed=true;
        Close(false);
    }

    private async Task<bool> ConfirmDiscard()=>await Confirm(this,"Unsaved changes","Discard your unsaved changes?","Keep editing","Discard changes","confirmDangerAction");

    private static async Task<bool> Confirm(Window owner,string title,string message,string cancel,string accept,string confirmRole,string dialogName="SurfaceDiscardConfirm")
    {
        var dialog=new Window{Name=dialogName,Title=title,Width=460,SizeToContent=SizeToContent.Height,CanResize=false,WindowStartupLocation=WindowStartupLocation.CenterOwner,Background=Brush.Parse("#F0E9D8")};
        var body=new StackPanel{Margin=new(24),Spacing=20};
        body.Children.Add(new TextBlock{Text=message,FontSize=15,TextWrapping=TextWrapping.Wrap,Foreground=Brush.Parse("#40392F")});
        var actions=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Spacing=12};
        var keep=EditorButton("KeepEditing",cancel,()=>dialog.Close(false),"secondaryAction");
        keep.HorizontalAlignment=HorizontalAlignment.Right;
        var proceed=EditorButton("DiscardChanges",accept,()=>dialog.Close(true),confirmRole);
        proceed.HorizontalAlignment=HorizontalAlignment.Right;
        actions.Children.Add(keep);actions.Children.Add(proceed);
        body.Children.Add(actions);
        dialog.Content=body;
        return await dialog.ShowDialog<bool>(owner);
    }

    private Slider MaterialSlider(StackPanel parent,string id,string label,double value,double min,double max,double step,bool percent)
    {
        var current=new TextBlock{FontWeight=FontWeight.SemiBold,VerticalAlignment=VerticalAlignment.Center,FontSize=13};
        var row=new Grid{ColumnDefinitions=new("140,*,48"),ColumnSpacing=6};
        row.Children.Add(new TextBlock{Text=label,FontSize=13,VerticalAlignment=VerticalAlignment.Center});Grid.SetColumn(current,2);row.Children.Add(current);
        var slider=new Slider{Name=id,Minimum=min,Maximum=max,Value=value,TickFrequency=step,SmallChange=step,IsSnapToTickEnabled=true,MinHeight=38,Height=38,Margin=new(0),Padding=new(0)};
        Grid.SetColumn(slider,1);row.Children.Add(slider);parent.Children.Add(row);
        void Update(){current.Text=percent?$"{slider.Value*100:0}%":$"{slider.Value:0}";}
        Update();slider.PropertyChanged+=(_,e)=>{if(e.Property==Slider.ValueProperty){Update();if(ready){RefreshValidation();RefreshMaterialPreview();}}};
        return slider;
    }

    private void RefreshMaterialPreview()
    {
        if(!ready||working)return;
        try {
            Sync();
            if(!File.Exists(draft.DiffusePath)){oldPreviewLabel.IsVisible=newPreviewLabel.IsVisible=false;materialImage.Source=null;materialBitmap?.Dispose();materialBitmap=null;materialError.Text="Choose a diffuse texture to preview the material.";return;}
            nativePreview.ShowScene(library.NativePreview(draft));
            var png=materialRenderer.Render(draft);
            if(originalMaterialPreview==null){
                // Keep the generated baseline only for detecting appearance edits.
                // The catalogue image is the authored in-game reference, not a render
                // produced by our approximate material shader.
                string? reference=draft.Existing?.PreviewPath;
                if(!string.IsNullOrEmpty(reference)&&File.Exists(reference)) {
                    catalogueMaterialPreview=File.ReadAllBytes(reference);
                    using var referenceStream=new MemoryStream(SurfaceMaterialPreview.AdjustReference(catalogueMaterialPreview,png,png));
                    originalMaterialBitmap=new Bitmap(referenceStream);
                }else {
                    using var originalStream=new MemoryStream(png);
                    originalMaterialBitmap=new Bitmap(originalStream);
                }
                originalMaterialImage.Source=originalMaterialBitmap;
                originalMaterialPreview=png.ToArray();
            }
            oldPreviewLabel.IsVisible=newPreviewLabel.IsVisible=!png.SequenceEqual(originalMaterialPreview);
            if(draft.OriginalAppearance!=null)png=SurfaceLibrary.SavedPreview(draft);
            using var stream=new MemoryStream(png);var next=new Bitmap(stream);
            materialImage.Source=next;materialBitmap?.Dispose();materialBitmap=next;materialError.Text="";
        }catch(Exception ex){oldPreviewLabel.IsVisible=newPreviewLabel.IsVisible=false;materialImage.Source=null;materialBitmap?.Dispose();materialBitmap=null;materialError.Text="Preview unavailable: "+ex.Message;}
    }

    private Task<bool> ConfirmSurfaceUpdate()=>Confirm(this,"Save surface",
        "Saving this surface will also update all surfaces that use it, continue?","Cancel","Continue","saveAction","SurfaceUpdateRoads");

    private async Task SaveAsync()
    {
        if(working)return;
        Sync();string? problem=Problem();
        if(problem!=null){error.Text="The surface was not saved: "+problem;RefreshValidation();return;}
        working=true;editContent.IsEnabled=false;save.IsEnabled=false;cancel.IsEnabled=false;
        try {
            if(existing&&!await ConfirmSurfaceUpdate())return;
            save.Content="Saving...";
            await Task.Run(()=>library.Save(draft,true));
            working=false;closeAllowed=true;Close(true);
        }catch(Exception ex){error.Text="The surface could not be saved: "+ex.Message;}
        finally {
            working=false;editContent.IsEnabled=true;cancel.IsEnabled=true;save.Content=existing?"Save changes":"Save surface";
            if(!closeAllowed)RefreshValidation();
        }
    }

    private async Task Browse(TextBox target)
    {
        try
        {
            var files=await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions{
                Title="Choose a DDS texture",
                AllowMultiple=false,
                SuggestedStartLocation=await SuggestedFolder(),
                FileTypeFilter=[new FilePickerFileType("DirectDraw Surface"){Patterns=["*.dds"]}]
            });
            if(files.Count==0)return;
            string? path=files[0].TryGetLocalPath();
            if(string.IsNullOrWhiteSpace(path)){error.Text="The chosen file could not be read from disk.";return;}
            error.Text="";
            target.Text=path;
        }
        catch(Exception ex){error.Text="The texture could not be selected: "+ex.Message;}
    }

    private async Task<IStorageFolder?> SuggestedFolder()
    {
        try
        {
            string? start=draft.DiffusePath.Length>0?Path.GetDirectoryName(draft.DiffusePath):null;
            if(!string.IsNullOrEmpty(start)&&Directory.Exists(start))return await StorageProvider.TryGetFolderFromPathAsync(start);
        }
        catch(Exception){}
        return null;
    }

    private static PhaseChoice[] SafePhaseChoices(SurfaceLibrary library)
    {
        try{return library.PhaseOptions.Select(option=>new PhaseChoice(option.Token,option.Name,option.ShowChannel)).ToArray();}
        catch(Exception){return [];}
    }

    private static IReadOnlyList<SurfaceResource> SafeResources(SurfaceLibrary library)
    {
        try{return library.Resources;}
        catch(Exception){return [];}
    }

    private static string Requirements(SurfaceLibrary library)
    {
        try{return library.TextureRequirements;}
        catch(Exception){return "Textures are DDS files with a power-of-two width between 128 and 1024 pixels and a height of 2048 pixels.";}
    }

    private static (string Specular,string Bump) BlankDefaults(SurfaceLibrary library)
    {
        try{var probe=library.NewDraft();return (probe.SpecularPath??"",probe.BumpPath??"");}
        catch(Exception){return ("","");}
    }

    private static TextBox Box(string name,string value,string watermark)=>new(){Name=name,Text=value,Watermark=watermark,MinHeight=32,HorizontalAlignment=HorizontalAlignment.Stretch};

    private static TextBlock Hint(string name)=>new(){Name=name,FontSize=14,TextWrapping=TextWrapping.Wrap,IsVisible=false};

    private static StackPanel Labeled(string title,Control control)=>new(){Spacing=3,Children={new TextBlock{Text=title,FontSize=14},control}};

    private static Button ResetButton(string name,string label,Action action)
    {
        var button=new Button{Name=name,Content=label,FontSize=14,Classes={"editorAction","secondaryAction"}};
        button.Click+=(_,_)=>action();
        return button;
    }

    private static Button EditorButton(string name,string label,Action action,string? extra=null)
    {
        var button=new Button{Name=name,Content=label};
        button.Classes.Add("editorAction");
        if(extra!=null)button.Classes.Add(extra);
        button.Click+=(_,_)=>action();
        return button;
    }

    private static Button EditorAsyncButton(string name,string label,Func<Task> action)
    {
        var button=new Button{Name=name,Content=label,Classes={"editorAction","secondaryAction"}};
        button.Click+=async(_,_)=>await action();
        return button;
    }

    private Control TextureBlock(string title,string description,TextBox path,string browseName,Func<Task> browse,Button? reset,TextBlock hint,Image? preview)
    {
        var panel=new StackPanel{Spacing=4};
        panel.Children.Add(new TextBlock{Text=title,FontSize=14,FontWeight=FontWeight.SemiBold});
        var row=new Grid{ColumnDefinitions=new("*,Auto,Auto"),ColumnSpacing=6};
        var filename=new TextBlock{VerticalAlignment=VerticalAlignment.Center,TextTrimming=TextTrimming.CharacterEllipsis,FontSize=14};
        var browseButton=EditorAsyncButton(browseName,"Choose texture",browse);browseButton.Padding=new(9,5);browseButton.FontSize=14;
        void Update(){filename.Text=string.IsNullOrEmpty(path.Text)?"No texture selected":Path.GetFileName(path.Text);browseButton.Content=string.IsNullOrEmpty(path.Text)?"Choose texture":"Change texture";}
        Update();path.TextChanged+=(_,_)=>Update();row.Children.Add(filename);Grid.SetColumn(browseButton,1);row.Children.Add(browseButton);panel.Children.Add(row);
        if(reset!=null){reset.Content=ReferenceEquals(path,blueprint)?"None":"Use blank";reset.Padding=new(8,3);reset.HorizontalAlignment=HorizontalAlignment.Right;Grid.SetColumn(reset,2);row.Children.Add(reset);}
        panel.Children.Add(hint);return panel;
    }
}
