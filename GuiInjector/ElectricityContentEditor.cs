using WorldOverhaul.BuildingEditor.Ui;
using WorldOverhaul.BuildingEditor.Formats.Convert;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using System.Numerics;
using System.Text.Json;
using System.Text.Json.Nodes;
namespace WorldOverhaul.Injector;
internal sealed class ElectricityContentEditor : UserControl, IDisposable
{
    private readonly ElectricityContentLibrary library;
    private readonly ElectricityContentDraft draft;
    private readonly List<ModelImportFiles> modelImports=new();
    private readonly string runtime;
    internal readonly RoadAssetModelViewer Viewer=new(pointControlsInViewer:false);
    private readonly CatalogueModelMaterialControls materialControls;
    private readonly StackPanel pointRows=new(){Spacing=5};
    private readonly StackPanel recipe=new(){Spacing=5};
    private readonly Dictionary<JsonObject,CatalogueRecipeEditor> recipeEditors=new();
    private readonly CatalogueNotificationArea notifications=new();
    private readonly TextBlock modelFile=Filename(),materialFile=Filename(),wireFile=Filename(),previewFile=Filename();
    private readonly Button generatePreview;
    private readonly Button save;
    private readonly CatalogueCompletion completion=new();
    private string? modelIssue,materialIssue,wireIssue;
    private readonly ComboBox role=new(){Name="ElectricityModelRole",HorizontalAlignment=HorizontalAlignment.Stretch};
    private readonly ComboBox variant=new(){Name="ElectricityVariant",HorizontalAlignment=HorizontalAlignment.Stretch};
    private readonly List<string?> variantIds=[null];
    private readonly Image preview=new(){MaxHeight=80,MaxWidth=120,Stretch=Stretch.Uniform,HorizontalAlignment=HorizontalAlignment.Left};
    private Avalonia.Media.Imaging.Bitmap? previewBitmap;
    private readonly string baseline;
    private bool disposed,busy;
    private int selected=-1;
    internal bool IsDirty=>baseline!=Signature();
    internal bool IsSaving=>busy;
    private string Signature()=>JsonSerializer.Serialize(new{draft.Name,points=draft.Attachments,reference=draft.WireReference,data=draft.Data.ToJsonString(),preview=draft.PendingPreview==null?null:Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(draft.PendingPreview))},new JsonSerializerOptions{IncludeFields=true});
    private static TextBlock Label(string text)=>new(){Text=text,TextWrapping=TextWrapping.Wrap};
    private static TextBlock Filename()=>new(){Text="Not selected",TextTrimming=TextTrimming.CharacterEllipsis,VerticalAlignment=VerticalAlignment.Center};
    private static void ShowFilename(TextBlock label,string? path)
    {
        label.Text=string.IsNullOrWhiteSpace(path)?"Not selected":Path.GetFileName(path);
        ToolTip.SetTip(label,string.IsNullOrWhiteSpace(path)?null:path);
    }
    private static Button Button(string text,Action action,string name,string? role=null){var b=new Button{Content=text,Name=name,Classes={"editorAction"},Padding=new(10,6)};if(role!=null)b.Classes.Add(role);b.Click+=(_,_)=>action();return b;}
    internal ElectricityContentEditor(ElectricityContentLibrary library,ElectricityContentDraft draft,string runtime,Action saved,Action cancelled,Func<Task<bool>> confirm)
    {
        this.library=library;this.draft=draft;this.runtime=runtime;
        var details=new StackPanel{Spacing=8};
        var settings=new StackPanel{Spacing=6};
        materialControls=new CatalogueModelMaterialControls(CurrentMaterial,RefreshModel);
        save=Button("Save changes",()=>{},"SaveElectricityContent","saveAction");
        var name=new TextBox{Name="ElectricityContentName",Text=draft.Name};
        name.TextChanged+=(_,_)=>{draft.Name=name.Text??"";RefreshCompletion();};
        details.Children.Add(CatalogueEditorFields.Pair(CatalogueEditorFields.Field("Name",Required("Name",name,draft.NameIssue)),
            CatalogueEditorFields.SourceField("ElectricityContentSource",CatalogueIdentity.Source(draft.Data))));
        var description=new TextBox{Name="ElectricityContentdescription",Text=draft.Data["description"]?.GetValue<string>()??""};
        description.TextChanged+=(_,_)=>draft.Data["description"]=description.Text??"";
        details.Children.Add(CatalogueEditorFields.Field("Description",description));
        details.Children.Add(CatalogueEditorFields.Field("Category",Label(DefinitionDraft.Label(draft.Entry.Category))));
        if(draft.IsNew)details.Children.Add(Label("Saving creates an independent catalogue entry."));
        var dimensions=new WrapPanel{Orientation=Orientation.Horizontal};
        foreach(var (key,label) in new[]{("diameter_m","Cable diameter (m)"),("model_extent_factor","Model extent factor")}){
            if(key=="diameter_m"&&draft.Entry.Category!="underground")continue;
            if(key=="model_extent_factor"&&draft.Entry.Category!="overhead"&&!draft.Data.ContainsKey(key))continue;
            var input=new NumericUpDown{Name="Electricity_"+key,Value=draft.Data[key] is JsonValue v?(decimal)v.GetValue<double>():null,Minimum=.000001m,Maximum=10000,Increment=.01m,Width=150};
            input.ValueChanged+=(_,_)=>{if(input.Value is decimal value)draft.Data[key]=(double)value;else draft.Data.Remove(key);RefreshCompletion();};
            var field=CatalogueEditorFields.Field(label,Required(label,input,()=>draft.DimensionIssue(key)));
            field.Margin=new(0,0,8,2);dimensions.Children.Add(field);
        }
        settings.Children.Add(dimensions);
        var assets=new StackPanel{Spacing=8};
        role.ItemsSource=draft.Roles.ToArray();role.SelectedIndex=0;
        role.SelectionChanged+=(_,_)=>{RefreshModel();materialControls.RefreshSelection();};
        var variantNames=new List<string>{"Default"};
        if(draft.Data["variants"] is JsonArray variants)foreach(var item in variants.OfType<JsonObject>()){variantIds.Add(item["id"]?.GetValue<string>());variantNames.Add(item["name"]?.GetValue<string>()??item["id"]?.GetValue<string>()??"Variant");}
        variant.ItemsSource=variantNames;variant.SelectedIndex=0;variant.SelectionChanged+=(_,_)=>{RefreshModel();materialControls.RefreshSelection();RefreshRecipe();};
        var modelPart=CatalogueEditorFields.Field("Model part",role);
        assets.Children.Add(variantIds.Count>1?CatalogueEditorFields.Pair(modelPart,CatalogueEditorFields.Field("Appearance",variant)):modelPart);
        var files=CatalogueAppearanceTable.Assets();
        var modelButton=CatalogueAppearanceTable.ActionButton("ChangeElectricityModel","Choose model",()=>_ = Import(false));
        var changeMaterial=CatalogueAppearanceTable.ActionButton("ChangeElectricityMaterial","Choose material",()=>_ = Import(true));
        files.AddRow(Required("Model",CatalogueAppearanceTable.AssetLabel("Model"),()=>modelIssue),modelFile,modelButton);
        files.AddRow(Required("Material",CatalogueAppearanceTable.AssetLabel("Material"),()=>materialIssue),materialFile,changeMaterial);
        if(draft.Data["materials"]?["wires"]!=null){
            var wireButton=CatalogueAppearanceTable.ActionButton("ChangeWireMaterial","Choose material",()=>_ = Import(true,"wires"));
            files.AddRow(Required("Wire material",CatalogueAppearanceTable.AssetLabel("Wire material"),()=>wireIssue),wireFile,wireButton);
        }
        assets.Children.Add(files);
        if(File.Exists(draft.Entry.PreviewPath)){
            ShowFilename(previewFile,draft.Entry.PreviewPath);
            try{previewBitmap=new Avalonia.Media.Imaging.Bitmap(draft.Entry.PreviewPath);preview.Source=previewBitmap;}
            catch(Exception e)when(e is IOException or ArgumentException){notifications.Error("Could not display the preview image. "+e.Message);}
        }
        generatePreview=CatalogueAppearanceTable.GeneratePreview("GenerateElectricityPreview",Capture);
        files.AddRow(CatalogueAppearanceTable.AssetLabel("Front preview"),
            new StackPanel{Spacing=4,Children={previewFile,preview}},generatePreview);
        bool overhead=draft.Entry.Category=="overhead";
        Viewer.UseWireAttachments();Viewer.AllowLampEditing=overhead;
        Viewer.LampAdded+=(p,_)=>{draft.AddPoint(p);RefreshPoints(draft.Attachments.Count-1);};
        Viewer.LampRemoved+=i=>{draft.RemovePoint(i);RefreshPoints();};
        Viewer.LampPositionChanged+=(i,p)=>{draft.SetPoint(i,p);RefreshPointRows();};
        Viewer.PointSelected+=i=>{selected=i;};
        if(overhead){
            settings.Children.Add(Label("Select a point to move it. X and Z move it horizontally. Y sets its height."));
            settings.Children.Add(Viewer.PointControls);
            settings.Children.Add(pointRows);
            if(draft.WireReference is Vector3 reference){
                var referenceRow=new Grid{ColumnDefinitions=new("*,*,*"),ColumnSpacing=6};
                foreach(var (label,value,index) in new[]{("X",reference.X,0),("Height / Y",reference.Y,1),("Z",reference.Z,2)}){
                    var input=new NumericUpDown{Name="WireReference"+index,Value=(decimal)value,Minimum=-1000,Maximum=1000,Increment=.1m,HorizontalAlignment=HorizontalAlignment.Stretch};
                    input.ValueChanged+=(_,_)=>{if(input.Value is not decimal number)return;var r=draft.WireReference??Vector3.Zero;if(index==0)r.X=(float)number;else if(index==1)r.Y=(float)number;else r.Z=(float)number;draft.WireReference=r;};
                    var field=CatalogueEditorFields.Field(label,input);Grid.SetColumn(field,index);referenceRow.Children.Add(field);
                }
                settings.Children.Add(CatalogueEditorFields.Advanced("Wire reference (model coordinates)",referenceRow));
            }
        }
        details.Children.Add(Required("Construction",recipe,()=>Issue(draft.ValidateRecipes)));
        save.Click+=async(_,_)=>{
            if(busy||disposed)return;
            RefreshCompletion();
            if(!save.IsEnabled)return;
            busy=true;IsEnabled=false;
            try{
                if((draft.RequiresSharedSaveConfirmation&&!await confirm())||disposed)return;
                library.Save(draft);notifications.Success("Catalogue entry saved.");saved();
            }catch(Exception e){notifications.Error(e.Message);}finally{busy=false;if(!disposed)IsEnabled=true;}
        };
        var cancel=Button("Cancel",cancelled,"CancelElectricityContent","secondaryAction");
        string title=(draft.IsNew?"Create ":"Edit ")+(overhead?"overhead pylon":"underground cable");
        Content=new CatalogueEditorLayout(title,save,cancel,assets,Viewer,details,materialControls,settings,status:notifications);
        RefreshAssets();RefreshPoints();RefreshRecipe();baseline=Signature();
    }
    private Control Required(string label,Control content,Func<string?> issue) =>
        draft.IsNew ? completion.Field(label,content,issue) : content;
    private static string? Issue(Action validate)
    {
        try { validate(); return null; }
        catch(Exception ex) when(ex is IOException or InvalidDataException or InvalidOperationException or ArgumentException or FormatException or UnauthorizedAccessException) { return ex.Message; }
    }
    private void RefreshCompletion()
    {
        if(!draft.IsNew||disposed)return;
        completion.Refresh();
        notifications.SetValidationWarning(completion.FirstIssue);
        save.IsEnabled=!completion.HasIssues;
        ToolTip.SetTip(save,save.IsEnabled?null:"Complete the marked fields on Appearance and Details.");
    }
    // Validate imported files once per asset change, never on a name or recipe keystroke.
    internal void RefreshAssets()
    {
        if(draft.IsNew){
            modelIssue=Issue(draft.ValidateModels);
            materialIssue=Issue(()=>draft.ValidateMaterials(false));
            wireIssue=Issue(()=>draft.ValidateMaterials(true));
        }
        RefreshModel();materialControls.RefreshSelection();RefreshCompletion();
    }
    private CatalogueMaterialSelection? CurrentMaterial()
    {
        if(role.SelectedItem is not string part)return null;
        var appearance=variantIds.ElementAtOrDefault(variant.SelectedIndex);
        var owner=draft.Owner(appearance);
        if(string.IsNullOrWhiteSpace(owner["materials"]?[part]?["material"]?.GetValue<string>()))return null;
        return new(owner,part,draft.MaterialPath(part,appearance),draft.MaterialText(part,appearance));
    }
    private void RefreshRecipe()
    {
        string priceYear=recipe.Children.OfType<CatalogueRecipeEditor>().FirstOrDefault()?.PriceEra??"mid";
        recipe.Children.Clear();
        var appearance=draft.Owner(variantIds.ElementAtOrDefault(variant.SelectedIndex));
        if(!recipeEditors.TryGetValue(appearance,out var editor)){
            editor=new CatalogueRecipeEditor(appearance,"Construction · selected appearance",Directory.GetParent(runtime)!.FullName,priceYear,priceSelectorName:"ElectricityCostEra");
            if(draft.IsNew)editor.Changed+=RefreshCompletion;
            recipeEditors.Add(appearance,editor);
        }
        editor.PriceEra=priceYear;editor.RefreshTotals();recipe.Children.Add(editor);
    }
    private void RefreshModel()
    {
        if(disposed||role.SelectedItem is not string part)return;
        try{
            string? appearance=variantIds.ElementAtOrDefault(variant.SelectedIndex);
            var materials=draft.Owner(appearance)["materials"];
            ShowFilename(modelFile,draft.Data["models"]?[part]?.GetValue<string>());
            ShowFilename(materialFile,materials?[part]?["material"]?.GetValue<string>());
            ShowFilename(wireFile,materials?["wires"]?["material"]?.GetValue<string>());
            if(draft.IsBlank&&(string.IsNullOrWhiteSpace(draft.Data["models"]?[part]?.GetValue<string>())
                ||string.IsNullOrWhiteSpace(draft.Owner(appearance)["materials"]?[part]?["material"]?.GetValue<string>()))) {
                Viewer.IsVisible=generatePreview.IsEnabled=false;notifications.SetPreviewError(null);return;
            }
            string model=draft.Asset(part),material=draft.MaterialPath(part,appearance);
            string media=Path.Combine(Directory.GetParent(runtime)!.FullName,"media_soviet");
            string text=draft.MaterialText(part,appearance);
            var adjustments=CatalogueMaterialTuning.Records(draft.Owner(appearance),part);
            Viewer.LoadModel(model,material,media,CatalogueMaterialBlocks.ApplyColours(text,adjustments),
                CatalogueMaterialTuning.NormalMaps(adjustments,text,material,draft.Entry.Folder,media));
            Viewer.IsVisible=generatePreview.IsEnabled=Viewer.HasModel;
            notifications.SetPreviewError(Viewer.Error);
        }catch(Exception e){Viewer.IsVisible=generatePreview.IsEnabled=false;notifications.SetPreviewError(e.Message);}
    }
    private void RefreshPoints(int index=-1)
    {
        selected=index;Viewer.SetAttachmentPoints(draft.Attachments,index);RefreshPointRows();
    }
    private void RefreshPointRows()
    {
        pointRows.Children.Clear();
        if(draft.Entry.Category!="overhead")return;
        static TextBlock Coordinate(float value)=>new(){Text=value.ToString("0.###"),HorizontalAlignment=HorizontalAlignment.Right,VerticalAlignment=VerticalAlignment.Center};
        var table=new CatalogueAppearanceTable("Wire attachments","Auto,*,*,*,Auto","Point","X (m)","Y (m)","Z (m)","Actions");
        for(int i=0;i<draft.Attachments.Count;i++){
            int index=i;var p=draft.Attachments[i];
            var select=Button((i+1).ToString(),()=>Viewer.SelectLamp(index),"SelectWirePoint"+i,"catalogueEditAction");
            Avalonia.Automation.AutomationProperties.SetName(select,"Select wire point "+(i+1));
            var up=Button("↑",()=>{draft.MovePoint(index,index-1);RefreshPoints(index-1);},"MoveWirePointUp"+i,"secondaryAction");up.IsEnabled=i>0;
            var down=Button("↓",()=>{draft.MovePoint(index,index+1);RefreshPoints(index+1);},"MoveWirePointDown"+i,"secondaryAction");down.IsEnabled=i<draft.Attachments.Count-1;
            Avalonia.Automation.AutomationProperties.SetName(up,"Move wire point "+(i+1)+" up");
            Avalonia.Automation.AutomationProperties.SetName(down,"Move wire point "+(i+1)+" down");
            var remove=ConstructionCostPresentation.Button("Remove wire point "+(i+1),"RemoveWirePoint"+i,"resource");
            remove.Click+=(_,_)=>{draft.RemovePoint(index);RefreshPoints();};
            var actions=new StackPanel{Spacing=3,Orientation=Orientation.Horizontal,Children={up,down,remove}};
            table.AddRow(select,Coordinate(p.X),Coordinate(p.Y),Coordinate(p.Z),actions);
        }
        pointRows.Children.Add(table);
    }
    private async Task Import(bool material,string? fixedRole=null)
    {
        var top=TopLevel.GetTopLevel(this);if(top==null||busy||disposed)return;
        try{
            string part=fixedRole??role.SelectedItem as string??throw new IOException("Choose a model part.");
            string? appearance=variantIds.ElementAtOrDefault(variant.SelectedIndex);
            if(!material){
                if(top is not Window owner)return;
                var imported=await ModelImportDialog.PickAsync(owner,allowAnimations:false);if(imported==null)return;
                if(disposed){imported.Dispose();return;}modelImports.Add(imported);
                if(imported.MaterialPath is string generatedMaterial)library.ImportMaterial(draft,part,generatedMaterial,appearance);
                library.ImportModel(draft,part,imported.ModelPath);RefreshAssets();notifications.Success("Model imported.");return;
            }
            var picked=await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions{
                Title="Choose material",AllowMultiple=false,
                FileTypeFilter=[new FilePickerFileType("Material"){Patterns=["*.mtl"]}]
            });
            if(disposed||picked.Count==0)return;
            string path=picked[0].TryGetLocalPath()??throw new IOException("Choose a local file.");
            library.ImportMaterial(draft,part,path,appearance);
            RefreshAssets();notifications.Success(Path.GetFileName(path)+" imported.");
        }catch(Exception e){notifications.Error(e.Message);}
    }
    private void Capture()
    {
        materialControls.FlushPending();
        if(!Viewer.HasModel){notifications.Warning("Load a valid model before generating its preview.");return;}
        Viewer.CapturePreview(bytes=>Avalonia.Threading.Dispatcher.UIThread.Post(()=>{
            if(disposed)return;
            if(bytes==null){
                if(Viewer.Error is {} problem)notifications.Error(problem);
                else notifications.Warning("Wait until the model is visible, then generate its preview.");
                return;
            }
            try{
                using var stream=new MemoryStream(bytes,false);
                var captured=new Avalonia.Media.Imaging.Bitmap(stream);
                preview.Source=captured;previewBitmap?.Dispose();previewBitmap=captured;draft.PendingPreview=bytes;
                previewFile.Text="Generated preview";ToolTip.SetTip(previewFile,null);
                notifications.Success("Preview captured. Save to keep it.");
            }catch(Exception e){notifications.Error(e.Message);}
        }));
    }
    public void Dispose(){if(disposed)return;disposed=true;foreach(var editor in recipeEditors.Values)editor.Dispose();materialControls.Dispose();Viewer.Dispose();foreach(var import in modelImports)import.Dispose();modelImports.Clear();previewBitmap?.Dispose();}
}
