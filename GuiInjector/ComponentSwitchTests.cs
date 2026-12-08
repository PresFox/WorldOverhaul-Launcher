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
        string runtime = Path.Combine(root,"prepared-runtime");
        Directory.CreateDirectory(Path.Combine(runtime,"config","workshopmanager"));
        Directory.CreateDirectory(Path.Combine(runtime,"bin"));
        Directory.CreateDirectory(Path.Combine(runtime,"bin-exp"));
        File.WriteAllText(Path.Combine(runtime,"configuration.ini"),original);
        string policyPath = Path.Combine(runtime,"config","workshopmanager","workshop_manager.ini");
        File.WriteAllText(policyPath,policy);
        RequiredRuntime.PreparePolicy(runtime);
        Check(File.ReadAllText(Path.Combine(runtime,"configuration.ini")) == original,"Preparation rewrote the legacy Loader configuration.");
        Check(File.ReadAllText(policyPath) == policy.Replace("$ENABLED 0","$ENABLED 1"),"Preparation did not enable the built-in filter policy.");

        const string core = "[component.core]\nbinary=bin/wo_core.dll\nenabled=1\n";
        const string optional = "[component.optional]\nbinary=bin-exp/local.dll\nenabled=0\n";
        string registry = Path.Combine(runtime,ExperimentalPackages.FileName);
        string local = Path.Combine(runtime,"bin-exp","local.dll");
        byte[] image = DllModsTests.ComponentImageFixture();
        File.WriteAllBytes(Path.Combine(runtime,"bin","wo_core.dll"),image);
        File.WriteAllText(registry,core + optional);
        RequiredRuntime.Validate(runtime); // A disabled DLL can be absent.
        void MustReject(string message)
        {
            try { RequiredRuntime.Validate(runtime); }
            catch (Exception ex) when (ex is IOException or InvalidDataException) { return; }
            throw new Exception(message);
        }
        foreach (string invalidCore in new[] { core.Replace("enabled=1","enabled=0"),core.Replace("[component.core]","[component.other]") })
        {
            File.WriteAllText(registry,invalidCore);
            MustReject("A valid legacy registration masked a missing or disabled modular Core.");
        }
        File.WriteAllText(registry,core + optional.Replace("enabled=0","enabled=1"));
        MustReject("An enabled registration with a missing DLL passed validation.");
        File.WriteAllText(local,"invalid PE");
        MustReject("An enabled registration with an invalid DLL passed validation.");
        File.WriteAllBytes(local,image);
        RequiredRuntime.Validate(runtime);
        File.WriteAllText(policyPath,policy);
        MustReject("Disabled Workshop filtering passed validation.");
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
