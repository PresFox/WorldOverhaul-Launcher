using SkiaSharp;
using System.Text.Json.Nodes;
using WorldOverhaul.BuildingEditor.Formats;
using WorldOverhaul.BuildingEditor.Viewport;

namespace WorldOverhaul.Injector;

internal sealed partial class RoadLayoutRenderer
{
    private readonly Dictionary<string, LaneTopPreview?> placementImages = new(StringComparer.OrdinalIgnoreCase);
    private TopPreviewScene? placementContext;
    private (string Text, string Era, int Lane, string Kind) placementContextKey;
    private IReadOnlyList<TopPreviewRow> selectedPlacementRows = [];

    internal double LanePresetAcross(double laneWidth, double fraction)
    {
        if (fraction == 0 || selectedPlacementRows.Count == 0) return laneWidth * fraction;
        double minimum = double.PositiveInfinity, maximum = double.NegativeInfinity;
        foreach (var row in selectedPlacementRows) {
            SKRect footprint;
            if (row.Image is { MarkerBounds: { } marker, Base: { } anchor })
                footprint = new((marker.Left - anchor.X) / LaneTopPreview.AuthoredPixelsPerMetre,
                    (marker.Top - anchor.Y) / LaneTopPreview.AuthoredPixelsPerMetre,
                    (marker.Right - anchor.X) / LaneTopPreview.AuthoredPixelsPerMetre,
                    (marker.Bottom - anchor.Y) / LaneTopPreview.AuthoredPixelsPerMetre);
            else footprint = new(row.Bounds.Min.X, row.Bounds.Min.Z, row.Bounds.Max.X, row.Bounds.Max.Z);
            // Fit the authored base, not its canopy, illumination or transparent margins.
            var rotated = SKMatrix.CreateRotationDegrees(row.Rotation).MapRect(footprint);
            if (row.TurnRate != 0) {
                // Repeated rotating objects must fit at every orientation.
                double x = Math.Max(Math.Abs(footprint.Left), Math.Abs(footprint.Right));
                double y = Math.Max(Math.Abs(footprint.Top), Math.Abs(footprint.Bottom));
                float radius = (float)Math.Sqrt(x * x + y * y);
                rotated = new(-radius, -radius, radius, radius);
            }
            minimum = Math.Min(minimum, rotated.Top); maximum = Math.Max(maximum, rotated.Bottom);
        }
        if (!double.IsFinite(minimum) || !double.IsFinite(maximum)) return laneWidth * fraction;
        // An oversized base cannot fit; balance its overhang instead of pushing it farther out.
        if (maximum - minimum > laneWidth) return -(minimum + maximum) / 2;
        return fraction < 0 ? -laneWidth / 2 - minimum : laneWidth / 2 - maximum;
    }

    private TopPreviewRow OrientBarrierRow(RoadProp? prop, TopPreviewRow row)
    {
        var image = row.Image;
        if (prop?.Type != "barrier" || image?.Base == null
            || image.Bitmap.Width <= prop.Length * TopPreviewPixelsPerMetre * 2
            || image.Bitmap.Height > prop.Width * TopPreviewPixelsPerMetre + 4) return row;
        string key = "barrier-strip:" + prop.PreviewTop + ":" + RoadText.Number(prop.Length);
        if (!placementImages.TryGetValue(key, out var segment))
            placementImages[key] = segment = image.ExtractCenteredStrip((float)prop.Length);
        // Continuous barrier artwork is already aligned along the road.
        return row with { Image = segment, Rotation = row.Rotation - 90 };
    }

    private LaneTopPreview? PlacementImage(string path)
    {
        if (placementImages.TryGetValue(path, out var image)) return image;
        return placementImages[path] = LaneTopPreview.Load(path);
    }

    private static (int Index, double Left, double Right, double Start, double End) LanePlacementRange(RoadLayoutDraft layout, RoadLane lane)
    {
        int index = layout.Lanes.IndexOf(lane);
        if (index < 0) throw new IOException("This lane no longer exists.");
        double left = layout.LaneCenter(lane) - lane.Width / 2;
        double right = left + lane.Width;
        return (index, left, right,
            left - (index > 0 ? layout.Lanes[index - 1].Width / 2 : 2),
            right + (index + 1 < layout.Lanes.Count ? layout.Lanes[index + 1].Width / 2 : 2));
    }

