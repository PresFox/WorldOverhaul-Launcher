using System.Globalization;
using System.Numerics;
using System.Text.RegularExpressions;
using WorldOverhaul.BuildingEditor.Document;

namespace WorldOverhaul.BuildingEditor.Roads;

public enum NodeRole { Lane, Junction, PortIn, PortOut, Station, Parking }

/// <summary>One node role: its enum, token, labels and the binding kind a bound role carries.</summary>
public sealed record RoleSpec(NodeRole Role, string Token, string Label, string Short, BindKind? Bound);

public sealed record GraphNode(int Id, Vector3 Position, NodeRole Role, int? Binding, int? Road, IReadOnlyList<string> Extra, string Comment, int Line, IReadOnlyList<string> Issues);

public sealed record GraphEdge(int Id, int From, int To, IReadOnlyList<Vector3> Points, double? Width, double? Speed, IReadOnlyList<string> Categories,
    IReadOnlyList<string> Other, IReadOnlyList<string> Extra, int? Road, string Comment, int Line, int EndLine, IReadOnlyList<string> Issues);

public sealed record Graph(IReadOnlyList<GraphNode> Nodes, IReadOnlyList<GraphEdge> Edges);

/// <summary>One two-point $CONNECTION_* directive, in file order.</summary>
public sealed record ContextConnection(int Index, string Token, Vector3 Front, Vector3 Back, bool Road);

/// <summary>One $VEHICLE_STATION or $VEHICLE_PARKING bay (indexed per kind from 0).</summary>
public sealed record ContextBay(BindKind Kind, int Index, Vector3 Stop, Vector3 Turn);

public sealed record BindingContext(IReadOnlyList<ContextConnection> Connections, IReadOnlyList<ContextBay> Stations, IReadOnlyList<ContextBay> Parkings);

/// <summary>One graph validation problem; Kind is "node", "edge", "graph" or "road".</summary>
public sealed record GraphProblem(ProblemLevel Level, string Kind, int? Id, int? Line, string Message);

public static class GraphModel
{
    public const string NodeToken = "$VEHICLE_GRAPH_NODE", EdgeToken = "$VEHICLE_GRAPH_EDGE";

    public static readonly IReadOnlyList<RoleSpec> Roles = new[]
    {
        new RoleSpec(NodeRole.Lane, "LANE", "Lane end", "Lane", null),
        new RoleSpec(NodeRole.Junction, "JUNCTION", "Junction", "Junction", null),
        new RoleSpec(NodeRole.PortIn, "PORT_IN", "Entry from road", "Entry", BindKind.Connection),
        new RoleSpec(NodeRole.PortOut, "PORT_OUT", "Exit to road", "Exit", BindKind.Connection),
        new RoleSpec(NodeRole.Station, "STATION", "Station bay", "Station", BindKind.Station),
        new RoleSpec(NodeRole.Parking, "PARKING", "Parking bay", "Parking", BindKind.Parking),
    };

