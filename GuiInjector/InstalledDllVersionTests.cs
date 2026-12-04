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
        Directory.CreateDirectory(Path.Combine(folder,"bin/tools"));
        string versioned = typeof(InstalledDllVersions).Assembly.Location;
        string expected = System.Diagnostics.FileVersionInfo.GetVersionInfo(versioned).FileVersion!;
        File.Copy(versioned,Path.Combine(folder,"WorldOverhaulLoader.dll"),true);
        File.Copy(versioned,Path.Combine(folder,"bin/package.dll"),true);
        File.WriteAllText(Path.Combine(folder,"bin/tools/unversioned.dll"),"No version resource");
        File.Copy(versioned,Path.Combine(folder,"bin/retired.dll"),true);
        // A stale registration for the retired standalone Workshop Manager must
        // not add a phantom "missing file" row: both a reserved [package.*] mapping
        // and the legacy [component.workshopmanager] section are ignored.
        const string config = "\uFEFF[loader]\n# binary=bin/ignored.dll\n[package.shared]\nbinary=bin/package.dll\n[package.stale]\nbinary=bin/workshopManager.dll\n[component.one]\npackage=shared\n[component.two]\nbinary=bin/./package.dll\n[component.disabled]\nenabled=0\nbinary=bin/tools/unversioned.dll\n[component.workshopmanager]\nbinary=bin/workshopManager.dll\n[component.missing]\nbinary=bin/missing.dll\n";
        File.WriteAllText(Path.Combine(folder,"configuration.ini"),config);
        byte[] configBytes = File.ReadAllBytes(Path.Combine(folder,"configuration.ini"));
        var snapshot = InstalledDllVersions.Read(folder);
        Check(snapshot.Warning is null && snapshot.Files.Count == 4,"DLL listing lost configured files, included retired files, or duplicated packages.");
        Check(!snapshot.Files.Any(f=>f.RelativePath.Contains("workshopManager",StringComparison.OrdinalIgnoreCase)),"Retired standalone Workshop Manager registration added a phantom row.");
        Check(snapshot.Files[0].Version == expected && snapshot.Files[1].Version == expected,"DLL versions were not read from file resources.");
        Check(snapshot.Files[2].DisplayVersion == "No version information" && snapshot.Files[3].DisplayVersion == "Missing file","Missing/unversioned DLLs have fabricated versions.");
        File.WriteAllText(Path.Combine(folder,"bin/package.dll"),"No version resource");
        Check(InstalledDllVersions.Read(folder).Files[1].Version is null,"Re-reading DLL versions retained stale metadata.");
        Check(File.ReadAllBytes(Path.Combine(folder,"configuration.ini")).SequenceEqual(configBytes),"Read-only listing changed configuration.");
        string other = Path.Combine(root,"other-dll-installation"); Directory.CreateDirectory(other);
        var missing = InstalledDllVersions.Read(other);
        Check(missing.Files.Count == 1 && !missing.Files[0].Exists && missing.Warning != null,"Another installation reused DLLs or hid missing configuration.");
        File.AppendAllText(Path.Combine(folder,"configuration.ini"),"[component.escape]\nbinary=../../outside.dll\n");
        Check(InstalledDllVersions.Read(folder).Warning != null,"Invalid configured path not reported.");
        File.WriteAllText(Path.Combine(folder,"wo_packages.ini"),"[component.core]\nbinary=bin-exp/wo_core.dll\nenabled=1\n[component.optional]\nbinary=bin-exp/optional.dll\nenabled=0\n");
        var experimental=InstalledDllVersions.Read(folder,"experimental");
        Check(experimental.Warning is null && experimental.Files.Count==3 && experimental.Files.Any(f=>f.RelativePath.EndsWith("optional.dll")),"Experimental version list must use package registry including disabled DLLs");
        RequiredRuntime.Validate(folder,"experimental"); // No classic package or policy required.
        Console.WriteLine("PASS: DLL file metadata, package deduplication, disabled components, missing/unversioned files, ignored retired Workshop Manager registration, refresh, selected installation and read-only configuration.");
    }

    internal static void RunUi(string root)
    {
        string folder = Path.Combine(root,"dll-versions-ui"); Directory.CreateDirectory(Path.Combine(folder,"bin"));
        File.WriteAllText(Path.Combine(folder,"configuration.ini"),"[package.test]\nbinary=bin/test.dll\n");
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
