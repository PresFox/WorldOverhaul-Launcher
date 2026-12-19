using System.Globalization;
using System.Numerics;
using Avalonia;
using Avalonia.Media;
using WorldOverhaul.BuildingEditor.Document;
using WorldOverhaul.BuildingEditor.Viewport;

namespace WorldOverhaul.BuildingEditor.Ui;

/// <summary>Placement requirements in building-local metres. These guides do not sample the map.</summary>
internal sealed class BuildingSiteRequirements
{
    sealed record Style(IBrush Fill, Pen Edge, string Hint);
    readonly record struct Area(float X0, float Z0, float X1, float Z1, Style Style);
    static readonly Pen Outline = new(Brush.Parse("#C0121C26"), 3.5);
    static readonly Style Water = new(Brush.Parse("#66058DFF"), new Pen(Brush.Parse("#63DBFF"), 1.8),
        "Blue needs open water at least 0.3 m deep.");
    static readonly Style Land = new(Brush.Parse("#5C5DD13E"), new Pen(Brush.Parse("#AAFF73"), 1.8),
        "Green needs land at least 0.3 m above water.");
    static readonly Style Shore = new(Brush.Parse("#59FF9D36"), new Pen(Brush.Parse("#FFB65A"), 1.8),
        "Orange can cover land or water.");
    static readonly Style Mountain = new(Brush.Parse("#807E49D5"), new Pen(Brush.Parse("#E3BDFF"), 1.8),
        "Purple needs mountain terrain");
    readonly List<Area> _areas = [];

    public string Hint { get; }

    public BuildingSiteRequirements(BuildingScene scene, BuildingDocument document)
    {
        float water = 0, terrain = 0, extendX = 0, extendZ = 0;
        float xNeg = 0, xPos = 0, zNeg = 0, zPos = 0;
        foreach (var d in document.Directives)
        {
            if (d.Args.Count != 1 || !Number(d.Args[0], out float value)) continue;
            // The native parser negates both harbour limits. The two X extensions
            // write the same field, so the last directive wins.
            switch (d.UpperName)
            {
                case "$HARBOR_OVER_WATER_FROM": water = -value; break;
                case "$HARBOR_OVER_TERRAIN_FROM": terrain = -value; break;
                case "$HARBOR_EXTEND_AREA_WHEN_BULDING":
                case "$EXTEND_AREA_WHEN_BULDING_X": extendX = value; break;
                case "$EXTEND_AREA_WHEN_BULDING_Z": extendZ = value; break;
                case "$TOLERANCE_EXTEND_AREA_WHEN_BULDING_XNEG": xNeg = value; break;
                case "$TOLERANCE_EXTEND_AREA_WHEN_BULDING_XPOS": xPos = value; break;
                case "$TOLERANCE_EXTEND_AREA_WHEN_BULDING_ZNEG": zNeg = value; break;
                case "$TOLERANCE_EXTEND_AREA_WHEN_BULDING_ZPOS": zPos = value; break;
            }
        }

        var legend = new List<string>();
        var bounds = scene.Bounds;
        bool harbour = water != 0 && terrain != 0;
        bool resized = extendX != 0 || extendZ != 0 || xNeg != 0 || xPos != 0 || zNeg != 0 || zPos != 0;
        if (!bounds.IsEmpty && (harbour || resized))
        {
            // Same directional limits as the game's placement grid. Water is on
            // the +X side of the building, even for a rotated site.
            float x0 = bounds.Min.X - xNeg, x1 = bounds.Max.X + extendX + xPos;
            float z0 = bounds.Min.Z - zNeg, z1 = bounds.Max.Z + extendZ + zPos;
            void Band(float start, float end, Style style)
            {
                if (start >= end || z0 >= z1 || !float.IsFinite(end - start) || !float.IsFinite(z1 - z0)) return;
                _areas.Add(new(start, z0, end, z1, style));
                legend.Add(style.Hint);
            }
            if (harbour)
            {
                Band(Math.Max(x0, water), x1, Water);
                Band(x0, Math.Min(x1, Math.Min(terrain, water)), Land);
                Band(Math.Max(x0, terrain), Math.Min(x1, water), Shore);
            }
            else Band(x0, x1, Land);
        }

        // Core accepts opposite corners in either order. These rectangles have
        // their own footprint and can be drawn even before a mesh is loaded.
        var depths = new SortedSet<float>();
        foreach (var d in document.Find("$CORE.INSIDE_TERRAIN"))
        {
            var args = d.Args;
            if (args.Count != 5 || !Coordinate(args[0], out float x0) || !Coordinate(args[1], out float z0) ||
                !Coordinate(args[2], out float x1) || !Coordinate(args[3], out float z1) ||
                !Coordinate(args[4], out float depth) || depth < 0 || x0 == x1 || z0 == z1) continue;
            _areas.Add(new(Math.Min(x0, x1), Math.Min(z0, z1), Math.Max(x0, x1), Math.Max(z0, z1), Mountain));
            depths.Add(depth);
        }
        if (depths.Count != 0)
        {
            string height = depths.Count == 1 ? $"at least {depths.Min:0.##} m above the base"
                : $"with minimum heights of {depths.Min:0.##}–{depths.Max:0.##} m above the base";
            legend.Add($"{Mountain.Hint} {height} (1 m tolerance).");
        }
        Hint = string.Join("\n", legend);
    }

    static bool Number(string text, out float value) =>
        float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && float.IsFinite(value);

    static bool Coordinate(string text, out float value) => Number(text, out value) && Math.Abs(value) <= 10000;

    public void Draw(DrawingContext context, Func<Vector3, Point> project)
    {
        foreach (var area in _areas)
        {
            var shape = new StreamGeometry();
            using (var path = shape.Open())
            {
                path.BeginFigure(project(new(area.X0, 0, area.Z0)), true);
                path.LineTo(project(new(area.X1, 0, area.Z0)));
                path.LineTo(project(new(area.X1, 0, area.Z1)));
                path.LineTo(project(new(area.X0, 0, area.Z1)));
                path.EndFigure(true);
            }
            context.DrawGeometry(area.Style.Fill, Outline, shape);
            context.DrawGeometry(null, area.Style.Edge, shape);
        }
    }
}
