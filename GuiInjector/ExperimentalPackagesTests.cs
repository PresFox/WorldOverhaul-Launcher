namespace WorldOverhaul.Injector;
internal static class ExperimentalPackagesTests
{
    internal static void Run()
    {
        const string core="[loader]\ndebugMode=0\n[component.core]\nbinary=bin-exp/wo_core.dll\nenabled=1\n";
        const string official="[component.official]\nbinary=bin-exp/official.dll\nenabled=1\nloadOrder=2\n";
        void Check(bool value,string message) { if(!value)throw new Exception(message); }
        void Reject(Action action) { try { action(); } catch(InvalidDataException) { return; } throw new Exception("Invalid component registry accepted"); }
        ExperimentalPackages.Validate("\uFEFF"+core+official);
        string mixed = core.Replace("bin-exp/", "bin/") + official;
        ExperimentalPackages.Validate(mixed);
        Check(ExperimentalPackages.Parse(mixed).Select(e => e.Binary).SequenceEqual(["bin/wo_core.dll","bin-exp/official.dll"]),
            "Registry must preserve each component's physical directory");
        Reject(()=>ExperimentalPackages.Validate(core.Replace("bin-exp/","other/")));
        Reject(()=>ExperimentalPackages.Validate(core.Replace("bin-exp/","bin/nested/")));
        Reject(()=>ExperimentalPackages.Validate(core.Replace("enabled=1","enabled=0")));
        Reject(()=>ExperimentalPackages.Validate(core+"[package.x]\nbinary=bin-exp/x.dll\n"));
        Reject(()=>ExperimentalPackages.Validate(core+"[component.x]\nbinary=bin-exp/sub/x.dll\n"));
        Reject(()=>ExperimentalPackages.Validate(core+"[component.x]\nbinary=../x.dll\n"));
        Reject(()=>ExperimentalPackages.Validate(core+"[component.x]\nbinary=bin-exp/wo_core.dll\n"));
        Reject(()=>ExperimentalPackages.Validate(core+"[component.x]\nbinary=bin-exp/x.dll\nenabled=yes\n"));
        Reject(()=>ExperimentalPackages.Validate(core+"[component.x]\nbinary=bin-exp/x.dll\npackage=foo\n"));
    }
}
