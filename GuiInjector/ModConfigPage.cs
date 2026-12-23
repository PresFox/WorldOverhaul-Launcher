using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace WorldOverhaul.Injector;

internal sealed record ModConfigField(string Key, string Label, string Kind, string[] Values,
    decimal Minimum = 0, decimal Maximum = 0, decimal Step = 1)
{
    internal string? Error(string? value)
    {
        if (value == null) return "Not set. Choose a value to add this setting.";
        if (value.Contains('\n') || value.Contains('\r') || value.Contains('\0')) return "Enter a single-line value.";
        if (Kind is "CHOICE" or "DROPDOWN" or "TOGGLE")
            return Values.Contains(value, StringComparer.Ordinal) ? null : "The saved value is not one of the available choices.";
        if (Kind is "SLIDER" or "NUMBER")
            return decimal.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) && n >= Minimum && n <= Maximum
                ? null : $"Enter a number between {Minimum.ToString(CultureInfo.InvariantCulture)} and {Maximum.ToString(CultureInfo.InvariantCulture)}.";
        return value != value.Trim() ? "Leading or trailing whitespace is not supported." : null;
    }
}
internal sealed record ModConfigItem(string Kind, string Text, ModConfigField? Field = null);
internal sealed record ModConfigDescriptor(string File, IReadOnlyList<ModConfigItem> Items)
{
    internal IEnumerable<ModConfigField> Fields => Items.Where(x => x.Field != null).Select(x => x.Field!);
    internal static ModConfigDescriptor Parse(string text, string filename)
    {
        var items = new List<ModConfigItem>();
        var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string? file = null, label = null;
        var lines = text.Split('\n');
        for (int i = 0; i < lines.Length; i++) {
            string line = lines[i].Trim().TrimStart('\uFEFF');
            if (line.Length == 0 || line[0] is '#' or ';') continue;
            InvalidDataException Invalid(string message) => new($"{filename}:{i + 1}: {message}");
            if (line.Contains('\0')) throw Invalid("NUL characters are not allowed.");
            if (line.StartsWith('$')) {
                if (label != null) throw Invalid("A label must be followed by a control.");
                var directive = Regex.Match(line, "^\\$(HEADER|SECTION|FILE)\\s+\"([^\"]+)\"$", RegexOptions.IgnoreCase);
                if (!directive.Success) throw Invalid("Expected $HEADER, $SECTION or $FILE followed by quoted text.");
                string kind = directive.Groups[1].Value.ToUpperInvariant(), value = directive.Groups[2].Value;
                if (kind == "FILE") {
                    if (file != null) throw Invalid("Only one $FILE is supported.");
                    if (Path.IsPathRooted(value) || value.Contains(':') || value.Split('/', '\\').Any(x => x is ".." or "." or ""))
                        throw Invalid("$FILE must be a relative file within the component configuration directory.");
                    file = value;
                } else items.Add(new(kind, value));
                continue;
            }
            var control = Regex.Match(line, @"^([A-Za-z_][A-Za-z0-9_.-]*)\s*=\s*\[([^\[\]]+)\]$");
            if (!control.Success) {
                if (line.Contains('=') || line.Contains('[') || line.Contains(']') || label != null) throw Invalid("Expected key=[CONTROL:arguments].");
                label = line; continue;
            }
            string key = control.Groups[1].Value;
            if (!keys.Add(key)) throw Invalid("Duplicate setting: " + key);
            var parts = control.Groups[2].Value.Split(':').Select(x => x.Trim()).ToArray();
            string type = parts[0].ToUpperInvariant(); if (type == "BUTTON") type = "CHOICE";
            string[] values = parts.Skip(1).ToArray();
            decimal min = 0, max = 0, step = 1;
            switch (type) {
                case "FILE": case "FOLDER":
                    if(values.Length is <1 or >2 || !Regex.IsMatch(values[0],@"^[A-Za-z_][A-Za-z0-9_-]*$") ||
                       (values.Length==2 && (string.IsNullOrWhiteSpace(values[1]) || Path.IsPathRooted(values[1]) || values[1].Contains(':') || values[1].Split('/', '\\').Any(string.IsNullOrEmpty))))
                        throw Invalid("Expected FILE/FOLDER:root-name[:subdirectory].");
                    break;
                case "TEXTBOX": if (values.Length != 0) throw Invalid("TEXTBOX takes no arguments."); break;
                case "TOGGLE": case "CHOICE": case "DROPDOWN":
                    if (values.Length < 2 || (type == "TOGGLE" && values.Length != 2) || values.Any(string.IsNullOrEmpty) || values.Distinct().Count() != values.Length)
                        throw Invalid("Choices must contain distinct nonempty values; TOGGLE requires exactly two.");
                    break;
                case "NUMBER": case "SLIDER":
                    if (values.Length is < 2 or > 3 || !decimal.TryParse(values[0], NumberStyles.Float, CultureInfo.InvariantCulture, out min) ||
                        !decimal.TryParse(values[1], NumberStyles.Float, CultureInfo.InvariantCulture, out max) ||
                        (values.Length == 3 && !decimal.TryParse(values[2], NumberStyles.Float, CultureInfo.InvariantCulture, out step)) || min >= max || step <= 0)
                        throw Invalid("Expected minimum < maximum and a positive optional step.");
                    break;
                default: throw Invalid("Unknown control: " + type);
            }
            var field = new ModConfigField(key, label ?? key, type, values, min, max, step);
            items.Add(new("FIELD", field.Label, field)); label = null;
        }
        if (label != null) throw new InvalidDataException($"{filename}:{lines.Length}: Label has no control.");
        if (file == null) throw new InvalidDataException($"{filename}:1: Missing $FILE.");
        return new(file, items);
    }
}

