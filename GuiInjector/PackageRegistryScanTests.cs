using System.Text;

namespace WorldOverhaul.Injector;

internal static class PackageRegistryScanTests
{
    internal static void Run(string outputRoot)
    {
        string root = Path.Combine(outputRoot,"registry-scan-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        string B(string relative, byte[] bytes)
        {
            string path = Configuration.Within(root, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path,bytes);
            return path;
        }
        void Dll(string relative,string id) => B(relative,DllModsTests.DescriptorImageFixture(id));
        void Check(bool success,string detail) { if (!success) throw new Exception("Registry scan: " + detail); }
        void Reject(Action action)
        {
            try { action(); }
            catch (Exception ex) when (ex is IOException or InvalidDataException or OperationCanceledException) { return; }
            throw new Exception("Registry scan should have failed without a write.");
        }
        string path = Path.Combine(root,ExperimentalPackages.FileName);
        Dll("bin/unrelated_filename.dll","easy_start");
        Dll("bin/zz_engine.dll","core");
        Dll("bin/workshopManager.dll","workshopmanager");
        B("bin/helper.dll","ordinary dependency"u8.ToArray());
        Dll("bin-exp/unregistered.dll","ignore_inactive");
        string? preview = null;
        Check(PackageRegistryScan.Reconcile(root,default,value => preview = value),"fresh registry not created");
        Check(File.ReadAllText(path) == preview,"stored bytes differed from preview");
        var fresh = ExperimentalPackages.Validate(preview!);
        Check(fresh.Select(e => e.Id).SequenceEqual(new[]{"core","easy_start"}) && fresh.All(e => e.Enabled)
            && fresh[0].Binary == "bin/zz_engine.dll" && fresh[1].Binary == "bin/unrelated_filename.dll"
            && fresh[1].LoadOrder > fresh[0].LoadOrder, "fresh order, descriptor identity, paths or initial enabled state");
        var stamp = File.GetLastWriteTimeUtc(path);
        bool validated = false;
        Check(!PackageRegistryScan.Reconcile(root,default,_ => validated = true) && validated
            && File.GetLastWriteTimeUtc(path) == stamp,"an unchanged registry was rewritten or skipped validation");

        const string old = "# Keep the preamble\r\n[LoAdEr]\r\ndebugMode = 1\r\n\r\n"
            + "[component.legacy]\r\nbinary=bin-exp/legacy.dll\r\nenabled=1\r\nloadOrder=5\r\n"
            + "[component.easy_start]\r\n  Binary = bin-exp/previous.dll  \r\nEnabled = 0\r\ndelay=13\r\nloadOrder=-7\r\n"
            + "[component.absent]\r\nbinary=bin/absent.dll\r\nenabled=1\r\n"
            + "# Standalone comment after removed entry\r\n"
            + "[component.core]\r\nbinary=bin/zz_engine.dll\r\nenabled=1\r\nloadOrder=999\r\n";
        File.WriteAllText(path,old,new UTF8Encoding(true));
        Dll("bin-exp/legacy.dll","legacy");
        Dll("bin-exp/previous.dll","easy_start");
        Dll("bin/new.dll","new_component");
        Check(PackageRegistryScan.Reconcile(root,default),"a migrated registration was not updated");
        byte[] migrated = File.ReadAllBytes(path);
        string text = File.ReadAllText(path);
        var entries = ExperimentalPackages.Validate(text);
        Check(migrated.AsSpan().StartsWith(Encoding.UTF8.Preamble) && text.StartsWith("# Keep the preamble\r\n[LoAdEr]\r\ndebugMode = 1\r\n")
            && text.Contains("  Binary = bin/unrelated_filename.dll  \r\nEnabled = 0\r\ndelay=13\r\nloadOrder=-7\r\n")
            && text.Contains("# Standalone comment after removed entry\r\n"),"user settings, BOM, newlines or comments were lost");
        Check(entries.Select(e => e.Id).SequenceEqual(new[]{"legacy","easy_start","core","new_component"})
            && entries[0].Binary == "bin-exp/legacy.dll" && entries[^1].LoadOrder > 999,"old ordering, legacy entry, removal or new ordering");
        Check(!PackageRegistryScan.Reconcile(root,default),"second scan after migration was not idempotent");
        Dll("bin/duplicate.dll","easy_start");
        Reject(() => PackageRegistryScan.Reconcile(root,default));
        Check(File.ReadAllBytes(path).SequenceEqual(migrated),"duplicate identities altered the registry");
        File.Delete(Path.Combine(root,"bin/duplicate.dll"));

        B("bin/unrelated_filename.dll",[]);
        Check(!PackageRegistryScan.Reconcile(root,default),"a broken disabled component lost its saved registration");
        B("bin/zz_engine.dll",[]);
        Reject(() => PackageRegistryScan.Reconcile(root,default));
        Check(File.ReadAllBytes(path).SequenceEqual(migrated),"a broken enabled component was silently removed");
        Dll("bin/zz_engine.dll","core");
        B("bin/unrelated_filename.dll",DllModsTests.ComponentImageFixture());
        Check(!PackageRegistryScan.Reconcile(root,default),"a dynamically described component lost its exact-path registration");
        B("bin/dynamic.dll",DllModsTests.ComponentImageFixture());
        Reject(() => PackageRegistryScan.Reconcile(root,default));
        Check(File.ReadAllBytes(path).SequenceEqual(migrated),"unidentified new DLL was registered by its filename");
        File.Delete(Path.Combine(root,"bin/dynamic.dll"));

        Dll("bin/wo_camera.dll","camera");
        string aliasRow = "[component.wo_camera]\r\nbinary=bin/wo_camera.dll\r\n# player preference\r\nenabled=0\r\ndelay=3\r\nloadOrder=15\r\n";
        File.AppendAllText(path,aliasRow);
        Check(PackageRegistryScan.Reconcile(root,default) &&
            File.ReadAllText(path) == text + aliasRow.Replace("[component.wo_camera]","[component.camera]"),
            "filename-derived import alias did not preserve the exact player choices");
        text = File.ReadAllText(path);
        migrated = File.ReadAllBytes(path);
        File.AppendAllText(path,"[component.wo_camera]\r\nbinary=bin/wrong.dll\r\nenabled=0\r\n");
        Dll("bin/wrong.dll","camera");
        byte[] conflicting = File.ReadAllBytes(path);
        Reject(() => PackageRegistryScan.Reconcile(root,default));
        Check(File.ReadAllBytes(path).SequenceEqual(conflicting),"an ambiguous import alias overwrote existing registrations");
        File.Delete(Path.Combine(root,"bin/wrong.dll"));
        File.WriteAllBytes(path,migrated);

        Dll("bin/later.dll","later");
        using var cancel = new CancellationTokenSource();
        Reject(() => PackageRegistryScan.Reconcile(root,cancel.Token,_ => cancel.Cancel()));
        Reject(() => PackageRegistryScan.Reconcile(root,default,_ => throw new InvalidDataException("rejected candidate")));
        Reject(() => PackageRegistryScan.Reconcile(root,default,_ => File.Delete(Path.Combine(root,"bin/later.dll"))));
        Check(File.ReadAllBytes(path).SequenceEqual(migrated),"cancellation, rejection or a changed DLL inventory wrote partial results");
        Reject(() => PackageRegistryScan.Reconcile(root,default,_ => File.AppendAllText(path,"# owned external edit\r\n")));
        Check(File.ReadAllText(path) == text + "# owned external edit\r\n","an external registry edit was overwritten");
        Console.WriteLine("PASS: file-discovered registry identities, legacy paths, user choices, atomic validation, conflicts and cancellation.");
    }
}
