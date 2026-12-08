namespace WorldOverhaul.Injector;
internal static class ExperimentalPackagesTests
{
    internal static void Run()
    {
        const string core="[loader]\ndebugMode=0\n[component.core]\nbinary=bin-exp/wo_core.dll\nenabled=1\n";
        const string official="[component.official]\nbinary=bin-exp/official.dll\nenabled=1\nloadOrder=2\n";
        const string user="[component.user]\nbinary=bin-exp/user.dll\nenabled=0\nloadOrder=900\n# keep user note\n";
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
        string existing=(core+official).Replace("debugMode=0","debugMode=1").Replace("loadOrder=2","loadOrder=12")+user;
        string merged=ExperimentalPackages.Merge(existing,core+official,core+official.Replace("official.dll","renamed.dll"));
        Check(merged.Contains("debugMode=1")&&merged.Contains("loadOrder=12")&&merged.Contains(user.TrimEnd()),"Component update lost user state");
        Check(merged.Contains("bin-exp/renamed.dll"),"Component update lost new supplied binary");
        string disabled = (core + official.Replace("enabled=1", "enabled=0")) + user;
        string promoted = ExperimentalPackages.Merge(disabled, core + official, (core + official).Replace("bin-exp/", "bin/"));
        var registrations = ExperimentalPackages.Parse(promoted);
        Check(registrations.Single(entry => entry.Id == "official") is { Enabled: false, Binary: "bin/official.dll" }
            && registrations.Single(entry => entry.Id == "user") is { Enabled: false, Binary: "bin-exp/user.dll" },
            "A release directory change lost the optional component switch or moved a user's own DLL");
        string removed=ExperimentalPackages.Merge(existing,core+official,core);
        Check(!removed.Contains("component.official")&&removed.Contains("component.user"),"Removal changed user ownership");
        Reject(()=>ExperimentalPackages.Merge(core+user,core,core+user));
        Reject(()=>ExperimentalPackages.Merge(core+user,core,core+"[component.other]\nbinary=bin-exp/user.dll\nenabled=1\n"));
        Check(ExperimentalPackages.Merge(null,null,core)==core,"First install changed supplied registry");
        Reject(()=>ExperimentalPackages.ValidateSupplied(core,Array.Empty<BranchDll>()));
    }
}
