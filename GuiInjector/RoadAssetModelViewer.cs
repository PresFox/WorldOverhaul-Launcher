using System.Globalization;
using System.Numerics;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using WorldOverhaul.BuildingEditor.Formats;
using WorldOverhaul.BuildingEditor.Sources;
using WorldOverhaul.BuildingEditor.Viewport;
using WorldOverhaul.BuildingEditor.Viewport.NativeViewer;

namespace WorldOverhaul.Injector;

/// <summary>Read-only asset geometry; offsets remain owned by the content editor's draft.</summary>
internal sealed class RoadAssetModelViewer : UserControl, IDisposable
{
    readonly BuildingViewportHost host = new();
    readonly NativeViewerLighting initialLighting;
    internal bool ShowModelAxes { get; init; }
    NativeAssetPreview? native;
    NativeAssetModel? nativeModel;
    string? nativeMediaRoot;
    bool nativeFrameRequested;
    int previewSections = 1;
    float previewSpacing;
    internal float ModelLength => scene?.Bounds.Extent.Z ?? 0;
    internal Vector3? ModelSize => scene?.Bounds.Extent;
    internal long TriangleCount => scene?.Meshes.Sum(mesh=>(long)mesh.Indices.Length/3)??0;
    Vector3 lightModelShift;
    float lightOriginHeight;
    internal void SetLightModelPosition(Vector3 meshShift,float height)
    {
        lightModelShift=meshShift;
        VerticalOffset=height;
        lightOriginHeight=height;
        if(nativeModel!=null)nativeModel=nativeModel with { Position=new(meshShift.X,LightPreviewGeometry.GroundY+height+meshShift.Y,meshShift.Z) };
        foreach(var window in windows.ToArray())window.Viewer.SetLightModelPosition(meshShift,height);
    }
    internal void ClearModel()
    {
        scene=null;
        nativeModel=null;
        native?.ShowScene(new([]));
        ApplyScene();
    }
    internal void SetPreviewRun(int sections, float spacing)
    {
        if (previewSections == sections && previewSpacing == spacing) return;
        previewSections = sections;
        previewSpacing = spacing;
        nativeFrameRequested = true;
        RefreshNative();
    }

