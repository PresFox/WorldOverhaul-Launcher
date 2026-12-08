using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace WorldOverhaul.Injector;

internal sealed record InstalledDllVersion(string RelativePath, string? Version, bool Exists)
{
    internal string DisplayVersion => Version ?? (Exists ? "No version information" : "Missing file");
}

internal static class InstalledDllVersions
{
    // Include the Loader and every registered component, even when disabled or missing.
    internal static (List<InstalledDllVersion> Files, string? Warning) Read(string root)
    {
        var files = new List<InstalledDllVersion>();
        void Add(string relative, bool component = false)
        {
            string path = Configuration.Within(root, relative.Replace('\\', Path.DirectorySeparatorChar).Replace('/', Path.DirectorySeparatorChar));
            string? version = component ? DllInspector.ReadComponentVersion(path) : ReleaseVersions.ReadFile(path);
            files.Add(new(Path.GetRelativePath(root,path), version, File.Exists(path)));
        }
        Add("WorldOverhaulLoader.dll");
        string? warning = null;
        try
        {
            foreach (var entry in ExperimentalPackages.Parse(ExperimentalPackages.ReadText(root)))
                Add(entry.Binary, component: true);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
        {
            warning = "Could not read the complete DLL list from the Loader configuration: " + ex.Message;
        }
        return (files,warning);
    }

    internal static Control View(string root)
    {
        var body = new StackPanel { Spacing = 8 };
        var heading = new Grid { ColumnDefinitions = new("*,Auto") };
        heading.Children.Add(new TextBlock { Text = "Installed DLL versions", FontSize = 16, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center });
        var refresh = new Button { Content = "Refresh", Padding = new Thickness(10,4), Classes = { "launcherAction", "launcherOperation" } };
        Grid.SetColumn(refresh,1); heading.Children.Add(refresh); body.Children.Add(heading);
        body.Children.Add(new TextBlock { Text = "Read from the DLL files in the selected installation.", Classes = { "muted" } });
        var rows = new StackPanel { Name = "InstalledDllVersionRows", Spacing = 6 };
        body.Children.Add(rows);
        void Update()
        {
            rows.Children.Clear();
            var snapshot = Read(root);
            foreach (var file in snapshot.Files)
            {
                var row = new Grid { ColumnDefinitions = new("*,Auto") };
                var name = new TextBlock { Text = Path.GetFileName(file.RelativePath), TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0,0,16,0) };
                ToolTip.SetTip(name,file.RelativePath);
                row.Children.Add(name);
                var version = new TextBlock { Text = file.DisplayVersion, FontWeight = FontWeight.SemiBold };
                Grid.SetColumn(version,1); row.Children.Add(version); rows.Children.Add(row);
            }
            if (snapshot.Warning is { } warning)
                rows.Children.Add(new TextBlock { Text = warning, TextWrapping = TextWrapping.Wrap, Classes = { "muted" } });
        }
        refresh.Click += (_,_) => Update();
        Update();
        return new Border { Name = "InstalledDllVersions", Classes = { "panel" }, Padding = new Thickness(16), Child = body };
    }
}
