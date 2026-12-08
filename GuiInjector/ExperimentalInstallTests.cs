namespace WorldOverhaul.Injector;

internal static class ExperimentalInstallTests
{
    internal static void Run()
    {
        string fixture = Directory.CreateTempSubdirectory("wo-registry-install-").FullName;
        try
        {
            string root = Directory.CreateDirectory(Path.Combine(fixture,"runtime")).FullName;
            string payload = Directory.CreateDirectory(Path.Combine(fixture,"payload")).FullName;
            string registry = Path.Combine(root,ExperimentalPackages.FileName);
            string baseline = Path.Combine(root,"state/gui_injector/experimental-packages.state");
            string binary = "bin/wo_core.dll";
            string source = Path.Combine(payload,"core.dll");
            File.WriteAllText(source,"current package binary");
            string hash = GameLaunch.Hash(source);
            var dll = new BranchDll(123,binary,"1.0.0",hash);
            var operations = new List<ManifestOperation> {
                new("copy-only",binary,"core.dll",hash,null),
                new("copy-only","WO_PACKAGES.INI","legacy-registry.ini",new string('0',64),null)
            };
            ComponentInstaller Plan() => ComponentInstaller.Inspect(root,[new(payload,new(123,"1.0.0",operations))],[dll]);
            void Check(bool condition,string message) { if (!condition) throw new Exception(message); }

            // Registry payloads from older releases have no bearing on the package's binaries.
            Plan().Apply(_=>{},CancellationToken.None);
            Check(File.ReadAllText(Path.Combine(root,binary))=="current package binary","Legacy registry entry blocked installation");
            Check(!File.Exists(registry) && !File.Exists(baseline),"Package created a registry or ownership baseline");

            File.WriteAllText(registry,"# Player registry\r\n[component.user_mod]\r\nbinary=bin/user.dll\r\nenabled=0\r\n",System.Text.Encoding.UTF8);
            Directory.CreateDirectory(Path.GetDirectoryName(baseline)!);
            File.WriteAllText(baseline,"[component.core]\nbinary=bin-exp/wo_core.dll\nenabled=1\n");
            byte[] originalRegistry = File.ReadAllBytes(registry), originalBaseline = File.ReadAllBytes(baseline);
            string obsolete = "bin/old_core.dll";
            File.WriteAllText(Path.Combine(root,obsolete),"retired");
            operations.Insert(0,new("remove",ExperimentalPackages.FileName,null,null,null));
            operations.Add(new("remove",obsolete,null,null,null));
            operations.Add(new("update",ExperimentalPackages.FileName,"old-update.ini",new string('0',64),null));
            File.WriteAllText(Path.Combine(root,binary),"older binary");
            var refresh = Plan();
            refresh.Apply(_=>{},CancellationToken.None,overwriteCopyOnly:true);
            refresh.Verify(verifyCopyOnly:true);
            Check(File.ReadAllText(Path.Combine(root,binary))=="current package binary" && !File.Exists(Path.Combine(root,obsolete)),
                "Force refresh did not update the component binary or retire its obsolete file");
            Check(File.ReadAllBytes(registry).SequenceEqual(originalRegistry) && File.ReadAllBytes(baseline).SequenceEqual(originalBaseline),
                "A legacy package changed the launcher registry or its previous ownership baseline");

            operations.Clear();
            operations.Add(new("remove",ExperimentalPackages.FileName,null,null,null));
            var retirement = Plan();
            retirement.Apply(_=>{},CancellationToken.None);
            retirement.Verify();
            Check(File.ReadAllBytes(registry).SequenceEqual(originalRegistry),"Package retirement deleted the launcher registry");

            void Reject(ManifestOperation operation)
            {
                operations.Clear();
                operations.Add(operation);
                try { Plan(); }
                catch (InvalidDataException) { return; }
                throw new Exception("Package accepted a directory operation targeting the launcher registry");
            }
            Reject(new("update","wo_packages.ini","payload",null,[]));
            Reject(new("remove","WO_PACKAGES.INI/nested",null,null,null));
            Console.WriteLine("PASS: legacy package install, refresh and removal preserve the launcher registry and prior ownership baseline.");
        }
        finally { Directory.Delete(fixture,true); }
    }
}