// Text edits are confined to value spans. The descriptor never executes code.
internal sealed class ModConfigDocument
{
    private readonly string root, path;
    private string original;
    private byte[]? baseline;
    private Encoding encoding;
    private byte[] preamble;
    private readonly Dictionary<string, string?> changes = new(StringComparer.OrdinalIgnoreCase);
    internal ModConfigDescriptor Descriptor { get; }
    private readonly Dictionary<string,string> pickerRoots;
    private readonly bool droneCamSettings;
    internal bool IsDirty => changes.Count != 0;
    internal ModConfigDocument(string componentConfigDirectory, ModConfigDescriptor descriptor,
        IReadOnlyDictionary<string,string>? pathRoots = null, bool droneCamSettings = false)
    {
        root = Path.GetFullPath(componentConfigDirectory); Descriptor = descriptor;
        this.droneCamSettings = droneCamSettings;
        pickerRoots = new(StringComparer.OrdinalIgnoreCase) { ["config"] = root };
        if(pathRoots!=null)foreach(var pair in pathRoots)pickerRoots[pair.Key]=Path.GetFullPath(pair.Value);
        foreach(var field in descriptor.Fields.Where(f=>f.Kind is "FILE" or "FOLDER"))_ = PickerRoot(field);
        path = Configuration.Within(root, descriptor.File);
        baseline = File.Exists(path) ? File.ReadAllBytes(path) : null;
        (encoding, preamble) = Configuration.DetectEncoding(baseline ?? []);
        original = baseline == null ? "" : encoding.GetString(baseline, preamble.Length, baseline.Length - preamble.Length);
        Validate(original);
    }
    // DroneCam reads the first assignment, including the entire value after '='.
    // Only 0 disables guidance. Keep later rows intact when editing the active one.
    private bool GuidanceKey(string key) => droneCamSettings &&
        (key.Equals("tutorials", StringComparison.OrdinalIgnoreCase) || key.Equals("hints", StringComparison.OrdinalIgnoreCase));
    internal bool IsGuidanceSwitch(ModConfigField field) =>
        GuidanceKey(field.Key) && field.Kind == "TOGGLE" && field.Values is ["0", "1"];