    internal static int LanePlacementHeight(RoadLayoutDraft layout, RoadLane lane, double pixelsPerMetre)
    {
        var range = LanePlacementRange(layout, lane);
        return Math.Max(1, (int)Math.Ceiling((range.End - range.Start) * pixelsPerMetre - 1e-8));
    }

    private TopPreviewRow PlacementRow(RoadLayoutDraft layout, string model, string preview, double across,
        Func<Bounds3,float> rotation, double spacing, int layer, double turnRate=0, double startSpacing=0)
    {
        LaneTopPreview? image=null;
        Bounds3 bounds=new(new(-.25f,0,-.25f),new(.25f,.5f,.25f));
        try {image=PlacementImage(preview);} catch(Exception ex) when(ex is IOException or ArgumentException or InvalidOperationException or UnauthorizedAccessException) { }
        try {bounds=TopModelBounds(layout.Draft,model);} catch(Exception ex) when(ex is IOException or ArgumentException or InvalidOperationException or UnauthorizedAccessException) {if(image?.Base==null)image=null;}
        return new(image,bounds,(float)across,rotation(bounds),spacing,layer,(float)turnRate,startSpacing);
    }

    internal byte[] LanePlacement(RoadLayoutDraft layout, RoadLane lane, RoadLight? light,
        string topPreview, int width, double pixelsPerMetre, out bool hasTopPreview)
    {
        var rows=new List<TopPreviewRow>();
        if(light!=null) {
            var effective=layout.EffectiveLightPlacement(light);
            string model=layout.LightPreset(light)?.Model??light.Model;
            rows.Add(PlacementRow(layout,model,topPreview,layout.LightCenter(effective),bounds=>90-LightTopRotation(effective,bounds),
                layout.LightSpacing(effective),1,TopNumber(string.Join('\n',effective.Extra),"TURNRATE",0),effective.StartSpacingMeters));
        }
        return LanePlacementImage(layout,lane,"light",rows,width,pixelsPerMetre,out hasTopPreview);
    }

    internal byte[] PropPlacement(RoadLayoutDraft layout,RoadLane lane,LanePropPlacement? placement,RoadProp? prop,
        int width,double pixelsPerMetre,out bool hasTopPreview,LanePropKind? editingKind=null)
    {
        var kind=editingKind??(prop?.Type=="barrier"?LanePropKind.Barrier:LanePropKind.Furniture);
        var rows=new List<TopPreviewRow>();
        if(placement!=null)rows.Add(OrientBarrierRow(prop,PlacementRow(layout,prop?.Model??"",prop?.PreviewTop??"",
            TopAcross(layout,lane,placement.Position,placement.Offset),_=>90-(float)placement.Rotation,
            layout.PropSpacing(kind,placement),1,TopNumber(placement.OriginalBlock??"","TURNRATE",0),placement.StartSpacingMeters)));
        return LanePlacementImage(layout,lane,kind==LanePropKind.Barrier?"barrier":"furniture",rows,width,pixelsPerMetre,out hasTopPreview);
    }

