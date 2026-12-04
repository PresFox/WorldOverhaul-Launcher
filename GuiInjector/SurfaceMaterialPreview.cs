using System.Buffers.Binary;
using System.Numerics;
using SkiaSharp;
using WorldOverhaul.BuildingEditor.Formats;

namespace WorldOverhaul.Injector;

// Editor-only lighting illustration, not a reconstruction of the C3D shader.
// One instance belongs to one dialog; call Render/Dispose on its UI thread.
internal sealed class SurfaceMaterialPreview : IDisposable
{
    internal const int Width=320, Height=240;
    private const int MaxBytes=64*1024*1024;
    private sealed record Texture(string Path,long Length,DateTime Modified,byte[] Pixels,Vector3[] Normals);
    private readonly List<Texture> textures=[];
    private bool disposed;
    private static readonly Vector3 Light=Vector3.Normalize(new(-.3f,.4f,1));
    private static readonly Vector3[] HalfVectors=CreateHalfVectors();

    // Apply only the difference from the opening material to the authored preview.
    // An unchanged material therefore reproduces the reference exactly.
    internal static byte[] AdjustReference(byte[] reference,byte[] baseline,byte[] current)
    {
        using var source=SKBitmap.Decode(reference);
        using var before=SKBitmap.Decode(baseline);
        using var after=SKBitmap.Decode(current);
        using var result=new SKBitmap(Width,Height);
        using(var canvas=new SKCanvas(result)) {
            double scale=Math.Max((double)Width/source.Width,(double)Height/source.Height);
            float w=(float)(source.Width*scale),h=(float)(source.Height*scale);
            using var paint=new SKPaint {FilterQuality=SKFilterQuality.High};
            canvas.DrawBitmap(source,new SKRect((Width-w)/2,(Height-h)/2,(Width+w)/2,(Height+h)/2),paint);
        }
        for(int y=0;y<Height;y++)for(int x=0;x<Width;x++) {
            var r=result.GetPixel(x,y);var b=before.GetPixel(x,y);var a=after.GetPixel(x,y);
            byte Adjust(byte value,byte oldValue,byte newValue)=>(byte)Math.Clamp(value+newValue-oldValue,0,255);
            result.SetPixel(x,y,new SKColor(Adjust(r.Red,b.Red,a.Red),Adjust(r.Green,b.Green,a.Green),Adjust(r.Blue,b.Blue,a.Blue),r.Alpha));
        }
        using var image=SKImage.FromBitmap(result);using var data=image.Encode(SKEncodedImageFormat.Png,100);return data.ToArray();
    }

    internal byte[] Render(SurfaceDraft draft,double exposure=1)
    {
        ObjectDisposedException.ThrowIf(disposed,this);
        ArgumentNullException.ThrowIfNull(draft);
        Validate(exposure,.01,10,"Preview exposure");
        Validate(draft.DiffuseStrength,0,2,"Diffuse brightness");
        Validate(draft.SpecularStrength,0,2,"Specular strength");
        Validate(draft.AmbientStrength,0,2,"Ambient brightness");
        Validate(draft.SpecularPower,1,128,"Specular power");
        foreach(var color in new[]{draft.DiffuseColor,draft.SpecularColor,draft.AmbientColor})
        {
            if(color==null||color.Length!=4)throw new InvalidDataException("Material colors must have four channels.");
            foreach(double value in color)Validate(value,0,2,"Material color");
        }
        var diffuse=Load(draft.DiffusePath);
        var specular=string.IsNullOrWhiteSpace(draft.SpecularPath)?null:Load(draft.SpecularPath);
        var bump=string.IsNullOrWhiteSpace(draft.BumpPath)?null:Load(draft.BumpPath);
        using var bitmap=new SKBitmap(new SKImageInfo(Width,Height,SKColorType.Rgba8888,SKAlphaType.Unpremul));
        for(int y=0;y<Height;y++)for(int x=0;x<Width;x++)
        {
            int pixel=y*Width+x,at=pixel*4;
            Vector3 normal=bump?.Normals[pixel]??Vector3.UnitZ;
            double lambert=Math.Max(0,Vector3.Dot(normal,Light));
            double highlight=Math.Pow(Math.Max(0,Vector3.Dot(normal,HalfVectors[pixel])),draft.SpecularPower);
            byte Channel(int c)
            {
                double albedo=diffuse.Pixels[at+c]/255.0;
                double mask=(specular?.Pixels[at+c]??255)/255.0;
                double radiance=albedo*(.22*draft.AmbientColor[c]*draft.AmbientStrength+
                    .8*lambert*draft.DiffuseColor[c]*draft.DiffuseStrength)+
                    1.5*mask*highlight*draft.SpecularColor[c]*draft.SpecularStrength;
                // Soft exposure keeps slider changes visible even on bright textures.
                return (byte)Math.Round(255*(1-Math.Exp(-radiance*exposure)));
            }
            byte alpha=(byte)Math.Round(diffuse.Pixels[at+3]*Math.Clamp(draft.DiffuseColor[3],0,1));
            bitmap.SetPixel(x,y,new SKColor(Channel(0),Channel(1),Channel(2),alpha));
        }
        using var image=SKImage.FromBitmap(bitmap);
        using var data=image.Encode(SKEncodedImageFormat.Png,100);
        return data.ToArray();
    }

