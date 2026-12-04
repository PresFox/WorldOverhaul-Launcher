using System.Globalization;
using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using WorldOverhaul.BuildingEditor.Document;
using WorldOverhaul.BuildingEditor.Objects;

namespace WorldOverhaul.BuildingEditor.Ui;

/// <summary>One block row being edited: its field cells, any tokens beyond the spec, and — for a
/// row the spec does not describe (an extra line) — its raw text kept verbatim.</summary>
internal sealed record BlockRowEdit(List<InspectorField> Cells, IReadOnlyList<string> Extra, string? RawLine);

public sealed partial class EditorWindow
{
    ScrollViewer _inspectorScroll = null!;
    StackPanel _inspectorHost = null!;
    bool _buildingInspector;
    Directive? _inspectorDirective;
    List<InspectorField> _argEditors = new();
    List<string> _extraArgs = new();
    TextBox? _commentBox;
    bool _commentDirty;
    List<BlockRowEdit> _blockRows = new();
    string? _blockTerminatorRaw;

    Control BuildInspectorTab()
    {
        _inspectorHost = new StackPanel { Spacing = 2 };
        _inspectorScroll = new ScrollViewer
        {
            Name = "InspectorScroll",
            Content = _inspectorHost,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        };
        return _inspectorScroll;
    }

