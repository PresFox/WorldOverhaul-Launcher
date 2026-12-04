using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using System.Globalization;
using System.Numerics;

namespace WorldOverhaul.Injector;

internal sealed class CoreDlcVisibility : UserControl, IDisposable
{
    // Verified from Steam depot manifests and their media_soviet/dlcN paths.
    // Steam enumeration order is NOT the game's hideDLC numbering. Soundtracks
    // and future unmapped products must never be assigned a number by position.
    private static readonly Dictionary<uint,int> GameNumbers = new()
    {
        [2499360] = 2, // Biomes
        [3334790] = 3, // Early Start
        [3333420] = 4  // World Maps
    };
    private readonly List<Bitmap> bitmaps = [];
    private readonly List<Image> images = [];
    private readonly CancellationTokenSource cancellation = new();
    private readonly WrapPanel tiles = new() { Orientation = Orientation.Horizontal };
    private readonly TextBlock progress = new() { Text = "Loading installed DLCs from Steam…", Classes = { "muted" } };
    private readonly SortedSet<BigInteger> selected;
    private readonly bool valid;
    private bool disposed;
    private bool started;
    private bool finished;
    internal event Action<string>? SelectionChanged;

    internal CoreDlcVisibility(string gameRoot, string? initial, Func<Task> steamConnectionFailed)
    {
        Name = "CoreDlcVisibility";
        valid = TryParse(initial ?? "", out selected);
        var picker = new StackPanel { Spacing = 10 };
        picker.Children.Add(new TextBlock
        {
            Text = "Hide buildings and tools from the DLC's below",
            FontSize = 17, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap
        });
        picker.Children.Add(new TextBlock
        {
            Text = "Select a DLC to hide its buildings and tools; selected artwork is greyed out. These can also be hidden temporarily within a save game.",
            FontSize = 14, LineHeight = 20, Classes = { "muted" }, TextWrapping = TextWrapping.Wrap
        });
        picker.Children.Add(progress);
        picker.Children.Add(tiles);
        if (!valid) picker.Children.Add(new TextBlock
        {
            Text = "DLC choices are unavailable because the saved hideDLC list is invalid. Its value has been preserved.",
            Foreground = Brushes.DarkRed, TextWrapping = TextWrapping.Wrap
        });
        var pickerRow = MainWindow.ComponentSettingsRow(picker);
        pickerRow.Name = "CoreDlcSelector";
        var note = new Border
        {
            Name = "CoreDlcVisibilityNote",
            Background = Brush.Parse("#E7EEF0"), BorderBrush = Brush.Parse("#718C96"),
            BorderThickness = new(3,0,0,0), Padding = new(12,10), CornerRadius = new(3),
            Child = new TextBlock
            {
                Text = "This only hides the selected DLC’s buildings and tools from the game menus. The DLC itself stays enabled. For example, you can hide Early Start buildings when playing a map set in a later era.",
                FontSize = 14, LineHeight = 20, Foreground = Brush.Parse("#354B54"), TextWrapping = TextWrapping.Wrap
            }
        };
        Content = new StackPanel { Spacing = 12, Children = { pickerRow, note } };
        AttachedToVisualTree += async (_, _) =>
        {
            if (started || disposed) return;
            started = true;
            try
            {
                var inventory = await SteamInventory.QueryDlcsIsolated(gameRoot,cancellation.Token);
                if (disposed) return;
                foreach (var dlc in (inventory.Dlcs ?? []).Where(dlc => dlc.Installed && GameNumbers.ContainsKey(dlc.AppId))
                    .OrderBy(dlc => GameNumbers[dlc.AppId]))
                {
                    int number = GameNumbers[dlc.AppId];
                    Bitmap? bitmap = await SteamDlcArtwork.Load(gameRoot,dlc.AppId,cancellation.Token);
                    if (disposed) { bitmap?.Dispose(); return; }
                    bitmap ??= LocalIcon(gameRoot,number);
                    if (bitmap != null) AddTile(number,dlc.Name,bitmap);
                }
                progress.IsVisible = false;
                IsVisible = tiles.Children.Count != 0;
            }
            catch (Exception) when (disposed || cancellation.IsCancellationRequested) { }
            catch (SteamOperationException ex) when (ex.RequiresSteamLogin)
            {
                SessionLog.Current?.WriteException("Steam DLC connection failed",ex);
                IsVisible = false;
                await steamConnectionFailed();
            }
            catch (Exception ex)
            {
                SessionLog.Current?.WriteException("Installed DLC lookup failed",ex);
                // Do not guess installation status from cached art or directories.
                IsVisible = false;
            }
            finally
            {
                finished = true;
                if (disposed) cancellation.Dispose();
            }
        };
    }

