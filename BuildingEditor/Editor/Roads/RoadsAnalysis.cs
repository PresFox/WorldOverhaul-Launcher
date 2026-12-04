using WorldOverhaul.BuildingEditor.Document;

namespace WorldOverhaul.BuildingEditor.Roads;

/// <summary>
/// The document-analysis adapter for the vehicle roads and the routing graph. In native mode a
/// building has none of these, so it reports nothing; in WorldOverhaul mode every road parse
/// issue and every graph validation problem becomes a document <see cref="Problem"/>, and
/// <see cref="Commit"/> is the pure half of the web tool's commit(): cut the roads that cross,
/// regenerate the graph block and report whether anything changed.
/// </summary>
public static class RoadsAnalysis
{
    public static IReadOnlyList<Problem> Problems(BuildingDocument document, EditorMode mode)
    {
        if (mode != EditorMode.WorldOverhaul) return Array.Empty<Problem>();
        var problems = new List<Problem>();
        foreach (var road in RoadModel.RoadsFrom(document))
            foreach (var issue in road.Issues)
                problems.Add(new Problem(ProblemLevel.Error, "road", road.Line, issue, RoadModel.RoadToken));

        foreach (var item in GraphModel.Validate(GraphModel.GraphFrom(document), GraphModel.ContextOf(document)))
        {
            string? token = item.Kind switch { "node" => GraphModel.NodeToken, "edge" => GraphModel.EdgeToken, _ => null };
            // A graph-level finding has no line: -1 is the file-level convention the Problems tab
            // shows as "file" (a 0 would point at the first line of the file).
            problems.Add(new Problem(item.Level, item.Kind, item.Line ?? -1, item.Message, token));
        }
        return problems;
    }

    public static (BuildingDocument Document, bool Changed) Commit(BuildingDocument document)
    {
        var resolved = RoadModel.ResolveCrossings(document);
        var roads = RoadModel.RoadsFrom(resolved);
        bool hasGraphNodes = GraphModel.GraphFrom(resolved).Nodes.Count > 0;
        BuildingDocument next = resolved;
        if (roads.Count > 0 || hasGraphNodes)
        {
            var graph = roads.Count > 0
                ? GraphModel.Generate(roads, GraphModel.ContextOf(resolved))
                : new Graph(Array.Empty<GraphNode>(), Array.Empty<GraphEdge>());
            next = GraphModel.WriteGraph(resolved, graph);
        }
        return (next, !SameLines(next, document));
    }

    static bool SameLines(BuildingDocument a, BuildingDocument b)
    {
        var la = a.Text.Texts; var lb = b.Text.Texts;
        if (la.Count != lb.Count) return false;
        for (int i = 0; i < la.Count; i++)
            if (!string.Equals(la[i], lb[i], StringComparison.Ordinal)) return false;
        return true;
    }
}
