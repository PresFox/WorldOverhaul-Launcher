using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace WorldOverhaul.Injector;

internal sealed class LaneTreePlacementStrip : Border, IDisposable
{
    internal const double PixelsPerMetre=LaneLightPlacementStrip.PixelsPerMetre;
    private readonly RoadLayoutDraft layout;
    private readonly RoadLane lane;
    private readonly Image image=new() {Stretch=Stretch.None,HorizontalAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Top};
    private RoadLayoutRenderer renderer=new();
    private Bitmap? bitmap;
    private LaneTreePlacement? tree;
    private TreeContentEntry? entry;
    private RoadContentEntry? hole;
    private bool disposed;
    internal bool HasTopPreview {get;private set;}
    internal double PresetAcross(double fraction)=>renderer.LanePresetAcross(lane.Width,fraction);
    internal double MarkerAcross=>tree==null?double.NaN:layout.LaneCenter(lane)+(tree.Position switch {
        "LEFT"=>-lane.Width/2+tree.Offset,"RIGHT"=>lane.Width/2-tree.Offset,_=>tree.Offset});

    internal LaneTreePlacementStrip(RoadLayoutDraft layout,RoadLane lane)
    {
        this.layout=layout;this.lane=lane;Name="LaneTreeStrip";
        Height=RoadLayoutRenderer.LanePlacementHeight(layout,lane,PixelsPerMetre)+2;
        MinWidth=260;BorderThickness=new(1);BorderBrush=Brush.Parse("#B9B39D");CornerRadius=new(3);ClipToBounds=true;Child=image;
        SizeChanged+=(_,_)=>Draw();
    }
    internal void SetTree(LaneTreePlacement? placement,TreeContentEntry? treeEntry,RoadContentEntry? treeHole,bool reloadAssets=false)
    {
        tree=placement;entry=treeEntry;hole=treeHole;
        if(reloadAssets){renderer.Dispose();renderer=new();}
        Draw();
    }
    private void Draw()
    {
        if(disposed)return;
        Height=RoadLayoutRenderer.LanePlacementHeight(layout,lane,PixelsPerMetre)+BorderThickness.Top+BorderThickness.Bottom;
        int width=Math.Max(258,(int)(Bounds.Width-BorderThickness.Left-BorderThickness.Right));
        byte[] png=renderer.TreePlacement(layout,lane,tree,entry,hole,width,PixelsPerMetre,out bool top);
        using var stream=new MemoryStream(png);var next=new Bitmap(stream);
        image.Source=next;bitmap?.Dispose();bitmap=next;HasTopPreview=top;
        ToolTip.SetTip(this,tree==null?"Select a tree to position on this lane. Other lane items remain visible."
            :top?"The blue outline marks the tree base (a dot on older previews). Use the arrows to move it across the lane. The tree is shown at mature size."
            :"The blue dot marks the tree base. A top preview is unavailable for this tree.");
    }
    public void Dispose(){if(disposed)return;disposed=true;image.Source=null;bitmap?.Dispose();bitmap=null;renderer.Dispose();}
}