    internal IReadOnlyList<NativeAssetModel> PreviewModels()
    {
        if (nativeModel == null) return [];
        if (previewSections == 1 || previewSpacing <= 0) return [nativeModel];
        int half = previewSections / 2;
        return Enumerable.Range(-half, previewSections).Select(i => i == 0 ? nativeModel : nativeModel with {
            Id = "repeat-" + i, Position = nativeModel.Position with { Z = nativeModel.Position.Z + i * previewSpacing }
        }).ToArray();
    }
    TextBlock? inputHelp;
    NativeViewerColor[] lampColors = [];
    float[] lampStrengths = [];
    internal NativeViewerModelShaderProfile Shader { get; set; } = NativeViewerModelShaderProfile.Infrastructure;
    internal int MeshPart { get; set; } = -1;
    internal NativeViewerVector? AxisScale { get; set; }
    internal float VerticalOffset { get; set; }
    readonly TextBlock status = new() { TextWrapping = TextWrapping.Wrap, FontSize = 13, Foreground = Brushes.Black };
    readonly List<(Window Window, RoadAssetModelViewer Viewer)> windows = [];
    Vector3[] lamps = [];
    float[] lampRadii = [];
    int selectedLamp = -1;
    internal int SelectedLampIndex => selectedLamp;
    internal Vector3 ModelCenter => scene?.Bounds.Center ?? Vector3.Zero;
    readonly Grid radiusControls=new(){ColumnDefinitions=new("Auto,*,*,*,*,Auto"),ColumnSpacing=5,IsVisible=false};
    readonly NumericUpDown posX=PositionControl("SelectedLampX"),posY=PositionControl("SelectedLampY"),height=PositionControl("SelectedLampHeight");
    readonly Button addLamp=new(){Name="AddViewerLamp",Content="+ Add lamp",HorizontalAlignment=HorizontalAlignment.Right,IsEnabled=false};
    readonly Button removeLamp=new(){Name="RemoveViewerLamp",Content="×",VerticalAlignment=VerticalAlignment.Bottom,Padding=new(8,6)};
    readonly TextBlock depthLabel=new(){Text="Y (m)",FontSize=12},heightLabel=new(){Text="Height (m)",FontSize=12};
    readonly bool pointControlsInViewer;
    internal Grid PointControls { get; } = new();
    internal event Action<int,Vector3>? LampPositionChanged;
    internal event Action<Vector3,float>? LampAdded;
    internal event Action<int>? LampRemoved;
    internal bool AllowLampEditing {set=>radiusControls.IsEnabled=addLamp.IsVisible=value;}
    static NumericUpDown PositionControl(string name)=>new(){Name=name,Minimum=-1000,Maximum=1000,Increment=.1m,FormatString="0.##",MinWidth=75,HorizontalAlignment=HorizontalAlignment.Stretch};
    readonly TextBlock radiusLabel=new(){VerticalAlignment=VerticalAlignment.Center};
    readonly NumericUpDown radiusControl=new(){Name="SelectedLampRadius",Minimum=.01m,Maximum=1000m,Increment=.1m,FormatString="0.##",MinWidth=75,HorizontalAlignment=HorizontalAlignment.Stretch};
    bool attachmentMode;
    Control? radiusField;
    internal event Action<int>? PointSelected;
    internal void UseWireAttachments()
    {
        attachmentMode=true;addLamp.Content="+ Add attachment";
        ToolTip.SetTip(removeLamp,"Remove selected attachment");
        AutomationProperties.SetName(removeLamp,"Remove selected attachment");
        if(radiusField!=null)radiusField.IsVisible=false;
        depthLabel.Text="Z (m)";heightLabel.Text="Height / Y (m)";
        radiusControls.ColumnDefinitions=new(pointControlsInViewer?"Auto,*,*,*,0,Auto":"*,*,*");
        UpdateOverlay();
    }
    internal void SetAttachmentPoints(IEnumerable<Vector3> points,int selectedIndex=-1)
    {
        var values=points.ToArray();SetLampOffsets(values);SetLampRadii(values.Select(_=>0f));
        if(selectedIndex>=0)SelectLamp(selectedIndex);
    }
    bool updatingRadius;
    internal event Action<int,float>? LampRadiusChanged;
    internal void DeselectLamp()
    {
        if(selectedLamp<0)return;
        selectedLamp=-1;radiusControls.IsVisible=false;UpdateOverlay();PointSelected?.Invoke(-1);
    }
    internal void SelectLamp(int index)
    {
        if(index<0||index>=lamps.Length||index>=lampRadii.Length)return;
        selectedLamp=index;updatingRadius=true;
        radiusLabel.Text=$"{(attachmentMode?"Point":"Lamp")} {index+1}:";radiusControl.Value=(decimal)lampRadii[index];
        posX.Value=(decimal)lamps[index].X;posY.Value=(decimal)lamps[index].Z;height.Value=(decimal)lamps[index].Y;
        radiusControls.IsVisible=true;updatingRadius=false;UpdateOverlay();PointSelected?.Invoke(index);
    }
    BuildingScene? scene;
    bool disposed;
    internal string? Error { get; private set; }
    internal bool HasModel => scene != null;
    internal BuildingViewportHost Host => host;

