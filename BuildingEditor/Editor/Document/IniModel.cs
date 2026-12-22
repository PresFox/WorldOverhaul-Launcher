using System.Text.RegularExpressions;

namespace WorldOverhaul.BuildingEditor.Document;

/// <summary>A line an edit produced: its text, and the line index it came from (a kept line keeps
/// its original ending) or -1 (a new line, which takes the document's dominant ending).</summary>
internal readonly record struct LineEdit(string Text, int Source);

/// <summary>
/// The pure, line-array port of the web tool's <c>ini_model.js</c>. Every function keeps the same
/// behaviour; the only additions are the source tracking carried in <see cref="LineEdit"/> so the
/// document layer can preserve endings byte-for-byte, and a schema that may be null (a schema-less
/// parse attaches the file's closing "end" to the last directive, exactly as the web tool).
/// </summary>
internal static class IniModel
{
    static readonly Regex DirectiveRegex = new(@"^\s*\$", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    // Workshop files also use a bare "--" divider between coordinate blocks.
    static readonly Regex CommentRegex = new(@"^\s*(#|//|-{3,}|--\s*$)", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    static readonly Regex TokenRegex = new("\"[^\"]*\"|\\S+", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public static IReadOnlyList<string> Tokenize(string text)
    {
        var result = new List<string>();
        foreach (Match match in TokenRegex.Matches(text)) result.Add(match.Value);
        return result;
    }

    public static bool IsDirectiveLine(string line) => DirectiveRegex.IsMatch(line);
    public static bool IsCommentLine(string line) => CommentRegex.IsMatch(line);

    /// <summary>Splits "$NAME a b  // note" into name, args and comment. A comment starts at the
    /// first argument token beginning with "#" or "//"; quoted strings are kept whole.</summary>
    public static (string Name, IReadOnlyList<string> Args, string Comment) SplitDirectiveLine(string line)
    {
        var tokens = Tokenize(line.Trim());
        int cut = -1;
        for (int i = 1; i < tokens.Count; i++)
            if (tokens[i].StartsWith('#') || tokens[i].StartsWith("//")) { cut = i; break; }
        var args = cut >= 0 ? tokens.Skip(1).Take(cut - 1).ToArray() : tokens.Skip(1).ToArray();
        var comment = cut >= 0 ? string.Join(" ", tokens.Skip(cut)) : "";
        return (tokens[0], args, comment);
    }

    /// <summary>The index of the closing bare "end" line, or -1.</summary>
    public static int FileEndLine(IReadOnlyList<string> lines)
    {
        int last = lines.Count - 1;
        while (last >= 0 && lines[last].Trim().Length == 0) last--;
        return last >= 0 && lines[last].Trim().Equals("end", StringComparison.OrdinalIgnoreCase) ? last : -1;
    }

    static string? TerminatorOf(BuildingSchema? schema, string name) => schema?.TerminatorOf(name);

    public static IReadOnlyList<Directive> Parse(IReadOnlyList<string> lines, BuildingSchema? schema)
    {
        var directives = new List<Directive>();
        int fileEnd = schema != null ? FileEndLine(lines) : -1;
        for (int i = 0; i < lines.Count; i++)
        {
            if (!IsDirectiveLine(lines[i])) continue;
            var (name, args, comment) = SplitDirectiveLine(lines[i]);
            var block = new List<DirectiveBlockLine>();
            int endLine = i;
            for (int j = i + 1; j < lines.Count && !IsDirectiveLine(lines[j]); j++)
            {
                if (lines[j].Trim().Length == 0 || IsCommentLine(lines[j])) continue;
                string text = lines[j].Trim();
                bool termIsEnd = string.Equals(TerminatorOf(schema, name) ?? "", "end", StringComparison.OrdinalIgnoreCase);
                bool notTerminatedYet = !block.Any(b => b.Text.Equals("end", StringComparison.OrdinalIgnoreCase));
                if (j == fileEnd && !(termIsEnd && notTerminatedYet)) break;
                block.Add(new DirectiveBlockLine(j, text, Tokenize(text)));
                endLine = j;
            }
            directives.Add(new Directive(directives.Count, name, name.ToUpperInvariant(), args, comment, i, endLine, block, lines[i]));
            i = endLine;
        }
        return directives;
    }

    public static IReadOnlyList<Directive> Find(IReadOnlyList<Directive> directives, string name)
    {
        string wanted = name.ToUpperInvariant();
        return directives.Where(d => d.UpperName == wanted).ToArray();
    }

    /// <summary>Lines for one directive: the head, then the already-formatted block lines.</summary>
    public static IReadOnlyList<string> Render(DirectiveEdit edit)
    {
        var args = edit.Args ?? Array.Empty<string>();
        string comment = edit.Comment ?? "";
        var block = edit.Block ?? Array.Empty<string>();
        string head = string.Join(" ", args.Prepend(edit.Name)) + (comment.Length > 0 ? "  " + comment : "");
        return block.Prepend(head).ToArray();
    }

    public static IReadOnlyList<LineEdit> Replace(IReadOnlyList<string> lines, Directive directive, DirectiveEdit changes)
    {
        var next = new DirectiveEdit(
            changes.Name,
            changes.Args ?? directive.Args,
            changes.Comment ?? directive.Comment,
            changes.Block ?? directive.Block.Select(b => b.Text).ToArray());
        var rendered = Render(next);
        string head = rendered[0];
        var blockTexts = rendered.Skip(1).ToArray();
        var oldBlock = new HashSet<int>(directive.Block.Select(item => item.Line));
        var range = new List<LineEdit>();
        int used = 0;
        for (int i = directive.Line; i <= directive.EndLine; i++)
        {
            if (i == directive.Line) { range.Add(SameTokens(head, lines[i]) ? new LineEdit(lines[i], i) : new LineEdit(head, -1)); continue; }
            if (!oldBlock.Contains(i)) { range.Add(new LineEdit(lines[i], i)); continue; }
            if (used < blockTexts.Length)
            {
                string text = blockTexts[used++];
                range.Add(SameTokens(text, lines[i]) ? new LineEdit(lines[i], i) : new LineEdit(text, -1));
            }
        }
        while (used < blockTexts.Length) range.Add(new LineEdit(blockTexts[used++], -1));
        return Splice(lines, directive.Line, directive.EndLine - directive.Line + 1, range);
    }

    /// <summary>Removals keep the file's closing "end" line even when a schema-less parse attached
    /// it to the removed directive, and collapse the blank pair a mid-file removal leaves.</summary>
    public static IReadOnlyList<LineEdit> Remove(IReadOnlyList<string> lines, Directive directive)
    {
        int fileEnd = FileEndLine(lines);
        bool keepEnd = fileEnd > directive.Line && fileEnd <= directive.EndLine;
        int deleteCount = (keepEnd ? fileEnd : directive.EndLine + 1) - directive.Line;
        var result = Splice(lines, directive.Line, deleteCount, Array.Empty<LineEdit>());
        int at = directive.Line;
        if (at > 0 && at < result.Count && result[at].Text.Trim().Length == 0 && result[at - 1].Text.Trim().Length == 0)
            result.RemoveAt(at);
        if (at == result.Count && at > 0 && result[at - 1].Text.Trim().Length == 0)
            result.RemoveAt(at - 1);
        return result;
    }

    /// <summary>Inserts a directive starting at line index <paramref name="at"/>, padded by single
    /// blank lines when it lands between non-blank lines and <paramref name="spaced"/> is true.</summary>
    public static IReadOnlyList<LineEdit> Insert(IReadOnlyList<string> lines, int at, DirectiveEdit edit, bool spaced)
    {
        var addition = new List<string>(Render(edit));
        int index = Math.Max(0, Math.Min(at, lines.Count));
        if (spaced)
        {
            if (index > 0 && lines[index - 1].Trim().Length > 0) addition.Insert(0, "");
            if (index < lines.Count && lines[index].Trim().Length > 0) addition.Add("");
        }
        var result = new List<LineEdit>(lines.Count + addition.Count);
        for (int i = 0; i < index; i++) result.Add(new LineEdit(lines[i], i));
        foreach (var line in addition) result.Add(new LineEdit(line, -1));
        for (int i = index; i < lines.Count; i++) result.Add(new LineEdit(lines[i], i));
        return result;
    }

    /// <summary>The line index where a new directive of <paramref name="category"/> belongs.</summary>
    public static int InsertionIndex(IReadOnlyList<string> lines, IReadOnlyList<Directive> directives,
        string category, IReadOnlyList<string> categoryOrder, Func<string, string?> categoryOf)
    {
        int Rank(string? id)
        {
            int index = -1;
            if (id != null)
                for (int k = 0; k < categoryOrder.Count; k++)
                    if (categoryOrder[k] == id) { index = k; break; }
            return index < 0 ? categoryOrder.Count : index;
        }

        int target = Rank(category);
        int fileEnd = FileEndLine(lines);
        Directive? final = directives.Count > 0 ? directives[directives.Count - 1] : null;
        int Clamp(int at) => fileEnd >= 0 && at > fileEnd && (final == null || fileEnd > final.EndLine) ? fileEnd : at;

        Directive? last = null;
        foreach (var directive in directives)
            if (string.Equals(categoryOf(directive.Name), category, StringComparison.Ordinal)) last = directive;
        if (last != null) return Clamp(last.EndLine + 1);
        foreach (var directive in directives)
            if (Rank(categoryOf(directive.Name)) > target) return directive.Line;
        if (directives.Count > 0) return Clamp(directives[directives.Count - 1].EndLine + 1);
        int end = lines.Count;
        while (end > 0 && lines[end - 1].Trim().Length == 0) end--;
        return Clamp(end);
    }

    static bool SameTokens(string a, string b) => string.Join(" ", Tokenize(a)) == string.Join(" ", Tokenize(b));

    static List<LineEdit> Splice(IReadOnlyList<string> lines, int start, int deleteCount, IReadOnlyList<LineEdit> range)
    {
        var result = new List<LineEdit>(lines.Count - deleteCount + range.Count);
        for (int i = 0; i < start; i++) result.Add(new LineEdit(lines[i], i));
        result.AddRange(range);
        for (int i = start + deleteCount; i < lines.Count; i++) result.Add(new LineEdit(lines[i], i));
        return result;
    }
}