    private void Validate(string text)
    {
        if (text.Contains('\0')) throw new InvalidDataException("The settings file contains NUL characters.");
        if (!droneCamSettings && Regex.IsMatch(text, @"^\s*\[", RegexOptions.Multiline)) throw new InvalidDataException("INI sections are not supported by this configuration page.");
        var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (Match m in Regex.Matches(text, @"^[\t ]*([^#;=\s][^=\r\n]*?)[\t ]*=", RegexOptions.Multiline))
            if (!keys.Add(m.Groups[1].Value.Trim()) && !GuidanceKey(m.Groups[1].Value.Trim()))
                throw new InvalidDataException("Duplicate setting: " + m.Groups[1].Value.Trim());
    }
    private static Match Entry(string text, string key)
    {
        string prefix = @"^[\t ]*" + Regex.Escape(key) + @"[\t ]*=";
        // Keep the separator before an inline comment when the existing value is empty.
        var empty = Regex.Match(text, prefix + @"(?<value>)(?<suffix>[\t ]+[#;][^\r\n]*)(?=\r?$)", RegexOptions.Multiline | RegexOptions.IgnoreCase);
        return empty.Success ? empty : Regex.Match(text, prefix + @"[\t ]*(?<value>[^\r\n]*?)(?<suffix>[\t ]+(?:[#;][^\r\n]*)?|[\t ]*)(?=\r?$)", RegexOptions.Multiline | RegexOptions.IgnoreCase);
    }
    internal string? Value(string key) => changes.TryGetValue(key, out var value) ? value : OriginalValue(key);
    private string? OriginalValue(string key)
    {
        if (GuidanceKey(key)) return CurrentSettingsText.Read(original, key, inlineComments: false, firstOccurrenceWins: true);
        var m = Entry(original, key);
        return m.Success ? m.Groups["value"].Value : null;
    }
    internal string PickerRoot(ModConfigField field)
    {
        if(!pickerRoots.TryGetValue(field.Values[0],out var directory))throw new InvalidDataException("Unknown picker root: "+field.Values[0]);
        // Descriptor roots may deliberately refer to sibling directories; selected values remain confined to the resolved root.
        return field.Values.Length==2?Path.GetFullPath(Path.Combine(directory,field.Values[1].Replace('\\',Path.DirectorySeparatorChar).Replace('/',Path.DirectorySeparatorChar))):directory;
    }
    internal string? FieldError(ModConfigField field,string? value)
    {
        var error=field.Error(value);if(error!=null)return error;
        if(field.Kind is not ("FILE" or "FOLDER"))return null;
        try{
            string target=value=="."?PickerRoot(field):Configuration.Within(PickerRoot(field),value!);
            if(field.Kind=="FILE"?!File.Exists(target):!Directory.Exists(target))return "The selected "+field.Kind.ToLowerInvariant()+" does not exist under its root.";
            return null;
        }catch(Exception e) when(e is IOException or InvalidDataException or ArgumentException){return e.Message;}
    }
    internal string RelativeSelection(ModConfigField field,string selected)
    {
        string relative=Path.GetRelativePath(PickerRoot(field),Path.GetFullPath(selected)).Replace('\\','/');
        var error=FieldError(field,relative);if(error!=null)throw new InvalidDataException(error);return relative;
    }
    internal void Set(string key, string value)
    {
        var field = Descriptor.Fields.Single(x => x.Key.Equals(key, StringComparison.OrdinalIgnoreCase));
        string? error = FieldError(field,value);
        if (error != null) throw new InvalidDataException(error);
        // Whitespace-prefixed # or ; denotes an inline comment in the supported format.
        if (Regex.IsMatch(value, @"\s[#;]")) throw new InvalidDataException("A value cannot contain an inline-comment delimiter preceded by whitespace.");
        if (value == OriginalValue(key)) changes.Remove(key); else changes[key] = value;
    }
    internal void Unset(string key)
    {
        var field = Descriptor.Fields.Single(x => x.Key.Equals(key, StringComparison.OrdinalIgnoreCase));
        // Removing the first key could activate a stale duplicate instead of the default.
        if (IsGuidanceSwitch(field)) {
            if (OriginalValue(key) == null) changes.Remove(key); else Set(key, "1");
            return;
        }
        if (OriginalValue(key) == null) changes.Remove(key); else changes[key] = null;
    }
    internal void Save()
    {
        Configuration.Within(root, Descriptor.File);
        byte[]? current = File.Exists(path) ? File.ReadAllBytes(path) : null;
        if ((baseline == null) != (current == null) || (baseline != null && !baseline.SequenceEqual(current!)))
            throw new IOException("This file changed outside the injector. Reload it before saving.");
        if (!IsDirty) return;
        string updated = original;
        string nl = original.Contains("\r\n") ? "\r\n" : "\n";
        foreach (var pair in changes) {
            if (GuidanceKey(pair.Key)) {
                updated = CurrentSettingsText.Set(updated, pair.Key, pair.Value, inlineComments: false, firstOccurrenceWins: true);
                continue;
            }
            var m = Entry(updated, pair.Key);
            if (pair.Value == null) {
                if (m.Success) {
                    int end=m.Index+m.Length;
                    if(end<updated.Length && updated[end]=='\r')end++;
                    if(end<updated.Length && updated[end]=='\n')end++;
                    string ending=updated[(m.Index+m.Length)..end];
                    string suffix=m.Groups["suffix"].Value;
                    string comment=suffix.TrimStart();
                    updated=updated.Remove(m.Index,end-m.Index).Insert(m.Index,
                        comment.StartsWith('#')||comment.StartsWith(';') ? comment+ending : "");
                }
                continue;
            }
            if (m.Success) { var g = m.Groups["value"]; updated = updated.Remove(g.Index,g.Length).Insert(g.Index,pair.Value); }
            else updated += (updated.Length == 0 || updated.EndsWith('\n') ? "" : nl) + pair.Key + "=" + pair.Value + nl;
        }
        byte[] bytes = [..preamble, ..encoding.GetBytes(updated)];
        Configuration.SaveAtomicBytes(path, bytes);
        original = updated; baseline = bytes; changes.Clear();
    }
}
