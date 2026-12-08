namespace WorldOverhaul.Injector;

internal static class ExperimentalInstallTests
{
    internal static void Run()
    {
        string fixture=Path.Combine(Path.GetTempPath(),"wo-experimental-install-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(fixture);
        try
        {
            void Check(bool condition,string message){if(!condition)throw new Exception(message);}
            void Reject(Action action){try{action();}catch(Exception e) when(e is InvalidDataException or IOException){return;}throw new Exception("Unsafe experimental installation accepted.");}
            void Write(string path,string text){Directory.CreateDirectory(Path.GetDirectoryName(path)!);File.WriteAllText(path,text);}
            string root=Path.Combine(fixture,"runtime"),payload=Path.Combine(fixture,"payload");
            string registry=Path.Combine(root,ExperimentalPackages.FileName);
            string classic=Path.Combine(root,"configuration.ini");
            Write(classic,"classic configuration must remain unchanged");
            (ComponentPackage Package,BranchDll[] Dlls) Package(string binary,string body,bool includeRegistry=true,bool badHash=false)
            {
                Write(Path.Combine(payload,"core.dll"),"new "+binary);
                Write(Path.Combine(payload,"registry.ini"),body);
                var operations=new List<ManifestOperation>{new("copy-only",binary,"core.dll",GameLaunch.Hash(Path.Combine(payload,"core.dll")),null)};
                if(includeRegistry)operations.Add(new("copy-only",ExperimentalPackages.FileName,"registry.ini",badHash?new string('0',64):GameLaunch.Hash(Path.Combine(payload,"registry.ini")),null));
                return (new(payload,new ComponentManifest(123,"1.0.0",operations)),new[]{new BranchDll(123,binary,"1.0.0",GameLaunch.Hash(Path.Combine(payload,"core.dll")))});
            }
            ComponentInstaller Plan((ComponentPackage Package,BranchDll[] Dlls) p)=>ComponentInstaller.Inspect(root,new[]{p.Package},p.Dlls,mergeRegistry:true);
            string initial="[component.core]\nbinary=bin-exp/core.dll\nenabled=1\n";
            var first=Package("bin-exp/core.dll",initial);Plan(first).Apply(_=>{},CancellationToken.None);
            Check(File.ReadAllText(registry)==initial,"Initial registry missing");
            Check(File.ReadAllText(Path.Combine(root,ExperimentalPackages.BaselinePath))==initial,"Registry ownership baseline missing");
            string user="[component.user_mod]\nbinary=bin-exp/user.dll\nenabled=0\ndelay=13\nloadOrder=42\n";
            File.AppendAllText(registry,user);
            string changed="[component.core]\nbinary=bin/wo_core.dll\nenabled=1\n";
            var refresh=Package("bin/wo_core.dll",changed);Plan(refresh).Apply(_=>{},CancellationToken.None);
            Check(File.ReadAllText(registry).Contains(user),"Refresh discarded third-party registration");
            Check(ExperimentalPackages.Parse(File.ReadAllText(registry)).Single(e=>e.Id=="core").Binary=="bin/wo_core.dll","Managed mapping not updated across component directories");
            Plan(refresh).Apply(_=>{},CancellationToken.None,overwriteCopyOnly:true);
            Check(File.ReadAllText(registry).Contains(user),"Forced refresh discarded third-party registration");
            Check(File.ReadAllText(classic)=="classic configuration must remain unchanged","Experimental touched classic registry");
            string before=File.ReadAllText(registry);
            var malformed=Package("bin-exp/new_core.dll","[component.core]\nbinary=bin-exp/new_core.dll\nenabled=0\n");
            Reject(()=>Plan(malformed).Apply(_=>{},CancellationToken.None));
            Check(!File.Exists(Path.Combine(root,"bin-exp/new_core.dll"))&&File.ReadAllText(registry)==before,"Invalid registry changed installed assets");
            var hashFailure=Package("bin-exp/hash_core.dll",initial,badHash:true);
            Reject(()=>Plan(hashFailure).Apply(_=>{},CancellationToken.None));
            Check(!File.Exists(Path.Combine(root,"bin-exp/hash_core.dll"))&&File.ReadAllText(registry)==before,"Bad registry hash changed installed assets");
            Plan(Package("bin-exp/missing_registry.dll",initial,includeRegistry:false));
            Check(!File.Exists(Path.Combine(root,"bin-exp/missing_registry.dll")),"Missing registry changed assets");
            Console.WriteLine("PASS: Experimental registry installation, managed mapping refresh, preserved third-party entries, forced refresh, preflight rejection and classic isolation.");
        }
        finally {Directory.Delete(fixture,true);}
    }
}
