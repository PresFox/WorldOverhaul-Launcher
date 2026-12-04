namespace WorldOverhaul.BuildingEditor.Sources;

/// <summary>The fields the listing needs from a workshop item's <c>workshopconfig.ini</c>.</summary>
public sealed record WorkshopConfig(string? ItemId, string? ItemType, string? ItemName, IReadOnlyList<string> Objects, bool IsBuilding);

/// <summary>
/// Reads a workshop item's <c>workshopconfig.ini</c>: the launcher's tokeniser (whitespace and BOM
/// skipped, <c>#</c> comments, quoted tokens, unterminated quote and NUL rejected) extended with
/// the web tool's <c>$OBJECT_BUILDING</c> objects and <c>$TYPE_BUILDING</c> flag.
/// </summary>
public static class WorkshopConfigParser
{
    const long MaxBytes = 1024L * 1024;
    const string BuildingType = "WORKSHOP_ITEMTYPE_BUILDING";

    /// <summary>The config at <paramref name="path"/>, or null when the file is missing. A config
    /// over 1 MiB is rejected; the text is strict UTF-8 with a Latin-1 fallback.</summary>
    public static WorkshopConfig? Read(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        if (!File.Exists(path)) return null;
        if (new FileInfo(path).Length > MaxBytes) throw new InvalidDataException("workshopconfig.ini exceeds 1 MiB.");
        return Parse(BuildingStore.DecodeText(File.ReadAllBytes(path), path));
    }

    public static WorkshopConfig Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (text.Contains('\0')) throw new InvalidDataException("Metadata contains NUL bytes.");
        int position = 0;
        (string Text, bool Quoted)? Next()
        {
            while (position < text.Length)
            {
                if (char.IsWhiteSpace(text[position]) || text[position] == '﻿') { position++; continue; }
                if (text[position] == '#') { while (position < text.Length && text[position] != '\n') position++; continue; }
                bool quoted = text[position] == '"'; if (quoted) position++;
                int start = position;
                if (quoted)
                {
                    while (position < text.Length && text[position] != '"') position++;
                    if (position == text.Length) throw new InvalidDataException("Unterminated quoted text in workshopconfig.ini.");
                    return (text[start..position++], true);
                }
                while (position < text.Length && !char.IsWhiteSpace(text[position]) && text[position] != '"') position++;
                return (text[start..position], false);
            }
            return null;
        }

        string? itemId = null, itemType = null, itemName = null;
        var objects = new List<string>();
        bool typeBuilding = false;

        while (Next() is { } token)
        {
            if (token.Quoted) continue;   // a stray quoted token is not a key
            string key = token.Text.ToUpperInvariant();
            if (key == "$TYPE_BUILDING") { typeBuilding = true; continue; }
            if (key == "$OBJECT_BUILDING")
            {
                // A bare "$OBJECT_BUILDING" followed by the next key has no value: that key must
                // not be swallowed as the value, so the position is put back in front of it.
                int before = position;
                var value = Next() ?? throw new InvalidDataException("Missing $OBJECT_BUILDING value.");
                if (!value.Quoted && value.Text.StartsWith('$')) { position = before; continue; }
                if (value.Text.Length > 0) objects.Add(value.Text);
                continue;
            }
            if (key is not ("$ITEM_NAME" or "$ITEM_DESC" or "$ITEM_TYPE" or "$ITEM_ID")) continue;
            var val = Next() ?? throw new InvalidDataException("Missing " + key + " value.");
            bool quotedText = key is "$ITEM_NAME" or "$ITEM_DESC";
            if (quotedText && !val.Quoted) throw new InvalidDataException(key + " must be quoted.");
            if (!quotedText && (val.Quoted || val.Text.StartsWith('$'))) throw new InvalidDataException("Invalid " + key + " value.");
            switch (key)
            {
                case "$ITEM_ID":
                    if (itemId != null) throw new InvalidDataException("Duplicate $ITEM_ID.");
                    itemId = val.Text; break;
                case "$ITEM_TYPE":
                    if (itemType != null) throw new InvalidDataException("Duplicate $ITEM_TYPE.");
                    itemType = val.Text; break;
                case "$ITEM_NAME":
                    if (itemName != null) throw new InvalidDataException("Duplicate $ITEM_NAME.");
                    itemName = val.Text; break;
                // $ITEM_DESC is read and validated but not part of the listing.
            }
        }

        bool isBuilding = string.Equals(itemType, BuildingType, StringComparison.OrdinalIgnoreCase) || typeBuilding;
        return new WorkshopConfig(itemId, itemType, itemName, objects, isBuilding);
    }
}
