using System.Buffers.Binary;
using SkiaSharp;

namespace WorldOverhaul.Injector;

internal static class SurfaceMaterialPreviewTests
{
    internal static void Run(string output,string runtimeRoot)
    {
        // Self-contained DDS fixtures never change installed assets.
        string folder=Path.Combine(output,"surface-preview-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        string diffuse=Path.Combine(folder,"diffuse.dds"),specular=Path.Combine(folder,"specular.dds"),bump=Path.Combine(folder,"bump.dds");
        File.WriteAllBytes(diffuse,Dds(125,105,85,137));
        File.WriteAllBytes(specular,Dds(220,220,220,255));
        File.WriteAllBytes(bump,Dds(128,128,255,255));
        var draft=new SurfaceDraft{DiffusePath=diffuse,SpecularPath=specular,BumpPath=bump};
        using var renderer=new SurfaceMaterialPreview();
        byte[] baseline=renderer.Render(draft);
        Check(baseline.SequenceEqual(renderer.Render(draft)),"Repeated preview is not deterministic.");
        using(var image=SKBitmap.Decode(baseline))
        {
            Check(image.Width==320&&image.Height==240,"Preview size changed.");
            Check(Math.Abs(image.GetPixel(160,120).Alpha-137)<=1,"Diffuse alpha was lost.");
        }
        void Different(string name,Action change,Action restore)
        {
            change();byte[] result=renderer.Render(draft);restore();
            Check(!baseline.SequenceEqual(result),name+" did not affect preview.");
            Check(baseline.SequenceEqual(renderer.Render(draft)),name+" restore differed from baseline.");
            File.WriteAllBytes(Path.Combine(folder,name+".png"),result);
        }
        Different("diffuse",()=>draft.DiffuseStrength=0,()=>draft.DiffuseStrength=1);
        Different("specular",()=>draft.SpecularStrength=0,()=>draft.SpecularStrength=.4);
        Different("ambient",()=>draft.AmbientStrength=0,()=>draft.AmbientStrength=1);
        Different("power",()=>draft.SpecularPower=128,()=>draft.SpecularPower=18);
        // Same path and length, new timestamp: stale decoded data must be replaced.
        DateTime old=File.GetLastWriteTimeUtc(specular);
        File.WriteAllBytes(specular,Dds(0,0,0,255));File.SetLastWriteTimeUtc(specular,old.AddSeconds(5));
        Check(!baseline.SequenceEqual(renderer.Render(draft)),"Specular map cache did not invalidate.");
        draft.SpecularPower=double.NaN;
        Reject(()=>renderer.Render(draft));draft.SpecularPower=18;
        draft.DiffuseColor=[1,1];Reject(()=>renderer.Render(draft));draft.DiffuseColor=[1,1,1,1];
        string bad=Path.Combine(folder,"bad.dds");
        byte[] oversized=Dds(1,1,1,255);Put(oversized,12,uint.MaxValue);File.WriteAllBytes(bad,oversized);
        draft.DiffusePath=bad;Reject(()=>renderer.Render(draft));
        File.WriteAllBytes(Path.Combine(folder,"baseline.png"),baseline);
        renderer.Dispose();
        try{renderer.Render(draft);throw new Exception("Disposed renderer was accepted.");}catch(ObjectDisposedException){}
        Console.WriteLine("PASS: deterministic material preview, four sliders, alpha, specular map cache invalidation, malformed inputs and disposal. Fixtures: "+folder);
    }

    private static void Check(bool condition,string message){if(!condition)throw new Exception(message);}
    private static void Reject(Action action){try{action();}catch(InvalidDataException){return;}throw new Exception("Invalid preview input was accepted.");}
    private static void Put(byte[] data,int at,uint value)=>BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(at),value);
    private static byte[] Dds(byte r,byte g,byte b,byte alpha)
    {
        byte[] data=new byte[128+4*4*4];
        Put(data,0,0x20534444);Put(data,4,124);Put(data,8,0x100f);Put(data,12,4);Put(data,16,4);Put(data,20,16);
        Put(data,76,32);Put(data,80,0x41);Put(data,88,32);Put(data,92,0xff);Put(data,96,0xff00);Put(data,100,0xff0000);Put(data,104,0xff000000);Put(data,108,0x1000);
        for(int i=128;i<data.Length;i+=4){data[i]=r;data[i+1]=g;data[i+2]=b;data[i+3]=alpha;}
        return data;
    }
}
