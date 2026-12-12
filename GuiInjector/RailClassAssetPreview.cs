using System.Globalization;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using WorldOverhaul.BuildingEditor.Viewport.NativeViewer;

namespace WorldOverhaul.Injector;

internal sealed class RailClassAssetPreview : Grid, IDisposable
{
    readonly RailClassDraft draft;
    readonly bool basic;
    readonly Action<string>? log;
    readonly DispatcherTimer debounce = new() { Interval = TimeSpan.FromMilliseconds(200) };
    readonly ComboBox era = new() {
        Name = "RailClassPreviewEra", ItemsSource = new[] { "Default", "Old", "Mid", "Late" },
        SelectedIndex = 0, MinWidth = 100
    };
    readonly TextBlock status = new() { Name = "RailClassPreviewStatus", FontSize = 12, TextWrapping = TextWrapping.Wrap };
    readonly NativeViewerViewport? viewport;
    readonly string classId;
    readonly string scratchDirectory;
    NativeViewerClient? client;
    Task pending = Task.CompletedTask;
    string section = "overview";
    string? activeDirectory, tramPoleId;
    int stagedRevision, acceptedEra;
    long revision, rendered = -1;
    long focusRequest, focused = -1;
    long sceneRevision;
    bool busy, disposed, needsFrame = true, restoringEra;

    internal RailClassAssetPreview(RailClassDraft draft, string gameRoot, bool headless = false, Action<string>? log = null, bool basic = false)
    {
        this.draft = draft;
        this.basic = basic;
        this.log = log;
        classId = draft.Existing?.Id ?? ("LAUNCHER_PREVIEW_" + Guid.NewGuid().ToString("N").ToUpperInvariant());
        // The helper resolves catalogue assets relative to media_soviet. A short
        // cache path on the same volume fits the native engine's path buffer.
        scratchDirectory = Path.Combine(gameRoot, "WorldOverhaul", "cache", "rail", Guid.NewGuid().ToString("N")[..12]);
        Name = "RailClassAssetPreview";
        RowDefinitions = new("Auto,Auto,*");
        RowSpacing = 6;
        var heading = new Grid { ColumnDefinitions = new("*,Auto,Auto"), ColumnSpacing = 8 };
        heading.Children.Add(new TextBlock { Text = "Rail preview", FontSize = 19, FontWeight = FontWeight.SemiBold });
        var overview = new Button { Name = "RailClassPreviewOverview", Content = "Overview", VerticalAlignment = VerticalAlignment.Center };
        overview.Click += (_, _) => Focus("overview");
        Grid.SetColumn(overview, 1);
        heading.Children.Add(overview);
        Grid.SetColumn(era, 2);
        heading.Children.Add(era);
        if (!basic) Children.Add(heading);
        else era.SelectedIndex = acceptedEra = 2;
        Avalonia.Automation.AutomationProperties.SetName(era, "Rail class viewing era");
        Grid.SetRow(status, 1);
        Children.Add(status);
        era.SelectionChanged += OnEraChanged;
        debounce.Tick += (_, _) => { debounce.Stop(); StartPending(); };

        if (headless || Application.Current?.ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime)
        {
            status.Text = "Native rail preview";
            return;
        }

        status.Text = "Starting rail preview…";
        viewport = new NativeViewerViewport {
            Name = "RailClassNativePreview",
            ViewerExecutable = Path.Combine(AppContext.BaseDirectory, "WorldOverhaul.NativeViewer.exe"),
            GameRoot = gameRoot, ContentRoot = Path.Combine(gameRoot, "WorldOverhaul"),
            CameraMode = NativeViewerCameraMode.CenterOrbit, Interactive = true,
            Lighting = NativeViewerLighting.Day, LightControl = true, ResetViewControl = true,
            EraControl = basic, RoadEra = ViewingEra, Season = NativeViewerSeason.Spring,
            Terrain = basic ? NativeViewerTerrainPreset.ElectricityLine : NativeViewerTerrainPreset.Flat
        };
        if (basic) viewport.EraChanged += value => era.SelectedIndex = value switch
        {
            NativeViewerEra.Old => 1, NativeViewerEra.Mid => 2, NativeViewerEra.Late => 3, _ => 0
        };
        viewport.Ready += ready => {
            client = ready;
            rendered = focused = -1;
            sceneRevision = 0;
            needsFrame = true;
            StartPending();
        };
        viewport.InitializationFailed += ShowError;
        viewport.Failed += ShowError;
        Grid.SetRow(viewport, 2);
        Children.Add(viewport);
    }

