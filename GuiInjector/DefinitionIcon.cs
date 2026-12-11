using SkiaSharp;
namespace WorldOverhaul.Injector;
internal static class DefinitionIcon
{
    internal static byte[] Overlay(byte[] bare,byte[] overlay)
    {
        using var bitmap=SKBitmap.Decode(bare)??throw new IOException("Invalid base icon.");
        using var badge=SKBitmap.Decode(overlay)??throw new IOException("Invalid electric overlay.");
        int right=0,bottom=0;
        for(int y=0;y<bitmap.Height;y++)for(int x=0;x<bitmap.Width;x++)if(bitmap.GetPixel(x,y).Alpha!=0){right=Math.Max(right,x+1);bottom=Math.Max(bottom,y+1);}
        using(var canvas=new SKCanvas(bitmap)) {using var paint=new SKPaint {IsAntialias=true,FilterQuality=SKFilterQuality.High};canvas.DrawBitmap(badge,new SKRect(right-25,bottom-25,right,bottom),paint);}
        using var image=SKImage.FromBitmap(bitmap);using var encoded=image.Encode(SKEncodedImageFormat.Png,100);return encoded.ToArray();
    }
    internal const int Size=96, Padding=8, MaxBytes=8*1024*1024;

    internal static byte[] FromFootpathFrame(byte[] frame,string definitionText,string runtimeRoot)
    {
        if(frame.Length==0||frame.Length>MaxBytes)throw new IOException("The footpath viewer returned an invalid image.");
        using var data=SKData.CreateCopy(frame);
        using var codec=SKCodec.Create(data);
        if(codec==null||codec.Info.Width!=codec.Info.Height||codec.Info.Width is < 80 or > 4096)
            throw new IOException("The footpath viewer must return a square photo.");
        using var source=SKBitmap.Decode(codec)??throw new IOException("Could not read the footpath photo.");
        using var icon=new SKBitmap(new SKImageInfo(Size,Size,SKColorType.Rgba8888,SKAlphaType.Premul));
        using(var canvas=new SKCanvas(icon)) {
            canvas.Clear(SKColors.Transparent);
            // A narrow warm rim separates the grassy scene from the menu, like
            // the native footpath icons. The 8 px exterior stays transparent.
            var rim=new SKRect(Padding,Padding,Size-Padding,Size-Padding);
            using var paint=new SKPaint {Color=new SKColor(151,113,94)};
            canvas.DrawRect(rim,paint);
            rim.Inflate(-1,-1);
            paint.Color=new SKColor(182,137,108);
            canvas.DrawRect(rim,paint);
            rim.Inflate(-2,-2);
            paint.Color=SKColors.White;
            paint.FilterQuality=SKFilterQuality.Medium; // Mipmapped reduction preserves paving and thin lamp posts.
            canvas.DrawBitmap(source,rim,paint);
            if(InfrastructureDefinitions.Directives(definitionText).Any(d=>d.Key=="$TREE")) {
                string path=Path.Combine(runtimeRoot,"vfx","infrastructure","icon_overlays","tree.png");
                using var tree=SKBitmap.Decode(path)??throw new IOException("Could not read the tree icon overlay: "+path);
                const int size=20,inset=1;
                var corner=new SKRect(rim.Right-inset-size,rim.Bottom-inset-size,rim.Right-inset,rim.Bottom-inset);
                canvas.DrawBitmap(tree,corner,paint);
            }
        }
        using var image=SKImage.FromBitmap(icon);
        using var png=image.Encode(SKEncodedImageFormat.Png,100);
        return png.ToArray();
    }