    internal byte[] TreePlacement(RoadLayoutDraft layout,RoadLane lane,LaneTreePlacement? tree,TreeContentEntry? entry,
        RoadContentEntry? hole,int width,double pixelsPerMetre,out bool hasTopPreview)
    {
        var rows=new List<TopPreviewRow>();
        if(tree!=null) {
            double across=TopAcross(layout,lane,tree.Position,tree.Offset);
            float rotation=90-(float)TopNumber(tree.OriginalBlock??"","ROTATION",0);
            double turnRate=TopNumber(tree.OriginalBlock??"","TURNRATE",0);
            if(hole!=null)try {
                JsonObject? data=hole.Data["era"] is JsonObject eras
                    ? eras[layout.Catalogue.ViewingEra] as JsonObject??eras["default"] as JsonObject:hole.Data;
                string model=data?["model"]?.GetValue<string>()??"",preview=data?["preview_top"]?.GetValue<string>()??"";
                rows.Add(PlacementRow(layout,Configuration.Within(hole.Folder,model),preview.Length==0?"":Configuration.Within(hole.Folder,preview),
                    across,_=>rotation,tree.Spacing,0,turnRate,tree.StartSpacingMeters));
            }catch(Exception ex) when(ex is IOException or ArgumentException or InvalidOperationException or UnauthorizedAccessException) { }
            rows.Add(PlacementRow(layout,entry?.ModelPath??"",entry?.TopPreviewPath??"",across,_=>rotation,tree.Spacing,2,turnRate,tree.StartSpacingMeters));
        }
        return LanePlacementImage(layout,lane,"tree",rows,width,pixelsPerMetre,out hasTopPreview);
    }

    // Right edge is station zero; instances use the absolute start distance and
    // nonnegative indices independent of strip width. Include image overhang.
    internal static IEnumerable<(double Index, float Along)> PlacementRepeats(int width,double spacing,double pixelsPerMetre,float reach,
        double roadLength=250,double startDistance=0)
    {
        double step=spacing*pixelsPerMetre,first=startDistance;
        if(!double.IsFinite(step)||step<=0||!double.IsFinite(first)||first<0||pixelsPerMetre<=0)yield break;
        double minimum=Math.Max(0,Math.Ceiling((-reach/pixelsPerMetre-first)/spacing));
        double maximum=Math.Floor((Math.Min(roadLength,(width+reach)/pixelsPerMetre)-first)/spacing);
        if(!double.IsFinite(minimum)||!double.IsFinite(maximum)||maximum<minimum)yield break;
        double stride=Math.Max(1,Math.Ceiling((maximum-minimum)/4096));
        int count=(int)Math.Min(4096,Math.Floor((maximum-minimum)/stride));
        for(int n=0;n<=count;n++) {
            double index=minimum+n*stride;
            yield return (index,(float)(width-(first+index*spacing)*pixelsPerMetre));
        }
    }

    internal static float PlacementReach(LaneTopPreview image,Bounds3 bounds,double pixelsPerMetre)
    {
        double x,y;
        if(image.Base is {} anchor) {
            x=Math.Max(anchor.X,image.Bitmap.Width-anchor.X)/LaneTopPreview.AuthoredPixelsPerMetre;
            y=Math.Max(anchor.Y,image.Bitmap.Height-anchor.Y)/LaneTopPreview.AuthoredPixelsPerMetre;
        }else {x=Math.Max(Math.Abs(bounds.Min.X),Math.Abs(bounds.Max.X));y=Math.Max(Math.Abs(bounds.Min.Z),Math.Abs(bounds.Max.Z));}
        double reach=Math.Sqrt(x*x+y*y)*pixelsPerMetre;
        return double.IsFinite(reach)?(float)reach:7;
    }

