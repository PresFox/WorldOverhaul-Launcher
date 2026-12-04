using SkiaSharp;
namespace WorldOverhaul.Injector;
internal static class DefinitionIconTests
{
    private static void Check(bool value,string message){if(!value)throw new Exception(message);}
    private static byte[] Png(int width,int height,bool transparent=false)
    {
        using var bitmap=new SKBitmap(new SKImageInfo(width,height,SKColorType.Rgba8888,SKAlphaType.Premul));
        using(var canvas=new SKCanvas(bitmap))canvas.Clear(transparent?SKColors.Transparent:new SKColor(220,50,20,128));
        using var image=SKImage.FromBitmap(bitmap);using var data=image.Encode(SKEncodedImageFormat.Png,100);return data.ToArray();
    }
    private static void Reject(byte[] bytes){try{DefinitionIcon.Prepare(bytes);}catch(IOException){return;}throw new Exception("Invalid icon accepted");}
    internal static void Run(string root)
    {
        byte[] original=Png(256,256),prepared=DefinitionIcon.Prepare(original);
        using var icon=SKBitmap.Decode(prepared);Check(icon.Width==96&&icon.Height==96,"Wrong output dimensions");
        for(int y=0;y<96;y++)for(int x=0;x<96;x++)if(x<8||x>=88||y<8||y>=88)Check(icon.GetPixel(x,y).Alpha==0,"Padding is not transparent");
        Check(Math.Abs(icon.GetPixel(48,48).Alpha-128)<=1,"Alpha lost during resize");
        Check(icon.GetPixel(8,8).Alpha>0&&icon.GetPixel(87,87).Alpha>0,"Artwork did not fill 80px area");
        Check(DefinitionIcon.Prepare(prepared).SequenceEqual(prepared),"Already padded icon gets padded twice");
        using var square=new SKBitmap(new SKImageInfo(256,256,SKColorType.Rgba8888,SKAlphaType.Premul));
        using(var canvas=new SKCanvas(square)){canvas.Clear(SKColors.Transparent);using var paint=new SKPaint{Color=SKColors.Red};canvas.DrawRect(new SKRect(20,30,180,110),paint);}
        using(var image=SKImage.FromBitmap(square))using(var data=image.Encode(SKEncodedImageFormat.Png,100))using(var result=SKBitmap.Decode(DefinitionIcon.Prepare(data.ToArray()))) {
            Check(result.GetPixel(48,27).Alpha==0&&result.GetPixel(48,28).Alpha>0&&result.GetPixel(48,67).Alpha>0&&result.GetPixel(48,68).Alpha==0,"Artwork aspect ratio/centering changed");
        }
        Reject(Png(256,128));Reject(Png(32,32,true));Reject([1,2,3]);Reject(new byte[DefinitionIcon.MaxBytes+1]);
        Check(SKBitmap.Decode(DefinitionIcon.Prepare(Png(1,1))).Width==96,"Small square not upscaled");
        File.WriteAllBytes(Path.Combine(root,"prepared-icon.png"),prepared);
        Console.WriteLine("PASS: square PNG validation, 96px output, 8px transparent border, alpha/aspect preservation, existing padding, tiny input and rejected empty/non-square/invalid/oversized input.");
    }
}
