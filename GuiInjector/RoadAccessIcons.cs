using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Media;
using SkiaSharp;

namespace WorldOverhaul.Injector;

internal static class RoadAccessIcons
{
    // Small filled vector glyphs stay legible at preview scale and require no font.
    private static readonly Dictionary<string,(string Path,string Tip)> Symbols=new() {
        ["Pedestrians"]=("M12 2 A2 2 0 1 1 12 6 A2 2 0 1 1 12 2 Z M10 7 L14 7 L16 11 L20 13 L19 15 L14 12 L13 10 L13 15 L17 21 L15 23 L11 17 L9 23 L6 22 L9 14 L9 10 L6 13 L4 12 L7 8 Z","Pedestrians: people can walk along this lane."),
        ["Vehicles"]=("F0 M5 4 H19 L22 12 V20 H18 V18 H6 V20 H2 V12 Z M6 6 L4 12 H20 L18 6 Z M5 14 A1.5 1.5 0 1 0 5 17 A1.5 1.5 0 1 0 5 14 Z M19 14 A1.5 1.5 0 1 0 19 17 A1.5 1.5 0 1 0 19 14 Z","Road vehicles: all road vehicles."),
        ["ServiceVehicles"]=("F0 M1 6 H14 V9 H19 L23 14 V18 H21 A3.5 3.5 0 1 1 14 18 H10 A3.5 3.5 0 1 1 3 18 H1 Z M16 11 V14 H21 L18 11 Z M6.5 16.5 A1.5 1.5 0 1 0 6.5 19.5 A1.5 1.5 0 1 0 6.5 16.5 Z M17.5 16.5 A1.5 1.5 0 1 0 17.5 19.5 A1.5 1.5 0 1 0 17.5 16.5 Z M6 5 V3 Q8 0 10 3 V5 Z","Service vehicles"),
        ["Trams"]=("F0 M8 1 H16 V3 H18 Q20 3 20 6 V17 Q20 19 17 19 L21 23 H18 L16 21 H8 L6 23 H3 L7 19 Q4 19 4 17 V6 Q4 3 6 3 H8 Z M7 6 V12 H17 V6 Z M8 14 A1.5 1.5 0 1 0 8 17 A1.5 1.5 0 1 0 8 14 Z M16 14 A1.5 1.5 0 1 0 16 17 A1.5 1.5 0 1 0 16 14 Z","Trams: only trams. Other road vehicles need the road-vehicle permission."),
        ["SteamTrams"]=("F0 M10 4 C8 3 10 1 12 2 C13 0 15 0 16 1 C19 -1 21 3 18 4 Z M9 5 H15 L14 7 L20 9 V11 H19 V20 H17 L21 24 H18 L17 23 H7 L6 24 H3 L7 20 H5 V11 H4 V9 L10 7 Z M7 11 H11 V15 H7 Z M13 11 H17 V15 H13 Z M10.5 17.5 A1.5 1.5 0 1 0 13.5 17.5 A1.5 1.5 0 1 0 10.5 17.5 Z M9 20 H15 L16 21.5 H8 Z","Trams only"),
        ["PedestrianCrossing"]=("M12 1 A2 2 0 1 1 12 5 A2 2 0 1 1 12 1 Z M10 6 H14 L16 9 L20 11 L19 13 L14 10 L13 8 V12 L17 16 L15 18 L11 14 L9 18 L6 17 L9 11 V9 L6 11 L4 10 L7 7 Z M2 20 H6 L4 24 H0 Z M10 20 H14 L12 24 H8 Z M18 20 H22 L20 24 H16 Z","Pedestrian crossing: people can cross this lane."),
        ["Junction"]=("F0 M8 0 H16 V8 H24 V16 H16 V24 H8 V16 H0 V8 H8 Z M11 1 H13 V5 H11 Z M11 19 H13 V23 H11 Z M1 11 H5 V13 H1 Z M19 11 H23 V13 H19 Z","Junction: vehicles can cross this lane."),
        ["Divider"]=("M10 1 H14 Q16 1 16 3 V21 Q16 23 14 23 H10 Q8 23 8 21 V3 Q8 1 10 1 Z M1 1 H3 V6 H1 Z M1 9 H3 V15 H1 Z M1 18 H3 V23 H1 Z M21 1 H23 V6 H21 Z M21 9 H23 V15 H21 Z M21 18 H23 V23 H21 Z","Divider lanes: strips that separate traffic lanes."),
        ["Trolley"]=("F0 M0 0 H24 V2 H0 Z M3 2 H5 L10 8 H8 Z M19 2 H21 L16 8 H14 Z M7 8 H17 Q21 8 21 12 V20 Q21 22 19 22 V24 H16 V22 H8 V24 H5 V22 Q3 22 3 20 V12 Q3 8 7 8 Z M6 11 H18 V16 H6 Z M6 18 H9 V20 H6 Z M15 18 H18 V20 H15 Z","Trolley lanes: road lanes with trolleybus overhead wires.")
    };
    internal static IEnumerable<string> Allowed(RoadLane lane) {
        if(lane.Pedestrians)yield return "Pedestrians";
        if(lane.Vehicles)yield return "Vehicles";
        if(lane.IsTram||lane.OtherSupports.Contains("TRAMS"))yield return "Trams";
    }
    internal static Border Badge(string kind,double size) {
        var symbol=Symbols[kind];var icon=new PathIcon{Data=Geometry.Parse(symbol.Path),Width=size-6,Height=size-6,Foreground=Brush.Parse("#FFF9E9")};
        var badge=new Border{Width=size,Height=size,Background=Brush.Parse("#DA303B30"),BorderBrush=Brush.Parse("#D6E3BF"),BorderThickness=new(1),CornerRadius=new(4),Child=icon};
        ToolTip.SetTip(badge,symbol.Tip);AutomationProperties.SetName(badge,symbol.Tip);return badge;
    }

    internal static void Draw(SKCanvas canvas,string kind,SKRect rect)
    {
        string data=Symbols[kind].Path;
        bool evenOdd=data.StartsWith("F0 ",StringComparison.Ordinal);
        using var path=SKPath.ParseSvgPathData(evenOdd?data[3..]:data);
        if(evenOdd)path.FillType=SKPathFillType.EvenOdd;
        using var background=new SKPaint{Color=new SKColor(48,59,48,218),IsAntialias=true};
        using var border=new SKPaint{Color=new SKColor(214,227,191),Style=SKPaintStyle.Stroke,StrokeWidth=1,IsAntialias=true};
        using var foreground=new SKPaint{Color=new SKColor(255,249,233),IsAntialias=true};
        canvas.DrawRoundRect(rect,4,4,background);canvas.DrawRoundRect(rect,4,4,border);
        canvas.Save();canvas.Translate(rect.Left+3,rect.Top+3);canvas.Scale((rect.Width-6)/24,(rect.Height-6)/24);
        canvas.DrawPath(path,foreground);canvas.Restore();
    }
}
