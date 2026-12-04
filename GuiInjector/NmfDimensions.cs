using System.Buffers.Binary;
namespace WorldOverhaul.Injector;
internal static class NmfDimensions
{
    // Read-only subset of the existing nmf_tools/viewer layouts; never rewrite model data.
    internal static byte[] ScaleWidth(byte[] source,double factor)
    {
        if(!double.IsFinite(factor)||factor<=0)throw new IOException("Invalid width scale.");
        var before=Parse(source);byte[] result=(byte[])source.Clone();
        uint U(int at)=>BinaryPrimitives.ReadUInt32LittleEndian(source.AsSpan(at,4));
        float F(int at)=>BitConverter.UInt32BitsToSingle(U(at));
        void Write(int at,double value){float f=(float)value;if(!float.IsFinite(f))throw new IOException("Scaled model contains invalid values.");BinaryPrimitives.WriteSingleLittleEndian(result.AsSpan(at,4),f);}
        bool native=source.AsSpan().StartsWith("B3DMH\0"u8);int offset=checked((int)((20L+U(8)*64L+7)&~7L));
        for(int obj=0;obj<U(12);obj++) {
            int vertices=checked((int)U(offset+0xE8)),indices=checked((int)U(offset+0xEC));
            int positions=checked(offset+0x100+indices*2);if(!native)positions=(positions+3)&~3;
            double[] min=[double.PositiveInfinity,double.PositiveInfinity,double.PositiveInfinity],max=[double.NegativeInfinity,double.NegativeInfinity,double.NegativeInfinity];
            for(int i=0;i<vertices;i++) {
                int at=positions+i*12;Write(at,F(at)*factor);
                for(int axis=0;axis<3;axis++){double v=axis==0?BitConverter.ToSingle(result,at):F(at+axis*4);min[axis]=Math.Min(min[axis],v);max[axis]=Math.Max(max[axis],v);}
                // Normals use inverse transpose; tangents/bitangents use the forward transform.
                for(int stream=1;stream<4;stream++) {
                    int v=positions+stream*vertices*12+i*12;double x=F(v)*(stream==1?1/factor:factor),y=F(v+4),z=F(v+8);
                    double length=Math.Sqrt(x*x+y*y+z*z);if(!double.IsFinite(length)){if(stream==1)throw new IOException("Invalid NMF normal.");continue;} // Preserve undefined native tangents from degenerate UVs.
                    if(length>0){Write(v,x/length);Write(v+4,y/length);Write(v+8,z/length);}
                }
            }
            for(int axis=0;axis<3;axis++){Write(offset+0xC8+axis*4,min[axis]);Write(offset+0xD4+axis*4,max[axis]);}
            offset=checked(offset+(int)U(offset)-(native?4:0));
        }
        var after=Parse(result);
        if(Math.Abs(after.Width-before.Width*factor)>Math.Max(0.0001,before.Width*factor*0.000001)||after.Height!=before.Height||after.Length!=before.Length)throw new IOException("Model dimension verification failed.");
        return result;
    }
    internal static (double Width,double Height,double Length) Read(string path)
    {
        if(new FileInfo(path).Length>64*1024*1024)throw new IOException("NMF exceeds 64 MiB.");
        return Parse(File.ReadAllBytes(path));
    }
    internal static (double Width,double Height,double Length) Parse(byte[] bytes)
    {
        bool converted=bytes.AsSpan().StartsWith("fromObj\0"u8),native=bytes.AsSpan().StartsWith("B3DMH\0"u8);
        if(!converted&&!native)throw new IOException("Unsupported NMF signature.");
        uint U(long at){if(at<0||at+4>bytes.Length)throw new IOException("Truncated NMF.");return BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan((int)at,4));}
        long materials=U(8),objects=U(12),offset=(20+materials*64+7)&~7L;
        if(objects==0||objects>10000||offset>bytes.Length)throw new IOException("Invalid NMF object table.");
        double[] min=[double.PositiveInfinity,double.PositiveInfinity,double.PositiveInfinity],max=[double.NegativeInfinity,double.NegativeInfinity,double.NegativeInfinity];
        for(int obj=0;obj<objects;obj++) {
            long size=U(offset),end=offset+size-(native?4:0),vertices=U(offset+0xE8),indices=U(offset+0xEC);
            // Native record lengths include a final four-byte boundary absent at EOF.
            if(obj==objects-1&&end==bytes.Length+4L&&U(16)==bytes.Length)end=bytes.Length;
            if(end<=offset+0x100||end>bytes.Length||U(offset+0xF8)!=0x4013A||vertices==0||vertices>65536)throw new IOException("Unsupported or invalid NMF mesh record.");
            long positions=offset+0x100+indices*2;if(converted)positions=(positions+3)&~3L;
            if(positions+vertices*56>end)throw new IOException("NMF vertex streams exceed mesh record.");
            for(long i=0;i<vertices;i++)for(int axis=0;axis<3;axis++) {
                float value=BitConverter.UInt32BitsToSingle(U(positions+i*12+axis*4));
                if(!float.IsFinite(value))throw new IOException("NMF contains non-finite vertices.");min[axis]=Math.Min(min[axis],value);max[axis]=Math.Max(max[axis],value);
            }
            offset=end;
        }
        return(max[0]-min[0],max[1]-min[1],max[2]-min[2]);
    }
}
