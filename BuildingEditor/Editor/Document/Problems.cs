using WorldOverhaul.BuildingEditor.Graphs;

namespace WorldOverhaul.BuildingEditor.Document;

public enum ProblemLevel { Error, Warning, Info }

/// <summary>One finding about a building.ini: its severity, the rule that produced it (Kind), the
/// line to navigate to (or -1 when the problem is about the file as a whole), the message and the
/// token it concerns.</summary>
public sealed record Problem(ProblemLevel Level, string Kind, int Line, string Message, string? Token);

/// <summary>
/// The problem list for a document, mirroring the web tool's analysis: schema errors per directive,
/// unrecognised and duplicate tokens, the file's single $TYPE_* and closing "end", and the
/// required/typical tokens of that type. Errors block Save in the editing phase.
/// </summary>
public static class Problems
{
    public static IReadOnlyList<Problem> Analyse(BuildingDocument document, EditorMode mode)
    {
        ArgumentNullException.ThrowIfNull(document);
        var problems = new List<Problem>();
        var firstLine = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var typeDirectives = document.Directives.Where(d => BuildingSchema.IsTypeToken(d.Name)).ToArray();
        HashSet<int>? lampLines = null;
        if (mode == EditorMode.WorldOverhaul && document.Directives.Any(d => d.UpperName is "$WORLDLIGHT.LAMP" or "$WORLDLIGHT.LAMP_ADD"))
        {
            lampLines = [];
            var blocks = WorldLightBlocks.Read(document);
            foreach (var block in blocks)
            {
                // Core strips the whole block before parsing native tokens. Never hide native
                // directives following a malformed opener.
                if (block.CanEdit && block.EndLine is int end)
                    for (int i = block.StartLine; i <= end; ++i) lampLines.Add(i);
                else lampLines.Add(block.StartLine);
                for (int i = 0; i < block.Problems.Count; ++i)
                    problems.Add(new Problem(!block.CanEdit && i == 0 ? ProblemLevel.Error : ProblemLevel.Warning,
                        "worldlight", block.StartLine, block.Problems[i], "$WORLDLIGHT.LAMP"));
            }
            if (blocks.Count > WorldLightBlocks.MaximumLamps)
                problems.Add(new Problem(ProblemLevel.Warning, "worldlight", blocks[WorldLightBlocks.MaximumLamps].StartLine,
                    $"A building has only {WorldLightBlocks.MaximumLamps} part slots for lamps and other parts.", "$WORLDLIGHT.LAMP"));
        }

        foreach (var directive in document.Directives)
        {
            if (lampLines?.Contains(directive.Line) == true) continue;
            var token = document.Schema.Token(directive.Name);
            bool recognized = token != null && token.Recognized;
            if (recognized)
            {
                var issues = DirectiveValues.Validate(token, directive);
                if (issues.Count > 0 && !LegacyGraphIni.ValidAlternateLayout(document, directive))
                    foreach (var issue in issues)
                        problems.Add(new Problem(ProblemLevel.Error, "schema", directive.Line, issue, directive.Name));
                if (!token!.Repeatable)
                {
                    if (firstLine.ContainsKey(directive.UpperName))
                        problems.Add(new Problem(ProblemLevel.Error, "duplicate", directive.Line, $"Duplicate {directive.Name}", directive.Name));
                    else
                        firstLine[directive.UpperName] = directive.Line;
                }
            }
            else if (!(mode == EditorMode.WorldOverhaul && SilentInWorldOverhaul(directive.Name)))
            {
                problems.Add(new Problem(ProblemLevel.Info, "unknown", directive.Line, $"Unrecognised token {directive.Name}", directive.Name));
            }
        }

        if (typeDirectives.Length != 1)
            problems.Add(new Problem(ProblemLevel.Error, "type", -1, "A building.ini needs exactly one $TYPE_* directive.", typeDirectives.Length > 0 ? typeDirectives[0].Name : null));
        if (document.FileEndLine < 0)
            problems.Add(new Problem(ProblemLevel.Warning, "end", -1, "The file should end with a bare \"end\" line.", null));

        if (typeDirectives.Length == 1)
        {
            string type = typeDirectives[0].Name;
            if (document.Schema.Requirements.TryGetValue(typeDirectives[0].UpperName, out var requirements))
            {
                int line = typeDirectives[0].Line;
                foreach (var required in requirements.Required)
                {
                    if (document.Find(required).Count > 0) continue;
                    bool alternativePresent = requirements.RequiredAlternatives.TryGetValue(required, out var alternatives)
                        && alternatives.Any(a => document.Find(a).Count > 0);
                    if (!alternativePresent)
                        problems.Add(new Problem(ProblemLevel.Warning, "required", line, $"{required} is required for {type}.", required));
                }
                foreach (var typical in requirements.Typical)
                    if (document.Find(typical).Count == 0)
                        problems.Add(new Problem(ProblemLevel.Info, "typical", line, $"{typical} is typical for {type}.", typical));
            }
        }
        return problems;
    }

    /// <summary>The native tokens WorldOverhaul takes over: silent when they would otherwise be
    /// "unknown", so a converted building does not nag about them.</summary>
    static bool SilentInWorldOverhaul(string name) =>
        name.StartsWith("$CATEGORY_", StringComparison.OrdinalIgnoreCase)
        || name.Equals("$TOOLTIP_STR", StringComparison.OrdinalIgnoreCase)
        || name.Equals("$VEHICLE_ROAD", StringComparison.OrdinalIgnoreCase)
        || name.Equals("$VEHICLE_GRAPH_NODE", StringComparison.OrdinalIgnoreCase)
        || name.Equals("$VEHICLE_GRAPH_EDGE", StringComparison.OrdinalIgnoreCase);
}
