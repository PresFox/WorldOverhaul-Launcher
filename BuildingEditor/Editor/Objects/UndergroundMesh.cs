using System.Text.RegularExpressions;
using WorldOverhaul.BuildingEditor.Document;

namespace WorldOverhaul.BuildingEditor.Objects;

/// <summary>One $UNDERGROUND_MESH_WORKSHOP reference: its two paths and the lines that hold them.</summary>
public sealed record UndergroundReference(string NmfPath, string MtlPath, int DirectiveLine, int PathLine);

/// <summary>
/// The pure half of app.js's underground-model layer: reading the $UNDERGROUND_MESH_WORKSHOP
/// directive (with its optional continuation line) and writing the two paths back.
/// </summary>
public static class UndergroundMesh
{
    static readonly Regex DirectiveRegex = new(@"^\s*\$UNDERGROUND_MESH_WORKSHOP\b(.*)$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    static readonly Regex FindRegex = new(@"^\s*\$UNDERGROUND_MESH_WORKSHOP\b", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    static readonly Regex ArgRegex = new(@"""(?<dq>[^""]+)""|'(?<sq>[^']+)'|(?<bare>\S+)", RegexOptions.Compiled);

    /// <summary>Splits a directive's tail into quoted and bare arguments, exactly as pathArguments.</summary>
    public static IReadOnlyList<string> PathArguments(string text)
    {
        var result = new List<string>();
        foreach (Match m in ArgRegex.Matches(text))
        {
            if (m.Groups["dq"].Success) result.Add(m.Groups["dq"].Value);
            else if (m.Groups["sq"].Success) result.Add(m.Groups["sq"].Value);
            else result.Add(m.Groups["bare"].Value);
        }
        return result;
    }

    /// <summary>Every reference in the file; throws when one has fewer than two paths.</summary>
    public static IReadOnlyList<UndergroundReference> References(IReadOnlyList<string> lines)
    {
        var references = new List<UndergroundReference>();
        for (int i = 0; i < lines.Count; i++)
        {
            var match = DirectiveRegex.Match(lines[i]);
            if (!match.Success) continue;
            var args = new List<string>(PathArguments(match.Groups[1].Value));
            int sourceLine = i;
            for (int j = i + 1; args.Count < 2 && j < lines.Count; j++)
            {
                string next = lines[j].Trim();
                if (next.Length == 0 || next.StartsWith("#")) continue;
                if (next.StartsWith("$")) break;
                args.AddRange(PathArguments(next));
                sourceLine = j;
            }
            if (args.Count < 2) throw new InvalidDataException("$UNDERGROUND_MESH_WORKSHOP requires an NMF and MTL path.");
            references.Add(new UndergroundReference(args[0], args[1], i, sourceLine));
        }
        return references;
    }

    /// <summary>The first reference, with a missing path read as ""; null when there is no directive.</summary>
    public static UndergroundReference? Declaration(IReadOnlyList<string> lines)
    {
        int directiveLine = -1;
        for (int i = 0; i < lines.Count; i++)
            if (FindRegex.IsMatch(lines[i])) { directiveLine = i; break; }
        if (directiveLine < 0) return null;
        var args = new List<string>(PathArguments(DirectiveRegex.Match(lines[directiveLine]).Groups[1].Value));
        int pathLine = directiveLine;
        for (int j = directiveLine + 1; args.Count < 2 && j < lines.Count; j++)
        {
            string next = lines[j].Trim();
            if (next.Length == 0 || next.StartsWith("#")) continue;
            if (next.StartsWith("$")) break;
            args.AddRange(PathArguments(next));
            pathLine = j;
        }
        return new UndergroundReference(args.Count > 0 ? args[0] : "", args.Count > 1 ? args[1] : "", directiveLine, pathLine);
    }

    /// <summary>Rewrites the existing declaration, or inserts one before the construction section.</summary>
    public static BuildingDocument ApplyPaths(BuildingDocument document, string nmfPath, string mtlPath)
    {
        ArgumentNullException.ThrowIfNull(document);
        string line = $"$UNDERGROUND_MESH_WORKSHOP {Quote(nmfPath)} {Quote(mtlPath)}";
        var declaration = Declaration(document.Text.Texts);
        if (declaration != null)
        {
            var doc = document.RewriteLine(declaration.DirectiveLine, line);
            return declaration.PathLine != declaration.DirectiveLine ? doc.RemoveLines(new[] { declaration.PathLine }) : doc;
        }
        var lines = document.Text.Lines;
        int index = ConnectionModel.ConstructionSectionIndex(document.Text.Texts);
        var addition = new List<string> { line };
        if (index > 0 && lines[index - 1].Text.Trim().Length > 0) addition.Insert(0, "");
        if (index < lines.Count && lines[index].Text.Trim().Length > 0) addition.Add("");
        return document.InsertLines(index, addition);
    }

    // A path with whitespace is double-quoted; embedded double quotes become single quotes.
    static string Quote(string path) => path.Any(char.IsWhiteSpace) ? $"\"{path.Replace("\"", "'")}\"" : path;
}
