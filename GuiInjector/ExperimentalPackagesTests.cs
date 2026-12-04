namespace WorldOverhaul.Injector;
internal static class ExperimentalPackagesTests
{
    internal static void Run()
    {
        const string core="[loader]\ndebugMode=0\n[component.core]\nbinary=bin-exp/wo_core.dll\nenabled=1\n";
        const string official="[component.official]\nbinary=bin-exp/official.dll\nenabled=1\nloadOrder=2\n";
        const string user="[component.user]\nbinary=bin-exp/user.dll\nenabled=0\nloadOrder=900\n# keep user note\n";
        void Check(bool value,string message) { if(!value)throw new Exception(message); }
        void Reject(Action action) { try { action(); } catch(InvalidDataException) { return; } throw new Exception("Invalid experimental registry accepted"); }
        ExperimentalPackages.Validate("\uFEFF"+core+official);
        Reject(()=>ExperimentalPackages.Validate(core.Replace("bin-exp/","bin/")));
        Reject(()=>ExperimentalPackages.Validate(core.Replace("enabled=1","enabled=0")));
        Reject(()=>ExperimentalPackages.Validate(core+"[package.x]\nbinary=bin-exp/x.dll\n"));
        Reject(()=>ExperimentalPackages.Validate(core+"[component.x]\nbinary=bin-exp/sub/x.dll\n"));
        Reject(()=>ExperimentalPackages.Validate(core+"[component.x]\nbinary=../x.dll\n"));
        Reject(()=>ExperimentalPackages.Validate(core+"[component.x]\nbinary=bin-exp/wo_core.dll\n"));
        Reject(()=>ExperimentalPackages.Validate(core+"[component.x]\nbinary=bin-exp/x.dll\nenabled=yes\n"));
        Reject(()=>ExperimentalPackages.Validate(core+"[component.x]\nbinary=bin-exp/x.dll\npackage=foo\n"));
        string existing=(core+official).Replace("debugMode=0","debugMode=1").Replace("loadOrder=2","loadOrder=12")+user;
        string merged=ExperimentalPackages.Merge(existing,core+official,core+official.Replace("official.dll","renamed.dll"));
        Check(merged.Contains("debugMode=1")&&merged.Contains("loadOrder=12")&&merged.Contains(user.TrimEnd()),"Experimental update lost user state");
        Check(merged.Contains("bin-exp/renamed.dll"),"Experimental update lost new supplied binary");
        string removed=ExperimentalPackages.Merge(existing,core+official,core);
        Check(!removed.Contains("component.official")&&removed.Contains("component.user"),"Removal changed user ownership");
        Reject(()=>ExperimentalPackages.Merge(core+user,core,core+user));
        Reject(()=>ExperimentalPackages.Merge(core+user,core,core+"[component.other]\nbinary=bin-exp/user.dll\nenabled=1\n"));
        Check(ExperimentalPackages.Merge(null,null,core)==core,"First install changed supplied registry");
        Reject(()=>ExperimentalPackages.ValidateSupplied(core,Array.Empty<BranchDll>()));
    }
}
