using SkiaSharp;

namespace WorldOverhaul.Injector;

// The same texture/marking composition is used by the live view and generated icons.
internal sealed partial class RoadLayoutRenderer : IDisposable
{
    private readonly Dictionary<string,SKBitmap> images=[];
    private readonly Dictionary<string,WorldOverhaul.BuildingEditor.Viewport.Bounds3> poleBounds=[];
    private SKBitmap? Image(string path)
    {
        if(images.TryGetValue(path,out var found))return found;
        if(!File.Exists(path)||new FileInfo(path).Length>16*1024*1024)return null;
        using var data=SKData.CreateCopy(File.ReadAllBytes(path));using var codec=SKCodec.Create(data);
        if(codec==null||codec.Info.Width>4096||codec.Info.Height>4096)return null;
        var image=SKBitmap.Decode(data);if(image!=null)images[path]=image;return image;
    }
    internal byte[] Preview(RoadLayoutDraft layout,int width=1000,int height=240,int selected=-1)
    {
        float margin=width<400?8:22;
        using var bitmap=new SKBitmap(width,height);using(var canvas=new SKCanvas(bitmap)){canvas.Clear(new SKColor(50,59,48));Draw(canvas,layout,new SKRect(margin,0,width-margin,height),selected,true);}
        return Encode(bitmap);
    }
    internal byte[] LanePreview(RoadLayoutDraft layout,int laneIndex)
    {
        using var bitmap=new SKBitmap(150,64);using(var canvas=new SKCanvas(bitmap)){
            canvas.Clear(new SKColor(47,57,46));var lane=layout.Lanes[laneIndex];float width=(float)Math.Min(144,144*lane.Width/4.6);
            DrawLane(canvas,layout,lane,new SKRect((150-width)/2,0,(150+width)/2,64),true);
        }return Encode(bitmap);
    }
    private static readonly SKRect IconFrame=new(8,8,88,88);
    internal byte[] Icon(RoadLayoutDraft layout)=>layout.Draft.UsesRoadIconBase
        ?StructureIcon(layout.Draft,layout.IconSigns).Icon
        :RenderIcon(layout,layout.Bridge?layout.BridgeType?.IconStamp:null);
    private byte[] RenderIcon(RoadLayoutDraft layout,string? bridgeStamp)
    {
        using var bitmap=new SKBitmap(new SKImageInfo(96,96,SKColorType.Rgba8888,SKAlphaType.Premul));
        using(var canvas=new SKCanvas(bitmap)) {
            canvas.Clear(SKColors.Transparent);canvas.Save();canvas.ClipRect(IconFrame);
            using(var ground=new SKPaint{Color=new SKColor(93,109,66)})canvas.DrawRect(IconFrame,ground);
            // Infrastructure's NormalizeAuthoredOneWay makes a one-way road follow the drag.
            // Only the icon uses that travel direction. Editing still shows the authored lanes.
            bool reverseOneWay=layout.Lanes.All(l=>!l.CarriesRoadTraffic||l.Direction=="B_TO_A");
            canvas.Translate(48,48);canvas.RotateDegrees(35);Draw(canvas,layout,new SKRect(-31,-90,31,90),-1,false,reverseOneWay);canvas.Restore();
            using(var border=new SKPaint{Color=new SKColor(160,132,104),Style=SKPaintStyle.Stroke,StrokeWidth=3,IsAntialias=true})canvas.DrawRect(new SKRect(9.5f,9.5f,86.5f,86.5f),border);
            // The authored bridge frame spans the full canvas. Keep all three
            // road overlay slots above its deck and piers.
            if(bridgeStamp!=null)Badge(canvas,bridgeStamp,new SKRect(0,0,96,96));
            DrawRoadSigns(canvas,layout.Catalogue.Runtime,layout.IconSigns);
        }
        return Encode(bitmap);
    }
    private void DrawRoadSigns(SKCanvas canvas,string runtime,RoadIconSigns signs)
    {
        string folder=Path.Combine(runtime,"vfx/infrastructure/icon_overlays");
        SKBitmap? Slot(string? name)=>name==null?null:BadgeImage(Path.Combine(folder,name+".png"));
        DrawRoadOverlays(canvas,Slot(signs.Left),Slot(signs.Middle),Slot(signs.Right));
    }
    private SKBitmap BadgeImage(string path)=>Image(path)??throw new IOException("Missing icon overlay: "+Path.GetFileName(path));
    private void Badge(SKCanvas canvas,string path,SKRect rect)
    {
        using var paint=new SKPaint{IsAntialias=true,FilterQuality=SKFilterQuality.High};
        canvas.DrawBitmap(BadgeImage(path),rect,paint);
    }
    internal static void DrawRoadOverlays(SKCanvas canvas,SKBitmap? left,SKBitmap? middle,SKBitmap? right)
    {
        if(left==null&&middle==null&&right==null)return;
        const float width=20,inset=2.5f;
        // Distribute the three slots evenly within the frame, leaving two 7.5 px gaps.
        float step=(IconFrame.Width-2*inset-width)/2;
        float bottom=IconFrame.Bottom-inset;
        using var paint=new SKPaint{IsAntialias=true,FilterQuality=SKFilterQuality.High};
        void DrawSlot(int index,SKBitmap? image)
        {
            if(image==null)return;
            float x=IconFrame.Left+inset+index*step;
            float height=width*image.Height/image.Width;
            canvas.DrawBitmap(image,new SKRect(x,bottom-height,x+width,bottom),paint);
        }
        canvas.Save();
        canvas.ClipRect(IconFrame);
        DrawSlot(0,left);
        DrawSlot(1,middle);
        DrawSlot(2,right);
        canvas.Restore();
    }
    private void Draw(SKCanvas canvas,RoadLayoutDraft layout,SKRect area,int selected,bool guides,bool reverseOneWay=false)
    {
        if(layout.TotalWidth<=0)return;
        float x=area.Left,scale=area.Width/(float)layout.TotalWidth;var boundaries=new List<float>{x};
        for(int i=0;i<layout.Lanes.Count;i++) {
            var lane=layout.Lanes[i];var rect=new SKRect(x,area.Top,x+(float)lane.Width*scale,area.Bottom);
            DrawLane(canvas,layout,lane,rect,true,reverseOneWay&&lane.CarriesRoadTraffic);
            if(i==selected&&guides){using var selectedPaint=new SKPaint{Color=new SKColor(159,222,149,48),Style=SKPaintStyle.Fill};canvas.DrawRect(rect,selectedPaint);}
            if(guides){using var label=new SKPaint{Color=SKColors.White,TextSize=12,IsAntialias=true,TextAlign=SKTextAlign.Center};using var shadow=new SKPaint{Color=new SKColor(0,0,0,170)};string text=area.Width<400?(i+1).ToString():(i+1)+" · "+RoadText.Number(lane.Width);float half=area.Width<400?10:25;canvas.DrawRoundRect(new SKRect(rect.MidX-half,8,rect.MidX+half,28),4,4,shadow);canvas.DrawText(text,rect.MidX,23,label);}
            x=rect.Right;
            boundaries.Add(x);
        }
        for(int boundary=0;boundary<boundaries.Count;boundary++)
            foreach(var marking in layout.MarkingsAtBoundary(boundary))Line(canvas,marking,boundaries[boundary],area,scale);
        DrawLights(canvas,layout,area,scale);
        if(guides)DrawPoles(canvas,layout,area,scale);
        foreach(var lane in layout.Lanes)if(layout.BarrierFor(lane) is {} barrier) {
            var image=Image(barrier.PreviewTop)??throw new IOException("Cannot read barrier top preview: "+barrier.PreviewTop);
            float center=area.MidX+(float)layout.LaneCenter(lane)*scale,width=(float)barrier.Width*scale;
            using var paint=new SKPaint{IsAntialias=true,FilterQuality=SKFilterQuality.High};
            canvas.Save();canvas.ClipRect(new SKRect(center-width/2,area.Top,center+width/2,area.Bottom));
            Tile(canvas,image,new SKRect(center-width/2,area.Top,center+width/2,area.Bottom),paint);canvas.Restore();
        }
    }
    private SKBitmap? PoleImage(string path)
    {
        string key="pole-cropped:"+path;
        if(images.TryGetValue(key,out var cached))return cached;
        if(Image(path) is not {} image)return null;
        int left=image.Width,top=image.Height,right=-1,bottom=-1;
        for(int y=0;y<image.Height;y++)for(int x=0;x<image.Width;x++)
            if(image.GetPixel(x,y).Alpha>0){left=Math.Min(left,x);right=Math.Max(right,x);top=Math.Min(top,y);bottom=Math.Max(bottom,y);}
        if(right<left)return null;
        var cropped=new SKBitmap();
        if(!image.ExtractSubset(cropped,new SKRectI(left,top,right+1,bottom+1))){cropped.Dispose();return null;}
        images[key]=cropped;return cropped;
    }
    private void DrawPoles(SKCanvas canvas,RoadLayoutDraft layout,SKRect area,float scale)
    {
        float left=area.Left;
        using var paint=new SKPaint{IsAntialias=true,FilterQuality=SKFilterQuality.High};
        foreach(var lane in layout.Lanes){
            if(layout.PoleFor(lane) is {} pole&&PoleImage(pole.PreviewTop) is {} image){
                if(!poleBounds.TryGetValue(pole.Model,out var bounds))poleBounds[pole.Model]=bounds=WorldOverhaul.BuildingEditor.Formats.NmfReader.Read(pole.Model).Bounds;
                float anchor=left+(lane.PolePosition=="RIGHT"?(float)lane.Width*scale:0);
                // Illustrative spacing keeps several examples visible in the short editor preview.
                float spacing=area.Height/4;
                for(float y=area.Top+spacing/2;y<area.Bottom;y+=spacing){
                    canvas.Save();canvas.Translate(anchor,y);canvas.RotateDegrees((float)lane.PoleRotation);
                    using var halo=SKImageFilter.CreateDropShadow(0,0,1,1,new SKColor(255,243,184,220));
                    paint.ImageFilter=halo;
                    canvas.DrawBitmap(image,new SKRect(bounds.Min.X*scale,bounds.Min.Z*scale,bounds.Max.X*scale,bounds.Max.Z*scale),paint);
                    paint.ImageFilter=null;
                    using var baseMarker=new SKPaint{Color=new SKColor(255,224,135),IsAntialias=true};
                    canvas.DrawCircle(0,0,2.2f,baseMarker);canvas.Restore();
                }
            }
            left+=(float)lane.Width*scale;
        }
    }
    private void DrawLane(SKCanvas canvas,RoadLayoutDraft layout,RoadLane lane,SKRect rect,bool arrows,bool forceForward=false)
    {
        canvas.Save();canvas.ClipRect(rect);
        using var paint=new SKPaint{IsAntialias=true,FilterQuality=SKFilterQuality.Medium};
        var surface=layout.Surface(lane);
        if(surface!=null&&Image(surface.Preview) is {} texture)Tile(canvas,texture,rect,paint);else{paint.Color=new SKColor(90,90,80);canvas.DrawRect(rect,paint);}
        if(lane.Special!="none"&&layout.Catalogue.Specials.TryGetValue(lane.Overlay,out var special)&&Image(special.Preview) is {} overlay)Tile(canvas,overlay,rect,paint);
        if(arrows&&lane.VehicleLane) {
            if(lane.Direction=="BOTH") {
                Arrow(canvas,layout,new SKRect(rect.Left,rect.Top,rect.MidX,rect.Bottom),false,paint);
                Arrow(canvas,layout,new SKRect(rect.MidX,rect.Top,rect.Right,rect.Bottom),true,paint);
            }
            else if(lane.Direction is "A_TO_B" or "B_TO_A")Arrow(canvas,layout,rect,forceForward||lane.Direction=="A_TO_B",paint);
        }
        canvas.Restore();
    }
    private static void Tile(SKCanvas canvas,SKBitmap image,SKRect rect,SKPaint paint)
    {
        float height=rect.Width*image.Height/image.Width;
        height=Math.Max(1,height);
        for(float y=rect.Top;y<rect.Bottom;y+=height)canvas.DrawBitmap(image,new SKRect(rect.Left,y,rect.Right,y+height),paint);
    }
    private void Line(SKCanvas canvas,RoadMarking marking,float x,SKRect area,float pixelsPerMetre)
    {
        var image=Image(marking.Preview)??throw new IOException("Cannot read road marking preview: "+marking.Preview);
        // Match the preview strips' texel scale: the 512px arrow strip spans a 4.6m lane.
        // Retain the line strip's transparent sides and its baked-in dash spacing.
        float width=image.Width*(4.6f/512)*pixelsPerMetre;
        using var paint=new SKPaint{IsAntialias=true,FilterQuality=SKFilterQuality.High};
        MarkingStrip(canvas,image,new SKRect(x-width/2,area.Top,x+width/2,area.Bottom),paint);
    }
    private void Arrow(SKCanvas canvas,RoadLayoutDraft layout,SKRect rect,bool up,SKPaint paint,int? count=null)
    {
        var image=Image(layout.Catalogue.DirectionArrowPreview)??throw new IOException("Cannot read direction arrow preview.");
        canvas.Save();if(!up)canvas.RotateDegrees(180,rect.MidX,rect.MidY);
        if(count is > 0) {
            // The authored texture has two arrows. Draw one half per requested
            // station so a long saved preview does not become a continuous row.
            var source=new SKRect(0,0,image.Width,image.Height/2f);
            float length=rect.Width*source.Height/source.Width;
            for(int i=0;i<count.Value;i++) {
                float center=rect.Top+rect.Height*(i+1)/(count.Value+1);
                canvas.DrawBitmap(image,source,new SKRect(rect.Left,center-length/2,rect.Right,center+length/2),paint);
            }
        }else MarkingStrip(canvas,image,rect,paint);
        canvas.Restore();
    }
    private void DrawLights(SKCanvas canvas,RoadLayoutDraft layout,SKRect area,float pixelsPerMetre)
    {
        if(layout.Lights.Count==0)return;
        if(!layout.Catalogue.Specials.TryGetValue("lights",out var lighting))throw new IOException("Missing street lighting preview in the surface catalogue.");
        var image=Image(lighting.Preview)??throw new IOException("Cannot read street lighting preview: "+lighting.Preview);
        // Lighting is a row overlay, like the marking strips. Keep the PNG's
        // transparent sides and repeated lamp markers at the same texel scale.
        float width=image.Width*(4.6f/512)*pixelsPerMetre;
        using var paint=new SKPaint{IsAntialias=true,FilterQuality=SKFilterQuality.High};
        foreach(var lights in layout.Lights) {
            float position=area.MidX+(float)layout.LightCenter(lights)*pixelsPerMetre;
            MarkingStrip(canvas,image,new SKRect(position-width/2,area.Top,position+width/2,area.Bottom),paint);
        }
    }
    private static void MarkingStrip(SKCanvas canvas,SKBitmap image,SKRect rect,SKPaint paint)
    {
        if(rect.Width<=0||rect.Height<=0)return;
        float height=Math.Max(1,rect.Width*image.Height/image.Width);
        // The arrow asset contains two repetitions. Centre one on the visible road,
        // including the cropped/rotated icon, rather than centring the gap between them.
        float start=rect.MidY-height/4;
        start-=MathF.Ceiling((start-rect.Top)/height)*height;
        canvas.Save();canvas.ClipRect(rect);
        for(float y=start;y<rect.Bottom;y+=height)canvas.DrawBitmap(image,new SKRect(rect.Left,y,rect.Right,y+height),paint);
        canvas.Restore();
    }
    private static byte[] Encode(SKBitmap b){using var image=SKImage.FromBitmap(b);using var data=image.Encode(SKEncodedImageFormat.Png,100);return data.ToArray();}
    public void Dispose(){foreach(var image in images.Values)image.Dispose();images.Clear();foreach(var image in placementImages.Values)image?.Dispose();placementImages.Clear();}
}