    internal string ViewingEra => era.SelectedIndex switch { 1 => "old", 2 => "mid", 3 => "late", _ => "default" };
    internal event Action? EraChanged;
    internal event Action<JsonElement, string>? AssetsLoaded;
    internal Func<bool>? CanChangeEra { get; set; }

    void OnEraChanged(object? sender, SelectionChangedEventArgs args)
    {
        if (restoringEra || disposed) return;
        if (CanChangeEra?.Invoke() == false)
        {
            restoringEra = true;
            era.SelectedIndex = acceptedEra;
            restoringEra = false;
            return;
        }
        acceptedEra = era.SelectedIndex;
        EraChanged?.Invoke();
        Refresh();
    }

    internal void Refresh()
    {
        if (disposed || viewport == null) return;
        ++revision;
        debounce.Stop();
        debounce.Start();
    }

    internal void Focus(string section)
    {
        if (disposed) return;
        this.section = section;
        ++focusRequest;
        if (!debounce.IsEnabled) StartPending();
    }

    internal void SetTramPole(string? id)
    {
        if (tramPoleId == id) return;
        tramPoleId = id;
        Refresh();
    }

    void StartPending()
    {
        if (!disposed && !busy && client != null && viewport?.Client == client)
            pending = FlushAsync(client);
    }

    async Task FlushAsync(NativeViewerClient connection)
    {
        busy = true;
        try
        {
            while (!disposed && viewport?.Client == connection)
            {
                long current = revision;
                long selection = focusRequest;
                string selectedSection = section;
                string? directory = null;
                try
                {
                    if (rendered != current)
                    {
                        directory = Directory.CreateDirectory(Path.Combine(scratchDirectory, (++stagedRevision).ToString(CultureInfo.InvariantCulture))).FullName;
                        string profile = Path.Combine(directory, "rail_classes.ini");
                        File.WriteAllText(profile, basic ? RailClassLibrary.BasicProfileText(draft) : RailClassLibrary.ExportPreview(draft, classId));
                        NativeViewerRailCatalogueDraft[] aliases = basic ? [] : draft.Assets.PreviewFiles(directory)
                            .Select(file => new NativeViewerRailCatalogueDraft(file.Source, file.Draft)).ToArray();
                        bool preserveView = sceneRevision > 0 && !needsFrame && focused == selection;
                        var requestedEra = ViewingEra;
                        var reply = await connection.SetRailClassPreviewAsync(
                            profile, classId, requestedEra, aliases, selectedSection, preserveView, tramPoleId, basic: basic);
                        if (disposed || client != connection || viewport?.Client != connection) return;

                        sceneRevision = reply.GetProperty("sceneRevision").GetInt64();
                        bool empty = reply.TryGetProperty("empty", out var value) && value.GetBoolean();
                        needsFrame = empty;
                        rendered = current;
                        if (!preserveView) focused = selection;
                        RemoveDirectory(activeDirectory);
                        activeDirectory = directory;
                        directory = null;
                        if (current == revision)
                        {
                            if (basic) AssetsLoaded?.Invoke(reply, requestedEra);
                            status.Text = empty ? (basic ? "This class has no track geometry." : "Choose rail assets to assemble the preview.") : "";
                            status.IsVisible = empty;
                        }
                    }
                    else if (focused != selection)
                    {
                        var reply = await connection.FocusRailClassSectionAsync(selectedSection, sceneRevision);
                        if (disposed || client != connection || viewport?.Client != connection) return;
                        needsFrame = !reply.GetProperty("focused").GetBoolean();
                        focused = selection;
                    }
                    else break;
                }
                catch (Exception error)
                {
                    if (disposed || client != connection || viewport?.Client != connection) return;
                    if (current != revision || (rendered == current && selection != focusRequest)) continue;
                    ShowError(error);
                    break;
                }
                finally { if (!disposed) RemoveDirectory(directory); }
            }
        }
        finally
        {
            busy = false;
            if (!disposed && client != connection)
                Dispatcher.UIThread.Post(StartPending);
        }
    }

    void ShowError(Exception error)
    {
        if (disposed) return;
        status.Text = "Rail preview unavailable: " + error.Message;
        status.IsVisible = true;
        log?.Invoke(status.Text);
    }

    static void RemoveDirectory(string? directory)
    {
        if (directory == null || !Directory.Exists(directory)) return;
        try { Directory.Delete(directory, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        debounce.Stop();
        _ = ReleaseAsync();
        Children.Clear();
    }

    async Task ReleaseAsync()
    {
        try
        {
            if (client != null) await client.DisposeAsync();
        }
        catch (Exception error) { log?.Invoke(error.Message); }
        finally
        {
            await pending;
            RemoveDirectory(scratchDirectory);
        }
    }
}