    private static Bitmap? LocalIcon(string gameRoot,int number)
    {
        try
        {
            using var stream = File.OpenRead(Configuration.Within(gameRoot,$"media_soviet/dlc{number}/icon.png"));
            return stream.Length <= 8 * 1024 * 1024 ? Bitmap.DecodeToWidth(stream,200) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException
            or NotSupportedException or InvalidOperationException) { return null; }
    }

    private void AddTile(int id,string fullName,Bitmap bitmap)
    {
        bitmaps.Add(bitmap);
        const string prefix = "Workers & Resources: Soviet Republic - ";
        string name = fullName.StartsWith(prefix,StringComparison.OrdinalIgnoreCase) ? fullName[prefix.Length..] : fullName;
        var picture = new Image { Source = bitmap, Width = 200, Height = 94, Stretch = Stretch.Uniform };
        images.Add(picture);
        var backing = new Border { Child = picture, Background = Brushes.Transparent, CornerRadius = new(3), ClipToBounds = true };
        var state = new TextBlock { FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center };
        var tileBody = new StackPanel { Spacing = 6, Width = 200 };
        tileBody.Children.Add(backing);
        tileBody.Children.Add(new TextBlock { Text = name, FontSize = 15, FontWeight = FontWeight.SemiBold,
            TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center });
        tileBody.Children.Add(state);
        var choice = new ToggleButton
        {
            Name = "CoreHideDlc" + id, Content = tileBody, IsChecked = valid && selected.Contains(id),
            IsEnabled = valid, Padding = new(8), Margin = new(0,0,12,12), BorderThickness = new(2),
            Foreground = Brush.Parse("#252B26")
        };
        ToolTip.SetTip(choice,fullName + "\nInstalled · Select to hide or show its buildings and tools.");
        AutomationProperties.SetName(choice,name);
        void Refresh()
        {
            bool hidden = choice.IsChecked == true;
            picture.Opacity = hidden ? 0.25 : 1;
            backing.Background = hidden ? Brush.Parse("#8B908B") : Brushes.Transparent;
            choice.Background = hidden ? Brush.Parse("#D9DCD8") : Brush.Parse("#EFE8D8");
            choice.BorderBrush = hidden ? Brush.Parse("#6D756C") : Brush.Parse("#BBAF98");
            state.Text = hidden ? "Hidden" : "Visible";
            AutomationProperties.SetHelpText(choice,hidden ? "Hidden. Select to show again." : "Visible. Select to hide.");
        }
        Refresh();
        choice.IsCheckedChanged += (_, _) =>
        {
            if (disposed || !valid) return;
            if (choice.IsChecked == true) selected.Add(id); else selected.Remove(id);
            Refresh();
            SelectionChanged?.Invoke(string.Join(",",selected.Select(value => value.ToString(CultureInfo.InvariantCulture))));
        };
        tiles.Children.Add(choice);
    }

    internal static bool IsValidSelection(string value) => TryParse(value, out _);

    private static bool TryParse(string value, out SortedSet<BigInteger> selected)
    {
        selected = [];
        if (string.IsNullOrWhiteSpace(value)) return true;
        foreach (string part in value.Split(','))
        {
            string token = part.Trim();
            if (token.Length == 0 || token.Any(c => c < '0' || c > '9') ||
                !BigInteger.TryParse(token, NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id <= 0)
                return false;
            selected.Add(id);
        }
        return true;
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        cancellation.Cancel();
        if (!started || finished) cancellation.Dispose();
        IsEnabled = false;
        foreach (var image in images) image.Source = null;
        foreach (var bitmap in bitmaps) bitmap.Dispose();
        images.Clear();
        bitmaps.Clear();
        SelectionChanged = null;
    }
}
