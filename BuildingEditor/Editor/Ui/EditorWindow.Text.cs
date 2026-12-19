using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace WorldOverhaul.BuildingEditor.Ui;

public sealed partial class EditorWindow
{
    TextBox _iniBox = null!;
    TextBlock _textCaption = null!;
    DispatcherTimer? _textTimer;
    bool _textProgrammatic;

    Control BuildTextTab()
    {
        _iniBox = new TextBox
        {
            Name = "TextBox",
            IsReadOnly = true,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.NoWrap,
            FontFamily = EditorTheme.MonoFont,
            FontSize = 12,
            VerticalContentAlignment = VerticalAlignment.Top,
        };
        _iniBox.TextChanged += (_, _) => OnTextChanged();
        ScrollViewer.SetVerticalScrollBarVisibility(_iniBox, ScrollBarVisibility.Auto);
        ScrollViewer.SetHorizontalScrollBarVisibility(_iniBox, ScrollBarVisibility.Auto);

        var textTab = new Grid { RowDefinitions = new RowDefinitions("Auto,*") };
        _textCaption = EditorControls.Caption("");
        Grid.SetRow(_textCaption, 0);
        Grid.SetRow(_iniBox, 1);
        textTab.Children.Add(_textCaption);
        textTab.Children.Add(_iniBox);
        return textTab;
    }

    void FlushPendingText()
    {
        if (_textTimer?.IsEnabled == true) FlushTextDebounce();
    }

    /// <summary>Force the pending Text-tab re-parse now (the 300 ms debounce normally fires it).</summary>
    public void FlushTextDebounce()
    {
        _textTimer?.Stop();
        _textTimer = null;
        CommitText();
    }

    void OnTextChanged()
    {
        if (_textProgrammatic || _iniBox.IsReadOnly) return;
        // Create the timer once with a single handler and only restart it on each keystroke; the
        // handler stops the timer before committing so a fire is strictly one-shot and can never
        // re-dirty the session after a save.
        if (_textTimer == null)
        {
            _textTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
            _textTimer.Tick += (_, _) =>
            {
                _textTimer.Stop();
                CommitText();
            };
        }
        _textTimer.Stop();
        _textTimer.Start();
    }

    void CommitText()
    {
        if (_session == null || _iniBox.IsReadOnly) return;
        // No-op when the box already matches the document, so a stray tick (or a smoke-test flush)
        // after a save cannot re-dirty the session.
        if ((_iniBox.Text ?? "") == _session.Document.ToPlainText()) return;
        _session.ReplaceText(_iniBox.Text ?? "");
    }

    /// <summary>Shows the document's text, editable only when the session is writable. The text is
    /// replaced only when it differs, so an edit made elsewhere never disturbs an in-progress edit.</summary>
    void RefreshText()
    {
        if (_session is not { } session) return;
        _iniBox.IsReadOnly = !session.IsWritable;
        _textCaption.Text = session.IsWritable ? "" : "read-only";
        string current = session.Document.ToPlainText();
        if (_iniBox.Text == current) return;
        if (_iniBox.IsFocused) return;   // the user is typing; do not steal the caret
        _textProgrammatic = true;
        try
        {
            int caret = Math.Min(_iniBox.CaretIndex, current.Length);
            _iniBox.Text = current;
            _iniBox.CaretIndex = caret;
        }
        finally
        {
            _textProgrammatic = false;
        }
    }

    /// <summary>Moves the Text-tab caret to the start of a document line (a directive's head).</summary>
    void MoveTextCaretTo(int line)
    {
        string text = _iniBox.Text ?? "";
        if (text.Length == 0 || line <= 0)
        {
            _iniBox.CaretIndex = 0;
            return;
        }
        int offset = 0, currentLine = 0;
        while (currentLine < line)
        {
            int nl = text.IndexOf('\n', offset);
            if (nl < 0) { offset = text.Length; break; }
            offset = nl + 1;
            currentLine++;
        }
        _iniBox.CaretIndex = Math.Min(offset, text.Length);
    }
}