    internal static byte[] FromElectricityPreview(string path,string? capacity,string runtimeRoot)
    {
        var file=new FileInfo(path);
        if(!file.Exists)throw new IOException("The electricity model’s catalogue preview is missing.");
        if(file.Length>MaxBytes)throw new IOException("The catalogue preview exceeds 8 MiB.");
        byte[] art=Prepare(File.ReadAllBytes(path),requireSquare:false);
        // The native blank tile supplies the parchment and its worn border.
        string framePath=Path.Combine(Directory.GetParent(runtimeRoot)!.FullName,"media_soviet","editor","blanksquare.png");
        if(!File.Exists(framePath))throw new IOException("Cannot generate the icon: the game's parchment template is missing: "+framePath+". Restore that game file or use Edit icon to import a PNG. The current icon has been kept.");
        using var bitmap=SKBitmap.Decode(Prepare(File.ReadAllBytes(framePath)));
        using var subject=SKBitmap.Decode(art);
        using var canvas=new SKCanvas(bitmap);
        using(var subjectPaint=new SKPaint {IsAntialias=true,FilterQuality=SKFilterQuality.Medium})
            canvas.DrawBitmap(subject,new SKRect(Padding,Padding,Size-Padding,Size-Padding),
                new SKRect(Padding+4,Padding+4,Size-Padding-4,Size-Padding-4),subjectPaint);
        if(decimal.TryParse(capacity,System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out var mw))
        {
            using var paint=new SKPaint {IsAntialias=true,TextSize=23,TextAlign=SKTextAlign.Center,Typeface=SKTypeface.Default};
            string label=mw.ToString("G29",System.Globalization.CultureInfo.InvariantCulture);
            float width=paint.MeasureText(label);
            if(width>Size-2*Padding-4)paint.TextSize*=(Size-2*Padding-4)/width;
            paint.Color=SKColors.Black;paint.Style=SKPaintStyle.Stroke;paint.StrokeWidth=3;paint.StrokeJoin=SKStrokeJoin.Round;
            canvas.DrawText(label,Size/2,Size-Padding-3,paint);
            paint.Style=SKPaintStyle.Fill;paint.Color=SKColors.White;
            canvas.DrawText(label,Size/2,Size-Padding-3,paint);
        }
        using var image=SKImage.FromBitmap(bitmap);
        using var encoded=image.Encode(SKEncodedImageFormat.Png,100);
        return encoded.ToArray();
    }

    internal static byte[] Prepare(byte[] bytes)=>Prepare(bytes,requireSquare:true);

    static byte[] Prepare(byte[] bytes,bool requireSquare)
    {
        if(bytes.Length>MaxBytes||bytes.Length<8||!bytes.AsSpan(0,8).SequenceEqual(new byte[]{137,80,78,71,13,10,26,10}))throw new IOException("Select a PNG icon up to 8 MiB.");
        using var data=SKData.CreateCopy(bytes);
        using var codec=SKCodec.Create(data);
        if(codec==null||codec.EncodedFormat!=SKEncodedImageFormat.Png)throw new IOException("The selected PNG cannot be read.");
        int width=codec.Info.Width,height=codec.Info.Height;
        if(requireSquare&&width!=height)throw new IOException("The PNG must be square (equal width and height).");
        if(width is <1 or >4096||height is <1 or >4096)throw new IOException("The PNG must be between 1 and 4096 pixels on each side.");
        using var source=SKBitmap.Decode(bytes);
        if(source==null)throw new IOException("The selected PNG cannot be decoded.");
        int left=width,top=height,right=-1,bottom=-1;
        for(int y=0;y<height;y++)for(int x=0;x<width;x++) {
            if(source.GetPixel(x,y).Alpha==0)continue;
            left=Math.Min(left,x);top=Math.Min(top,y);right=Math.Max(right,x);bottom=Math.Max(bottom,y);
        }
        if(right<left)throw new IOException("The PNG is completely transparent. Choose an icon with visible artwork.");
        float contentWidth=right-left+1,contentHeight=bottom-top+1;
        float scale=(Size-2*Padding)/Math.Max(contentWidth,contentHeight);
        float outputWidth=contentWidth*scale,outputHeight=contentHeight*scale;
        using var output=new SKBitmap(new SKImageInfo(Size,Size,SKColorType.Rgba8888,SKAlphaType.Premul));
        using(var canvas=new SKCanvas(output)) {
            canvas.Clear(SKColors.Transparent);
            using var paint=new SKPaint {IsAntialias=true,FilterQuality=SKFilterQuality.High};
            // Clip the artwork box so interpolation cannot bleed into the transparent border.
            canvas.ClipRect(new SKRect(Padding,Padding,Size-Padding,Size-Padding));
            canvas.DrawBitmap(source,new SKRect(left,top,right+1,bottom+1),new SKRect((Size-outputWidth)/2,(Size-outputHeight)/2,(Size+outputWidth)/2,(Size+outputHeight)/2),paint);
        }
        using var image=SKImage.FromBitmap(output);using var encoded=image.Encode(SKEncodedImageFormat.Png,100);
        return encoded.ToArray();
    }
}