    static readonly Regex NumberRegex = new(@"^[-+]?([0-9]+\.?[0-9]*|\.[0-9]+)([eE][-+]?[0-9]+)?$", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    static readonly Regex IntRegex = new(@"^[-+]?[0-9]+$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    internal static bool IsNumeric(string? token) => token != null && NumberRegex.IsMatch(token);

    internal static double Num(string? token) =>
        token != null && NumberRegex.IsMatch(token) ? double.Parse(token, NumberStyles.Float, CultureInfo.InvariantCulture) : double.NaN;

    /// <summary>The integer a token holds, or -1 when it is not a whole number in range.</summary>
    internal static int IntOf(string? token) =>
        token != null && IntRegex.IsMatch(token) && int.TryParse(token, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : -1;

    internal static string Fmt(double value) => DirectiveValues.FormatNumber(value, 4);

    internal static double Distance(Vector3 a, Vector3 b)
    {
        double dx = b.X - a.X, dy = b.Y - a.Y, dz = b.Z - a.Z;
        return Math.Sqrt(dx * dx + dy * dy + dz * dz);
    }

    internal static double GroundDistance(Vector3 a, Vector3 b)
    {
        double dx = b.X - a.X, dz = b.Z - a.Z;
        return Math.Sqrt(dx * dx + dz * dz);
    }

    public static bool IsGraphToken(string name)
    {
        string upper = (name ?? "").ToUpperInvariant();
        return upper == NodeToken || upper == EdgeToken;
    }

    /// <summary>The line at which something new belongs at the end of a file: before its closing
    /// "end", else after the last line. When that "end" also terminates the last directive (the
    /// shipped files close a last $TEXT_CAPTION with the file's own end), a line inserted before it
    /// would land inside that directive's block and leave it unterminated, so the new lines go
    /// before that directive instead: the caption and the end stay last.</summary>
    public static int AppendIndex(BuildingDocument document)
    {
        int end = document.FileEndLine;
        if (end < 0) return document.Text.Texts.Count;
        var last = document.Directives.Count > 0 ? document.Directives[^1] : null;
        return last != null && last.EndLine == end ? last.Line : end;
    }

    // ---- parsing ------------------------------------------------------------------------

    static RoleSpec? SpecOf(NodeRole role) => Roles.FirstOrDefault(s => s.Role == role);
    static RoleSpec? SpecOfToken(string upper) => Roles.FirstOrDefault(s => s.Token == upper);
    static string RoleToken(NodeRole role) => SpecOf(role)?.Token ?? "";
    static string BoundWord(BindKind kind) => kind switch { BindKind.Connection => "connection", BindKind.Station => "station", _ => "parking" };
    static bool IsInt(string? token) => token != null && IntRegex.IsMatch(token);
    static int? IntOrNull(string? token) =>
        token != null && IntRegex.IsMatch(token) && int.TryParse(token, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : null;
    static Vector3 V3(double x, double y, double z) => new((float)x, (float)y, (float)z);
    static bool IsFinite(Vector3 p) => float.IsFinite(p.X) && float.IsFinite(p.Y) && float.IsFinite(p.Z);
    static double PolylineLength(IReadOnlyList<Vector3> points)
    {
        double total = 0;
        for (int i = 1; i < points.Count; i++) total += Distance(points[i - 1], points[i]);
        return total;
    }

    public static GraphNode ParseNode(Directive directive)
    {
        var args = directive.Args;
        int id = args.Count > 0 ? IntOf(args[0]) : -1;
        double x = args.Count > 1 ? Num(args[1]) : double.NaN;
        double y = args.Count > 2 ? Num(args[2]) : double.NaN;
        double z = args.Count > 3 ? Num(args[3]) : double.NaN;
        string roleToken = args.Count > 4 ? args[4] : "";
        var spec = SpecOfToken(roleToken.ToUpperInvariant());
        var rest = args.Count > 5 ? args.Skip(5).ToArray() : Array.Empty<string>();
        var issues = new List<string>();
        int? binding = null;
        var extra = new List<string>(rest);
        if (id < 0) issues.Add("the id must be a whole number");
        if (!double.IsFinite(x) || !double.IsFinite(y) || !double.IsFinite(z)) issues.Add("the position must be three numbers");
        if (spec == null) issues.Add(roleToken.Length > 0 ? $"unknown role {roleToken}" : "the role is missing");
        else if (spec.Bound != null)
        {
            binding = IntOrNull(rest.Length > 0 ? rest[0] : null);
            extra = rest.Skip(1).ToList();
            if (binding == null || binding < 0) issues.Add($"{spec.Label} needs a {BoundWord(spec.Bound.Value)} index");
        }
        return new GraphNode(id, V3(x, y, z), spec?.Role ?? NodeRole.Lane, binding, null, extra, directive.Comment, directive.Line, issues);
    }

    public static GraphEdge ParseEdge(Directive directive)
    {
        var args = directive.Args;
        int id = args.Count > 0 ? IntOf(args[0]) : -1;
        int from = args.Count > 1 ? IntOf(args[1]) : -1;
        int to = args.Count > 2 ? IntOf(args[2]) : -1;
        var extra = args.Count > 3 ? args.Skip(3).ToArray() : Array.Empty<string>();
        var issues = new List<string>();
        double? width = null, speed = null;
        var categories = new List<string>();
        var points = new List<Vector3>();
        var other = new List<string>();
        foreach (var item in directive.Block)
        {
            var tokens = item.Tokens;
            string key = tokens.Count > 0 ? tokens[0].ToLowerInvariant() : "";
            if (tokens.Count == 3 && tokens.All(t => IsNumeric(t)))
                points.Add(V3(Num(tokens[0]), Num(tokens[1]), Num(tokens[2])));
            else if (key == "width" || key == "speed")
            {
                if (tokens.Count == 2 && IsNumeric(tokens[1])) { if (key == "width") width = Num(tokens[1]); else speed = Num(tokens[1]); }
                else issues.Add($"the {key} must be one number");
            }
            else if (key == "categories") categories = tokens.Skip(1).Select(t => t.ToUpperInvariant()).ToList();
            else other.Add(item.Text);
        }
        if (id < 0) issues.Add("the id must be a whole number");
        if (!(args.Count > 1 && IsInt(args[1])) || !(args.Count > 2 && IsInt(args[2]))) issues.Add("the start and end node ids must be whole numbers");
        if (width != null && !(width > 0)) issues.Add("the width must be positive");
        if (speed != null && !(speed > 0)) issues.Add("the speed limit must be positive");
        return new GraphEdge(id, from, to, points, width, speed, categories, other, extra, null, directive.Comment, directive.Line, directive.EndLine, issues);
    }

    public static Graph GraphFrom(BuildingDocument document)
    {
        var nodes = new List<GraphNode>();
        var edges = new List<GraphEdge>();
        foreach (var directive in document.Directives)
        {
            if (directive.UpperName == NodeToken) nodes.Add(ParseNode(directive));
            else if (directive.UpperName == EdgeToken) edges.Add(ParseEdge(directive));
        }
        return new Graph(nodes, edges);
    }

    // ---- serialization ------------------------------------------------------------------

    public static string NodeTitle(GraphNode node)
    {
        var spec = SpecOf(node.Role);
        if (spec == null) return "?";
        if (spec.Bound != null) return $"{spec.Short} {(node.Binding != null ? node.Binding.Value.ToString(CultureInfo.InvariantCulture) : "?")}";
        return spec.Short;
    }

    public static string NodeText(GraphNode node)
    {
        var spec = SpecOf(node.Role);
        var args = new List<string>
        {
            node.Id.ToString(CultureInfo.InvariantCulture),
            Fmt(node.Position.X), Fmt(node.Position.Y), Fmt(node.Position.Z),
            RoleToken(node.Role),
        };
        if (spec?.Bound != null) args.Add((node.Binding ?? 0).ToString(CultureInfo.InvariantCulture));
        args.AddRange(node.Extra);
        string head = string.Join(" ", args.Prepend(NodeToken));
        return node.Comment.Length > 0 ? head + "  " + node.Comment : head;
    }

    public static DirectiveEdit EdgeDirective(GraphEdge edge)
    {
        var block = new List<string>();
        if (edge.Width != null) block.Add($"width {Fmt(edge.Width.Value)}");
        if (edge.Speed != null) block.Add($"speed {Fmt(edge.Speed.Value)}");
        if (edge.Categories.Count > 0) block.Add($"categories {string.Join(" ", edge.Categories)}");
        foreach (var point in edge.Points) block.Add($"{Fmt(point.X)} {Fmt(point.Y)} {Fmt(point.Z)}");
        foreach (var text in edge.Other) block.Add(text);
        var args = new List<string>
        {
            edge.Id.ToString(CultureInfo.InvariantCulture),
            edge.From.ToString(CultureInfo.InvariantCulture),
            edge.To.ToString(CultureInfo.InvariantCulture),
        };
        args.AddRange(edge.Extra);
        return new DirectiveEdit(EdgeToken, args, edge.Comment, block);
    }

    public static IReadOnlyList<string> EdgeLines(GraphEdge edge) => IniModel.Render(EdgeDirective(edge));

    // ---- geometry -----------------------------------------------------------------------

    public static IReadOnlyList<Vector3> Polyline(Graph graph, GraphEdge edge)
    {
        GraphNode? a = null, b = null;
        foreach (var node in graph.Nodes) if (node.Id == edge.From) { a = node; break; }
        foreach (var node in graph.Nodes) if (node.Id == edge.To) { b = node; break; }
        if (a == null || b == null) return Array.Empty<Vector3>();
        return new[] { a.Position }.Concat(edge.Points).Append(b.Position).ToArray();
    }

    // ---- what a node can bind to -------------------------------------------------------

    static readonly Regex ConnectionRegex = new(@"^\$CONNECTION_(\S+)", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    static Vector3? Coordinate(string? line)
    {
        if (line == null) return null;
        var values = line.Trim().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (values.Length != 3 || values.Any(v => !IsNumeric(v))) return null;
        return V3(Num(values[0]), Num(values[1]), Num(values[2]));
    }

    static IReadOnlyList<ContextBay> BaysFrom(IReadOnlyList<string> lines, BindKind kind, string token)
    {
        var result = new List<ContextBay>();
        string wanted = token.ToUpperInvariant();
        foreach (var line in lines)
        {
            var head = line.Trim().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (head.Length == 0 || !head[0].Equals(wanted, StringComparison.OrdinalIgnoreCase)) continue;
            var values = head.Skip(1).Take(6).ToArray();
            if (values.Length == 6 && values.All(v => IsNumeric(v)))
                result.Add(new ContextBay(kind, result.Count, V3(Num(values[0]), Num(values[1]), Num(values[2])), V3(Num(values[3]), Num(values[4]), Num(values[5]))));
        }
        return result;
    }

    public static BindingContext ContextOf(BuildingDocument document)
    {
        var lines = document.Text.Texts;
        var connections = new List<ContextConnection>();
        for (int i = 0; i < lines.Count; i++)
        {
            var match = ConnectionRegex.Match(lines[i].Trim());
            if (!match.Success) continue;
            int first = i + 1;
            while (first < lines.Count && lines[first].Trim().Length == 0) first++;
            int second = first + 1;
            while (second < lines.Count && lines[second].Trim().Length == 0) second++;
            var front = Coordinate(first < lines.Count ? lines[first] : null);
            var back = Coordinate(second < lines.Count ? lines[second] : null);
            if (front == null || back == null) continue;
            string token = "$CONNECTION_" + match.Groups[1].Value.ToUpperInvariant();
            connections.Add(new ContextConnection(connections.Count, token, front.Value, back.Value,
                token.StartsWith("$CONNECTION_ROAD", StringComparison.Ordinal)));
            i = second;
        }
        return new BindingContext(connections, BaysFrom(lines, BindKind.Station, "$VEHICLE_STATION"), BaysFrom(lines, BindKind.Parking, "$VEHICLE_PARKING"));
    }

    static Vector3? AnchorFor(BindKind kind, int index, BindingContext context)
    {
        if (kind == BindKind.Connection)
        {
            if (index < 0 || index >= context.Connections.Count) return null;
            return context.Connections[index].Front;
        }
        var bays = kind == BindKind.Station ? context.Stations : context.Parkings;
        if (index < 0 || index >= bays.Count) return null;
        return bays[index].Stop;
    }

    // ---- generation ---------------------------------------------------------------------

    sealed class LaneInfo
    {
        public readonly VehicleRoad Road;
        public readonly double Offset;
        public readonly IReadOnlyList<Vector3> Forward;
        public readonly IReadOnlyList<Vector3>? Backward;
        public readonly double? LaneWidth;
        public readonly double? Speed;
        public readonly IReadOnlyList<string> Categories;
        public LaneInfo(VehicleRoad road, double offset, IReadOnlyList<Vector3> forward, IReadOnlyList<Vector3>? backward, double? laneWidth, double? speed, IReadOnlyList<string> categories)
        { Road = road; Offset = offset; Forward = forward; Backward = backward; LaneWidth = laneWidth; Speed = speed; Categories = categories; }
    }

    sealed class End
    {
        public readonly VehicleRoad Road;
        public readonly LaneInfo Info;
        public readonly string Which;
        public readonly Vector3 Point;
        public readonly Vector3 DirOut;
        public Vector3? InPoint;
        public Vector3? OutPoint;
        public GraphNode? InNode;
        public GraphNode? OutNode;
        public End(VehicleRoad road, LaneInfo info, string which, Vector3 point, Vector3 dirOut)
        { Road = road; Info = info; Which = which; Point = point; DirOut = dirOut; }
    }

    sealed record Turn(GraphNode From, GraphNode To, IReadOnlyList<Vector3> Points, double? Speed, IReadOnlyList<string> Categories, VehicleRoad Road);

    public static Graph Generate(IReadOnlyList<VehicleRoad> roads, BindingContext context)
    {
        var nodes = new List<GraphNode>();
        var edges = new List<GraphEdge>();
        int nodeId = 1, edgeId = 1;

        GraphNode AddNode(Vector3 position, NodeRole role, int? binding, VehicleRoad road)
        {
            var node = new GraphNode(nodeId++, position, role, binding, road.Id, Array.Empty<string>(), "", -1, Array.Empty<string>());
            nodes.Add(node);
            return node;
        }
        void AddEdge(GraphNode from, GraphNode to, IReadOnlyList<Vector3> points, double? width, double? speed, IReadOnlyList<string> categories, VehicleRoad road)
        {
            edges.Add(new GraphEdge(edgeId++, from.Id, to.Id, points, width, speed, categories, Array.Empty<string>(), Array.Empty<string>(), road.Id, "", -1, -1, Array.Empty<string>()));
        }

        var usable = roads.Where(r => r.Start != null && r.End != null && r.Issues.Count == 0 && RoadModel.RoadLength(r) >= .1).ToArray();

        var lanes = new List<LaneInfo>();
        foreach (var road in usable)
        {
            var samples = RoadModel.RoadPoints(road);
            double width = road.Width ?? RoadModel.DefaultWidth;
            double offset = road.OneWay ? 0 : width / 4;
            var forward = RoadModel.OffsetPolyline(samples, offset);
            IReadOnlyList<Vector3>? backward = road.OneWay ? null : RoadModel.OffsetPolyline(samples.Reverse().ToArray(), offset);
            double? laneWidth = road.Width == null ? null : (road.OneWay ? road.Width : road.Width / 2);
            lanes.Add(new LaneInfo(road, offset, forward, backward, laneWidth, road.Speed, road.Categories));
        }

        var groupOrder = new List<string>();
        var groups = new Dictionary<string, List<End>>();
        var endOf = new Dictionary<string, End>();
        foreach (var info in lanes)
            foreach (var which in new[] { "start", "end" })
            {
                var end = new End(info.Road, info, which,
                    which == "start" ? info.Road.Start!.Value : info.Road.End!.Value,
                    RoadModel.TangentOut(info.Road, which));
                if (which == "start") { end.OutPoint = info.Forward[0]; if (info.Backward != null) end.InPoint = info.Backward[info.Backward.Count - 1]; }
                else { end.InPoint = info.Forward[info.Forward.Count - 1]; if (info.Backward != null) end.OutPoint = info.Backward[0]; }
                string key = RoadModel.JunctionKey(end.Point);
                if (!groups.ContainsKey(key)) { groups[key] = new List<End>(); groupOrder.Add(key); }
                groups[key].Add(end);
                endOf[$"{info.Road.Id}:{which}"] = end;
            }

        var turns = new List<Turn>();
        IReadOnlyList<string> TurnCategories(LaneInfo a, LaneInfo b)
        {
            var first = a.Categories; var second = b.Categories;
            if (first.Count == 0) return second.ToArray();
            if (second.Count == 0) return first.ToArray();
            return first.Where(name => second.Contains(name)).ToArray();
        }
        foreach (var key in groupOrder)
        {
            var group = groups[key];
            Vector3 point = group[0].Point;
            Binding? bind = null;
            foreach (var end in group) { var b = RoadModel.BindOf(end.Road, end.Which); if (b != null) { bind = b; break; } }
            if (bind != null && (bind.Kind == BindKind.Station || bind.Kind == BindKind.Parking))
            {
                var role = bind.Kind == BindKind.Station ? NodeRole.Station : NodeRole.Parking;
                var node = AddNode(AnchorFor(bind.Kind, bind.Index, context) ?? point, role, bind.Index, group[0].Road);
                foreach (var end in group) { if (end.InPoint != null) end.InNode = node; if (end.OutPoint != null) end.OutNode = node; }
                continue;
            }
            if (bind != null && bind.Kind == BindKind.Connection)
            {
                ContextConnection? connection = bind.Index >= 0 && bind.Index < context.Connections.Count ? context.Connections[bind.Index] : null;
                Vector3 centre = connection?.Front ?? point;
                Vector3 inward = connection == null
                    ? group[0].DirOut
                    : RoadModel.UnitXZ(new Vector3(connection.Back.X - connection.Front.X, 0f, connection.Back.Z - connection.Front.Z)) ?? group[0].DirOut;
                Vector3 r = RoadModel.RightOf(inward);
                double offset = group[0].Info.Offset;
                GraphNode? portIn = null, portOut = null;
                foreach (var end in group)
                {
                    if (end.OutPoint != null)
                    {
                        if (portIn == null) portIn = AddNode(new Vector3(centre.X + r.X * (float)offset, centre.Y, centre.Z + r.Z * (float)offset), NodeRole.PortIn, bind.Index, end.Road);
                        end.OutNode = portIn;
                    }
                    if (end.InPoint != null)
                    {
                        if (portOut == null) portOut = AddNode(new Vector3(centre.X - r.X * (float)offset, centre.Y, centre.Z - r.Z * (float)offset), NodeRole.PortOut, bind.Index, end.Road);
                        end.InNode = portOut;
                    }
                }
                continue;
            }
            var local = new List<GraphNode>();
            GraphNode NodeAt(Vector3 position, VehicleRoad road)
            {
                foreach (var n in local) if (Distance(n.Position, position) < RoadModel.Merge) return n;
                var node = AddNode(position, NodeRole.Lane, null, road);
                local.Add(node);
                return node;
            }
            foreach (var end in group)
            {
                if (end.InPoint != null) end.InNode = NodeAt(end.InPoint.Value, end.Road);
                if (end.OutPoint != null) end.OutNode = NodeAt(end.OutPoint.Value, end.Road);
            }
            if (group.Count == 1)
            {
                var end = group[0];
                if (end.InNode == null || end.OutNode == null || end.InNode == end.OutNode) continue;
                double uOffset = end.Info.Offset > 0 ? end.Info.Offset : 1;
                Vector3 u = RoadModel.UnitXZ(new Vector3(end.InPoint!.Value.X - point.X, 0f, end.InPoint.Value.Z - point.Z)) ?? RoadModel.RightOf(end.DirOut);
                Vector3 back = new(-end.DirOut.X, 0f, -end.DirOut.Z);
                var arc = new List<Vector3>();
                for (int k = 1; k <= 4; k++)
                {
                    double a = Math.PI * k / 5;
                    arc.Add(new Vector3(
                        (float)(point.X + uOffset * (Math.Cos(a) * u.X + Math.Sin(a) * back.X)),
                        point.Y,
                        (float)(point.Z + uOffset * (Math.Cos(a) * u.Z + Math.Sin(a) * back.Z))));
                }
                turns.Add(new Turn(end.InNode, end.OutNode, arc, end.Info.Speed, end.Info.Categories, end.Road));
                continue;
            }
            foreach (var a in group) foreach (var b in group)
            {
                if (a == b || a.InNode == null || b.OutNode == null || a.InNode == b.OutNode) continue;
                Vector3 p0 = a.InPoint!.Value, p3 = b.OutPoint!.Value;
                double length = Distance(p0, p3), d = length * .4;
                Vector3 t0 = new(-a.DirOut.X, 0f, -a.DirOut.Z), t1 = b.DirOut;
                Vector3 p1 = new((float)(p0.X + t0.X * d), p0.Y, (float)(p0.Z + t0.Z * d));
                Vector3 p2 = new((float)(p3.X - t1.X * d), p3.Y, (float)(p3.Z - t1.Z * d));
                var points = new List<Vector3>();
                for (int k = 1; k <= 5; k++)
                {
                    double t = k / 6.0, u = 1 - t;
                    points.Add(new Vector3(
                        (float)(u * u * u * p0.X + 3 * u * u * t * p1.X + 3 * u * t * t * p2.X + t * t * t * p3.X),
                        (float)(u * u * u * p0.Y + 3 * u * u * t * p1.Y + 3 * u * t * t * p2.Y + t * t * t * p3.Y),
                        (float)(u * u * u * p0.Z + 3 * u * u * t * p1.Z + 3 * u * t * t * p2.Z + t * t * t * p3.Z)));
                }
                var speeds = new[] { a.Info.Speed, b.Info.Speed }.Where(v => v != null).Select(v => v!.Value).ToArray();
                double? speed = speeds.Length > 0 ? speeds.Min() : null;
                turns.Add(new Turn(a.InNode, b.OutNode, points, speed, TurnCategories(a.Info, b.Info), a.Road));
            }
        }

        foreach (var info in lanes)
        {
            var start = endOf[$"{info.Road.Id}:start"];
            var end = endOf[$"{info.Road.Id}:end"];
            AddEdge(start.OutNode!, end.InNode!, info.Forward.Skip(1).Take(info.Forward.Count - 2).ToArray(), info.LaneWidth, info.Speed, info.Categories, info.Road);
            if (info.Backward != null)
                AddEdge(end.OutNode!, start.InNode!, info.Backward.Skip(1).Take(info.Backward.Count - 2).ToArray(), info.LaneWidth, info.Speed, info.Categories, info.Road);
        }
        foreach (var turn in turns)
            if (turn.From != turn.To) AddEdge(turn.From, turn.To, turn.Points, null, turn.Speed, turn.Categories, turn.Road);

        var outDegree = new Dictionary<int, int>();
        var inDegree = new Dictionary<int, int>();
        foreach (var edge in edges)
        {
            outDegree[edge.From] = outDegree.GetValueOrDefault(edge.From) + 1;
            inDegree[edge.To] = inDegree.GetValueOrDefault(edge.To) + 1;
        }
        for (int i = 0; i < nodes.Count; i++)
            if (nodes[i].Role == NodeRole.Lane && (outDegree.GetValueOrDefault(nodes[i].Id) > 1 || inDegree.GetValueOrDefault(nodes[i].Id) > 1))
                nodes[i] = nodes[i] with { Role = NodeRole.Junction };

        return new Graph(nodes, edges);
    }

    // ---- validation ---------------------------------------------------------------------

    static int? LineOr(int line) => line >= 0 ? line : null;

    public static IReadOnlyList<GraphProblem> Validate(Graph graph, BindingContext context)
    {
        var problems = new List<GraphProblem>();
        void Add(ProblemLevel level, string kind, int? id, int? line, string message) =>
            problems.Add(new GraphProblem(level, kind, id, line, message));

        var nodes = new Dictionary<int, GraphNode>();
        foreach (var node in graph.Nodes)
        {
            if (nodes.ContainsKey(node.Id)) Add(ProblemLevel.Error, "node", node.Id, LineOr(node.Line), $"node {node.Id} is defined twice");
            else nodes[node.Id] = node;
            foreach (var issue in node.Issues) Add(ProblemLevel.Error, "node", node.Id, LineOr(node.Line), issue);
        }
        var edges = new Dictionary<int, GraphEdge>();
        foreach (var edge in graph.Edges)
        {
            if (edges.ContainsKey(edge.Id)) Add(ProblemLevel.Error, "edge", edge.Id, LineOr(edge.Line), $"lane {edge.Id} is defined twice");
            else edges[edge.Id] = edge;
            foreach (var issue in edge.Issues) Add(ProblemLevel.Error, "edge", edge.Id, LineOr(edge.Line), issue);
            if (edge.From >= 0 && !nodes.ContainsKey(edge.From)) Add(ProblemLevel.Error, "edge", edge.Id, LineOr(edge.Line), $"start node {edge.From} does not exist");
            if (edge.To >= 0 && !nodes.ContainsKey(edge.To)) Add(ProblemLevel.Error, "edge", edge.Id, LineOr(edge.Line), $"end node {edge.To} does not exist");
            if (edge.From >= 0 && edge.From == edge.To) Add(ProblemLevel.Error, "edge", edge.Id, LineOr(edge.Line), "starts and ends at the same node");
            var points = Polyline(graph, edge);
            if (points.Count >= 2 && points.All(IsFinite) && PolylineLength(points) < .01) Add(ProblemLevel.Error, "edge", edge.Id, LineOr(edge.Line), "has no length");
            foreach (var text in edge.Other) Add(ProblemLevel.Warning, "edge", edge.Id, LineOr(edge.Line), $"line \"{text}\" is not understood");
        }

        foreach (var node in graph.Nodes)
        {
            var spec = SpecOf(node.Role);
            if (spec?.Bound == null || node.Binding == null) continue;
            bool hasTarget;
            bool targetIsRoad = false;
            string targetToken = "";
            if (spec.Bound == BindKind.Connection)
            {
                hasTarget = node.Binding >= 0 && node.Binding < context.Connections.Count;
                if (hasTarget) { targetIsRoad = context.Connections[node.Binding.Value].Road; targetToken = context.Connections[node.Binding.Value].Token; }
            }
            else
            {
                var bays = spec.Bound == BindKind.Station ? context.Stations : context.Parkings;
                hasTarget = node.Binding >= 0 && node.Binding < bays.Count;
            }
            if (!hasTarget) Add(ProblemLevel.Error, "node", node.Id, LineOr(node.Line), $"{BoundWord(spec.Bound.Value)} {node.Binding.Value} does not exist");
            else if (spec.Bound == BindKind.Connection && !targetIsRoad) Add(ProblemLevel.Error, "node", node.Id, LineOr(node.Line), $"connection {node.Binding.Value} is {targetToken}, not a road");
        }

        var outMap = new Dictionary<int, List<int>>();
        var inMap = new Dictionary<int, List<int>>();
        foreach (var edge in graph.Edges)
        {
            if (!nodes.ContainsKey(edge.From) || !nodes.ContainsKey(edge.To)) continue;
            if (!outMap.TryGetValue(edge.From, out var outs)) { outs = new List<int>(); outMap[edge.From] = outs; }
            outs.Add(edge.To);
            if (!inMap.TryGetValue(edge.To, out var ins)) { ins = new List<int>(); inMap[edge.To] = ins; }
            ins.Add(edge.From);
        }
        HashSet<int> Reach(IEnumerable<int> starts, Dictionary<int, List<int>> links)
        {
            var seen = new HashSet<int>(starts);
            var queue = new Queue<int>(starts);
            while (queue.Count > 0)
            {
                int id = queue.Dequeue();
                if (links.TryGetValue(id, out var next))
                    foreach (var n in next) if (seen.Add(n)) queue.Enqueue(n);
            }
            return seen;
        }
        var entries = graph.Nodes.Where(n => n.Role == NodeRole.PortIn).Select(n => n.Id).ToArray();
        var exits = graph.Nodes.Where(n => n.Role == NodeRole.PortOut).Select(n => n.Id).ToArray();
        var fromEntry = Reach(entries, outMap);
        var toExit = Reach(exits, inMap);
        if (graph.Nodes.Count > 0 || graph.Edges.Count > 0)
        {
            if (entries.Length == 0) Add(ProblemLevel.Warning, "graph", null, null, "no entry from a road connection, so vehicles cannot enter");
            if (exits.Length == 0) Add(ProblemLevel.Warning, "graph", null, null, "no exit to a road connection, so vehicles cannot leave");
        }
        foreach (var node in graph.Nodes)
        {
            int leaving = outMap.TryGetValue(node.Id, out var outs) ? outs.Count : 0;
            int arriving = inMap.TryGetValue(node.Id, out var ins) ? ins.Count : 0;
            if (node.Role == NodeRole.Station || node.Role == NodeRole.Parking)
            {
                if (!fromEntry.Contains(node.Id)) Add(ProblemLevel.Error, "node", node.Id, LineOr(node.Line), "no route from an entry");
                if (!toExit.Contains(node.Id)) Add(ProblemLevel.Error, "node", node.Id, LineOr(node.Line), "no route to an exit");
            }
            else if (node.Role == NodeRole.PortIn && leaving == 0) Add(ProblemLevel.Warning, "node", node.Id, LineOr(node.Line), "no lane leaves this entry");
            else if (node.Role == NodeRole.PortOut && arriving == 0) Add(ProblemLevel.Warning, "node", node.Id, LineOr(node.Line), "no lane reaches this exit");
            else if (leaving == 0 && arriving == 0) Add(ProblemLevel.Warning, "node", node.Id, LineOr(node.Line), "not connected to any lane");
        }
        return problems;
    }

    // ---- the generated block ------------------------------------------------------------

    public static IReadOnlyList<string> GraphBlock(Graph graph)
    {
        var block = new List<string> { RoadModel.GeneratedComment };
        foreach (var node in graph.Nodes) block.Add(NodeText(node));
        foreach (var edge in graph.Edges) { block.Add(""); block.AddRange(EdgeLines(edge)); }
        return block;
    }

    public static BuildingDocument WriteGraph(BuildingDocument document, Graph graph)
    {
        // Remove the old graph directives bottom-up, then any generated comment (both texts).
        foreach (var d in document.Directives.Where(d => IsGraphToken(d.Name)).OrderByDescending(d => d.Line))
            document = document.Remove(d);
        var commentLines = new List<int>();
        var texts = document.Text.Texts;
        for (int i = 0; i < texts.Count; i++)
            if (RoadModel.IsGeneratedComment(texts[i])) commentLines.Add(i);
        if (commentLines.Count > 0) document = document.RemoveLines(commentLines);
        if (graph.Nodes.Count == 0 && graph.Edges.Count == 0) return document;

        var roads = RoadModel.RoadsFrom(document);
        int at = roads.Count > 0 ? roads.Max(r => r.EndLine) + 1 : AppendIndex(document);
        // The removal can leave a spare blank line where the block was; one separator is enough.
        var blanks = new List<int>();
        int index = at;
        while (index < document.Text.Texts.Count && document.Text.Texts[index].Trim().Length == 0 &&
               (index + 1 >= document.Text.Texts.Count || document.Text.Texts[index + 1].Trim().Length == 0))
        {
            blanks.Add(index);
            index++;
        }
        if (blanks.Count > 0) document = document.RemoveLines(blanks);

        var addition = new List<string>(GraphBlock(graph));
        texts = document.Text.Texts;
        if (at > 0 && texts[at - 1].Trim().Length > 0) addition.Insert(0, "");
        if (at < texts.Count && texts[at].Trim().Length > 0) addition.Add("");
        return document.InsertLines(at, addition);
    }

    public static bool InSync(BuildingDocument document, Graph graph)
    {
        var current = GraphFrom(document);
        string Text(Graph g) => string.Join("\n", g.Nodes.Select(NodeText).Concat(g.Edges.SelectMany(EdgeLines)));
        return Text(current) == Text(graph);
    }
}