    internal RoadAssetModelViewer(bool pointControlsInViewer=true, NativeViewerLighting initialLighting=NativeViewerLighting.Day)
    {
        this.pointControlsInViewer=pointControlsInViewer;
        this.initialLighting=initialLighting;
        host.MinHeight=pointControlsInViewer?250:0;
        PointControls.Children.Add(radiusControls);
        addLamp.Classes.Add("editorAction");
        addLamp.Classes.Add("saveAction");
        removeLamp.Classes.Add("editorAction");removeLamp.Classes.Add("dangerAction");
        ToolTip.SetTip(removeLamp,"Remove selected lamp");
        AutomationProperties.SetName(removeLamp,"Remove selected lamp");
        Control Field(TextBlock label,NumericUpDown input)=>pointControlsInViewer
            ?new StackPanel{Spacing=3,Children={label,input}}
            :CatalogueEditorFields.Field(label,input);
        var fields=new[]{Field(new(){Text="X (m)",FontSize=12},posX),Field(depthLabel,posY),Field(heightLabel,height),Field(new(){Text="Radius (m)",FontSize=12},radiusControl)};
        radiusField=fields[3];
        if(pointControlsInViewer){
            PointControls.MinHeight=62;PointControls.ColumnDefinitions=new("*,Auto");PointControls.ColumnSpacing=8;
            radiusControls.Children.Add(radiusLabel);
            Grid.SetColumn(removeLamp,5);radiusControls.Children.Add(removeLamp);
            Grid.SetColumn(addLamp,1);
        }else{
            // The marker actions share a header, leaving the full settings column for the coordinates.
            PointControls[!IsVisibleProperty]=this[!IsVisibleProperty];
            radiusControls.RowDefinitions=new("Auto,Auto");radiusControls.RowSpacing=4;
            radiusControls.ColumnDefinitions=new("*,*,*,*");
            foreach(var input in new[]{posX,posY,height,radiusControl})input.ShowButtonSpinner=false;
            var selection=new StackPanel{Orientation=Orientation.Horizontal,Spacing=6,HorizontalAlignment=HorizontalAlignment.Left,Children={radiusLabel,removeLamp}};
            Grid.SetColumnSpan(selection,3);radiusControls.Children.Add(selection);
            addLamp.VerticalAlignment=VerticalAlignment.Top;
        }
        for(int i=0;i<fields.Length;i++){
            Grid.SetColumn(fields[i],pointControlsInViewer?i+1:i);
            if(!pointControlsInViewer)Grid.SetRow(fields[i],1);
            radiusControls.Children.Add(fields[i]);
        }
        PointControls.Children.Add(addLamp);
        removeLamp.Click+=(_,_)=>{
            if(selectedLamp<0)return;int index=selectedLamp;
            lamps=lamps.Where((_,i)=>i!=index).ToArray();lampRadii=lampRadii.Where((_,i)=>i!=index).ToArray();selectedLamp=-1;radiusControls.IsVisible=false;
            UpdateOverlay();LampRemoved?.Invoke(index);
        };
        addLamp.Click+=(_,_)=>{
            if(scene==null||lamps.Length>=64)return;
            var centre=scene.Bounds.Center;lamps=[..lamps,centre];lampRadii=[..lampRadii,attachmentMode?0:5];
            LampAdded?.Invoke(centre,attachmentMode?0:5);SelectLamp(lamps.Length-1);
        };
        foreach(var input in new[]{posX,posY,height})input.ValueChanged+=(_,_)=>{
            if(updatingRadius||selectedLamp<0||posX.Value==null||posY.Value==null||height.Value==null)return;
            var point=new Vector3((float)posX.Value.Value,(float)height.Value.Value,(float)posY.Value.Value);
            lamps[selectedLamp]=point;UpdateOverlay();LampPositionChanged?.Invoke(selectedLamp,point);
        };
        radiusControl.ValueChanged+=(_,_)=>{
            if(updatingRadius||selectedLamp<0||selectedLamp>=lampRadii.Length||radiusControl.Value is not decimal value)return;
            lampRadii[selectedLamp]=(float)value;UpdateOverlay();LampRadiusChanged?.Invoke(selectedLamp,(float)value);
        };
        var grid = new Grid { RowDefinitions = new("Auto,*,Auto,Auto"), RowSpacing = pointControlsInViewer?6:0 };
        if(pointControlsInViewer)grid.Children.Add(PointControls);
        Grid.SetRow(host, 1); grid.Children.Add(host);
        var dimensionCard=new Border{Child=status,Background=Brush.Parse("#EAF8F3E8"),Padding=new(8,4),CornerRadius=new(3),HorizontalAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Bottom,Margin=new(8),IsHitTestVisible=false};
        host.AddControls(dimensionCard);
        var help = new TextBlock { Text = "Right drag to orbit · Wheel to zoom · Middle drag to pan", FontSize = 14, FontWeight=FontWeight.SemiBold, Foreground = Brushes.Black, TextWrapping = TextWrapping.Wrap };
        inputHelp = help;
        Grid.SetRow(help,3);grid.Children.Add(help);
        Content = grid;
        host.Overlay.ShowLabels = true;host.Overlay.ShowMeshLabels=false;host.Overlay.InteractiveWorldLabels=true;host.Overlay.WorldLabelClicked+=index=>{if(index<lamps.Length)SelectLamp(index);else DeselectLamp();};
        host.Viewport.AddHandler(InputElement.PointerPressedEvent,(_,_)=>DeselectLamp(),RoutingStrategies.Tunnel);
        status.Text = "Choose an NMF model to preview.";
    }