    void RefreshInspector()
    {
        if (_session is not { } session) return;
        _buildingInspector = true;
        try
        {
            _inspectorHost.Children.Clear();
            _argEditors = new List<InspectorField>();
            _extraArgs = new List<string>();
            _blockRows = new List<BlockRowEdit>();
            _commentBox = null;
            _commentDirty = false;
            _blockTerminatorRaw = null;

            if (session.Selected is not { } directive)
            {
                _inspectorDirective = null;
                _inspectorHost.Children.Add(new TextBlock
                {
                    Text = "Select a directive in the Outline to edit it here.",
                    FontSize = 12,
                    Foreground = EditorTheme.TextMuted,
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 6, 0, 0),
                });
                return;
            }

            _inspectorDirective = directive;
            var spec = session.Schema.Token(directive.Name);
            BuildPositionCard(session, directive);
            BuildHeader(session, directive, spec);
            BuildArgs(session, directive, spec);
            BuildBlock(session, directive, spec);
        }
        finally
        {
            _buildingInspector = false;
        }
    }

    // ---- spatial "Position" card ---------------------------------------------------------
    // When the selected directive is a marker, connection or assembly, a Position card precedes
    // the field grid: one row per point in game axes (game X = file x, game Y = file z,
    // game Z = file y), plus elevation/copy/rail controls as applicable.

    void BuildPositionCard(EditorSession session, Directive directive)
    {
        var tool = _toolState;
        if (tool == null) return;

        if (tool.Markers.FirstOrDefault(m => m.Line == directive.Line) is { } marker)
        {
            BuildMarkerPosition(tool, marker);
            return;
        }
        if (tool.Connections.FirstOrDefault(c => c.DirectiveLine == directive.Line) is { } conn)
        {
            BuildConnectionPosition(tool, conn);
            return;
        }
        if (tool.Assemblies.FirstOrDefault(a => a.DirectiveLine == directive.Line || a.SecondDirectiveLine == directive.Line) is { } asm)
        {
            BuildAssemblyPosition(tool, asm);
            return;
        }
    }

    void BuildMarkerPosition(ToolState tool, Marker marker)
    {
        var body = new StackPanel { Spacing = 2 };
        if (marker.Kind == SpatialKind.Plane)
        {
            body.Children.Add(FieldRow("Height", AxisBox(marker.Points[0].Y,
                v => tool.SetMarkerPoint(marker, 0, new Vector3(marker.Points[0].X, v, marker.Points[0].Z)))));
        }
        else
        {
            for (int i = 0; i < marker.Points.Count; i++)
                body.Children.Add(PointRow($"Point {i + 1}", marker.Points[i], p => tool.SetMarkerPoint(marker, i, p)));
        }
        body.Children.Add(ElevationRow(tool));
        if (MarkerModel.Sideways(marker) != null) body.Children.Add(CopyRow(tool, marker.Style, marker.Width));
        _inspectorHost.Children.Add(EditorControls.Card(body, "Position"));
    }

    void BuildConnectionPosition(ToolState tool, Connection conn)
    {
        var body = new StackPanel { Spacing = 2 };
        body.Children.Add(PointRow("Front", conn.Front, p => tool.SetConnection(conn, p, conn.Back)));
        body.Children.Add(PointRow("Back", conn.Back, p => tool.SetConnection(conn, conn.Front, p)));
        body.Children.Add(ElevationRow(tool));
        if (ConnectionModel.IsRail(conn.Type))
        {
            string direction = ConnectionModel.DirectionMode(conn, tool.Connections) switch
            {
                RailDirection.In => "in",
                RailDirection.Out => "out",
                _ => "both",
            };
            body.Children.Add(FieldRow("Direction", EditorControls.Horizontal(
                new TextBlock { Text = direction, FontSize = 12, Foreground = EditorTheme.Text, VerticalAlignment = VerticalAlignment.Center },
                EditorControls.Button("Cycle", () => tool.CycleRailDirection()))));
        }
        _inspectorHost.Children.Add(EditorControls.Card(body, "Position"));
    }

    void BuildAssemblyPosition(ToolState tool, Assembly asm)
    {
        var body = new StackPanel { Spacing = 2 };
        var a = new Vector3(asm.A.X, asm.Height, asm.A.Y);
        var b = new Vector3(asm.B.X, asm.Height, asm.B.Y);
        body.Children.Add(PointRow("A", a, p => tool.SetAssembly(asm, new Vector2(p.X, p.Z), asm.B, p.Y)));
        body.Children.Add(PointRow("B", b, p => tool.SetAssembly(asm, asm.A, new Vector2(p.X, p.Z), p.Y)));
        body.Children.Add(ElevationRow(tool));
        _inspectorHost.Children.Add(EditorControls.Card(body, "Position"));
    }

    static Control PointRow(string caption, Vector3 point, Action<Vector3> commit)
    {
        // Game axes: X = point.X, Y = point.Z, Z = point.Y.
        var xBox = AxisBox(point.X, v => commit(new Vector3(v, point.Y, point.Z)));
        var yBox = AxisBox(point.Z, v => commit(new Vector3(point.X, point.Y, v)));
        var zBox = AxisBox(point.Y, v => commit(new Vector3(point.X, v, point.Z)));
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("70,*,*,*"), ColumnSpacing = 4, Margin = new Thickness(0, 2, 0, 2) };
        var captionBlock = new TextBlock { Text = caption, FontSize = 12, Foreground = EditorTheme.Text, VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(captionBlock, 0);
        Grid.SetColumn(xBox, 1);
        Grid.SetColumn(yBox, 2);
        Grid.SetColumn(zBox, 3);
        grid.Children.Add(captionBlock);
        grid.Children.Add(xBox);
        grid.Children.Add(yBox);
        grid.Children.Add(zBox);
        return grid;
    }

    static Control ElevationRow(ToolState tool) => FieldRow("Elevation", EditorControls.Horizontal(
        EditorControls.Button("Up", () => tool.LiftSelected(1)),
        EditorControls.Button("Down", () => tool.LiftSelected(-1))));

    static Control CopyRow(ToolState tool, string style, float defaultWidth)
    {
        float spacing = tool.SpacingByStyle.TryGetValue(style, out var s) && s > 0f ? s : defaultWidth;
        return FieldRow("Copy", EditorControls.Horizontal(
            EditorControls.Button("Copy left", () => tool.DuplicateSelected(-1)),
            EditorControls.Button("Copy right", () => tool.DuplicateSelected(1)),
            AxisBox(spacing, v => tool.SpacingByStyle[style] = v)));
    }

    static string Fmt(float value) => value.ToString("0.0000", CultureInfo.InvariantCulture);

    /// <summary>A single coordinate TextBox: 4 decimals, commit on Enter or focus loss, reverting
    /// to the last valid value on unparsable input.</summary>
    static TextBox AxisBox(float value, Action<float> commit)
    {
        var box = new TextBox
        {
            Text = Fmt(value),
            Width = 82,
            FontFamily = EditorTheme.MonoFont,
            FontSize = 12,
        };
        string last = box.Text;
        void Commit()
        {
            if (box.Text == last) return;
            if (float.TryParse(box.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out float v) && float.IsFinite(v))
            {
                last = Fmt(v);
                box.Text = last;
                commit(v);
            }
            else
            {
                box.Text = last;
            }
        }
        box.KeyDown += (_, e) => { if (e.Key == Key.Enter) Commit(); };
        box.LostFocus += (_, _) => Commit();
        return box;
    }

    void BuildHeader(EditorSession session, Directive directive, TokenSpec? spec)
    {
        bool recognized = spec != null && spec.Recognized;
        var header = new StackPanel { Spacing = 2, Margin = new Thickness(0, 2, 0, 4) };
        header.Children.Add(new TextBlock
        {
            Text = directive.Name,
            FontWeight = FontWeight.Bold,
            FontSize = 15,
            Foreground = recognized ? EditorTheme.TextStrong : EditorTheme.TextFaint,
            TextWrapping = TextWrapping.Wrap,
        });
        if (recognized)
        {
            header.Children.Add(new TextBlock
            {
                Text = spec!.Label,
                FontSize = 12,
                Foreground = EditorTheme.Text,
                TextWrapping = TextWrapping.Wrap,
            });
            if (spec.Description is { Length: > 0 } description)
                header.Children.Add(new TextBlock
                {
                    Text = description,
                    FontSize = 11,
                    Foreground = EditorTheme.TextMuted,
                    TextWrapping = TextWrapping.Wrap,
                });
        }
        string categoryId = session.Schema.CategoryOf(directive.Name, session.Mode);
        string categoryLabel = session.Schema.Categories.FirstOrDefault(c => c.Id == categoryId)?.Label ?? categoryId;
        header.Children.Add(new TextBlock
        {
            Text = "Category: " + categoryLabel,
            FontSize = 11,
            Foreground = EditorTheme.TextMuted,
            TextWrapping = TextWrapping.Wrap,
        });
        _inspectorHost.Children.Add(header);

        _commentBox = new TextBox
        {
            Name = "Comment",
            Text = directive.Comment,
            Watermark = "Comment",
            MinHeight = 30,
            FontSize = 12,
        };
        _commentBox.TextChanged += (_, _) => _commentDirty = true;
        _commentBox.KeyDown += (_, e) => { if (e.Key == Key.Enter) CommitInspector(); };
        _commentBox.LostFocus += (_, _) => CommitInspector();
        _inspectorHost.Children.Add(FieldRow("Comment", _commentBox));
    }

    void BuildArgs(EditorSession session, Directive directive, TokenSpec? spec)
    {
        var fields = spec?.Args ?? Array.Empty<FieldSpec>();
        var (values, extra) = DirectiveValues.ArgValues(spec, directive.Args);
        _extraArgs = extra.ToList();
        for (int i = 0; i < fields.Count; i++)
        {
            var parsed = values[i];
            var editor = InspectorField.Create(fields[i], parsed.Raw, parsed.Value, session.Schema, session.NodeNames, CommitInspector);
            _argEditors.Add(editor);
            _inspectorHost.Children.Add(FieldRow(FieldLabel(fields[i]), editor.Control));
        }
        if (_extraArgs.Count > 0)
            _inspectorHost.Children.Add(new TextBlock
            {
                Text = "extra: " + string.Join(" ", _extraArgs),
                FontSize = 11,
                Foreground = EditorTheme.TextMuted,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 2, 0, 4),
            });
    }

    void BuildBlock(EditorSession session, Directive directive, TokenSpec? spec)
    {
        bool recognized = spec != null && spec.Recognized;
        if (!recognized || spec!.Block == null)
        {
            if (directive.Block.Count == 0) return;
            var raw = new TextBox
            {
                Text = string.Join("\n", directive.Block.Select(b => b.Text)),
                AcceptsReturn = true,
                IsReadOnly = true,
                FontFamily = EditorTheme.MonoFont,
                FontSize = 12,
                MinHeight = 60,
            };
            _inspectorHost.Children.Add(FieldRow("Block", raw));
            return;
        }

        var block = spec.Block;
        _blockTerminatorRaw = TerminatorText(directive, block);
        var (rows, _) = DirectiveValues.BlockValues(spec, directive.Block);
        if (rows.Count == 0 && block.Lines.Count == 0) return;

        if (block.Repeat)
        {
            var header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(0, 6, 0, 2) };
            header.Children.Add(new TextBlock { Text = $"Block · {rows.Count} rows", FontWeight = FontWeight.SemiBold, FontSize = 12, Foreground = EditorTheme.Text, VerticalAlignment = VerticalAlignment.Center });
            var add = EditorControls.DarkButton("Add row", AddBlockRow);
            add.Name = "AddBlockRow";
            Grid.SetColumn(add, 1);
            header.Children.Add(add);
            _inspectorHost.Children.Add(header);
        }
        else if (rows.Count > 0)
        {
            _inspectorHost.Children.Add(new TextBlock
            {
                Text = $"Block · {rows.Count} rows",
                FontWeight = FontWeight.SemiBold,
                FontSize = 12,
                Foreground = EditorTheme.Text,
                Margin = new Thickness(0, 6, 0, 2),
            });
        }

        for (int i = 0; i < rows.Count; i++)
            BuildBlockRow(session, block, rows[i], i);

        if (block.Terminator != null)
            _inspectorHost.Children.Add(new TextBlock
            {
                Text = $"ends with \"{block.Terminator}\" (kept)",
                FontSize = 11,
                Foreground = EditorTheme.TextMuted,
                Margin = new Thickness(0, 2, 0, 2),
            });
    }

    void BuildBlockRow(EditorSession session, BlockSpec block, BlockRow row, int rowIndex)
    {
        // A block line beyond the spec's line specs (a validation error, but must never be dropped):
        // show it read-only and keep its raw text.
        if (row.Fields is not { Count: > 0 })
        {
            var raw = new TextBox
            {
                Text = row.Line.Text,
                IsReadOnly = true,
                FontFamily = EditorTheme.MonoFont,
                FontSize = 12,
                Margin = new Thickness(0, 2, 0, 2),
            };
            _inspectorHost.Children.Add(raw);
            _blockRows.Add(new BlockRowEdit(new List<InspectorField>(), row.Extra, row.Line.Text));
            return;
        }

        var fields = row.Fields;
        var cells = new List<InspectorField>();
        string colSpec = string.Join(",", Enumerable.Repeat("*", fields.Count).Concat(block.Repeat ? new[] { "Auto" } : Array.Empty<string>()));
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions(colSpec), ColumnSpacing = 4, Margin = new Thickness(0, 2, 0, 2) };
        int column = 0;
        for (int i = 0; i < fields.Count; i++)
        {
            var parsed = row.Values[i];
            var editor = InspectorField.Create(fields[i], parsed.Raw, parsed.Value, session.Schema, session.NodeNames, CommitInspector);
            cells.Add(editor);
            var cell = new StackPanel { Spacing = 1 };
            cell.Children.Add(new TextBlock { Text = fields[i].Name, FontSize = 10, Foreground = EditorTheme.TextMuted });
            cell.Children.Add(editor.Control);
            Grid.SetColumn(cell, column++);
            grid.Children.Add(cell);
        }
        if (block.Repeat)
        {
            var remove = EditorControls.DangerButton("Remove", () => RemoveBlockRow(rowIndex));
            Grid.SetColumn(remove, column);
            grid.Children.Add(remove);
        }
        _blockRows.Add(new BlockRowEdit(cells, row.Extra, null));
        _inspectorHost.Children.Add(grid);
    }

    void AddBlockRow()
    {
        if (_session is not { Selected: { } directive }) return;
        var spec = _session.Schema.Token(directive.Name);
        if (spec?.Block is not { Repeat: true, Lines.Count: > 0 } block) return;
        var (rows, _) = DirectiveValues.BlockValues(spec, directive.Block);
        var lineSpec = block.Lines[Math.Min(rows.Count, block.Lines.Count - 1)];
        var blockLines = rows.Select(r => r.Line.Text).ToList();
        blockLines.Add(string.Join(" ", lineSpec.Fields.Select(f => DirectiveValues.DefaultToken(f, _session.Schema, _session.NodeNames))));
        if (TerminatorText(directive, block) is { } terminator) blockLines.Add(terminator);
        _session.Apply(_session.Document.Replace(directive, new DirectiveEdit(directive.Name, directive.Args, directive.Comment, blockLines)),
            "Add row to " + directive.Name);
    }

    void RemoveBlockRow(int rowIndex)
    {
        if (_session is not { Selected: { } directive }) return;
        var spec = _session.Schema.Token(directive.Name);
        if (spec?.Block is not { Repeat: true, Lines.Count: > 0 } block) return;
        var (rows, _) = DirectiveValues.BlockValues(spec, directive.Block);
        var blockLines = new List<string>();
        for (int i = 0; i < rows.Count; i++)
            if (i != rowIndex) blockLines.Add(rows[i].Line.Text);
        if (TerminatorText(directive, block) is { } terminator) blockLines.Add(terminator);
        _session.Apply(_session.Document.Replace(directive, new DirectiveEdit(directive.Name, directive.Args, directive.Comment, blockLines)),
            "Remove row from " + directive.Name);
    }

    void CommitInspector()
    {
        if (_buildingInspector || _session is not { Selected: { } directive }) return;
        if (!ReferenceEquals(_inspectorDirective, directive)) return;

        foreach (var editor in _argEditors)
            if (editor.IsDirty() && !editor.IsValid()) return;
        foreach (var row in _blockRows)
            foreach (var cell in row.Cells)
                if (cell.IsDirty() && !cell.IsValid()) return;

        bool blockDirty = _blockRows.Any(r => r.Cells.Any(c => c.IsDirty()));
        bool dirty = _commentDirty || _argEditors.Any(e => e.IsDirty()) || blockDirty;
        if (!dirty) return;

        var args = new List<string>();
        foreach (var editor in _argEditors)
        {
            if (!editor.IsDirty())
            {
                if (editor.OriginalRaw != null) args.Add(editor.OriginalRaw);
                else break;
            }
            else
            {
                string? token = DirectiveValues.FormatValue(editor.Field, editor.Read());
                if (token == null) break;
                args.Add(token);
            }
        }
        args.AddRange(_extraArgs);

        // Only rebuild the block when a block cell changed; otherwise pass null so Replace keeps the
        // directive's own block lines byte-for-byte.
        IReadOnlyList<string>? blockLines = null;
        if (blockDirty)
        {
            var built = new List<string>();
            foreach (var row in _blockRows)
            {
                if (row.RawLine != null) { built.Add(row.RawLine); continue; }
                var tokens = new List<string>();
                foreach (var cell in row.Cells)
                {
                    if (!cell.IsDirty())
                    {
                        if (cell.OriginalRaw != null) tokens.Add(cell.OriginalRaw);
                    }
                    else
                    {
                        string? token = DirectiveValues.FormatValue(cell.Field, cell.Read());
                        if (token != null) tokens.Add(token);
                    }
                }
                tokens.AddRange(row.Extra);
                built.Add(string.Join(" ", tokens));
            }
            if (_blockTerminatorRaw != null) built.Add(_blockTerminatorRaw);
            blockLines = built;
        }

        var edit = new DirectiveEdit(directive.Name, args, _commentDirty ? _commentBox?.Text : null, blockLines);
        _session.Apply(_session.Document.Replace(directive, edit), "Edit " + directive.Name);
    }

    static string? TerminatorText(Directive directive, BlockSpec block)
    {
        if (block.Terminator == null) return null;
        return directive.Block.FirstOrDefault(b => b.Text.Equals(block.Terminator, StringComparison.OrdinalIgnoreCase))?.Text ?? block.Terminator;
    }

    static string FieldLabel(FieldSpec field) => string.IsNullOrEmpty(field.Label) ? field.Name : field.Label;

    static Control FieldRow(string label, Control control)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("110,*"), ColumnSpacing = 8, Margin = new Thickness(0, 2, 0, 2) };
        var caption = new TextBlock
        {
            Text = label,
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            Foreground = EditorTheme.Text,
        };
        Grid.SetColumn(caption, 0);
        Grid.SetColumn(control, 1);
        grid.Children.Add(caption);
        grid.Children.Add(control);
        return grid;
    }
}
