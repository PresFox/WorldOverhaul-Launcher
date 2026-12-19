using System.Xml;
using WorldOverhaul.BuildingEditor.Document;
using WorldOverhaul.BuildingEditor.Graphs;

namespace WorldOverhaul.BuildingEditor.Sources;

internal static class BuildingSaveIdentity
{
    static readonly StringComparison PathComparison = OperatingSystem.IsWindows()
        ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    // Only the unpublished copy receives a literal display name. Keep the original internal ID,
    // all block rows and the exact line endings of surviving lines.
    public static void SetName(string iniPath, string name, bool enable)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Contains('"') || name.Any(char.IsControl))
            throw new InvalidDataException("Enter a building name without double quotes or control characters.");
        string ini = StagedDefinition(iniPath);
        byte[] expected = File.ReadAllBytes(ini);
        var text = BuildingText.Decode(expected);
        if (text.Encoding.GetString(text.Encoding.GetBytes(name)) != name)
            throw new InvalidDataException("The building name cannot be represented in this definition's text encoding.");
        var lines = text.Lines.ToList();
        string replacement = $"$NAME_STR \"{name}\"";
        bool named = false;
        var remove = new HashSet<int>();
        foreach (var (index, token) in IdentityRows(text))
        {
            bool disabled = token == "$DISABLED";
            if (disabled && !enable) continue;
            var line = lines[index];
            string raw = line.Text;
            int indent = raw.Length - raw.TrimStart().Length;
            int comment = CommentStart(raw, indent + token.Length);
            if (!disabled && !named)
            {
                int suffix = raw[..comment].TrimEnd().Length;
                lines[index] = line with { Text = raw[..indent] + replacement + raw[suffix..] };
                named = true;
            }
            else if (comment < raw.Length)
                lines[index] = line with { Text = raw[..indent] + raw[comment..] };
            else remove.Add(index);
        }
        var kept = lines.Where((_, i) => !remove.Contains(i)).ToList();
        if (!named)
        {
            // A retained disable marker stays first.
            int at = !enable && kept.Count > 0 && Token(kept[0]) == "$DISABLED" ? 1 : 0;
            if (at == 1 && kept[0].Ending.Length == 0) kept[0] = kept[0] with { Ending = text.DominantEnding };
            kept.Insert(at, new(replacement, text.DominantEnding));
        }
        LegacySidecarSave.StageFile(ini, expected, text.WithLines(kept).Encode());
    }

    public static void NameGraph(string iniPath, string folderName)
    {
        string ini = StagedDefinition(iniPath);
        if (BuildingGraphSidecar.FindLegacy(ini) is not { } found) return;
        string path = PathGuard.Within(Path.GetDirectoryName(ini)!, Path.GetFileName(found));
        byte[] original = File.ReadAllBytes(path);
        // A declared enhanced graph can have an arbitrary filename, even a legacy-looking one.
        try
        {
            using var stream = new MemoryStream(original, writable: false);
            using var reader = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit });
            reader.MoveToContent();
            if (reader.Name != "buildingGraph" || reader.GetAttribute("format") != "legacy") return;
        }
        catch (XmlException ex) { throw new InvalidDataException(ex.Message, ex); }
        var sidecar = new LegacySidecarSave(path, original, original, LegacyGraphCodec.Read(original));
        sidecar.NameNewBuilding(folderName);
        sidecar.StageInDraft(original);
    }

    public static void DisableOriginal(BuildingLocation source, byte[] expected)
    {
        ArgumentNullException.ThrowIfNull(expected);
        string ini = OriginalDefinition(source);
        LegacySidecarSave.WithBuildingLock(ini, () =>
        {
            LegacySidecarSave.Verify(ini, expected);
            var text = BuildingText.Decode(expected);
            if (IdentityRows(text).Any(row => row.Token == "$DISABLED")) return false;
            string backup = PathGuard.Within(Path.GetDirectoryName(ini)!, Path.GetFileName(ini) + ".bak");
            if (!File.Exists(backup)) LegacySidecarSave.StageFile(backup, null, expected);
            var updated = text.WithLines([new("$DISABLED", text.DominantEnding), .. text.Lines]);
            LegacySidecarSave.StageFile(ini, expected, updated.Encode());
            return true;
        });
    }

    static string StagedDefinition(string iniPath)
    {
        string full = Path.GetFullPath(iniPath);
        if (!Path.GetFileName(full).Equals("building.ini", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("The staged definition must be named building.ini.");
        return PathGuard.Within(Path.GetDirectoryName(full)!, Path.GetFileName(full));
    }

    static string OriginalDefinition(BuildingLocation source)
    {
        string path;
        if (source.Source == BuildingSource.Native && Path.GetFileName(source.Name) == source.Name)
            path = PathGuard.Within(source.MediaRoot, Path.Combine("buildings_types", source.Name + ".ini"));
        else if (source.Source == BuildingSource.Workshop)
        {
            string root = source.WorkshopRoot is { } library &&
                Path.GetFullPath(source.Folder).StartsWith(Path.TrimEndingDirectorySeparator(Path.GetFullPath(library))
                    + Path.DirectorySeparatorChar, PathComparison)
                ? library : SubscribedRoot(source.Folder);
            string relative = Path.GetRelativePath(root, source.Folder);
            if (relative == ".") throw new IOException("Select a subscribed building inside a Workshop item.");
            path = PathGuard.Within(root, Path.Combine(relative, "building.ini"));
        }
        else throw new IOException("Only native and subscribed buildings can be disabled when saving a copy.");
        if (!path.Equals(Path.GetFullPath(source.IniPath), PathComparison))
            throw new IOException("The original building no longer matches the selected definition.");
        return path;
    }

    // The launcher inventory can locate subscribed items even when the game is outside Steam.
    static string SubscribedRoot(string folder)
    {
        for (DirectoryInfo? item = new(folder); item != null; item = item.Parent)
            if (item.Name.Length > 0 && item.Name.All(char.IsAsciiDigit) &&
                item.Parent is { Name: "784150" } root &&
                root.Parent?.Name.Equals("content", PathComparison) == true &&
                root.Parent.Parent?.Name.Equals("workshop", PathComparison) == true)
                return root.FullName;
        throw new IOException("Cannot verify the original building's subscribed Workshop folder.");
    }

    static string Token(IniLine line)
    {
        var row = line.Text.AsSpan().TrimStart();
        if (row.IsEmpty || row[0] != '$') return "";
        int length = 1;
        while (length < row.Length && !char.IsWhiteSpace(row[length])) length++;
        return row[..length].ToString().ToUpperInvariant();
    }

    // Core consumes component blocks before the game's definition parser sees the file.
    // Recognise paired blocks from other components as well as known openers missing their end.
    static IEnumerable<(int Index, string Token)> IdentityRows(BuildingText text)
    {
        var tokens = text.Lines.Select(Token).ToArray();
        var ends = tokens.Where(t => t.Contains('.') && t.EndsWith("_ADD", StringComparison.Ordinal)).ToHashSet();
        string? end = null;
        for (int i = 0; i < tokens.Length; i++)
        {
            string token = tokens[i];
            if (end != null)
            {
                if (token == end) end = null;
                continue;
            }
            if (token is "$CORE.TYPE" or "$CORE.PURPOSE" or "$WORLDLIGHT.LAMP" or "$INFRASTRUCTURE.CONNECTIONS"
                or "$INFRASTRUCTURE.FREE_TRAINSETS" or "$INFRASTRUCTURE.UTILITY" || token.Contains('.') && ends.Contains(token + "_ADD"))
                end = token + "_ADD";
            else if (token is "$NAME" or "$NAME_STR" or "$DISABLED") yield return (i, token);
        }
    }

    static int CommentStart(string raw, int start)
    {
        bool quoted = false;
        for (int i = start; i < raw.Length; i++)
        {
            if (raw[i] == '"') quoted = !quoted;
            if (!quoted && char.IsWhiteSpace(raw[i - 1]) &&
                (raw[i] == '#' || raw.AsSpan(i).StartsWith("//", StringComparison.Ordinal))) return i;
        }
        return raw.Length;
    }
}
