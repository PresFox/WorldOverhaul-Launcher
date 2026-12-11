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

    internal static byte[] Electricity(SKBitmap subject,double capacity,string runtimeRoot)
    {
        string framePath=Path.Combine(Directory.GetParent(runtimeRoot)!.FullName,"media_soviet","editor","blanksquare.png");
        if(!File.Exists(framePath))throw new IOException("Cannot generate the icon: the game's parchment template is missing: "+framePath);
        using var bitmap=SKBitmap.Decode(Prepare(File.ReadAllBytes(framePath)));
        using var canvas=new SKCanvas(bitmap);
        var plaque=new SKRect(Padding+3,Padding+3,Size-Padding-3,Padding+24);
        var modelArea=new SKRect(plaque.Left,plaque.Bottom+2,plaque.Right,Size-Padding-3);
        var source=VisibleBounds(subject);
        using var paint=new SKPaint {IsAntialias=true,FilterQuality=SKFilterQuality.Medium};
        canvas.DrawBitmap(subject,source,modelArea.AspectFit(source.Size),paint);

        paint.Color=new SKColor(52,37,29);
        canvas.DrawRoundRect(plaque,2,2,paint);
        using var face=SKTypeface.FromFamilyName("Arial",SKFontStyle.Bold);
        paint.Typeface=face;paint.TextSize=21;paint.Color=SKColors.White;
        string label=capacity.ToString("G",System.Globalization.CultureInfo.InvariantCulture)+" MW";
        SKRect ink=default;
        paint.MeasureText(label,ref ink);
        paint.TextSize*=Math.Min(1,Math.Min((plaque.Width-5)/ink.Width,(plaque.Height-4)/ink.Height));
        paint.MeasureText(label,ref ink);
        canvas.DrawText(label,plaque.MidX-ink.MidX,plaque.MidY-ink.MidY,paint);
        using var image=SKImage.FromBitmap(bitmap);
        using var encoded=image.Encode(SKEncodedImageFormat.Png,100);
        return encoded.ToArray();
    }

    static SKRect VisibleBounds(SKBitmap source)
    {
        int left=source.Width,top=source.Height,right=-1,bottom=-1;
        for(int y=0;y<source.Height;y++)for(int x=0;x<source.Width;x++) {
            if(source.GetPixel(x,y).Alpha==0)continue;
            left=Math.Min(left,x);top=Math.Min(top,y);right=Math.Max(right,x);bottom=Math.Max(bottom,y);
        }
        if(right<left)throw new IOException("The icon image contains no visible artwork.");
        return new(left,top,right+1,bottom+1);
    }

    internal static byte[] Prepare(byte[] bytes,bool keepFrame=false)
    {
        if(bytes.Length>MaxBytes||bytes.Length<8||!bytes.AsSpan(0,8).SequenceEqual(new byte[]{137,80,78,71,13,10,26,10}))throw new IOException("Select a PNG icon up to 8 MiB.");
        using var data=SKData.CreateCopy(bytes);
        using var codec=SKCodec.Create(data);
        if(codec==null||codec.EncodedFormat!=SKEncodedImageFormat.Png)throw new IOException("The selected PNG cannot be read.");
        int width=codec.Info.Width,height=codec.Info.Height;
        if(width!=height)throw new IOException("The PNG must be square (equal width and height).");
        if(width is <1 or >4096||height is <1 or >4096)throw new IOException("The PNG must be between 1 and 4096 pixels on each side.");
        using var source=SKBitmap.Decode(bytes);
        if(source==null)throw new IOException("The selected PNG cannot be decoded.");
        var bounds=keepFrame?new SKRect(0,0,width,height):VisibleBounds(source);
        int inset=keepFrame?0:Padding;
        float contentWidth=bounds.Width,contentHeight=bounds.Height;
        float scale=(Size-2*inset)/Math.Max(contentWidth,contentHeight);
        float outputWidth=contentWidth*scale,outputHeight=contentHeight*scale;
        using var output=new SKBitmap(new SKImageInfo(Size,Size,SKColorType.Rgba8888,SKAlphaType.Premul));
        using(var canvas=new SKCanvas(output)) {
            canvas.Clear(SKColors.Transparent);
            using var paint=new SKPaint {IsAntialias=true,FilterQuality=SKFilterQuality.High};
            // Clip the artwork box so interpolation cannot bleed into the transparent border.
            canvas.ClipRect(new SKRect(inset,inset,Size-inset,Size-inset));
            canvas.DrawBitmap(source,bounds,new SKRect((Size-outputWidth)/2,(Size-outputHeight)/2,(Size+outputWidth)/2,(Size+outputHeight)/2),paint);
        }
        using var image=SKImage.FromBitmap(output);using var encoded=image.Encode(SKEncodedImageFormat.Png,100);
        return encoded.ToArray();
    }
}
