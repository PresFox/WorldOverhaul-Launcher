namespace WorldOverhaul.BuildingEditor.Document;

/// <summary>One line of a building.ini: its text and the ending that followed it on disk.</summary>
public sealed record IniLine(string Text, string Ending);

/// <summary>
/// The bytes of a building.ini split into lines without losing a byte. Every line keeps its own
/// ending ("\r\n", "\n", "\r" or "" for a last line without one), so
/// <see cref="Decode(byte[])"/> followed by <see cref="Encode"/> reproduces the input for every
/// input, mixed endings included. The encoding is strict UTF-8 when the bytes are valid UTF-8,
/// Latin-1 otherwise; a leading UTF-8 byte order mark sets <see cref="HasBom"/> and is not a line.
/// </summary>
public sealed record BuildingText(IReadOnlyList<IniLine> Lines, System.Text.Encoding Encoding, bool HasBom)
{
    public static BuildingText Decode(byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        bool hasBom = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF;
        byte[] content = hasBom ? bytes[3..] : bytes;
        System.Text.Encoding encoding;
        string text;
        try
        {
            encoding = new System.Text.UTF8Encoding(false, true);
            text = encoding.GetString(content);
        }
        catch (System.Text.DecoderFallbackException)
        {
            encoding = System.Text.Encoding.Latin1;
            text = encoding.GetString(content);
        }
        return new BuildingText(SplitLines(text), encoding, hasBom);
    }

    public byte[] Encode()
    {
        using var stream = new MemoryStream();
        if (HasBom)
        {
            stream.WriteByte(0xEF);
            stream.WriteByte(0xBB);
            stream.WriteByte(0xBF);
        }
        foreach (var line in Lines)
        {
            Write(stream, line.Text);
            Write(stream, line.Ending);
        }
        return stream.ToArray();

        void Write(MemoryStream target, string value)
        {
            if (value.Length == 0) return;
            var bytes = Encoding.GetBytes(value);
            target.Write(bytes, 0, bytes.Length);
        }
    }

    /// <summary>The most frequent non-empty ending, "\r\n" when no line has an ending.</summary>
    public string DominantEnding
    {
        get
        {
            var counts = new Dictionary<string, int>();
            var order = new List<string>();
            foreach (var line in Lines)
            {
                if (line.Ending.Length == 0) continue;
                if (!counts.ContainsKey(line.Ending))
                {
                    counts[line.Ending] = 0;
                    order.Add(line.Ending);
                }
                counts[line.Ending]++;
            }
            string best = "\r\n";
            int bestCount = 0;
            foreach (var ending in order)
                if (counts[ending] > bestCount) { best = ending; bestCount = counts[ending]; }
            return best;
        }
    }

    public IReadOnlyList<string> Texts => Lines.Select(line => line.Text).ToArray();

    public BuildingText WithLines(IReadOnlyList<IniLine> lines) => this with { Lines = lines };

    /// <summary>Splits on "\r\n", "\n" and "\r"; UTF-8, no BOM. Used by tests and the Text tab.</summary>
    public static BuildingText FromString(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return new BuildingText(SplitLines(text), new System.Text.UTF8Encoding(false, true), false);
    }

    /// <summary>The texts joined by "\n" — what the Text tab shows.</summary>
    public string ToPlainText() => string.Join("\n", Texts);

    static IReadOnlyList<IniLine> SplitLines(string text)
    {
        var lines = new List<IniLine>();
        int start = 0, i = 0;
        while (i < text.Length)
        {
            char c = text[i];
            if (c == '\r')
            {
                if (i + 1 < text.Length && text[i + 1] == '\n') { lines.Add(new IniLine(text[start..i], "\r\n")); i += 2; }
                else { lines.Add(new IniLine(text[start..i], "\r")); i += 1; }
                start = i;
            }
            else if (c == '\n')
            {
                lines.Add(new IniLine(text[start..i], "\n"));
                i += 1;
                start = i;
            }
            else i++;
        }
        if (start < text.Length || lines.Count == 0) lines.Add(new IniLine(text[start..], ""));
        return lines;
    }
}
