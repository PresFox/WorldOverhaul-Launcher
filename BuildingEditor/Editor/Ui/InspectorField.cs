using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using WorldOverhaul.BuildingEditor.Document;

namespace WorldOverhaul.BuildingEditor.Ui;

/// <summary>
/// One editable field of the Inspector: its control, how to read the typed value and whether it is
/// valid. <see cref="IsDirty"/> is true once the user touched the control, so an untouched field
/// serialises its original raw token verbatim and never reformats the file. The <c>commit</c>
/// callback fires on Enter, focus loss, a checkbox toggle or a combo selection.
/// </summary>
internal sealed class InspectorField
{
    public required FieldSpec Field { get; init; }
    public required Control Control { get; init; }
    public required Func<object?> Read { get; init; }
    public required Func<bool> IsValid { get; init; }
    public required Func<bool> IsDirty { get; init; }
    public string? OriginalRaw { get; init; }

    static readonly IBrush InvalidBrush = EditorTheme.DangerText;

    public static InspectorField Create(FieldSpec field, string? raw, object? value, BuildingSchema schema,
        IReadOnlyList<string> nodeNames, Action commit)
    {
        var options = schema.FieldOptions(field);
        var result = field.Type switch
        {
            "bool01" => Bool(field, value, commit),
            "node" => Choice(field, raw, nodeNames, commit),
            "int" or "float" => Number(field, raw, commit),
            _ => options is { Count: > 0 } ? Choice(field, raw, options, commit) : Text(field, raw, value, commit),
        };
        result.Control.Name = "Arg_" + field.Name;
        return result;
    }

    static InspectorField Bool(FieldSpec field, object? value, Action commit)
    {
        var check = new CheckBox { IsChecked = value is true, MinHeight = 24, VerticalAlignment = VerticalAlignment.Center };
        bool dirty = false;
        check.IsCheckedChanged += (_, _) => { dirty = true; commit(); };
        return new InspectorField
        {
            Field = field,
            Control = check,
            Read = () => check.IsChecked == true,
            IsValid = () => true,
            IsDirty = () => dirty,
            OriginalRaw = value is null ? null : value is true ? "1" : "0",
        };
    }

    static InspectorField Text(FieldSpec field, string? raw, object? value, Action commit)
    {
        var text = new TextBox { Text = value is string s ? s : "", MinHeight = 30, FontSize = 12 };
        bool dirty = false;
        text.TextChanged += (_, _) => dirty = true;
        text.KeyDown += (_, e) => { if (e.Key == Key.Enter) commit(); };
        text.LostFocus += (_, _) => commit();
        return new InspectorField
        {
            Field = field,
            Control = text,
            Read = () => text.Text,
            IsValid = () => true,
            IsDirty = () => dirty,
            OriginalRaw = raw,
        };
    }

    static InspectorField Number(FieldSpec field, string? raw, Action commit)
    {
        var text = new TextBox { Text = raw ?? "", MinHeight = 30, FontSize = 12 };
        bool dirty = false;
        // A valid field returns to the launcher's input border rather than to no border at all.
        void Mark() => text.BorderBrush = DirectiveValues.ParseValue(field, text.Text).Valid
            ? EditorTheme.InputBorder
            : InvalidBrush;
        text.TextChanged += (_, _) => { dirty = true; Mark(); };
        text.KeyDown += (_, e) => { if (e.Key == Key.Enter) commit(); };
        text.LostFocus += (_, _) => commit();
        return new InspectorField
        {
            Field = field,
            Control = text,
            Read = () =>
            {
                var parsed = DirectiveValues.ParseValue(field, text.Text);
                return parsed.Valid ? parsed.Value : null;
            },
            IsValid = () => DirectiveValues.ParseValue(field, text.Text).Valid,
            IsDirty = () => dirty,
            OriginalRaw = raw,
        };
    }

    static InspectorField Choice(FieldSpec field, string? raw, IReadOnlyList<string> options, Action commit)
    {
        var combo = new ComboBox { IsEditable = true, ItemsSource = options, MinHeight = 30, FontSize = 12 };
        string initial = raw ?? "";
        if (options.Contains(initial)) combo.SelectedItem = initial;
        else combo.Text = initial;
        bool dirty = false;
        combo.SelectionChanged += (_, _) => { dirty = true; commit(); };
        combo.LostFocus += (_, _) => commit();
        return new InspectorField
        {
            Field = field,
            Control = combo,
            Read = () => combo.Text,
            IsValid = () => true,
            IsDirty = () => dirty,
            OriginalRaw = raw,
        };
    }
}
