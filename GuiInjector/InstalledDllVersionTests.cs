using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

namespace WorldOverhaul.Injector;

internal static class InstalledDllVersionTests
{
    private static void Check(bool value,string message) { if (!value) throw new Exception(message); }

    internal static void Run(string root)
    {
        string folder = Path.Combine(root,"dll-versions");
        Directory.CreateDirectory(Path.Combine(folder,"bin"));
        Directory.CreateDirectory(Path.Combine(folder,"bin-exp"));
        string versioned = typeof(InstalledDllVersions).Assembly.Location;
        string expected = System.Diagnostics.FileVersionInfo.GetVersionInfo(versioned).FileVersion!;
        File.Copy(versioned,Path.Combine(folder,"WorldOverhaulLoader.dll"),true);
        File.Copy(versioned,Path.Combine(folder,"bin/wo_core.dll"),true);
        File.WriteAllText(Path.Combine(folder,"bin-exp/unversioned.dll"),"No version resource");
        // A leftover classic package is irrelevant to the installed modular DLL list.
        File.WriteAllText(Path.Combine(folder,"configuration.ini"),"[package.shared]\nbinary=bin/retired.dll\n");
        string registry = Path.Combine(folder,ExperimentalPackages.FileName);
        const string config = "[component.core]\nbinary=bin/wo_core.dll\nenabled=1\n"
            + "[component.disabled]\nbinary=bin-exp/unversioned.dll\nenabled=0\n"
            + "[component.workshopmanager]\nbinary=bin/workshopManager.dll\n"
            + "[component.missing]\nbinary=bin/missing.dll\nenabled=1\n";
        File.WriteAllText(registry,config);
        byte[] configBytes = File.ReadAllBytes(registry);
        var snapshot = InstalledDllVersions.Read(folder);
        Check(snapshot.Warning is null && snapshot.Files.Count == 4,"DLL listing lost configured files, included retired files, or duplicated packages.");
        Check(!snapshot.Files.Any(f=>f.RelativePath.Contains("workshopManager",StringComparison.OrdinalIgnoreCase)),"Retired standalone Workshop Manager registration added a phantom row.");
        Check(snapshot.Files[0].Version == expected && snapshot.Files[1].Version == expected,"DLL versions were not read from file resources.");
        Check(snapshot.Files[2].DisplayVersion == "No version information" && snapshot.Files[3].DisplayVersion == "Missing file","Missing/unversioned DLLs have fabricated versions.");
        File.WriteAllText(Path.Combine(folder,"bin/wo_core.dll"),"No version resource");
        Check(InstalledDllVersions.Read(folder).Files[1].Version is null,"Re-reading DLL versions retained stale metadata.");
        Check(File.ReadAllBytes(registry).SequenceEqual(configBytes),"Read-only listing changed configuration.");
        string other = Path.Combine(root,"other-dll-installation"); Directory.CreateDirectory(other);
        var missing = InstalledDllVersions.Read(other);
        Check(missing.Files.Count == 1 && !missing.Files[0].Exists && missing.Warning != null,"Another installation reused DLLs or hid missing configuration.");
        File.AppendAllText(registry,"[component.escape]\nbinary=../../outside.dll\n");
        Check(InstalledDllVersions.Read(folder).Warning != null,"Invalid configured path not reported.");
        Console.WriteLine("PASS: DLL file metadata, modular registry discovery, disabled components, missing/unversioned files, ignored retired Workshop Manager registration, refresh, selected installation and read-only configuration.");
    }

    internal static void RunUi(string root)
    {
        string folder = Path.Combine(root,"dll-versions-ui"); Directory.CreateDirectory(Path.Combine(folder,"bin"));
        File.WriteAllText(Path.Combine(folder,ExperimentalPackages.FileName),"[component.core]\nbinary=bin/test.dll\nenabled=1\n");
        string path = Path.Combine(folder,"bin/test.dll");
        File.Copy(typeof(InstalledDllVersions).Assembly.Location,path,true);
        var window = new Window { Content = InstalledDllVersions.View(folder) };
        window.Show();
        var rows = window.GetVisualDescendants().OfType<StackPanel>().Single(p => p.Name == "InstalledDllVersionRows");
        Check(((TextBlock)((Grid)rows.Children[1]).Children[1]).Text == ReleaseVersions.ReadFile(path),"DLL version missing from Settings view.");
        File.WriteAllText(path,"No version resource");
        window.GetVisualDescendants().OfType<Button>().Single().RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(((TextBlock)((Grid)rows.Children[1]).Children[1]).Text == "No version information","Settings Refresh did not reread the DLL.");
        window.Close();
        Console.WriteLine("PASS: DLL versions view and Refresh button.");
    }
}