    private byte[] LanePlacementImage(RoadLayoutDraft layout,RoadLane lane,string kind,List<TopPreviewRow> selected,
        int width,double pixelsPerMetre,out bool hasTopPreview)
    {
        selectedPlacementRows = selected;
        hasTopPreview=selected.Any(row=>row.Image!=null);
        var (index,laneLeft,laneRight,start,_)=LanePlacementRange(layout,lane);
        int height=LanePlacementHeight(layout,lane,pixelsPerMetre);
        float scale=(float)pixelsPerMetre;
        using var bitmap=new SKBitmap(width,height);
        using var canvas=new SKCanvas(bitmap);
        canvas.Clear(new SKColor(111,128,78));
        canvas.Save();canvas.Translate(width,0);canvas.RotateDegrees(90);
        for(int i=Math.Max(0,index-1);i<=Math.Min(layout.Lanes.Count-1,index+1);i++) {
            var adjacent=layout.Lanes[i];
            float x=(float)(layout.LaneCenter(adjacent)-adjacent.Width/2-start)*scale;
            DrawLane(canvas,layout,adjacent,new SKRect(x,0,x+(float)adjacent.Width*scale,width),false);
        }
        canvas.Restore();
        float top=(float)(laneLeft-start)*scale,bottom=(float)(laneRight-start)*scale;
        using var muted=new SKPaint {Color=new SKColor(235,232,219,130)};
        canvas.DrawRect(0,0,width,top,muted);canvas.DrawRect(0,bottom,width,height-bottom,muted);
        var key=(layout.Draft.Text,layout.Catalogue.ViewingEra,index,kind);
        if(placementContext==null||placementContextKey!=key) {
            placementContext=TopScene(layout,layout.Draft.Text,index,kind);placementContextKey=key;
        }
        bool authoredBase=selected.Any(row=>row.Image?.Base!=null);
        foreach(var row in placementContext.Rows.Concat(selected).OrderBy(row=>row.Layer)) {
            float across=(float)(row.Across-start)*scale;
            float reach=row.Image==null?7:PlacementReach(row.Image,row.Bounds,pixelsPerMetre);
            foreach(var repeat in PlacementRepeats(width,row.Spacing,pixelsPerMetre,reach,roadLength:width/pixelsPerMetre,startDistance:row.StartSpacingMeters)) {
                if(row.Image!=null)row.Image.Draw(canvas,new SKPoint(repeat.Along,across),(float)((row.Rotation-repeat.Index*row.TurnRate)%360),scale,row.Bounds);
                else if(!selected.Contains(row))DrawBase(repeat.Along,across,5);
            }
        }
        if(selected.Count>0) {
            var marker=selected[^1];
            float across=(float)(marker.Across-start)*scale,margin=Math.Min(8,height/2f);
            float visibleAcross=Math.Clamp(across,margin,height-margin);
            if(!authoredBase)foreach(var repeat in PlacementRepeats(width,marker.Spacing,pixelsPerMetre,7,roadLength:width/pixelsPerMetre,startDistance:marker.StartSpacingMeters))DrawBase(repeat.Along,visibleAcross,7);
        }
        void DrawBase(float x,float y,float radius) {
            using var outer=new SKPaint {Color=SKColors.White,IsAntialias=true};
            using var inner=new SKPaint {Color=new SKColor(0,130,181),IsAntialias=true};
            canvas.DrawCircle(x,y,radius,outer);canvas.DrawCircle(x,y,radius*.64f,inner);
        }
        using var boundary=new SKPaint {Color=new SKColor(101,198,232),StrokeWidth=2,IsAntialias=true};
        canvas.DrawLine(0,top,width,top,boundary);canvas.DrawLine(0,bottom,width,bottom,boundary);
        using var label=new SKPaint {Color=SKColors.White,TextSize=11,IsAntialias=true};
        using var backing=new SKPaint {Color=new SKColor(32,42,40,190)};
        string caption="Lane "+(index+1)+" · "+(width/pixelsPerMetre).ToString("0.#",System.Globalization.CultureInfo.CurrentCulture)+" m";
        canvas.DrawRoundRect(new SKRect(6,top+3,18+label.MeasureText(caption),top+21),3,3,backing);
        canvas.DrawText(caption,12,top+16,label);
        return Encode(bitmap);
    }

    private static float LightTopRotation(RoadLight light,Bounds3 bounds)
    {
        float rotation=(float)RoadText.Numeric(RoadText.Get(string.Join("\n",light.Extra),"ROTATION")??"0");
        if(light.Position is not ("LEFT" or "RIGHT"))return rotation;
        float[] reaches=[Math.Max(0,bounds.Max.X),Math.Max(0,-bounds.Min.X),Math.Max(0,bounds.Max.Z),Math.Max(0,-bounds.Min.Z)];
        int dominant=Array.IndexOf(reaches,reaches.Max());
        float second=reaches.Where((_,i)=>i!=dominant).Max();
        if(reaches[dominant]<=.001f||reaches[dominant]-second<=.001f)return rotation;
        bool left=light.Position=="LEFT";
        return rotation+(dominant switch {0=>left?0:180,1=>left?180:0,2=>left?90:-90,_=>left?-90:90});
    }
}
