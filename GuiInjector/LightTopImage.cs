using System.Runtime.InteropServices;
using SkiaSharp;
using WorldOverhaul.BuildingEditor.Formats;
using WorldOverhaul.BuildingEditor.Viewport;

namespace WorldOverhaul.Injector;

// Coordinates of the upper-left pixel edge in the road editor's placement space.
internal sealed record LightTopFrame(int Left,int Top,int Width,int Height,int FootHalfX,int FootHalfZ)
{
    const float Scale=LaneTopPreview.AuthoredPixelsPerMetre;
    internal int Size => Math.Max(16,Math.Max(Width,Height));
    internal float WorldWidth => Size/Scale;
    internal float CenterX => (Left+Size*.5f)/Scale;
    internal float CenterZ => (Top+Size*.5f)/Scale;
}

internal static class LightTopImage
{
    const float Scale=LaneTopPreview.AuthoredPixelsPerMetre;

    internal static LightTopFrame Frame(Bounds3 bounds,SceneModel model,IReadOnlyList<LightLamp> lights)
    {
        var foot=Bounds3.Empty;
        float baseHeight=model.Bounds.Min.Y+.05f;
        foreach(var mesh in model.Meshes)
            foreach(var p in mesh.Positions)
                if(p.Y<=baseHeight)foot=foot.Union(new(p,p));
        float halfX=foot.IsEmpty?1:Math.Max(1,MathF.Ceiling(foot.Extent.X*Scale*.5f));
        float halfZ=foot.IsEmpty?1:Math.Max(1,MathF.Ceiling(foot.Extent.Z*Scale*.5f));
        float minX=MathF.Min(bounds.Min.X*Scale,-halfX),maxX=MathF.Max(bounds.Max.X*Scale,halfX);
        float minZ=MathF.Min(bounds.Min.Z*Scale,-halfZ),maxZ=MathF.Max(bounds.Max.Z*Scale,halfZ);
        foreach(var lamp in lights) {
            minX=MathF.Min(minX,(lamp.Position.X-lamp.Radius)*Scale);
            maxX=MathF.Max(maxX,(lamp.Position.X+lamp.Radius)*Scale);
            minZ=MathF.Min(minZ,(lamp.Position.Z-lamp.Radius)*Scale);
            maxZ=MathF.Max(maxZ,(lamp.Position.Z+lamp.Radius)*Scale);
        }
        float left=MathF.Floor(minX)-2,top=MathF.Floor(minZ)-2;
        float width=MathF.Ceiling(maxX)+2-left,height=MathF.Ceiling(maxZ)+2-top;
        if(!float.IsFinite(width)||!float.IsFinite(height)||width>4096||height>4096)
            throw new InvalidDataException("This light is too large for a top preview. The model, placement and lamp radii must fit inside 204.6 × 204.6 metres.");
        return new((int)left,(int)top,(int)width,(int)height,(int)halfX,(int)halfZ);
    }

    internal static byte[] Compose(LightTopFrame frame,byte[] nativeBgra,IReadOnlyList<LightLamp> lights,RgbaImage? pool)
    {
        if(nativeBgra.Length!=checked(frame.Size*frame.Size*4))
            throw new InvalidDataException("The viewer returned a top image with the wrong dimensions.");
        var pixels=new byte[frame.Width*frame.Height*4];
        if(pool!=null)
            foreach(var lamp in lights) DrawPool(pixels,frame,pool,lamp);
        bool hasModel=false;
        for(int y=0;y<frame.Height;y++) for(int x=0;x<frame.Width;x++) {
            int i=(y*frame.Size+x)*4,j=(y*frame.Width+x)*4;
            if(nativeBgra[i+3]!=0) {
                hasModel=true;
                Blend(pixels,j,nativeBgra[i],nativeBgra[i+1],nativeBgra[i+2],nativeBgra[i+3]/255f);
            }
            // Reserve the placement marker's exact colour even on user-authored models.
            if(pixels[j]==255&&pixels[j+1]==160&&pixels[j+2]==0&&pixels[j+3]==254)pixels[j+3]=253;
        }
        if(!hasModel)throw new InvalidDataException("The viewer returned an empty top view of the light model.");
        int x0=-frame.Left-frame.FootHalfX,x1=-frame.Left+frame.FootHalfX-1;
        int y0=-frame.Top-frame.FootHalfZ,y1=-frame.Top+frame.FootHalfZ-1;
        void Marker(int x,int y) {
            int i=(y*frame.Width+x)*4;
            pixels[i]=255; pixels[i+1]=160; pixels[i+2]=0; pixels[i+3]=254;
        }
        for(int x=x0;x<=x1;x++){Marker(x,y0);Marker(x,y1);}
        for(int y=y0+1;y<y1;y++){Marker(x0,y);Marker(x1,y);}
        using var bitmap=new SKBitmap(new SKImageInfo(frame.Width,frame.Height,SKColorType.Bgra8888,SKAlphaType.Unpremul));
        Marshal.Copy(pixels,0,bitmap.GetPixels(),pixels.Length);
        using var png=bitmap.Encode(SKEncodedImageFormat.Png,100);
        if(png.Size>LaneTopPreview.MaximumPngBytes)throw new InvalidDataException("The light's top preview exceeds the road editor's 16 MiB image limit.");
        return png.ToArray();
    }

    static void DrawPool(byte[] pixels,LightTopFrame frame,RgbaImage texture,LightLamp lamp)
    {
        if(lamp.Radius<=0||lamp.Strength<=0)return;
        float radius=lamp.Radius*Scale;
        float left=lamp.Position.X*Scale-frame.Left-radius,top=lamp.Position.Z*Scale-frame.Top-radius;
        int x0=Math.Max(0,(int)MathF.Ceiling(left-.5f)),x1=Math.Min(frame.Width,(int)MathF.Ceiling(left+2*radius-.5f));
        int y0=Math.Max(0,(int)MathF.Ceiling(top-.5f)),y1=Math.Min(frame.Height,(int)MathF.Ceiling(top+2*radius-.5f));
        for(int y=y0;y<y1;y++) for(int x=x0;x<x1;x++) {
            int u=Math.Clamp((int)((x+.5f-left)/(2*radius)*texture.Width),0,texture.Width-1);
            int v=Math.Clamp((int)((y+.5f-top)/(2*radius)*texture.Height),0,texture.Height-1);
            int i=(v*texture.Width+u)*4;
            float opacity=Math.Clamp(texture.Rgba[i+3]/255f*lamp.Strength,0,1);
            if(opacity>0)Blend(pixels,(y*frame.Width+x)*4,texture.Rgba[i+2]*lamp.Colour.B,
                texture.Rgba[i+1]*lamp.Colour.G,texture.Rgba[i]*lamp.Colour.R,opacity);
        }
    }

    // Both the native plate and the final placement PNG carry straight alpha.
    static void Blend(byte[] pixels,int i,float b,float g,float r,float a)
    {
        float underneath=pixels[i+3]/255f*(1-a),alpha=a+underneath;
        pixels[i]=(byte)Math.Clamp(MathF.Round((a*b+underneath*pixels[i])/alpha),0,255);
        pixels[i+1]=(byte)Math.Clamp(MathF.Round((a*g+underneath*pixels[i+1])/alpha),0,255);
        pixels[i+2]=(byte)Math.Clamp(MathF.Round((a*r+underneath*pixels[i+2])/alpha),0,255);
        pixels[i+3]=(byte)MathF.Round(255*alpha);
    }
}
