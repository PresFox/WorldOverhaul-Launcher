using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace WorldOverhaul.Injector;

internal sealed class LanePropPlacementStrip : Border, IDisposable
{
    internal const double PixelsPerMetre=LaneLightPlacementStrip.PixelsPerMetre;
    private readonly RoadLayoutDraft layout;
    private readonly RoadLane lane;
    private readonly LanePropKind kind;
    private readonly Image image=new(){Stretch=Stretch.None,HorizontalAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Top};
    private RoadLayoutRenderer renderer=new();
    private Bitmap? bitmap;
    private LanePropPlacement? placement;
    private bool disposed;
    internal bool HasTopPreview {get;private set;}
    internal double PresetAcross(double fraction)=>renderer.LanePresetAcross(lane.Width,fraction);
    internal double MarkerAcross=>placement==null?double.NaN:layout.LaneCenter(lane)+(placement.Position switch {
        "LEFT"=>-lane.Width/2+placement.Offset,"RIGHT"=>lane.Width/2-placement.Offset,_=>placement.Offset});
    internal LanePropPlacementStrip(RoadLayoutDraft layout,RoadLane lane,LanePropKind kind)
    {
        this.layout=layout;this.lane=lane;this.kind=kind;Name=kind==LanePropKind.Barrier?"LaneBarrierStrip":"LaneFurnitureStrip";
        Height=RoadLayoutRenderer.LanePlacementHeight(layout,lane,PixelsPerMetre)+2;
        MinWidth=260;BorderThickness=new(1);BorderBrush=Brush.Parse("#B9B39D");CornerRadius=new(3);ClipToBounds=true;Child=image;
        SizeChanged+=(_,_)=>Draw();
    }
    internal void SetPlacement(LanePropPlacement? value,bool reloadAssets=false)
    {
        placement=value;
        if(reloadAssets){renderer.Dispose();renderer=new();}
        Draw();
    }
    private void Draw()
    {
        if(disposed)return;
        Height=RoadLayoutRenderer.LanePlacementHeight(layout,lane,PixelsPerMetre)+2;
        byte[] png=renderer.PropPlacement(layout,lane,placement,placement==null?null:layout.PropFor(kind,placement.CatalogueId),Math.Max(258,(int)(Bounds.Width-2)),PixelsPerMetre,out bool top,kind);
        var next=new Bitmap(new MemoryStream(png));image.Source=next;bitmap?.Dispose();bitmap=next;HasTopPreview=top;
        ToolTip.SetTip(this,placement==null?"Select a model to position on this lane.":top?"The blue outline marks the authored base. Use the arrows to move it across the lane.":"The blue dot marks the base. A top preview is unavailable.");
    }
    public void Dispose(){disposed=true;image.Source=null;bitmap?.Dispose();bitmap=null;renderer.Dispose();}
}
