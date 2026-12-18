using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace WorldOverhaul.BuildingEditor.Ui;

internal sealed class WorldLightIcons(string gameRoot) : IDisposable
{
    readonly string _folder = Path.Combine(gameRoot, "WorldOverhaul", "vfx", "worldlight", "panel");
    readonly Dictionary<string, Bitmap?> _pictures = new(StringComparer.OrdinalIgnoreCase);
    // The panel rebuilds the lamp list. Do not retain buttons from earlier selections.
    readonly ConditionalWeakTable<Button, string> _buttons = new();
    bool _disposed;

    static readonly FuncControlTemplate<Button> IconTemplate = new((button, _) => new ContentPresenter
    {
        Background = Brushes.Transparent,
        HorizontalContentAlignment = HorizontalAlignment.Stretch,
        VerticalContentAlignment = VerticalAlignment.Stretch,
        [!ContentPresenter.ContentProperty] = button[!ContentControl.ContentProperty],
    });

    internal void Apply(Button button, string stem, string fallback, string tip, int size = 34)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ToolTip.SetTip(button, tip);
        ToolTip.SetShowOnDisabled(button, true);
        AutomationProperties.SetName(button, string.IsNullOrWhiteSpace(tip) ? fallback : tip);
        if (_buttons.Remove(button)) button.PropertyChanged -= StateChanged;
        button.Width = button.Height = size;
        button.MinWidth = button.MinHeight = 0;
        button.Padding = default;
        if (Picture(stem + "_normal") == null)
        {
            if (button.Template == IconTemplate) button.ClearValue(TemplatedControl.TemplateProperty);
            button.Content = fallback;
            return;
        }

        button.Template = IconTemplate;
        button.Background = button.BorderBrush = Brushes.Transparent;
        button.BorderThickness = default;
        button.Content = new Image { Stretch = Stretch.Uniform };
        _buttons.Add(button, stem);
        button.PropertyChanged += StateChanged;
        Refresh(button, stem);
    }

    void StateChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property != Button.IsPointerOverProperty && e.Property != Button.IsEffectivelyEnabledProperty &&
            e.Property != ToggleButton.IsCheckedProperty) return;
        if (sender is Button button && _buttons.TryGetValue(button, out var stem)) Refresh(button, stem);
    }

    void Refresh(Button button, string stem)
    {
        if (button.Content is not Image image) return;
        string state = !button.IsEffectivelyEnabled ? "_off" :
            button is ToggleButton { IsChecked: true } ? "_selected" : button.IsPointerOver ? "_hover" : "_normal";
        var picture = Picture(stem + state);
        image.Source = picture ?? Picture(stem + "_normal");
        image.Opacity = picture == null && !button.IsEffectivelyEnabled ? .45 : 1;
    }

    internal Bitmap? Picture(string name)
    {
        if (_pictures.TryGetValue(name, out var picture)) return picture;
        string path = Path.Combine(_folder, name + ".png");
        if (File.Exists(path))
        {
            try
            {
                using var input = File.OpenRead(path);
                picture = new Bitmap(input);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or
                InvalidOperationException or NotSupportedException)
            {
                EditorLog.Write($"Cannot load WorldLight icon {name}. {ex.Message}");
            }
        }
        return _pictures[name] = picture;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        foreach (var (button, _) in _buttons)
        {
            button.PropertyChanged -= StateChanged;
            if (button.Content is Image image) image.Source = null;
        }
        _buttons.Clear();
        foreach (var picture in _pictures.Values) picture?.Dispose();
        _pictures.Clear();
    }
}
