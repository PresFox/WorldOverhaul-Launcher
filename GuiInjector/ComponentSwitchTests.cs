using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace WorldOverhaul.Injector;

internal static class ComponentSwitchTests
{
    private static void Check(bool ok,string message) { if (!ok) throw new Exception(message); }
    private static string Fixture => "# Keep this comment\r\n[loader]\r\ndebugMode=1\r\n[package.world_overhaul]\r\nbinary=bin/WorldOverhaul.dll\r\n" + string.Concat(new[] {"core","buildings","infrastructure","infrastructure_runtime","gui","workshopmanager","easy_start","external"}.Select(id => $"[component.{id}]\r\npackage=world_overhaul\r\nenabled = {(id == "workshopmanager" ? 0 : 1)}\r\n"));
    internal static void Run(string root)
    {
        var binding = new ComponentBinding(3799262663,["buildings","infrastructure","infrastructure_runtime","gui"],"Infrastructure");
        string original = Fixture;
        var before = ComponentSwitches.Read(original,binding);
        string disabled = ComponentSwitches.Rewrite(original,binding,[]);
        Check(ComponentSwitches.Read(disabled,binding).Values.All(x => !x.Enabled),"Infrastructure group not disabled.");
        string restored = ComponentSwitches.Rewrite(disabled,binding,before.Where(x => x.Value.Enabled).Select(x => x.Key));
        Check(restored == original,"Restore changed disabled members, Core, Easy Start, external components or formatting.");
        const string policy = "# user selection\r\n$ENABLED 0\r\n$MODE WHITELIST\r\n$LOAD_WORKSHOP_WIP 1\r\n$REQUIRED_CONTENT_ID 42\r\n$WORKSHOP_ID 43\r\n";
        Check(RequiredRuntime.EnablePolicy(policy) == policy.Replace("$ENABLED 0","$ENABLED 1"),"Mandatory policy changed user choices.");
        // The standalone Workshop Manager is retired: the Loader owns the built-in
        // filter, so the launcher validates Core only, accepts a stale
        // [component.workshopmanager] section without rewriting it, and never
        // reinserts the registration or requires bin/workshopManager.dll.
        const string coreOnly = "# Keep this comment\r\n[loader]\r\ndebugMode=1\r\n[package.world_overhaul]\r\nbinary=bin/WorldOverhaul.dll\r\n[component.core]\r\npackage=world_overhaul\r\nenabled = 1\r\n";
        RequiredRuntime.ValidateConfiguration(coreOnly);
        RequiredRuntime.ValidateConfiguration(original);
        string runtime = Path.Combine(root,"prepared-runtime");
        Directory.CreateDirectory(Path.Combine(runtime,"config","workshopmanager"));
        File.WriteAllText(Path.Combine(runtime,"configuration.ini"),original);
        File.WriteAllText(Path.Combine(runtime,"config","workshopmanager","workshop_manager.ini"),policy);
        RequiredRuntime.PreparePolicy(runtime);
        Check(File.ReadAllText(Path.Combine(runtime,"configuration.ini")) == original,"Preparation rewrote configuration.ini or reinserted the retired Workshop Manager registration.");
        RequiredRuntime.Validate(runtime);
        File.WriteAllText(Path.Combine(runtime,"configuration.ini"),coreOnly);
        RequiredRuntime.Validate(runtime);
        Check(File.ReadAllText(Path.Combine(runtime,"config","workshopmanager","workshop_manager.ini")) == policy.Replace("$ENABLED 0","$ENABLED 1"),"Preparation did not enable the built-in filter policy.");
        foreach (string invalidRequired in new[] { coreOnly.Replace("enabled = 1","enabled = 0"),coreOnly.Replace("package=world_overhaul","binary=bin/other.dll"),coreOnly.Replace("[component.core]","[component.missing]") })
        {
            bool rejected = false; try { RequiredRuntime.ValidateConfiguration(invalidRequired); } catch (InvalidDataException) { rejected = true; }
            Check(rejected,"Required Core configuration bypassed.");
        }
        foreach (string invalid in new[] { original.Replace("enabled = 1","enabled = true"),original + "[component.gui]\r\nenabled=1\r\n",original.Replace("[component.gui]","[component.missing]") })
        {
            bool rejected = false; try { ComponentSwitches.Read(invalid,binding); } catch (InvalidDataException) { rejected = true; }
            Check(rejected,"Invalid Loader flag configuration accepted.");
        }
        string configRoot = Path.Combine(root,"component-switches");
        var preferences = InjectorConfiguration.LoadOrCreate(configRoot);
        preferences.SaveComponentRestore("infrastructure",before.Where(x => x.Value.Enabled).Select(x => x.Key));
        Check(!InjectorConfiguration.LoadOrCreate(configRoot).Settings.ComponentRestore["infrastructure"].Contains("workshopmanager"),"Restore preferences lost original disabled member.");
        File.WriteAllText(Path.Combine(configRoot,"configuration.ini"),original + "# External edit\r\n");
        bool conflict = false; try { ComponentSwitches.Save(configRoot,original,disabled); } catch (IOException) { conflict = true; }
        Check(conflict && File.ReadAllText(Path.Combine(configRoot,"configuration.ini")).EndsWith("# External edit\r\n"),"External Loader config edit overwritten.");
        Console.WriteLine("PASS: Loader group flags, exact restoration, Core/external/Easy Start isolation, malformed flags, config conflicts and extensible bindings.");
    }
}
