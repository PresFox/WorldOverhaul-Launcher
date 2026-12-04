using System.Globalization;
using System.Text.RegularExpressions;

namespace WorldOverhaul.BuildingEditor.Document;

/// <summary>One parsed argument or block field: its spec, raw token, typed value and validity.</summary>
public sealed record ParsedValue(FieldSpec? Field, string? Raw, object? Value, bool Valid);

/// <summary>One parsed block line: the line it came from, the fields it was read against, the
/// values and any tokens beyond the field count.</summary>
public sealed record BlockRow(DirectiveBlockLine Line, IReadOnlyList<FieldSpec>? Fields, IReadOnlyList<ParsedValue> Values, IReadOnlyList<string> Extra);

/// <summary>
/// The schema-driven argument handling of <c>ini_model.js</c> (parseValue, formatValue, argValues,
/// serializeArgs, blockValues, serializeBlock, validate) plus formatNumber/quoteString and the
/// default-token helper of <c>properties_tab.js</c>. Number formatting is invariant-culture.
/// </summary>
public static class DirectiveValues
{
    static readonly Regex NumberRegex = new(@"^[-+]?([0-9]+\.?[0-9]*|\.[0-9]+)([eE][-+]?[0-9]+)?$", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    static readonly Regex IntRegex = new(@"^[-+]?[0-9]+$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public static ParsedValue ParseValue(FieldSpec field, string? raw)
    {
        if (raw == null) return new ParsedValue(field, null, null, false);
        switch (field.Type)
        {
            case "int": return new ParsedValue(field, raw, ToNumber(raw), IntRegex.IsMatch(raw));
            case "float": return new ParsedValue(field, raw, ToNumber(raw), NumberRegex.IsMatch(raw));
            case "bool01": return new ParsedValue(field, raw, raw != "0", raw == "0" || raw == "1");
            case "string": return new ParsedValue(field, raw, Unquote(raw), true);
            case "enum": return new ParsedValue(field, raw, raw, field.Options == null || field.Options.Contains(raw));
            default: return new ParsedValue(field, raw, raw, true);
        }
    }

    public static string? FormatValue(FieldSpec field, object? value)
    {
        if (value == null || value is string s0 && s0.Length == 0) return null;
        switch (field.Type)
        {
            case "int":
            {
                double rounded = Math.Floor(ToNumber(value) + 0.5);
                return rounded is >= long.MinValue and <= long.MaxValue && !double.IsNaN(rounded) && !double.IsInfinity(rounded)
                    ? ((long)rounded).ToString(CultureInfo.InvariantCulture)
                    : rounded.ToString("0", CultureInfo.InvariantCulture);
            }
            case "float":
                return field.Fixed != null
                    ? NormaliseNegativeZero(ToNumber(value).ToString("F" + field.Fixed.Value, CultureInfo.InvariantCulture))
                    : FormatNumber(ToNumber(value));
            case "bool01":
            {
                bool truthy = value is null ? false
                    : value is bool b ? b
                    : value is string str ? str.Length > 0
                    : value is double d ? !double.IsNaN(d) && d != 0
                    : value is int i ? i != 0
                    : true;
                return truthy && !(value is string z && z == "0") ? "1" : "0";
            }
            case "string":
                return QuoteString(value is string s ? s : Convert.ToString(value, CultureInfo.InvariantCulture) ?? "");
            default:
                return value is string t ? t : Convert.ToString(value, CultureInfo.InvariantCulture) ?? "";
        }
    }

    public static string FormatNumber(double value, int decimals = 4)
    {
        if (!double.IsFinite(value)) return "0";
        if (value == Math.Truncate(value) && Math.Abs(value) < 1e15)
            return ((long)value).ToString(CultureInfo.InvariantCulture);
        string trimmed = TrimTrailingZeros(value.ToString("F" + decimals, CultureInfo.InvariantCulture));
        // A tiny negative rounds to zero, never to "-0" (ini_model.js: String(Number("-0.0000")) is "0").
        return trimmed == "-0" ? "0" : trimmed;
    }

    public static string QuoteString(string value) => "\"" + value.Replace("\"", "'") + "\"";

    public static (IReadOnlyList<ParsedValue> Values, IReadOnlyList<string> Extra) ArgValues(TokenSpec? spec, IReadOnlyList<string> args)
    {
        var fields = spec?.Args ?? Array.Empty<FieldSpec>();
        var values = new List<ParsedValue>(fields.Count);
        for (int i = 0; i < fields.Count; i++)
            values.Add(ParseValue(fields[i], i < args.Count ? args[i] : null));
        return (values, args.Skip(fields.Count).ToArray());
    }

    public static IReadOnlyList<string> SerializeArgs(TokenSpec? spec, IReadOnlyList<object?> values, IReadOnlyList<string>? extra = null)
    {
        var fields = spec?.Args ?? Array.Empty<FieldSpec>();
        var result = new List<string>();
        for (int i = 0; i < fields.Count; i++)
        {
            string? token = FormatValue(fields[i], i < values.Count ? values[i] : null);
            if (token == null) break;
            result.Add(token);
        }
        if (extra != null) result.AddRange(extra);
        return result;
    }

    public static (IReadOnlyList<BlockRow> Rows, bool Terminated) BlockValues(TokenSpec? spec, IReadOnlyList<DirectiveBlockLine> block)
    {
        var lineSpecs = spec?.Block?.Lines ?? Array.Empty<BlockLineSpec>();
        string? terminator = spec?.Block?.Terminator;
        var result = new List<BlockRow>();
        bool terminated = false;
        foreach (var line in block)
        {
            if (terminator != null && line.Text.Equals(terminator, StringComparison.OrdinalIgnoreCase)) { terminated = true; continue; }
            int index = Math.Min(result.Count, lineSpecs.Count - 1);
            BlockLineSpec? lineSpec = index >= 0 && index < lineSpecs.Count ? lineSpecs[index] : null;
            if (lineSpec == null)
            {
                result.Add(new BlockRow(line, null, line.Tokens.Select(t => new ParsedValue(null, t, t, true)).ToArray(), Array.Empty<string>()));
                continue;
            }
            var values = new List<ParsedValue>(lineSpec.Fields.Count);
            for (int i = 0; i < lineSpec.Fields.Count; i++)
                values.Add(ParseValue(lineSpec.Fields[i], i < line.Tokens.Count ? line.Tokens[i] : null));
            result.Add(new BlockRow(line, lineSpec.Fields, values, line.Tokens.Skip(lineSpec.Fields.Count).ToArray()));
        }
        return (result, terminated);
    }

    public static IReadOnlyList<string> SerializeBlock(TokenSpec? spec, IReadOnlyList<IReadOnlyList<object?>> rows)
    {
        var lineSpecs = spec?.Block?.Lines ?? Array.Empty<BlockLineSpec>();
        string? terminator = spec?.Block?.Terminator;
        var result = new List<string>();
        for (int rowIndex = 0; rowIndex < rows.Count; rowIndex++)
        {
            var row = rows[rowIndex];
            int specIndex = Math.Min(rowIndex, lineSpecs.Count - 1);
            BlockLineSpec? lineSpec = specIndex >= 0 && specIndex < lineSpecs.Count ? lineSpecs[specIndex] : null;
            var tokens = new List<string>();
            if (lineSpec != null)
            {
                for (int i = 0; i < lineSpec.Fields.Count; i++)
                {
                    string? token = FormatValue(lineSpec.Fields[i], i < row.Count ? row[i] : null);
                    if (token != null) tokens.Add(token);
                }
            }
            else
            {
                foreach (var v in row) tokens.Add(v is string s ? s : v?.ToString() ?? "");
            }
            result.Add(string.Join(" ", tokens));
        }
        if (terminator != null) result.Add(terminator);
        return result;
    }

    public static IReadOnlyList<string> Validate(TokenSpec? spec, Directive directive)
    {
        var issues = new List<string>();
        if (spec == null) return issues;
        var (values, _) = ArgValues(spec, directive.Args);
        foreach (var item in values)
        {
            var field = item.Field!;
            if (item.Raw == null && !field.Optional) issues.Add($"missing {field.Name}");
            else if (item.Raw != null && !item.Valid) issues.Add($"{field.Name} should be {field.Type}: {item.Raw}");
        }
        if (spec.Block is { } block)
        {
            var (rows, terminated) = BlockValues(spec, directive.Block);
            int minimum = block.Min ?? (block.Repeat ? 1 : block.Lines.Count);
            if (rows.Count < minimum) issues.Add($"expects {minimum} value line{(minimum == 1 ? "" : "s")} below it");
            if (!block.Repeat && rows.Count > block.Lines.Count) issues.Add($"has {rows.Count - block.Lines.Count} extra value line(s)");
            if (block.Terminator != null && !terminated) issues.Add($"must end with \"{block.Terminator}\"");
            foreach (var row in rows)
                foreach (var item in row.Values)
                {
                    if (item.Field != null && item.Raw == null) issues.Add($"missing {item.Field.Name}");
                    else if (item.Field != null && !item.Valid) issues.Add($"{item.Field.Name} should be {item.Field.Type}: {item.Raw}");
                }
        }
        return issues;
    }

    /// <summary>One sensible token for a field of a freshly added directive (properties_tab.js
    /// defaultToken): FixedValue, the first option, then the type default.</summary>
    public static string DefaultToken(FieldSpec field, BuildingSchema schema, IReadOnlyList<string> nodeNames)
    {
        if (field.FixedValue != null) return field.FixedValue;
        var options = schema.FieldOptions(field);
        if (options is { Count: > 0 }) return options[0];
        switch (field.Type)
        {
            case "int": return (field.Min ?? 0).ToString(CultureInfo.InvariantCulture);
            case "float": return field.Fixed != null
                ? (field.Min ?? 0).ToString("F" + field.Fixed.Value, CultureInfo.InvariantCulture)
                : (field.Min ?? 0).ToString(CultureInfo.InvariantCulture);
            case "bool01": return "0";
            case "string": return "\"\"";
            case "node": return nodeNames.Count > 0 ? nodeNames[0] : "node";
            case "file": return "model" + (field.Ext ?? "");
            default: return "none";
        }
    }

    /// <summary>A new directive of the token: the required arguments, the block lines the spec
    /// asks for (a repeat block gets its minimum row count) and the terminator when there is one.</summary>
    public static DirectiveEdit Default(TokenSpec spec, BuildingSchema schema, IReadOnlyList<string> nodeNames)
    {
        var args = spec.Args.Where(f => !f.Optional).Select(f => DefaultToken(f, schema, nodeNames)).ToArray();
        var block = new List<string>();
        var lines = spec.Block?.Lines ?? Array.Empty<BlockLineSpec>();
        if (spec.Block != null)
        {
            int count = spec.Block.Repeat ? Math.Max(spec.Block.Min ?? 1, lines.Count) : lines.Count;
            for (int i = 0; i < count && lines.Count > 0; i++)
                block.Add(string.Join(" ", BlockFields(spec, i).Select(f => DefaultToken(f, schema, nodeNames))));
            if (spec.Block.Terminator != null) block.Add(spec.Block.Terminator);
        }
        return new DirectiveEdit(spec.Token, args, null, block);
    }

    static IReadOnlyList<FieldSpec> BlockFields(TokenSpec spec, int index)
    {
        var lines = spec.Block?.Lines ?? Array.Empty<BlockLineSpec>();
        return lines.Count == 0 ? Array.Empty<FieldSpec>() : lines[Math.Min(index, lines.Count - 1)].Fields;
    }

    static double ToNumber(object? value) => value switch
    {
        double d => d,
        float f => f,
        int i => i,
        long l => l,
        string s => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : double.NaN,
        bool b => b ? 1 : 0,
        _ => double.NaN,
    };

    static string Unquote(string raw) => raw.Length >= 2 && raw[0] == '"' && raw[^1] == '"' ? raw[1..^1] : raw;

    static string NormaliseNegativeZero(string formatted) =>
        formatted.StartsWith("-0") && formatted.Skip(1).All(c => c == '0' || c == '.') ? formatted[1..] : formatted;

    static string TrimTrailingZeros(string s)
    {
        if (!s.Contains('.')) return s;
        int end = s.Length;
        while (end > 0 && s[end - 1] == '0') end--;
        if (end > 0 && s[end - 1] == '.') end--;
        return s[..end];
    }
}
