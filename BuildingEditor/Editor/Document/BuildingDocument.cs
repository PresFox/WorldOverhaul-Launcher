namespace WorldOverhaul.BuildingEditor.Document;

/// <summary>One continuation line that belongs to a directive: its file line index, trimmed text
/// and the tokens of that text.</summary>
public sealed record DirectiveBlockLine(int Line, string Text, IReadOnlyList<string> Tokens);

/// <summary>One "$DIRECTIVE" line with its arguments, trailing comment and continuation lines.</summary>
public sealed record Directive(int Index, string Name, string UpperName, IReadOnlyList<string> Args, string Comment,
    int Line, int EndLine, IReadOnlyList<DirectiveBlockLine> Block, string Raw);

/// <summary>The edit for a directive: the head name, then the arguments, comment and block lines.
/// A null argument keeps the directive's current value when replacing; for an insert every null
/// means empty.</summary>
public sealed record DirectiveEdit(string Name, IReadOnlyList<string>? Args = null, string? Comment = null, IReadOnlyList<string>? Block = null);

/// <summary>
/// An immutable document over one building.ini: the <see cref="Text"/> as it is on disk, the
/// <see cref="Directives"/> parsed from it, and the <see cref="Schema"/> they were parsed with.
/// Every edit returns a new document; only the lines of the touched directive change, everything
/// else stays byte-identical.
/// </summary>
public sealed class BuildingDocument
{
    public BuildingText Text { get; }
    public IReadOnlyList<Directive> Directives { get; }
    public BuildingSchema Schema { get; }

    BuildingDocument(BuildingText text, IReadOnlyList<Directive> directives, BuildingSchema schema)
    {
        Text = text;
        Directives = directives;
        Schema = schema;
    }

    public static BuildingDocument Parse(BuildingText text, BuildingSchema schema)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(schema);
        return new BuildingDocument(text, IniModel.Parse(text.Texts, schema), schema);
    }

    public IReadOnlyList<Directive> Find(string name) => IniModel.Find(Directives, name);

    /// <summary>The directive whose [Line, EndLine] covers <paramref name="line"/>, or null.</summary>
    public Directive? At(int line) => Directives.FirstOrDefault(d => line >= d.Line && line <= d.EndLine);

    public int FileEndLine => IniModel.FileEndLine(Text.Texts);

    /// <summary>The lines joined by "\n" — what the Text tab shows.</summary>
    public string ToPlainText() => Text.ToPlainText();

    public BuildingDocument Replace(Directive directive, DirectiveEdit changes) => Apply(IniModel.Replace(Text.Texts, directive, changes));

    public BuildingDocument Remove(Directive directive) => Apply(IniModel.Remove(Text.Texts, directive));

    public BuildingDocument Insert(int at, DirectiveEdit directive, bool spaced = true) => Apply(IniModel.Insert(Text.Texts, at, directive, spaced));

    /// <summary>Rewrites one raw line, keeping its ending.</summary>
    public BuildingDocument RewriteLine(int line, string text) => RewriteLines(new[] { (line, text) });

    /// <summary>Rewrites several raw lines. Every line must be distinct and within range.</summary>
    public BuildingDocument RewriteLines(IReadOnlyList<(int Line, string Text)> edits)
    {
        var lines = Text.Lines.ToArray();
        var seen = new HashSet<int>();
        foreach (var (line, _) in edits)
        {
            if (line < 0 || line >= lines.Length) throw new ArgumentOutOfRangeException(nameof(edits), $"Line {line} is outside the document's {lines.Length} lines.");
            if (!seen.Add(line)) throw new ArgumentOutOfRangeException(nameof(edits), $"Line {line} appears more than once.");
        }
        foreach (var (line, text) in edits) lines[line] = lines[line] with { Text = text };
        return WithLines(lines);
    }

    /// <summary>Raw removal with no blank-line collapsing.</summary>
    public BuildingDocument RemoveLines(IReadOnlyCollection<int> lines)
    {
        var removed = new HashSet<int>(lines);
        return WithLines(Text.Lines.Where((_, i) => !removed.Contains(i)).ToArray());
    }

    /// <summary>Raw insertion at index <paramref name="at"/> (0..Lines.Count) with no blank padding;
    /// new lines take the dominant ending.</summary>
    public BuildingDocument InsertLines(int at, IReadOnlyList<string> texts)
    {
        if (at < 0 || at > Text.Lines.Count) throw new ArgumentOutOfRangeException(nameof(at), $"Index {at} is outside 0..{Text.Lines.Count}.");
        string ending = Text.DominantEnding;
        var result = new List<IniLine>(Text.Lines);
        result.InsertRange(at, texts.Select(t => new IniLine(t, ending)));
        return WithLines(result);
    }

    public int InsertionIndex(string category, EditorMode mode) =>
        IniModel.InsertionIndex(Text.Texts, Directives, category, Schema.CategoryOrder, name => Schema.CategoryOf(name, mode));

    public static IReadOnlyList<string> Tokenize(string text) => IniModel.Tokenize(text);
    public static bool IsDirectiveLine(string line) => IniModel.IsDirectiveLine(line);
    public static bool IsCommentLine(string line) => IniModel.IsCommentLine(line);
    public static (string Name, IReadOnlyList<string> Args, string Comment) SplitDirectiveLine(string line) => IniModel.SplitDirectiveLine(line);
    public static IReadOnlyList<string> Render(DirectiveEdit directive) => IniModel.Render(directive);

    BuildingDocument Apply(IReadOnlyList<LineEdit> edits)
    {
        string ending = Text.DominantEnding;
        var lines = edits.Select(e => new IniLine(e.Text, e.Source >= 0 ? Text.Lines[e.Source].Ending : ending)).ToArray();
        return WithLines(lines);
    }

    internal BuildingDocument WithLines(IReadOnlyList<IniLine> lines)
    {
        // Only a file's last line may lack an ending. When an edit puts another line after such a
        // line (an append to a file without a trailing newline), that line needs an ending now,
        // else the two would run together when encoded. New lines always carry the dominant ending.
        var fixedLines = lines.ToArray();
        string ending = Text.DominantEnding;
        for (int i = 0; i < fixedLines.Length - 1; i++)
            if (fixedLines[i].Ending.Length == 0) fixedLines[i] = fixedLines[i] with { Ending = ending };
        var text = Text.WithLines(fixedLines);
        return new BuildingDocument(text, IniModel.Parse(text.Texts, Schema), Schema);
    }
}