    private Texture Load(string path)
    {
        if(string.IsNullOrWhiteSpace(path))throw new InvalidDataException("Choose a diffuse DDS texture to preview.");
        string full=Path.GetFullPath(path);
        var info=new FileInfo(full);
        if(!info.Exists)throw new FileNotFoundException("The preview texture is missing.",full);
        if(info.Length<128||info.Length>MaxBytes)throw new InvalidDataException("Preview DDS files must be between 128 bytes and 64 MiB.");
        int found=textures.FindIndex(t=>string.Equals(t.Path,full,StringComparison.OrdinalIgnoreCase));
        if(found>=0)
        {
            Texture cached=textures[found];textures.RemoveAt(found);
            if(cached.Length==info.Length&&cached.Modified==info.LastWriteTimeUtc){textures.Add(cached);return cached;}
        }
        // Bound the read even if the file changes after the metadata check.
        using var stream=new FileStream(full,FileMode.Open,FileAccess.Read,FileShare.Read);
        long length=stream.Length;
        if(length<128||length>MaxBytes)throw new InvalidDataException("Preview DDS file size is invalid.");
        byte[] bytes=new byte[(int)length];stream.ReadExactly(bytes);
        uint h=BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(12));
        uint w=BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(16));
        if(w==0||h==0||w>4096||h>4096||(ulong)w*h>4*1024*1024)
            throw new InvalidDataException("Preview DDS dimensions exceed the four-million-pixel limit.");
        RgbaImage decoded=DdsImage.Decode(bytes,Path.GetFileName(full));
        // Cache only the small preview, not the full-resolution decoded maps.
        var pixels=new byte[Width*Height*4];
        double scale=Math.Max(Width/(double)decoded.Width,Height/(double)decoded.Height);
        double cropX=(decoded.Width-Width/scale)*.5,cropY=(decoded.Height-Height/scale)*.5;
        for(int y=0;y<Height;y++)for(int x=0;x<Width;x++)
        {
            int sx=Math.Min(decoded.Width-1,(int)(cropX+(x+.5)/scale));
            int sy=Math.Min(decoded.Height-1,(int)(cropY+(y+.5)/scale));
            decoded.Pixel(sx,sy).CopyTo(pixels.AsSpan((y*Width+x)*4,4));
        }
        var texture=new Texture(full,length,info.LastWriteTimeUtc,pixels,CreateNormals(pixels));
        if(textures.Count==3)textures.RemoveAt(0);
        textures.Add(texture);return texture;
    }

    private static Vector3[] CreateNormals(byte[] pixels)
    {
        // Blue-biased maps are treated as tangent-space normals. Other maps use
        // luminance gradients as height; this intentionally does not guess C3D's
        // packed-channel conventions. Constant white/black maps stay flat.
        long red=0,green=0,blue=0;
        for(int i=0;i<pixels.Length;i+=4){red+=pixels[i];green+=pixels[i+1];blue+=pixels[i+2];}
        bool normalMap=blue>red*1.15&&blue>green*1.15;
        var normals=new Vector3[Width*Height];
        float HeightAt(int x,int y){int i=(Math.Clamp(y,0,Height-1)*Width+Math.Clamp(x,0,Width-1))*4;return (pixels[i]+pixels[i+1]+pixels[i+2])/(3f*255);}
        for(int y=0;y<Height;y++)for(int x=0;x<Width;x++)
        {
            int i=(y*Width+x)*4;
            Vector3 n=normalMap?new((pixels[i]/255f*2-1)*.45f,(1-pixels[i+1]/255f*2)*.45f,Math.Max(.2f,pixels[i+2]/255f*2-1)):
                new((HeightAt(x-1,y)-HeightAt(x+1,y))*1.5f,(HeightAt(x,y+1)-HeightAt(x,y-1))*1.5f,1);
            normals[y*Width+x]=Vector3.Normalize(n);
        }
        return normals;
    }

    private static Vector3[] CreateHalfVectors()
    {
        var result=new Vector3[Width*Height];
        // Perspective viewing direction across a flat plane makes the reflected
        // directional light form a highlight whose width shows specular power.
        for(int y=0;y<Height;y++)for(int x=0;x<Width;x++)
        {
            var view=Vector3.Normalize(new Vector3((.5f-x/(float)Width)*2.8f,(y/(float)Height-.5f)*2.1f,1.4f));
            result[y*Width+x]=Vector3.Normalize(Light+view);
        }
        return result;
    }

    private static void Validate(double value,double min,double max,string label)
    {
        if(!double.IsFinite(value)||value<min||value>max)throw new InvalidDataException($"{label} must be between {min} and {max}.");
    }
    public void Dispose(){textures.Clear();disposed=true;}
}
