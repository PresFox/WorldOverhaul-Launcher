using System.Text.Json;
using WorldOverhaul.BuildingEditor.Formats;
using WorldOverhaul.BuildingEditor.Formats.Convert;

namespace WorldOverhaul.Injector;

internal static class RoadBlueprint
{
    // SurfaceBlueprint already authors each catalogue's white/ink DDS. Compose
    // those authored images rather than converting the photographic previews
    // again, and reuse the editor's existing DDS codec/mipmap writer.
    internal static byte[] Generate(RoadLayoutDraft layout)
    {
        string root=Path.Combine(layout.Catalogue.Folder,"surfaces");
        using var document=JsonDocument.Parse(RoadText.BoundedText(Path.Combine(root,"surfaces.json")));
        var surfaces=document.RootElement.GetProperty("surfaces").EnumerateArray().ToDictionary(surface=>
            layout.IsGroundFootpath?CatalogueIdentity.FootpathReference(surface):CatalogueIdentity.Reference(surface));
        var loaded=new Dictionary<string,RgbaImage>();
        var lanes=new List<(double End,RgbaImage Image)>();
        double edge=0;
        foreach(var lane in layout.Lanes) {
            if(!loaded.TryGetValue(lane.Surface,out var image)) {
                if(!surfaces.TryGetValue(lane.Surface,out var surface)||!surface.TryGetProperty("blueprint",out var blueprint))
                    throw new IOException("The selected surface needs an authored blueprint: "+lane.Surface);
                string folder=Configuration.Within(root,surface.GetProperty("asset_directory").GetString()!);
                string path=Configuration.Within(folder,blueprint.GetString()!);
                if(new FileInfo(path).Length>64*1024*1024)throw new IOException("Surface blueprint exceeds 64 MiB.");
                image=DdsImage.Decode(File.ReadAllBytes(path),path);loaded.Add(lane.Surface,image);
            }
            edge+=lane.Width;lanes.Add((edge,image));
        }
        if(!double.IsFinite(edge)||edge<=0)throw new IOException("Cannot generate a blueprint without positive lane widths.");
        const int width=1024,height=2048;
        var pixels=new byte[width*height*4];
        int index=0;double start=0;
        for(int x=0;x<width;x++) {
            double position=(x+.5)*edge/width;
            while(index<lanes.Count-1&&position>=lanes[index].End){start=lanes[index].End;index++;}
            var (end,image)=lanes[index];
            int sx=Math.Clamp((int)((position-start)/(end-start)*image.Width),0,image.Width-1);
            for(int y=0;y<height;y++) {
                int sy=Math.Min(image.Height-1,y*image.Height/height);
                image.Pixel(sx,sy).CopyTo(pixels.AsSpan((y*width+x)*4,4));
            }
        }
        return DdsWriter.EncodeDxt5(new(width,height,pixels));
    }
}
