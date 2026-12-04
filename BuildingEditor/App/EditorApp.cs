using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using WorldOverhaul.BuildingEditor.Sources;
using WorldOverhaul.BuildingEditor.Ui;

namespace WorldOverhaul.BuildingEditor.App;

/// <summary>
/// The Avalonia application: Fluent light theme, one editor window. With <c>--screenshot</c> it
/// switches to an explicit-shutdown lifetime and lets <see cref="ScreenshotMode"/> drive the
/// capture-then-exit flow instead of opening an interactive window.
/// </summary>
/// <remarks>
/// Standalone, the app styles are the code-built copy of the launcher's <c>InjectorApp.axaml</c>
/// (<see cref="EditorTheme.AppStyles"/>), so Fluent-default surfaces — popups, flyouts, tool tips,
/// the file dialogs' owner — read like the launcher too. Inside the launcher those styles already
/// exist and this class is never constructed; each window's own <see cref="EditorTheme.Apply"/>
/// carries the look either way (UI-R13a, "Two hosts, one look").
/// </remarks>
public sealed class EditorApp : Application
{
    public override void Initialize()
    {
        RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Light;
        Styles.Add(new FluentTheme());
        foreach (var style in EditorTheme.AppStyles()) Styles.Add(style);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            Dispatcher.UIThread.UnhandledException += (_, e) => EditorLog.WriteException("Unhandled UI exception", e.Exception);
            string[] args = desktop.Args ?? [];
            if (Program.Argument(args, "--screenshot") is { } screenshotPath)
            {
                desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
                ScreenshotMode.Run(desktop, screenshotPath, args);
            }
            else if (Program.Argument(args, "--building") != null || Program.Argument(args, "--native") != null)
            {
                var location = Program.ResolveBuilding(args, out string gameRoot);
                desktop.MainWindow = new EditorWindow(location, gameRoot, Program.WorkshopCache(args));
            }
            else
            {
                var environment = new EditorEnvironment(Program.Argument(args, "--game-root") ?? GameRoot.Discover(),
                    WorkshopCachePath: Program.WorkshopCache(args));
                var start = new StartBuildingWindow(environment);
                start.Chosen += () =>
                {
                    if (start.Choice is not { } choice) return;
                    var editor = choice.Terrain is { } island
                        ? new EditorWindow(environment, choice.Location, island)
                        : new EditorWindow(environment, choice.Location);
                    desktop.MainWindow = editor;
                    editor.Show();
                };
                desktop.MainWindow = start;
            }
        }
        base.OnFrameworkInitializationCompleted();
    }
}