    internal void LoadModel(string nmfPath, string? materialPath = null, string? mediaRoot = null, string? materialText = null,
        IReadOnlyDictionary<string, CatalogueNormalAdjustment>? normalMaps = null)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        try
        {
            scene = LoadScene(nmfPath, materialPath, mediaRoot, materialText);
            if (materialPath != null && mediaRoot != null) {
                if (native == null && Content is Grid grid) {
                    native = new NativeAssetPreview(Directory.GetParent(Path.GetFullPath(mediaRoot))!.FullName,
                        initialLighting:initialLighting);
                    native.Clicked += hit => {
                        if (hit.ObjectId is {} id && id.StartsWith("marker-", StringComparison.Ordinal) && int.TryParse(id[7..], out int index)) SelectLamp(index);
                        else DeselectLamp();
                    };
                    // Retain the managed render target beneath the native child for the
                    // independent authored-image export path. The child owns visible rendering.
                    Grid.SetRow(native, 1); grid.Children.Add(native);
                    if (inputHelp != null) inputHelp.Text = pointControlsInViewer
                        ? "Left drag to orbit · Wheel to zoom · Click a marker to select"
                        : "Drag to orbit · Scroll to zoom · Click a marker";
                }
                nativeMediaRoot = mediaRoot;
                nativeFrameRequested |= nativeModel?.Model != nmfPath || nativeModel?.MeshPart != MeshPart;
                nativeModel = new("asset", nmfPath, materialPath, materialText, new(lightModelShift.X, LightPreviewGeometry.GroundY + VerticalOffset + lightModelShift.Y, lightModelShift.Z),
                    Shader:Shader, MeshPart:MeshPart, AxisScale:AxisScale, NormalMaps:normalMaps);
            }
            Error = null;
            var size = scene.Bounds.Extent;
            status.Text = FormattableString.Invariant($"Width {size.X:0.###} m · Height {size.Y:0.###} m · Length {size.Z:0.###} m");
            var problems = scene.Materials.Where(m => m.Problem != null).Select(m => m.Problem).Distinct().ToArray();
            if (problems.Length > 0) status.Text += "\nSome textures could not be shown; model geometry is still available.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            ClearModel();
            Error = ex.Message;
            status.Text = "Model preview unavailable: " + ex.Message;
        }
        ApplyScene();
        foreach (var item in windows.ToArray()) item.Viewer.CopyFrom(this);
    }

    internal static BuildingScene LoadScene(string nmfPath, string? materialPath = null, string? mediaRoot = null, string? materialText = null)
    {
        var model = NmfReader.Read(nmfPath);
        if (model.Meshes.Count == 0 || model.Bounds.IsEmpty || !Finite(model.Bounds.Min) || !Finite(model.Bounds.Max))
            throw new InvalidDataException("The NMF contains no usable model geometry.");
        if (string.IsNullOrWhiteSpace(materialPath)) return BuildingScene.LoadModel(model, model.Bounds);
        var info = new FileInfo(materialPath);
        if (materialText == null && (!info.Exists || info.Length > 1024 * 1024)) throw new InvalidDataException("Choose an existing MTL file smaller than 1 MiB.");
        var materials = MtlMaterials.Parse(materialText ?? File.ReadAllText(materialPath));
        var textures = new List<TextureRef>();
        var folder = Path.GetDirectoryName(Path.GetFullPath(materialPath))!;
        foreach (var material in materials)
        {
            if (string.IsNullOrWhiteSpace(material.DiffuseTexture)) continue;
            try
            {
                string root = material.DiffuseRelativeToMtl ? folder : mediaRoot ?? throw new InvalidDataException("A game media directory is required for native texture paths.");
                string path = Configuration.Within(root, material.DiffuseTexture);
                var texture = new FileInfo(path);
                if (!texture.Exists || texture.Length > 64L * 1024 * 1024) throw new InvalidDataException("Texture missing or larger than 64 MiB.");
                textures.Add(new(material.Name, material.DiffuseTexture, path, null));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                textures.Add(new(material.Name, material.DiffuseTexture, null, ex.Message));
            }
        }
        var location = new BuildingLocation(BuildingSource.Wip, Path.GetFileName(nmfPath), "", folder, "", null, null, mediaRoot ?? folder, null, false, true, 0, null);
        var building = new LoadedBuilding(folder, "", [], "", RenderConfig.Empty, nmfPath, materialPath, model, materials, textures, location, false);
        return BuildingScene.Load(building);
    }

    internal void SetLampOffsets(IEnumerable<Vector3> offsets, int selectedIndex = -1)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        var values = offsets.Take(257).ToArray();
        if (values.Length > 256 || values.Any(p => !Finite(p))) throw new ArgumentException("Lamp offsets must be finite, with at most 256 lamps.", nameof(offsets));
        lamps = values; selectedLamp = selectedIndex;radiusControls.IsVisible=false;
        UpdateOverlay();
        foreach (var item in windows.ToArray()) item.Viewer.SetLampOffsets(values, selectedIndex);
    }

    internal void SetLampRadii(IEnumerable<float> radii)
    {
        var values=radii.Take(257).ToArray();
        if(values.Length>256||values.Any(r=>!float.IsFinite(r)||r<0))throw new ArgumentException("Lamp radii must be finite and nonnegative.");
        lampRadii=values;UpdateOverlay();
        foreach(var item in windows.ToArray())item.Viewer.SetLampRadii(values);
    }

    internal Window OpenWindow(Window owner, string title = "Model preview")
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (windows.Count > 0) { windows[0].Window.Activate(); return windows[0].Window; }
        var viewer = new RoadAssetModelViewer(initialLighting:initialLighting) { ShowModelAxes = ShowModelAxes };
        viewer.CopyFrom(this);
        var window = new Window { Title = title, Width = 760, Height = 640, MinWidth = 460, MinHeight = 400, Content = viewer, Padding = new Thickness(12), Background = Brush.Parse("#EEE8D8"), WindowStartupLocation = WindowStartupLocation.CenterOwner };
        windows.Add((window, viewer));
        window.Closed += (_, _) => { windows.RemoveAll(v => v.Window == window); viewer.Dispose(); };
        window.Show(owner);
        return window;
    }

    // Catalogue photos come from the C3D child. Calibrated transparent plan images use
    // the authored top-view path with its existing scale and crop contract.
    internal void CapturePreview(Action<byte[]?> completed, bool topPreview=false)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (!topPreview) {
            _ = CaptureNativeAsync();
            return;
        }
        async Task CaptureNativeAsync()
        {
            byte[]? png = null;
            try {
                if (native != null && scene != null) png = await native.CaptureModelPreviewAsync();
            } catch (Exception ex) when (ex is IOException or InvalidOperationException or OperationCanceledException or TimeoutException) {
                Error = ex.Message;
            }
            completed(disposed ? null : png);
        }
        host.Viewport.RequestScreenshot(bitmap =>
        {
            using (bitmap)
            {
                if (bitmap == null) { completed(null); return; }
                using var bytes = new MemoryStream(); bitmap.Save(bytes);
                using var image=SkiaSharp.SKBitmap.Decode(bytes.ToArray());
                int left=image.Width,top=image.Height,right=-1,bottom=-1;
                for(int y=0;y<image.Height;y++)for(int x=0;x<image.Width;x++)if(image.GetPixel(x,y).Alpha>0){left=Math.Min(left,x);right=Math.Max(right,x);top=Math.Min(top,y);bottom=Math.Max(bottom,y);}
                if(right<left){completed(null);return;}
                using var cropped=new SkiaSharp.SKBitmap();
                image.ExtractSubset(cropped,new SkiaSharp.SKRectI(left,top,right+1,bottom+1));
                using var encoded=cropped.Encode(SkiaSharp.SKEncodedImageFormat.Png,100);completed(encoded.ToArray());
            }
        }, frontPreview:true, topPreview:topPreview);
    }

    void CopyFrom(RoadAssetModelViewer source)
    {
        scene = source.scene; Error = source.Error; status.Text = source.status.Text;
        lamps = source.lamps.ToArray(); lampRadii=source.lampRadii.ToArray(); selectedLamp = source.selectedLamp;
        lampColors=source.lampColors.ToArray();lampStrengths=source.lampStrengths.ToArray();
        Shader=source.Shader;MeshPart=source.MeshPart;AxisScale=source.AxisScale;VerticalOffset=source.VerticalOffset;lightModelShift=source.lightModelShift;lightOriginHeight=source.lightOriginHeight;
        previewSections=source.previewSections;previewSpacing=source.previewSpacing;
        if(source.nativeModel is {} model) LoadModel(model.Model,model.Material,source.nativeMediaRoot,model.MaterialText,model.NormalMaps);
        else ApplyScene();
    }
    void ApplyScene() { addLamp.IsEnabled=scene!=null; host.Viewport.Scene = scene; UpdateOverlay(); Fit(); }
    void Fit()
    {
        if (scene == null) return;
        var bounds = scene.Bounds;
        for(int i=0;i<lamps.Length;i++){
            var lamp=lamps[i];bounds=bounds.Union(new Bounds3(lamp,lamp));
            if(i<lampRadii.Length){var centre=new Vector3(lamp.X,0,lamp.Z);var extent=new Vector3(lampRadii[i],0,lampRadii[i]);bounds=bounds.Union(new Bounds3(centre-extent,centre+extent));}
        }
        host.Viewport.Camera.Fit(bounds.Expand(.15f));
        host.Viewport.Overlay = host.Viewport.Overlay;
    }
    void UpdateOverlay()
    {
        RefreshNative();
        float axis = scene == null ? 1 : Math.Clamp(scene.Bounds.Radius * .5f, 1, 8);
        host.Viewport.Overlay = BuildOverlay(lamps, selectedLamp, axis, lampRadii, ShowModelAxes);
        var labels = new List<(Vector3 World, string Text, bool Endpoint)>();
        labels.AddRange(lamps.Select((p, i) => (p, (attachmentMode?"Point ":"Lamp ") + (i + 1).ToString(CultureInfo.InvariantCulture), false)));
        labels.Add((Vector3.UnitX*axis,"X →",false));
        labels.Add((Vector3.UnitZ*axis,attachmentMode||ShowModelAxes?"Z ↓":"Y ↓",false));
        if (ShowModelAxes) labels.Add((Vector3.UnitY * axis, "Y ↑", false));
        host.Overlay.SelectedWorldLabel=selectedLamp;
        host.Overlay.SetWorldLabels(labels);
        host.Overlay.Update(host.Viewport);
    }
    internal void SetEditorLamps(IReadOnlyList<LightLamp> values,int selectedIndex)
    {
        lamps=values.Select(l=>l.Position).ToArray();
        lampRadii=values.Select(l=>l.Radius).ToArray();
        lampColors=values.Select(l=>l.Colour).ToArray();
        lampStrengths=values.Select(l=>l.Strength).ToArray();
        int previous=selectedLamp;
        selectedLamp=selectedIndex>=0&&selectedIndex<lamps.Length?selectedIndex:-1;
        UpdateOverlay();
        if(previous!=selectedLamp)PointSelected?.Invoke(selectedLamp);
        foreach(var item in windows.ToArray())item.Viewer.SetEditorLamps(values,selectedLamp);
    }
    void RefreshNative()
    {
        if (native == null || nativeModel == null || disposed) return;
        var markers = new List<NativeViewerPrimitive>();
        var lights = new List<NativeViewerBillboard>();
        if (ShowModelAxes && scene != null)
        {
            // The preview ground represents world Y = 0. Both authored mesh movement
            // and the catalogue's independent height adjustment leave the axes fixed.
            float span = Math.Clamp(scene.Bounds.Radius * 2.2f, 2, 200);
            float stroke = Math.Clamp(span * .0025f, .014f, .15f);
            var zero = new NativeViewerVector(0, LightPreviewGeometry.GroundY, 0);
            var white = new NativeViewerColor(1, 1, 1);
            void Axis(string id, NativeViewerVector size) =>
                markers.Add(new(id, NativeViewerPrimitiveType.Box, zero, default, size, white, Pickable:false, DepthTest:false));
            Axis("world-axis-x", new(span*2, stroke, stroke));
            Axis("world-axis-y", new(stroke, span*2, stroke));
            Axis("world-axis-z", new(stroke, stroke, span*2));
        }
        for (int i = 0; i < lamps.Length; i++) {
            var p = lamps[i]; var position = new NativeViewerVector(p.X, p.Y + lightOriginHeight + LightPreviewGeometry.GroundY, p.Z);
            bool selected=i==selectedLamp;
            markers.Add(new("marker-" + i, NativeViewerPrimitiveType.Sphere, position, default, new(.18f,.18f,.18f),
                selected ? new(1,1,.2f) : new(1,.5f,.1f)));
            if(selected&&!attachmentMode)AddSelectionMarks(markers,position);
            if (attachmentMode || i >= lampRadii.Length || lampRadii[i] <= 0) continue;
            var colour = i < lampColors.Length ? lampColors[i] : new NativeViewerColor(1,1,1);
            float strength = i < lampStrengths.Length ? lampStrengths[i] : 1;
            LightPreviewGeometry.AddLamp(lights,i,position,lampRadii[i],colour,strength);
        }
        native.ShowScene(new(PreviewModels(), Markers:markers, Lights:lights), preserveView:!nativeFrameRequested);
        nativeFrameRequested = false;
    }

    // Leave the actual bulb visible inside the six ticks, even with its night glow on.
    static void AddSelectionMarks(List<NativeViewerPrimitive> markers,NativeViewerVector centre)
    {
        const float gap=.50f, length=.28f, stroke=.065f;
        var cyan=new NativeViewerColor(.1f,.95f,1);
        foreach(int sign in new[]{-1,1}){
            float offset=sign*(gap+length/2);
            Tick("x"+sign,centre with {X=centre.X+offset}, new(length,stroke,stroke));
            Tick("y"+sign,centre with {Y=centre.Y+offset}, new(stroke,length,stroke));
            Tick("z"+sign,centre with {Z=centre.Z+offset}, new(stroke,stroke,length));
        }
        void Tick(string axis,NativeViewerVector position,NativeViewerVector size) =>
            markers.Add(new("selection-"+axis,NativeViewerPrimitiveType.Box,position,default,size,cyan,Pickable:false));
    }
    internal static OverlayBatch BuildOverlay(IReadOnlyList<Vector3> offsets, int selectedIndex, float axis, IReadOnlyList<float>? radii=null, bool modelAxes=false)
    {
        var batch = new OverlayBatch();
        if (modelAxes)
        {
            foreach (var direction in new[] { Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ })
                batch.Lines.Add(new(-direction * axis, direction * axis, Vector4.One));
        }
        else
        {
            batch.Lines.Add(new(Vector3.Zero, Vector3.UnitX * axis, new(1, .2f, .2f, 1)));
            batch.Lines.Add(new(Vector3.Zero, Vector3.UnitY * axis, new(.2f, 1, .3f, 1)));
            batch.Lines.Add(new(Vector3.Zero, Vector3.UnitZ * axis, new(.2f, .5f, 1, 1)));
            // Arrowheads in the horizontal plane: user Y maps to model Z; vertical is Height.
            float head=axis*.2f;
            batch.Lines.Add(new(Vector3.UnitX*axis,Vector3.UnitX*(axis-head)+Vector3.UnitZ*head*.5f,new(1,.2f,.2f,1)));
            batch.Lines.Add(new(Vector3.UnitX*axis,Vector3.UnitX*(axis-head)-Vector3.UnitZ*head*.5f,new(1,.2f,.2f,1)));
            batch.Lines.Add(new(Vector3.UnitZ*axis,Vector3.UnitZ*(axis-head)+Vector3.UnitX*head*.5f,new(.2f,.5f,1,1)));
            batch.Lines.Add(new(Vector3.UnitZ*axis,Vector3.UnitZ*(axis-head)-Vector3.UnitX*head*.5f,new(.2f,.5f,1,1)));
        }
        for (int i = 0; i < offsets.Count; i++)
        {
            var p = offsets[i];
            if(radii!=null&&i<radii.Count&&radii[i]>0){
                const int segments=96;
                for(int segment=0;segment<segments;segment++){
                    Vector3 Point(int step){float angle=2*MathF.PI*step/segments;return new Vector3(p.X+MathF.Cos(angle)*radii[i],.02f,p.Z+MathF.Sin(angle)*radii[i]);}
                    batch.Lines.Add(new(Point(segment),Point(segment+1),new Vector4(1,1,0,1)));
                    if(i==selectedIndex)batch.Tris.Add(new(new Vector3(p.X,.02f,p.Z),Point(segment+1),Point(segment),new Vector4(1,1,0,1)));
                }
            }
            var colour = i == selectedIndex ? new Vector4(1, 1, .25f, 1) : new Vector4(1, .65f, .1f, 1);
            batch.Handles.Add(new(p, Math.Clamp(axis * .06f, .07f, .2f), colour, HandleShape.TurnPoint));
            batch.Lines.Add(new(new Vector3(p.X, 0, p.Z), p, colour));
        }
        return batch;
    }
    static bool Finite(Vector3 p) => float.IsFinite(p.X) && float.IsFinite(p.Y) && float.IsFinite(p.Z);
    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        native?.Dispose();
        foreach (var child in windows.ToArray()) child.Window.Close();
        windows.Clear(); host.Viewport.Scene = null; host.Viewport.Overlay = null; scene = null;
    }
}


