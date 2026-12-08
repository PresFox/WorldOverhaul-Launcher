using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform;
using Avalonia.Threading;
using Avalonia.VisualTree;
using System.Reflection;

namespace WorldOverhaul.Injector;

internal static class CatalogueTitleBarTests
{
    // The headless backend exposes the same callback Win32 invokes on WM_CLOSE.
    // Window.Close() sets IsProgrammatic and bypasses the native title-bar path.
    internal static void PressClose(Window window)
    {
        if (!window.IsVisible || window.SystemDecorations != SystemDecorations.Full)
            throw new IOException($"The active '{window.Title}' window has no visible native close button.");
        bool nativeClose = false;
        void Observe(object? sender, WindowClosingEventArgs e)
        {
            if (e.CloseReason == WindowCloseReason.WindowClosing && !e.IsProgrammatic) nativeClose = true;
        }
        window.Closing += Observe;
        try
        {
            // Avalonia hides this backend hook from application code in its reference assembly.
            var closingProperty = typeof(IWindowImpl).GetProperty("Closing", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            var close = closingProperty?.GetValue(window.PlatformImpl) as Func<WindowCloseReason, bool>
                ?? throw new IOException("Missing platform close handler.");
            close(WindowCloseReason.WindowClosing);
            Dispatcher.UIThread.RunJobs();
            if (!nativeClose) throw new IOException("Expected a non-programmatic window close request.");
        }
        finally { window.Closing -= Observe; }
    }

    internal static void DirectSurface(string fixtureGame, string id)
    {
        var launch = Parse(fixtureGame, "surfaces", id);
        string catalogue = Path.Combine(fixtureGame, "WorldOverhaul/vfx/infrastructure/content/surfaces/surfaces.json");
        byte[] before = File.ReadAllBytes(catalogue);
        foreach (bool dirty in new[] { false, true })
        {
            var host = new MainWindow(launch);
            host.Show();
            WaitFor(() => host.OwnedWindows.OfType<SurfaceEditorDialog>().Any(), "direct surface editor to open");
            var editor = host.OwnedWindows.OfType<SurfaceEditorDialog>().Single();
            if (dirty)
            {
                CatalogueTabTests.Details(editor);
                var tags = editor.GetVisualDescendants().OfType<TextBox>().Single(box => box.Name == "SurfaceTags");
                tags.Text = "unsaved close check";
                PressClose(editor);
                var prompt = Prompt(editor);
                PressClose(editor);
                if (!ReferenceEquals(prompt, Prompt(editor))) throw new IOException("A repeated close opened another discard prompt.");
                PressClose(prompt);
                WaitFor(() => !prompt.IsVisible, "confirmation X to return to the editor");
                if (!editor.IsVisible || tags.Text != "unsaved close check")
                    throw new IOException("Closing the discard prompt lost the surface draft.");
                PressClose(editor);
                Discard(Prompt(editor));
            }
            else PressClose(editor);
            WaitFor(() => !host.IsVisible && !editor.IsVisible, "direct surface editor and host to exit");
        }
        if (!File.ReadAllBytes(catalogue).SequenceEqual(before))
            throw new IOException("Closing the direct editor wrote the unsaved surface.");
    }

    internal static void DirectTree(string fixtureGame, string reference)
    {
        var host = new MainWindow(Parse(fixtureGame, "trees", reference));
        host.Show();
        WaitFor(() => host.Content is TreeContentEditor, "direct tree editor to open");
        DirtyTreeAndClose(host);
        WaitFor(() => !host.IsVisible, "direct tree editor to exit");
    }

    internal static void DirtyTreeAndClose(MainWindow host)
    {
        var editor = (TreeContentEditor)host.Content!;
        CatalogueTabTests.Details(editor);
        var name = editor.GetVisualDescendants().OfType<TextBox>().Single(box => box.Name == "TreeContentName");
        name.Text = "Unsaved tree close check";
        WaitFor(() => editor.IsDirty, "the typed tree name to reach the draft");
        PressClose(host);
        var prompt = Prompt(host);
        PressClose(prompt);
        if (!host.IsVisible || host.Content != editor || name.Text != "Unsaved tree close check")
            throw new IOException("Dismissing the discard prompt lost the tree draft.");
        PressClose(host);
        Discard(Prompt(host));
    }

    static CatalogueEditorLaunch Parse(string fixtureGame, string catalogue, string asset) =>
        CatalogueEditorLaunch.Parse(["--edit-asset", catalogue, asset, "--game-root", fixtureGame])
        ?? throw new IOException("Catalogue command line did not resolve.");

    static Window Prompt(Window owner)
    {
        WaitFor(() => owner.OwnedWindows.Any(w => w.Title == "Unsaved changes"), "one discard confirmation");
        return owner.OwnedWindows.Single(w => w.Title == "Unsaved changes");
    }

    static void Discard(Window prompt)
    {
        var discard = prompt.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content, "Discard changes"));
        discard.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
    }

    internal static void WaitFor(Func<bool> done, string description)
    {
        var timer = System.Diagnostics.Stopwatch.StartNew();
        do {
            Dispatcher.UIThread.RunJobs();
            if (done()) return;
            Thread.Sleep(10);
        } while (timer.Elapsed < TimeSpan.FromSeconds(5));
        throw new IOException("Timed out waiting for " + description + ".");
    }
}
