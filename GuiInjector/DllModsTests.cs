using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Text;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace WorldOverhaul.Injector;

internal static class DllModsTests
{
    private static void Check(bool ok,string message) { if (!ok) throw new Exception(message); }
    private static void Reject(Action action,string name)
    {
        try { action(); } catch (InvalidDataException) { return; }
        throw new Exception("Accepted invalid input: " + name);
    }
    private static void RejectFile(Action action,string name)
    {
        try { action(); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return; }
        throw new Exception("Accepted invalid file input: " + name);
    }
    private static void RejectAccess(Action action,string name)
    {
        try { action(); } catch (UnauthorizedAccessException) { return; }
        throw new Exception("Expected the write to fail: " + name);
    }
    private static (char Before,char After) SingleDifference(string before,string after)
    {
        if (before.Length != after.Length) throw new Exception("Toggle changed the configuration length.");
        int index = -1;
        for (int position = 0; position < before.Length; position++)
        {
            if (before[position] == after[position]) continue;
            if (index >= 0) throw new Exception("Toggle changed more than one byte.");
            index = position;
        }
        if (index < 0) throw new Exception("Toggle did not change the configuration.");
        return (before[index],after[index]);
    }

    // Loader configuration with the mandatory registrations, two package
    // mappings, one packaged component, standalone registrations that do not
    // exist on disk yet, and one disabled component carrying the highest load
    // order. The primary fixture models an existing bin installation.
    private static string Fixture(string tail = "") => string.Concat(
        "# Keep this comment\r\n",
        "[loader]\r\ndebugMode=1\r\n",
        "[component.shared]\r\nbinary=bin/shared.dll\r\nenabled=0\r\n",
        "[component.core]\r\nbinary=bin/core.dll\r\nenabled=1\r\n",
        "[component.workshopmanager]\r\nbinary=bin/workshopManager.dll\r\nloadOrder=-100\r\ndelay=0\r\nenabled=1\r\n",
        "[component.easy_start]\r\nbinary=bin/easy_start.dll\r\nloadOrder=50\r\nenabled=1\r\n",
        "[component.external]\r\nbinary=bin/external.dll\r\nloadOrder=-5\r\nenabled=0\r\n",
        "[component.third_party_a]\r\nbinary=bin/other.dll\r\nloadOrder=10\r\nenabled=1\r\n",
        "[component.high_disabled]\r\nbinary=bin/high.dll\r\nloadOrder=900\r\nenabled=0\r\n",
        tail);

    internal static void Run(string root)
    {
        string work = Path.Combine(root,"dll-mods"); Directory.CreateDirectory(work);
        string fixtures = Path.Combine(work,"fixtures"); Directory.CreateDirectory(fixtures);
        string sources = Path.Combine(work,"sources"); Directory.CreateDirectory(sources);
        string variants = Path.Combine(work,"variants"); Directory.CreateDirectory(variants);
        string Variant(string name,string text)
        {
            string directory = Path.Combine(variants,name); Directory.CreateDirectory(directory);
            File.WriteAllText(Path.Combine(directory,"wo_packages.ini"),text);
            return directory;
        }

        // 1. DLL support is an explicit opt-in boolean in launcher settings.
        Check(!InjectorConfiguration.Parse("#dll_allowed=1\n").DllAllowed,"Comment activated DLL support");
        Check(InjectorConfiguration.Parse("dll_allowed=1\n").DllAllowed,"Enabled DLL support was not read");
        Check(InjectorConfiguration.Parse("DLL_ALLOWED=true\r\n").DllAllowed,"Case-insensitive DLL support was not read");
        Check(!InjectorConfiguration.Parse("dll_allowed=0\n").DllAllowed && !InjectorConfiguration.Parse("dll_allowed=false\n").DllAllowed,"Explicit false enabled DLL support");
        Check(!InjectorConfiguration.Parse(InjectorConfiguration.DefaultText).DllAllowed,"Shipped defaults activated DLL support");
        Check(!InjectorConfiguration.Parse("is_dev=1\n").DllAllowed,"Development mode activated DLL support");
        Reject(() => InjectorConfiguration.Parse("dll_allowed=yes\n"),"invalid DLL support boolean");
        Reject(() => InjectorConfiguration.Parse("dll_allowed=1\nDLL_ALLOWED=0\n"),"duplicate DLL support key");
        Reject(() => InjectorConfiguration.Parse("$DLL_ALLOWED\n"),"legacy token in active launcher settings");

        // 2. Static inspection of owned synthetic PE fixtures. Nothing is loaded.
        string valid = Write(fixtures,"fixture.dll",PeImage(new()));
        var inspection = DllInspector.Inspect(valid);
        Check(inspection.Valid,"Valid synthetic component DLL rejected: " + inspection.Status);
        Check(!inspection.HasShutdown,"Optional shutdown export reported without one");
        Check(DllInspector.Inspect(Write(fixtures,"shutdown.dll",PeImage(new() { Shutdown = true }))).HasShutdown,"Optional shutdown export not detected");
        Check(!DllInspector.Inspect(Write(fixtures,"x86.dll",PeImage(new() { Pe32 = true, Machine = 0x014C }))).Valid,"32-bit image accepted");
        Check(!DllInspector.Inspect(Write(fixtures,"console.exe",PeImage(new() { Dll = false }))).Valid,"EXE accepted as a component DLL");
        Check(!DllInspector.Inspect(Write(fixtures,"wrong_export.dll",PeImage(new() { Export = "SomethingElse" }))).Valid,"DLL without the required export accepted");
        Check(!DllInspector.Inspect(Write(fixtures,"forwarder.dll",PeImage(new() { Forwarder = true }))).Valid,"Forwarded required export accepted");
        Check(!DllInspector.Inspect(Write(fixtures,"bad_rva.dll",PeImage(new() { CorruptRva = true }))).Valid,"Export outside the file image accepted");
        Check(!DllInspector.Inspect(Write(fixtures,"managed.dll",PeImage(new() { Managed = true }))).Valid,"Managed .NET assembly accepted");
        Check(!DllInspector.Inspect(Write(fixtures,"truncated.dll",PeImage(new() { Truncate = 0x80 }))).Valid,"Truncated PE image accepted");
        Check(!DllInspector.Inspect(Write(fixtures,"garbage.dll",[0x4D,0x5A,0x00,0x00])).Valid,"Garbage accepted as a PE image");
        Check(!DllInspector.Inspect(Write(fixtures,"empty.dll",[])).Valid,"Empty file accepted");
        Check(!DllInspector.Inspect(Path.Combine(fixtures,"absent","absent.dll")).Valid,"Missing file reported ready");
        Check(inspection.Status == DllInspector.NativeStatus,"Unexpected status for a valid DLL: " + inspection.Status);
        // The required entry point must be file-backed code in an executable
        // section; headers, data sections, truncated raw ranges and names that
        // run past their mapped region are refused.
        Check(!DllInspector.Inspect(Write(fixtures,"data_export.dll",PeImage(new() { ExportPointer = ExportPlacement.Data }))).Valid,"Entry point in a data section accepted");
        Check(!DllInspector.Inspect(Write(fixtures,"header_export.dll",PeImage(new() { ExportPointer = ExportPlacement.Headers }))).Valid,"Entry point in the PE headers accepted");
        Check(!DllInspector.Inspect(Write(fixtures,"directory_in_headers.dll",PeImage(new() { ExportDirectoryInHeaders = true }))).Valid,"Export directory in the PE headers accepted");
        Check(!DllInspector.Inspect(Write(fixtures,"truncated_section.dll",PeImage(new() { TruncatedSection = true }))).Valid,"Truncated raw section range accepted");
        Check(!DllInspector.Inspect(Write(fixtures,"name_past_section.dll",PeImage(new() { UnterminatedName = true }))).Valid,"Export name past its mapped section accepted");
        CheckStaticDescriptors(fixtures);

        // 3. File-name and component-ID admission rules.
        Check(ThirdPartyDlls.ComponentId("My Mod v2.dll") == "my_mod_v2","File-name sanitizing failed");
        Check(ThirdPartyDlls.ComponentId("3dj-fix.dll") == "dll_3dj_fix","Leading-digit handling failed");
        Check(ThirdPartyDlls.ComponentId("UPPER.DLL") == "upper","Uppercase file-name handling failed");
        Check(ThirdPartyDlls.ComponentId("component .dll") == "component","Space before the extension was not sanitized");
        Reject(() => ThirdPartyDlls.ValidateFileName("WorldOverhaulLoader.dll"),"protected Loader name");
        Reject(() => ThirdPartyDlls.ValidateFileName("workshopManager.dll"),"protected Workshop Manager name");
        Reject(() => ThirdPartyDlls.ValidateFileName("easy_start.dll"),"protected Easy Start name");
        Reject(() => ThirdPartyDlls.ValidateFileName("wo_diagnostics.dll"),"protected modular Diagnostics binary");
        Reject(() => ThirdPartyDlls.ValidateFileName("..\\escape.dll"),"path traversal in the selected name");
        Reject(() => ThirdPartyDlls.ValidateFileName("sub/escape.dll"),"directory in the selected name");
        Reject(() => ThirdPartyDlls.ValidateFileName("component.txt"),"non-DLL selection");
        Reject(() => ThirdPartyDlls.ValidateFileName("con.dll"),"reserved device name");
        Reject(() => ThirdPartyDlls.ValidateFileName("component.dll "),"trailing space in the selected name");
        Reject(() => ThirdPartyDlls.ValidateFileName("component.dll."),"trailing dot in the selected name");
        Reject(() => ThirdPartyDlls.ComponentId("---.dll"),"unnamable component DLL");
        Reject(() => ThirdPartyDlls.ComponentId("core.dll"),"protected component ID");
        Reject(() => ThirdPartyDlls.ComponentId(".dll"),"empty component name");

        // 4. The selected catalogue determines which registered IDs appear.
        // Ownership still protects writes to unlisted, managed registrations.
        string runtime = Path.Combine(work,"runtime"); Directory.CreateDirectory(runtime);
        string configuration = Path.Combine(runtime,"wo_packages.ini");
        File.WriteAllText(configuration,Fixture(),new UTF8Encoding(true));
        var settings = new InjectorSettings { DllAllowed = true, ReleaseBranch = "stable", BranchDlls = ImmutableArray.Create(BranchReleases.Dll(1,"bin/shared.dll","0.1.0",new string('a',64))) };
        valid = Write(fixtures,"component.dll",ComponentImageFixture());
        Check(DllInspector.InspectComponent(valid).Valid,"Component descriptor export rejected");
        var beta = settings with { ReleaseBranch = "beta" };
        string[] stableIds = ["core","infrastructure","diagnostics","dronecam"];
        string[] betaIds = [..stableIds,"third_party_a"];
        Write(Path.Combine(runtime,"bin"),"unregistered.dll",ComponentImageFixture());
        var listed = ThirdPartyDlls.Read(runtime,settings,stableIds);
        Check(listed.Warning == null,"Unexpected listing warning: " + listed.Warning);
        string[] expected = ["shared","workshopmanager","easy_start","external","third_party_a","high_disabled"];
        Check(listed.Entries.Count == expected.Length && listed.Entries.Select(e => e.Id).ToHashSet().SetEquals(expected),
            "Third-party list was " + string.Join(",",listed.Entries.Select(e => e.Id)));
        Check(listed.Entries.Single(e => e.Id == "workshopmanager").ManagementOwner != null,
            "The retired Workshop Manager registration was editable");
        var betaList = ThirdPartyDlls.Read(runtime,beta,betaIds);
        Check(betaList.Entries.Count == expected.Length - 1 && betaList.Entries.All(e => e.Id != "third_party_a"),
            "A Beta catalogue ID was still listed as third-party");
        Check(ThirdPartyDlls.CountEnabled(runtime,stableIds) == 3 && ThirdPartyDlls.CountEnabled(runtime,betaIds) == 2,
            "Branch counts did not follow enabled registry flags for missing DLLs");
        Check(ThirdPartyDlls.CountEnabled(runtime,[..stableIds,"workshopmanager","easy_start","third_party_a"]) == 0,
            "A valid registry with only disabled third-party entries did not have a zero count");
        Check(ThirdPartyDlls.CountEnabled(Path.Combine(work,"absent-registry"),stableIds) == 0,
            "An installation without registrations did not have a zero count");
        Reject(() => ThirdPartyDlls.SetEnabled(runtime,beta,"third_party_a",false,betaIds),"switching a selected-catalogue component by its local binary alias");
        var externalFeed = settings with { BranchDlls = settings.BranchDlls.Add(BranchReleases.Dll(1,"bin/external.dll","0.1.0",new string('a',64))) };
        var feedManaged = ThirdPartyDlls.Read(runtime,externalFeed,stableIds);
        Check(feedManaged.Entries.Single(e => e.Id == "external").ManagementOwner != null,
            "A stale managed binary mapping did not remain visible and protected");
        Check(listed.Entries.All(e => !e.Usable) && listed.Entries.Single(e => e.Id == "third_party_a").Detail.Contains("Missing"),
            "Missing registered DLLs were not reported as missing");
        string malformedRoot = Path.Combine(work,"malformed"); Directory.CreateDirectory(malformedRoot);
        File.WriteAllText(Path.Combine(malformedRoot,"wo_packages.ini"),Fixture(
            "[component.bad_flag]\r\nbinary=bin/bad.dll\r\nenabled=yes\r\n"));
        var malformed = ThirdPartyDlls.Read(malformedRoot,settings,stableIds);
        Check(malformed.Warning != null && !malformed.Entries.Any(e => e.Id == "bad_flag"),
            "Malformed component sections were listed or not reported: " + malformed.Warning);
        Check(ThirdPartyDlls.CountEnabled(malformedRoot,stableIds) == null,
            "An invalid registry produced a partial enabled count");

        string windowsPaths = Path.Combine(work,"windows-paths"); Directory.CreateDirectory(windowsPaths);
        string windowsIni = Path.Combine(windowsPaths,"wo_packages.ini");
        string windowsText = Fixture().Replace("bin/easy_start.dll",@"bin-exp\easy_start.dll").Replace("bin/",@"bin\");
        File.WriteAllText(windowsIni,windowsText);
        Directory.CreateDirectory(Path.Combine(windowsPaths,"bin-exp"));
        File.Copy(valid,Path.Combine(windowsPaths,"bin-exp","easy_start.dll"),true);
        Check(ThirdPartyDlls.Read(windowsPaths,settings,stableIds).Warning == null,"Windows separators rejected");
        Check(!ThirdPartyDlls.SetEnabled(windowsPaths,settings,"easy_start",false,stableIds).Enabled,"Windows-path mod could not be disabled");
        var enabledInBin = ThirdPartyDlls.SetEnabled(windowsPaths,settings,"easy_start",true,stableIds);
        Check(enabledInBin.Usable && enabledInBin.Enabled && enabledInBin.Binary == "bin-exp/easy_start.dll","Toggle did not use the installed DLL in bin-exp");
        Check(File.ReadAllText(windowsIni) == windowsText,"Toggle rewrote the mixed-folder registrations");
        var windowsFeed = settings with { BranchDlls = ImmutableArray.Create(BranchReleases.Dll(1,"bin-exp/easy_start.dll","0.1.0",new string('a',64))) };
        Reject(() => ThirdPartyDlls.SetEnabled(windowsPaths,windowsFeed,"easy_start",false,stableIds),"Windows-path managed mapping switched");

        // 5. Gated actions, then import: stage, inspect, register enabled at
        // max+1 and preserve every existing byte.
        string spaced = Write(sources,"Fixture Mod v2.dll",ComponentImageFixture());
        string original = File.ReadAllText(configuration);
        Reject(() => ThirdPartyDlls.Import(runtime,new InjectorSettings(),spaced,stableIds),"import without DLL support");
        Reject(() => ThirdPartyDlls.SetEnabled(runtime,new InjectorSettings(),"external",true,stableIds),"toggle without DLL support");
        Check(File.ReadAllText(configuration) == original,"A gated operation changed the configuration");
        var imported = ThirdPartyDlls.Import(runtime,settings,spaced,stableIds);
        Check(imported.Id == "fixture_mod_v2","Derived component ID: " + imported.Id);
        Check(imported.Enabled,"Imported component was not enabled for the next launch");
        Check(imported.LoadOrder == 901,"Imported loadOrder was " + imported.LoadOrder + " instead of max+1");
        Check(imported.Usable,"Imported component was not statically valid: " + imported.Detail);
        Check(File.Exists(Path.Combine(runtime,"bin","Fixture Mod v2.dll")),"Imported DLL was not copied into bin");
        string registered = File.ReadAllText(configuration);
        Check(registered.StartsWith(original,StringComparison.Ordinal),"Import changed existing configuration bytes");
        Check(registered.Contains("[component.fixture_mod_v2]\r\nbinary=bin/Fixture Mod v2.dll\r\ndelay=0\r\nloadOrder=901\r\nenabled=1"),
            "Imported section text: " + registered[original.Length..]);
        Check(File.ReadAllBytes(configuration).Take(3).SequenceEqual(new byte[]{0xEF,0xBB,0xBF}),"Import dropped the UTF-8 BOM");
        var second = ThirdPartyDlls.Import(runtime,beta,Write(sources,"second_mod.dll",ComponentImageFixture()),betaIds);
        string development = Variant("development",Fixture().Replace("bin/core.dll",@"bin-exp\core.dll"));
        var devImport = ThirdPartyDlls.Import(development,beta with { IsDev = true },spaced,betaIds);
        Check(devImport.Binary == "bin/Fixture Mod v2.dll" && devImport.Usable,"Developer import did not use bin");
        string migrated = Variant("migrated",Fixture().Replace("bin/core.dll","bin-exp/core.dll"));
        var migratedImport = ThirdPartyDlls.Import(migrated,beta,spaced,betaIds);
        Check(migratedImport.Binary == "bin/Fixture Mod v2.dll" && migratedImport.Usable,"Production import used a legacy binary directory");
        Check(ThirdPartyDlls.SetEnabled(runtime,beta,second.Id,true,betaIds).Enabled,"Beta could not enable an imported mod");
        Check(second.LoadOrder == 902,"Second import loadOrder was " + second.LoadOrder);
        Check(!Directory.EnumerateFiles(runtime,"*.tmp",SearchOption.AllDirectories).Any(),"Import left a staging file");
        string descriptorSource = Write(sources,"renamed-file.dll",DescriptorImageFixture("survey_mod"));
        var renamed = ThirdPartyDlls.Import(runtime,settings,descriptorSource,stableIds);
        Check(renamed.Id == "survey_mod" && renamed.Enabled && renamed.Binary == "bin/renamed-file.dll"
            && File.ReadAllText(configuration).Contains("[component.survey_mod]\r\nbinary=bin/renamed-file.dll"),
            "A renamed DLL did not register under its authored component ID");
        Reject(() => ThirdPartyDlls.Import(runtime,settings,Write(sources,"second-name.dll",DescriptorImageFixture("survey_mod")),stableIds),
            "duplicate descriptor ID under a different filename");
        Reject(() => ThirdPartyDlls.Import(runtime,settings,Write(sources,"new-name.dll",DescriptorImageFixture("survey_catalogue")),[..stableIds,"survey_catalogue"]),
            "a renamed DLL with an ID reserved by the selected catalogue");
        foreach (string official in new[] { "loader", "core", "workshopmanager", "infrastructure", "dronecam", "diagnostics", "easy_start" })
            Reject(() => ThirdPartyDlls.Import(runtime,settings,Write(sources,"renamed-official.dll",DescriptorImageFixture(official)),stableIds),
                "renamed DLL using the official ID " + official);
        Check(!File.Exists(Path.Combine(runtime,"bin","second-name.dll")) && !File.Exists(Path.Combine(runtime,"bin","new-name.dll"))
            && !File.Exists(Path.Combine(runtime,"bin","renamed-official.dll")),
            "A rejected descriptor was copied");
        string beforeLock = File.ReadAllText(configuration);
        using (RequiredPreparation.Acquire(runtime))
        {
            RejectFile(() => ThirdPartyDlls.Import(runtime,settings,Write(sources,"locked.dll",ComponentImageFixture()),stableIds), "concurrent preparation and import");
            RejectFile(() => ThirdPartyDlls.SetEnabled(runtime,settings,renamed.Id,false,stableIds), "concurrent preparation and toggle");
        }
        Check(File.ReadAllText(configuration) == beforeLock && !File.Exists(Path.Combine(runtime,"bin","locked.dll")),
            "An import or toggle changed the installation while another preparation held the lock");

        // 6. Duplicate, protected, colliding and unrunnable imports are refused
        // without changing the configuration or copying a file.
        string stable = File.ReadAllText(configuration);
        Reject(() => ThirdPartyDlls.Import(runtime,settings,spaced,stableIds),"duplicate component ID");
        Reject(() => ThirdPartyDlls.Import(runtime,settings,Write(sources,"WorldOverhaul.dll",ComponentImageFixture()),stableIds),"protected official binary");
        Reject(() => ThirdPartyDlls.Import(runtime,settings,Write(sources,"other.dll",ComponentImageFixture()),stableIds),"colliding registered binary path");
        Reject(() => ThirdPartyDlls.Import(runtime,settings,Write(sources,"shared.dll",ComponentImageFixture()),stableIds),"package-owned binary destination");
        Reject(() => ThirdPartyDlls.Import(runtime,settings,Write(sources,"not_a_pe.dll",[0x4D,0x5A,0x00]),stableIds),"DLL that fails static inspection");
        RejectFile(() => ThirdPartyDlls.Import(runtime,settings,Path.Combine(sources,"absent.dll"),stableIds),"missing source file");
        Check(File.ReadAllText(configuration) == stable,"A rejected import changed the configuration");
        Check(!File.Exists(Path.Combine(runtime,"bin","other.dll")) && !File.Exists(Path.Combine(runtime,"bin","not_a_pe.dll")),"A rejected import copied a DLL");
        // The source may live anywhere; only its file name is used, and a
        // duplicate name is still refused.
        Reject(() => ThirdPartyDlls.Import(runtime,settings,Path.Combine(sources,"..","sources","second_mod.dll"),stableIds),"duplicate from a relative source path");
        var feedSettings = settings with { BranchDlls = ImmutableArray.Create(BranchReleases.Dll(1,"bin/future_branch.dll","0.1.0",new string('b',64))) };
        Reject(() => ThirdPartyDlls.Import(runtime,feedSettings,Write(sources,"future_branch.dll",ComponentImageFixture()),stableIds),"feed-managed reserved destination");

        // 7. Import fails closed and rolls back its own file without touching
        // pre-existing files. A redirected bin directory is refused outright.
        string rollback = Path.Combine(work,"rollback"); Directory.CreateDirectory(rollback);
        string rollbackConfiguration = Path.Combine(rollback,"wo_packages.ini");
        File.WriteAllText(rollbackConfiguration,Fixture(),new UTF8Encoding(true));
        Directory.CreateDirectory(Path.Combine(rollback,"bin"));
        string keep = Path.Combine(rollback,"bin","keep.dll"); File.WriteAllBytes(keep,[0x01,0x02]);
        string rollbackBefore = File.ReadAllText(rollbackConfiguration);
        File.SetAttributes(rollbackConfiguration,FileAttributes.ReadOnly);
        try
        {
            RejectAccess(() => ThirdPartyDlls.Import(rollback,settings,Write(sources,"rollback_mod.dll",ComponentImageFixture()),stableIds),"configuration save failure");
        }
        finally { File.SetAttributes(rollbackConfiguration,FileAttributes.Normal); }
        Check(!File.Exists(Path.Combine(rollback,"bin","rollback_mod.dll")),"Failed import left its copied DLL behind");
        Check(File.Exists(keep) && File.ReadAllText(rollbackConfiguration) == rollbackBefore,"Failed import damaged pre-existing files");
        Check(!Directory.EnumerateFiles(rollback,"*.tmp",SearchOption.AllDirectories).Any(),"Failed import left staged files");
        string linkedRoot = Variant("linked-root",Fixture());
        string outside = Path.Combine(work,"outside-root"); Directory.CreateDirectory(outside);
        if (TryJunction(Path.Combine(linkedRoot,"bin"),outside))
        {
            RejectFile(() => ThirdPartyDlls.Import(linkedRoot,settings,Write(sources,"linked_mod.dll",ComponentImageFixture()),stableIds),"link escape through a redirected bin directory");
            Check(!File.Exists(Path.Combine(outside,"linked_mod.dll")),"A linked bin directory received a copied DLL");
        }
        else Console.WriteLine("NOTE: junction creation unavailable; redirected-bin check skipped.");

        // 8. Load order is max(existing, including disabled) + 1 with a checked
        // signed 64-bit limit; malformed existing orders block importing.
        string overflow = Variant("overflow",Fixture("[component.max_order]\r\nbinary=bin/max.dll\r\nloadOrder=9223372036854775807\r\nenabled=0\r\n"));
        Reject(() => ThirdPartyDlls.Import(overflow,settings,Write(sources,"overflow_mod.dll",ComponentImageFixture()),stableIds),"loadOrder overflow");
        Check(!File.Exists(Path.Combine(overflow,"bin","overflow_mod.dll")) && !File.ReadAllText(Path.Combine(overflow,"wo_packages.ini")).Contains("overflow_mod"),"Overflowing import changed the installation");
        string malformedOrder = Variant("malformed-order",Fixture("[component.bad_order]\r\nbinary=bin/bad.dll\r\nloadOrder=lots\r\nenabled=0\r\n"));
        Reject(() => ThirdPartyDlls.Import(malformedOrder,settings,Write(sources,"ordered_mod.dll",ComponentImageFixture()),stableIds),"malformed existing loadOrder");

        // 9. Enabling revalidates the installed file; disabling never requires it.
        string validation = Variant("validation",Fixture("[component.fresh]\r\nbinary=bin/fresh.dll\r\nloadOrder=5\r\nenabled=0\r\n"));
        string validationConfiguration = Path.Combine(validation,"wo_packages.ini");
        Directory.CreateDirectory(Path.Combine(validation,"bin"));
        string fresh = Path.Combine(validation,"bin","fresh.dll"); File.Copy(valid,fresh,true);
        Check(ThirdPartyDlls.SetEnabled(validation,settings,"fresh",true,stableIds).Enabled,"Valid installed DLL was not enabled");
        string enabledText = File.ReadAllText(validationConfiguration);
        Check(!ThirdPartyDlls.SetEnabled(validation,settings,"fresh",false,stableIds).Enabled,"Disable did not persist");
        Check(ThirdPartyDlls.SetEnabled(validation,settings,"fresh",true,stableIds).Enabled,"Re-enabling a valid DLL failed");
        Check(File.ReadAllText(validationConfiguration) == enabledText,"Re-enable changed unrelated bytes");
        File.WriteAllBytes(fresh,[0x4D,0x5A,0x01]);
        Reject(() => ThirdPartyDlls.SetEnabled(validation,settings,"fresh",true,stableIds),"enabling a corrupt DLL");
        Check(File.ReadAllText(validationConfiguration) == enabledText,"Failed enable changed the configuration");
        File.Delete(fresh);
        Reject(() => ThirdPartyDlls.SetEnabled(validation,settings,"fresh",true,stableIds),"enabling a missing DLL");
        string manual = ThirdPartyDlls.RewriteEnabled(File.ReadAllText(validationConfiguration),"fresh",true);
        File.WriteAllText(validationConfiguration,manual);
        var missing = ThirdPartyDlls.Read(validation,settings,stableIds).Entries.Single(e => e.Id == "fresh");
        Check(missing.Enabled && !missing.Usable && missing.Detail.Contains("Missing"),"Enabled missing DLL was not listed as missing");
        Check(!ThirdPartyDlls.SetEnabled(validation,settings,"fresh",false,stableIds).Enabled,"Missing DLL could not be disabled");
        Reject(() => ThirdPartyDlls.SetEnabled(validation,settings,"core",false,stableIds),"toggling a packaged component");
        Reject(() => ThirdPartyDlls.SetEnabled(validation,settings,"absent",false,stableIds),"toggling an unregistered component");
        const string withoutFlag = "[component.no_flag]\r\nbinary=bin/no.dll\r\nloadOrder=1\r\n";
        Check(ThirdPartyDlls.RewriteEnabled(withoutFlag,"no_flag",false) == withoutFlag + "enabled=0\r\n","Missing enabled flag was not appended");
        Reject(() => ThirdPartyDlls.RewriteEnabled(withoutFlag + "enabled=maybe\r\n","no_flag",true),"invalid enabled value was rewritten");

        // 10. Registry admission rejects structurally invalid registrations
        // before staging, protects package/feed/Loader mappings on mutation, and
        // keeps unrelated settings untouched.
        string variantSource = Write(sources,"variant_mod.dll",ComponentImageFixture());
        foreach (var (name,text) in new[]
        {
            ("duplicate",Fixture("[component.external]\r\nbinary=bin/dupe.dll\r\nenabled=1\r\n")),
            ("neither",Fixture("[component.nothing]\r\nloadOrder=1\r\n")),
            ("both",Fixture("[component.both]\r\nbinary=bin/both.dll\r\npackage=world_overhaul\r\nenabled=0\r\n")),
            ("empty_binary",Fixture("[component.emptybin]\r\nbinary=\r\nenabled=0\r\n")),
            ("invalid_id",Fixture("[component.bad id]\r\nbinary=bin/bad.dll\r\nenabled=0\r\n")),
            ("unknown_key",Fixture("[component.unknownkey]\r\nbinary=bin/unknown.dll\r\npriority=5\r\nenabled=0\r\n")),
            ("missing_package",Fixture("[component.orphan]\r\npackage=absent_package\r\nenabled=0\r\n")),
            ("unclosed",Fixture("[component.unclosed\r\nbinary=bin/u.dll\r\nenabled=0\r\n")),
            ("root_relative",Fixture("[component.loose]\r\nbinary=WorldOverhaulLoader.dll\r\nenabled=1\r\n")),
            ("package_shared",Fixture("[component.shared_component]\r\nbinary=bin/shared.dll\r\nenabled=1\r\n")),
            ("traversal_in_bin",Fixture("[component.escaped]\r\nbinary=bin/../unrelated.dll\r\nenabled=1\r\n")),
        })
        {
            string directory = Variant(name,text);
            Reject(() => ThirdPartyDlls.Import(directory,settings,variantSource,stableIds),$"admission: {name}");
            Check(!File.Exists(Path.Combine(directory,"bin","variant_mod.dll")) && !Directory.EnumerateFiles(directory,"*.tmp",SearchOption.AllDirectories).Any(),$"Admission staged or copied a file for {name}");
            Check(ThirdPartyDlls.Read(directory,settings,stableIds).Warning != null,$"Invalid registry reported no warning for {name}");
            Reject(() => ThirdPartyDlls.SetEnabled(directory,settings,"easy_start",false,stableIds),$"mutation admission: {name}");
        }
        foreach (string folder in new[] {"bin","bin-exp"})
        {
            string directory = Variant("loader-in-" + folder,Fixture($"[component.loaderish]\r\nbinary={folder}/WorldOverhaulLoader.dll\r\nenabled=1\r\n"));
            var loaderAlias = ThirdPartyDlls.Read(directory,settings,stableIds).Entries.Single(e => e.Id == "loaderish");
            Check(loaderAlias.Enabled && loaderAlias.ManagementOwner != null && ThirdPartyDlls.CountEnabled(directory,stableIds) == 4,
                $"The unlisted ID using the Loader binary in {folder} was not visible, counted and protected");
            Reject(() => ThirdPartyDlls.Import(directory,settings,variantSource,stableIds),$"import with a Loader binary alias in {folder}");
            Reject(() => ThirdPartyDlls.SetEnabled(directory,settings,"easy_start",false,stableIds),$"mutation with a Loader binary alias in {folder}");
            Reject(() => ThirdPartyDlls.SetEnabled(directory,settings,"loaderish",false,stableIds),$"switching a Loader binary alias in {folder}");
            Check(!File.Exists(Path.Combine(directory,"bin","variant_mod.dll")),$"A Loader alias registry admitted a DLL in {folder}");
        }
        string packageOwned = Variant("package-owned",Fixture());
        Check(ThirdPartyDlls.Read(packageOwned,settings,stableIds).Entries.Single(e => e.Id == "shared").ManagementOwner != null,
            "An unlisted ID using a supplied binary was editable");
        string receipt = Configuration.Within(packageOwned,"state/gui_injector/experimental-packages.state");
        Directory.CreateDirectory(Path.GetDirectoryName(receipt)!);
        File.WriteAllText(receipt,Fixture("[component.variant_mod]\nbinary=bin/packaged_variant.dll\nenabled=0\n"));
        var formerlyPackaged = ThirdPartyDlls.Import(packageOwned,settings,variantSource,stableIds);
        Check(formerlyPackaged.Enabled && !ThirdPartyDlls.SetEnabled(packageOwned,settings,formerlyPackaged.Id,false,stableIds).Enabled,
            "An obsolete receipt blocked an explicitly imported mod");
        string tolerantText = Fixture() + "[mystery]\nfoo=bar\n";
        string tolerant = Variant("tolerant",tolerantText);
        Reject(() => ThirdPartyDlls.Import(tolerant,settings,Write(sources,"tolerant_mod.dll",ComponentImageFixture()),stableIds),"unknown component registry section");
        string upper = Variant("upper_enabled",Fixture("[component.upper_mod]\r\nbinary=bin/upper.dll\r\nloadOrder=3\r\nENABLED=0\r\n"));
        Directory.CreateDirectory(Path.Combine(upper,"bin"));
        File.Copy(valid,Path.Combine(upper,"bin","upper.dll"),true);
        Check(ThirdPartyDlls.SetEnabled(upper,settings,"upper_mod",true,stableIds).Enabled,"Uppercase ENABLED section could not be enabled");
        string upperText = File.ReadAllText(Path.Combine(upper,"wo_packages.ini"));
        Check(Section(upperText,"upper_mod") == "[component.upper_mod]\r\nbinary=bin/upper.dll\r\nloadOrder=3\r\nENABLED=1\r\n",
            "Uppercase ENABLED flag was duplicated or rewritten: " + Section(upperText,"upper_mod").Replace("\r\n","|"));
        Check(ThirdPartyDlls.RewriteEnabled("[component.x]\r\nbinary=bin/x.dll\r\nENABLED=0\r\n","x",true) == "[component.x]\r\nbinary=bin/x.dll\r\nENABLED=1\r\n",
            "Uppercase ENABLED flag was not rewritten in place");

        // 11. Toggles preserve every other byte, keep the BOM, and never
        // overwrite an external edit. The picker target helper refuses a stale
        // installation or configuration.
        string conflict = Path.Combine(work,"conflict"); Directory.CreateDirectory(conflict);
        string conflictConfiguration = Path.Combine(conflict,"wo_packages.ini");
        File.WriteAllText(conflictConfiguration,Fixture(),new UTF8Encoding(true));
        Directory.CreateDirectory(Path.Combine(conflict,"bin"));
        File.Copy(valid,Path.Combine(conflict,"bin","external.dll"),true);
        string toggleBase = File.ReadAllText(conflictConfiguration);
        Check(ThirdPartyDlls.SetEnabled(conflict,settings,"external",true,stableIds).Enabled,"Enabling a registered standalone component failed");
        string toggled = File.ReadAllText(conflictConfiguration);
        Check(toggled.Length == toggleBase.Length && SingleDifference(toggleBase,toggled) == ('0','1'),"Toggle changed unrelated configuration bytes");
        Check(File.ReadAllBytes(conflictConfiguration).Take(3).SequenceEqual(new byte[]{0xEF,0xBB,0xBF}),"Toggle dropped the UTF-8 BOM");
        Check(!ThirdPartyDlls.SetEnabled(conflict,settings,"external",false,stableIds).Enabled && File.ReadAllText(conflictConfiguration) == toggleBase,"Disabling did not restore the original bytes");
        Reject(() => ThirdPartyDlls.SetEnabled(conflict,externalFeed,"external",false,stableIds),"feed-managed mapping switched on a stale row");
        Reject(() => ThirdPartyDlls.SetEnabled(conflict,settings,"workshopmanager",false,stableIds),"reserved retired component switched");
        string stale = File.ReadAllText(conflictConfiguration);
        string rewritten = ThirdPartyDlls.RewriteEnabled(stale,"external",true);
        File.AppendAllText(conflictConfiguration,"# External edit\n");
        bool conflicted = false;
        try { ThirdPartyDlls.SaveConfiguration(conflictConfiguration,rewritten,stale,true); } catch (IOException) { conflicted = true; }
        Check(conflicted && File.ReadAllText(conflictConfiguration).EndsWith("# External edit\n"),"Optimistic save overwrote an external edit");
        var capturedConfig = InjectorConfiguration.LoadOrCreate(Path.Combine(work,"stable-target","WorldOverhaul"));
        var otherConfig = InjectorConfiguration.LoadOrCreate(Path.Combine(work,"other-target","WorldOverhaul"));
        Check(MainWindow.DllImportTargetStable(capturedConfig,"C:\\root",capturedConfig,"c:\\ROOT"),"Stable picker target not recognised");
        Check(!MainWindow.DllImportTargetStable(null,"C:\\root",capturedConfig,"C:\\root"),"A closed configuration was treated as stable");
        Check(!MainWindow.DllImportTargetStable(otherConfig,"C:\\root",capturedConfig,"C:\\root"),"A reloaded configuration was treated as stable");
        Check(!MainWindow.DllImportTargetStable(capturedConfig,"C:\\root",capturedConfig,"C:\\other"),"A different installation was treated as stable");

        // 12. The Settings toggle writes dll_allowed=1/0, keeps the UTF-8 BOM
        // and CRLF bytes, and is idempotent. A commented example stays a
        // comment and an external edit wins.
        string allowRoot = Path.Combine(work,"dll-support"); Directory.CreateDirectory(allowRoot);
        string allowIni = InjectorConfiguration.SettingsPath(allowRoot); Directory.CreateDirectory(Path.GetDirectoryName(allowIni)!);
        string allowFixture = "# Launcher settings\r\ninjector_guid=" + Guid.NewGuid().ToString("D") + "\r\nsteam_timeout_seconds=30\r\nlanguage=en\r\ndll_allowed=0\r\n";
        File.WriteAllText(allowIni,"\uFEFF" + allowFixture,new UTF8Encoding(false));
        byte[] allowBefore = File.ReadAllBytes(allowIni);
        var allow = InjectorConfiguration.LoadOrCreate(allowRoot);
        Check(!allow.Settings.DllAllowed,"Fixture unexpectedly enabled DLL support");
        allow.SaveDllAllowed(true);
        byte[] allowEnabled = File.ReadAllBytes(allowIni);
        Check(allowEnabled.Length == allowBefore.Length,"Enabling changed the configuration length");
        Check(allowEnabled[0] == 0xEF && allowEnabled[1] == 0xBB && allowEnabled[2] == 0xBF,"Enabling dropped the UTF-8 BOM");
        Check(new UTF8Encoding(false).GetString(allowEnabled,3,allowEnabled.Length - 3) == allowFixture.Replace("dll_allowed=0","dll_allowed=1"),"Enabling changed unrelated text, comments or line endings");
        Check(InjectorConfiguration.LoadOrCreate(allowRoot).Settings.DllAllowed,"A reloaded configuration lost the enabled flag");
        allow.SaveDllAllowed(true);
        Check(File.ReadAllBytes(allowIni).SequenceEqual(allowEnabled),"Enabling twice changed the file");
        InjectorConfiguration.LoadOrCreate(allowRoot).SaveDllAllowed(false);
        Check(File.ReadAllBytes(allowIni).SequenceEqual(allowBefore),"Disabling did not restore the original BOM and bytes");
        InjectorConfiguration.LoadOrCreate(allowRoot).SaveDllAllowed(false);
        Check(File.ReadAllBytes(allowIni).SequenceEqual(allowBefore),"Disabling an already disabled setting rewrote the file");

        // A commented example is left alone; enabling appends an active line.
        string commentRoot = Path.Combine(work,"dll-support-comment"); Directory.CreateDirectory(commentRoot);
        string commentIni = InjectorConfiguration.SettingsPath(commentRoot); Directory.CreateDirectory(Path.GetDirectoryName(commentIni)!);
        string commentFixture = "# dll_allowed=1 enables DLL support\ninjector_guid=" + Guid.NewGuid().ToString("D") + "\nlanguage=en\n";
        File.WriteAllText(commentIni,commentFixture,new UTF8Encoding(false));
        var commentConfig = InjectorConfiguration.LoadOrCreate(commentRoot);
        Check(!commentConfig.Settings.DllAllowed,"A commented DLL support setting was read as active");
        commentConfig.SaveDllAllowed(true);
        Check(File.ReadAllText(commentIni) == commentFixture + "dll_allowed=1\n","Enabling rewrote the commented example instead of appending");
        Check(!File.ReadAllBytes(commentIni).Take(3).SequenceEqual(new byte[]{0xEF,0xBB,0xBF}),"Enabling introduced a BOM into a BOM-free configuration");
        commentConfig.SaveDllAllowed(false);
        Check(File.ReadAllText(commentIni) == commentFixture + "dll_allowed=0\n","Disabling did not persist false or changed the commented example");

        // A generated default configuration already means "disabled": disabling
        // must not rewrite it and the shipped defaults must stay opt-out.
        string defaultRoot = Path.Combine(work,"dll-support-default"); Directory.CreateDirectory(defaultRoot);
        Check(!InjectorConfiguration.Parse(InjectorConfiguration.DefaultText).DllAllowed,"Shipped defaults enabled DLL support");
        var defaultConfig = InjectorConfiguration.LoadOrCreate(defaultRoot);
        Check(!defaultConfig.Settings.DllAllowed,"A generated configuration enabled DLL support");
        byte[] defaultBytes = File.ReadAllBytes(defaultConfig.FilePath);
        defaultConfig.SaveDllAllowed(false);
        Check(File.ReadAllBytes(defaultConfig.FilePath).SequenceEqual(defaultBytes),"Disabling support twice rewrote the generated file");

        // The optimistic conflict check still wins over an external edit.
        var allowStale = InjectorConfiguration.LoadOrCreate(allowRoot);
        string allowConflict = File.ReadAllText(allowIni);
        File.AppendAllText(allowIni,"# External edit\n");
        bool allowRejected = false;
        try { allowStale.SaveDllAllowed(true); } catch (IOException) { allowRejected = true; }
        Check(allowRejected && File.ReadAllText(allowIni) == allowConflict + "# External edit\n","The DLL support toggle overwrote an external edit");
        Check(!File.ReadAllText(allowIni).Contains("dll_allowed=1"),"A refused save still enabled DLL support");

        Console.WriteLine("PASS: DLL support key/value boolean, static PE/export/managed admission and file-name/component-ID rules.");
        Console.WriteLine("PASS: entry point must be file-backed executable-section code; header, data, truncated-range and section-crossing export names are refused.");
        Console.WriteLine("PASS: third-party rows and enabled counts follow branch catalogue IDs and registry flags, retain protected mappings as read-only, and report invalid registrations.");
        Console.WriteLine("PASS: explicit import stages and inspects the DLL, registers its component ID enabled in bin, shares the preparation lock and preserves protected registrations.");
        Console.WriteLine("PASS: enabling revalidates the installed DLL, missing DLLs stay visible and disableable, managed mappings cannot be switched, and toggles preserve unrelated bytes, the BOM and external edits.");
        Console.WriteLine("PASS: picker target helper refuses a stale installation or reloaded configuration.");
        Console.WriteLine("PASS: the settings toggle persists dll_allowed=1/0, preserves BOM/CRLF/comments, is idempotent and refuses an external edit.");
    }

    // Explicit evidence run: inspects real installed binaries. This is not part
    // of the production self-test, so launcher validation never depends on a
    // particular installation being present.
    internal static int RunEvidence(string[] args)
    {
        try
        {
            string root = Program.Argument(args,"--game-root") ?? Configuration.DiscoverGameRoot();
            string runtime = Path.Combine(root,"WorldOverhaul");
            int inspected = 0;
            foreach (var component in ExperimentalPackages.Parse(ExperimentalPackages.ReadText(runtime)))
            {
                string candidate = component.Binary;
                string path = Configuration.Within(runtime,candidate);
                if (!File.Exists(path)) { Console.WriteLine("SKIP: not installed: " + candidate); continue; }
                var inspection = DllInspector.InspectComponent(path);
                Check(inspection.Valid,$"Installed standalone component rejected: {candidate} ({inspection.Status})");
                Console.WriteLine($"PASS: installed standalone component accepted: {candidate} ({inspection.Status}; shutdown={(inspection.HasShutdown ? "present" : "absent")}).");
                inspected++;
            }
            string loader = Path.Combine(runtime,"WorldOverhaulLoader.dll");
            if (File.Exists(loader))
            {
                var inspection = DllInspector.InspectComponent(loader);
                Check(!inspection.Valid && inspection.Status.Contains("Missing required export"),"Loader DLL was not refused for the component export: " + inspection.Status);
                Console.WriteLine("PASS: Loader DLL refused for the missing component export.");
                inspected++;
            }
            Console.WriteLine($"PASS: real-binary inspection evidence ({inspected} file(s)); static inspection only, nothing was loaded or executed.");
            return inspected > 0 ? 0 : 1;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }

    internal static void RunUi(string outputDirectory)
    {
        string root = Path.Combine(AppContext.BaseDirectory,"test-work","dll-mods-ui-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        string runtime = Path.Combine(root,"WorldOverhaul");
        Directory.CreateDirectory(Path.Combine(runtime,"bin"));
        var config = InjectorConfiguration.LoadOrCreate(runtime);
        config.SaveUiMode(LauncherMode.ContentEditor);
        string registryPath = Path.Combine(runtime,"wo_packages.ini");
        File.WriteAllText(registryPath,Fixture(
            "[component.broken_mod]\r\nbinary=bin/broken.dll\r\nloadOrder=20\r\nenabled=1\r\n" +
            "[component.manual_alias]\r\nbinary=bin/wo_diagnostics.dll\r\nenabled=1\r\n"),new UTF8Encoding(true));
        byte[] originalRegistry = File.ReadAllBytes(registryPath);
        File.Copy(Write(Path.Combine(root,"fixtures"),"ok.dll",ComponentImageFixture()),Path.Combine(runtime,"bin","other.dll"),true);
        Write(Path.Combine(runtime,"bin"),"loose.dll",ComponentImageFixture());
        File.WriteAllBytes(Path.Combine(runtime,"bin","broken.dll"),[0x4D,0x5A,0x01]);
        string navigation = Path.Combine(runtime,"navigation.ini");
        var window = new MainWindow(root,launcherOnly:true);
        window.Show();
        try
        {
            string Page() => typeof(MainWindow).GetField("currentPage",System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(window) as string ?? "";
            Button CheckButton(string state)
            {
                var button = window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "Navigation_dll_mods");
                var group = window.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "NavigationGroup_components");
                Check(group.GetVisualDescendants().OfType<Button>().Last() == button && button.IsEffectivelyVisible && button.IsEnabled,
                    "Third-party DLLs must be the last usable button in Components.");
                var labels = button.GetVisualDescendants().OfType<TextBlock>().ToArray();
                Check(labels.Any(label => label.Text == "Third-party DLLs") &&
                    labels.Single(label => label.Name == "NavigationStatus_dll_mods").Text == state,
                    $"Expected Third-party DLLs sidebar state '{state}', saw '{string.Join(" | ",labels.Select(label => label.Text))}'.");
                return button;
            }
            void Browse(string state)
            {
                CheckButton(state).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Dispatcher.UIThread.RunJobs();
                Check(Page() == ThirdPartyDlls.PageId,"Third-party DLLs did not open.");
            }
            ToggleSwitch[] Rows() => window.GetVisualDescendants().OfType<ToggleSwitch>().ToArray();
            void CheckRows(params string[] files)
            {
                var actual = Rows().Select(t => AutomationProperties.GetName(t)).Order(StringComparer.Ordinal).ToArray();
                Check(actual.SequenceEqual(files.Select(file => "Enable " + file).Order(StringComparer.Ordinal)),
                    "Unexpected third-party DLL rows: " + string.Join(", ",actual));
            }
            void ReceiveCatalogue(params string[] stableIds)
            {
                var feed = ComponentConfigMenuUiTests.CatalogueFeed(stableIds,["workshopmanager","easy_start","third_party_a"]);
                typeof(MainWindow).GetMethod("UpdateSidebarCatalogue",System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
                    .Invoke(window,[feed]);
                Dispatcher.UIThread.RunJobs();
            }
            void Reload()
            {
                window.Navigate("diagnostics"); Dispatcher.UIThread.RunJobs();
                window.GetVisualDescendants().OfType<Button>().Single(b => b.Content?.ToString() == "Reload launcher configuration")
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Dispatcher.UIThread.RunJobs();
            }

            File.WriteAllText(navigation,"# Navigation\n$PAGE home|root|Home|\n$PAGE dll_mods|root|DLL mods|\n$PAGE workshop|root|Workshop|\n$PAGE settings|root|Settings|\n$PAGE diagnostics|root|Diagnostics|\n");
            Reload();
            Browse("Catalogue unavailable");
            CheckRows();
            ReceiveCatalogue("workshopmanager");
            CheckButton("4 enabled");
            string[] stableFiles = ["shared.dll","easy_start.dll","external.dll","other.dll","high.dll","broken.dll","wo_diagnostics.dll"];
            CheckRows(stableFiles);
            Check(Rows().All(toggle => !toggle.IsEnabled),"A DLL toggle was enabled with third-party changes disabled.");
            Check(!window.GetVisualDescendants().OfType<Button>().Any(b => AutomationProperties.GetName(b) == "Add DLL" && b.IsEnabled),
                "The Add DLL action was enabled with third-party changes disabled.");
            Check(File.ReadAllBytes(registryPath).SequenceEqual(originalRegistry),"Browsing changed the Loader registry.");

            File.WriteAllText(config.FilePath,File.ReadAllText(config.FilePath).Replace("dll_allowed=0","dll_allowed=1"));
            File.WriteAllText(navigation,"# Navigation\n$PAGE home|root|Home|\n$PAGE workshop|root|Workshop|\n$PAGE settings|root|Settings|\n$PAGE diagnostics|root|Diagnostics|\n");
            Reload();
            Browse("4 enabled");
            CheckRows(stableFiles);
            Check(window.GetVisualDescendants().OfType<Button>().Single(b => AutomationProperties.GetName(b) == "Add DLL").IsEnabled,
                "The Add DLL action was unavailable after enabling third-party changes.");
            var toggles = Rows();
            Check(toggles.All(t => t.IsEnabled == (AutomationProperties.GetName(t) is "Enable broken.dll" or "Enable other.dll" or "Enable easy_start.dll")),
                "Unexpected switch availability: " + string.Join(",",toggles.Select(t => AutomationProperties.GetName(t) + "=" + t.IsEnabled)));
            Check(toggles.Single(t => AutomationProperties.GetName(t) == "Enable broken.dll").IsChecked == true,"Broken DLL was not shown enabled");
            Check(window.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text?.Contains("Not a PE file") == true),"Static inspection failure was not shown");
            Check(window.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text?.Contains("Missing file") == true),"Missing DLL was not shown");
            using (var image = new RenderTargetBitmap(new PixelSize(1200,900),new Vector(96,96)))
            {
                image.Render(window);
                Directory.CreateDirectory(outputDirectory);
                image.Save(Path.Combine(outputDirectory,"dll-mods.png"));
            }
            toggles.Single(t => AutomationProperties.GetName(t) == "Enable broken.dll").IsChecked = false; Dispatcher.UIThread.RunJobs();
            Check(File.ReadAllText(Path.Combine(runtime,"wo_packages.ini")).Contains("[component.broken_mod]\r\nbinary=bin/broken.dll\r\nloadOrder=20\r\nenabled=0"),
                "Disabling a broken DLL did not persist");
            Check(Rows().Single(t => AutomationProperties.GetName(t) == "Enable broken.dll").IsChecked == false,"Toggle did not reflect the saved state");
            CheckButton("3 enabled");
            Check(!SessionLog.Current!.Text.Contains("Action failed"),"DLL mods page construction failed");

            ReceiveCatalogue("workshopmanager","third_party_a");
            CheckButton("2 enabled");
            CheckRows("shared.dll","easy_start.dll","external.dll","high.dll","broken.dll","wo_diagnostics.dll");
            File.WriteAllText(config.FilePath,File.ReadAllText(config.FilePath).Replace("release_branch=stable","release_branch=beta"));
            Reload();
            Browse("1 enabled");
            CheckRows("shared.dll","external.dll","high.dll","broken.dll","wo_diagnostics.dll");

            // The Settings checkbox writes the dll_allowed boolean,
            // refreshes the sidebar entry immediately and reverts while
            // preparation or a DLL change is in progress.
            window.Navigate("settings"); Dispatcher.UIThread.RunJobs();
            Check(File.ReadAllLines(config.FilePath).Any(l => l.Trim() == "dll_allowed=1"),"Fixture did not contain dll_allowed=1");
            Check(!File.ReadAllBytes(config.FilePath).Take(3).SequenceEqual(new byte[]{0xEF,0xBB,0xBF}),"Fixture unexpectedly carried a BOM");
            var support = window.GetVisualDescendants().OfType<CheckBox>().Single(c => AutomationProperties.GetName(c) == "Enable third-party DLL support");
            Check(support.IsChecked == true,"The DLL support checkbox did not reflect the enabled flag");
            SetBusy(window,true);
            support.IsChecked = false; Dispatcher.UIThread.RunJobs();
            Check(support.IsChecked == true,"The DLL support checkbox did not revert while busy");
            Check(File.ReadAllLines(config.FilePath).Any(l => l.Trim() == "dll_allowed=1"),"A busy injector still disabled DLL support");
            Check(SessionLog.Current!.Text.Contains("Wait for the current operation before changing DLL support"),"The busy refusal was not logged for DLL support");
            SetBusy(window,false);
            support.IsChecked = false; Dispatcher.UIThread.RunJobs();
            Check(File.ReadAllLines(config.FilePath).Any(l => l.Trim() == "dll_allowed=0"),"Disabling support did not persist dll_allowed=0");
            CheckButton("1 enabled");
            support.IsChecked = true; Dispatcher.UIThread.RunJobs();
            Check(File.ReadAllLines(config.FilePath).Count(l => l.Trim() == "dll_allowed=1") == 1 && !File.ReadAllLines(config.FilePath).Any(l => l.Trim() == "dll_allowed=0"),"Enabling support did not leave exactly one enabled key");
            Check(!File.ReadAllBytes(config.FilePath).Take(3).SequenceEqual(new byte[]{0xEF,0xBB,0xBF}),"The settings toggle introduced a BOM into a BOM-free configuration");
            CheckButton("1 enabled");
            Check(!SessionLog.Current!.Text.Contains("Action failed"),"The settings page construction failed");

            using (var locked = new FileStream(registryPath,FileMode.Open,FileAccess.Read,FileShare.None))
            {
                Reload();
                CheckButton("Registry unavailable");
            }
            File.WriteAllText(registryPath,ThirdPartyDlls.RewriteEnabled(File.ReadAllText(registryPath),"manual_alias",false),new UTF8Encoding(true));
            Reload();
            Browse("0 enabled");
            CheckRows("shared.dll","external.dll","high.dll","broken.dll","wo_diagnostics.dll");

            // A pending DLL change blocks an installation switch, and the
            // launcher keeps the selected installation. The refusal is a handled
            // error, so it is logged like the existing busy/monitoring guards.
            SetPendingDllOperation(window);
            window.Navigate("settings"); Dispatcher.UIThread.RunJobs();
            var installation = window.GetVisualDescendants().OfType<TextBox>().First(t => t.Text == root);
            installation.Text = Path.Combine(root,"elsewhere");
            window.GetVisualDescendants().OfType<Button>().Single(b => b.Content?.ToString() == "Use this installation")
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            Check(SessionLog.Current!.Text.Contains("Finish the DLL change before changing installation"),"Installation switch was allowed while a DLL change was pending");
            Check(typeof(MainWindow).GetField("gameRoot",System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(window) as string == root,
                "A pending DLL change allowed the installation to switch");
            var pendingSupport = window.GetVisualDescendants().OfType<CheckBox>().Single(c => AutomationProperties.GetName(c) == "Enable third-party DLL support");
            Check(pendingSupport.IsChecked == true,"The DLL support checkbox did not reflect the saved flag");
            pendingSupport.IsChecked = false; Dispatcher.UIThread.RunJobs();
            Check(pendingSupport.IsChecked == true,"The DLL support checkbox did not revert while a DLL change was pending");
            Check(File.ReadAllLines(config.FilePath).Any(l => l.Trim() == "dll_allowed=1"),"A pending DLL change did not block the DLL support toggle");
            Check(SessionLog.Current!.Text.Contains("Finish the DLL change before changing DLL support"),"The pending-DLL-change refusal was not logged for DLL support");
            Console.WriteLine("PASS: Third-party DLLs sidebar placement, enabled counts, read-only browsing, live catalogue updates, branch membership, edit guards and headless render (dll-mods.png).");
        }
        finally { window.Close(); }
    }

    private static void SetPendingDllOperation(MainWindow window)
        => typeof(MainWindow).GetField("dllModOperation",System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.SetValue(window,1);

    private static void SetBusy(MainWindow window,bool value)
        => typeof(MainWindow).GetField("busy",System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.SetValue(window,value);

    private static string Section(string text,string id)
    {
        int start = text.IndexOf("[component." + id + "]",StringComparison.OrdinalIgnoreCase);
        if (start < 0) return "";
        int next = text.IndexOf("\n[",start,StringComparison.Ordinal);
        return next < 0 ? text[start..] : text[start..(next + 1)];
    }

    private static string Write(string directory,string name,byte[] bytes)
    {
        Directory.CreateDirectory(directory);
        string path = Path.Combine(directory,name);
        File.WriteAllBytes(path,bytes);
        return path;
    }

    // Junctions usually need no elevation, which makes the redirected-directory
    // guard testable offline. Callers skip when the link cannot be created.
    private static bool TryJunction(string link,string target)
    {
        try
        {
            if (Directory.Exists(link) || File.Exists(link)) return false;
            var start = new System.Diagnostics.ProcessStartInfo("cmd.exe",$"/c mklink /J \"{link}\" \"{target}\"") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            using var process = System.Diagnostics.Process.Start(start);
            if (process == null) return false;
            process.StandardOutput.ReadToEnd(); process.StandardError.ReadToEnd();
            if (!process.WaitForExit(20000)) { process.Kill(true); return false; }
            return process.ExitCode == 0 && Directory.Exists(link) && (new DirectoryInfo(link).Attributes & FileAttributes.ReparsePoint) != 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return false;
        }
    }

    internal enum ExportPlacement { Text, Data, Headers }

    private static void CheckStaticDescriptors(string fixtures)
    {
        const int descriptor = 0x300, entry = 0x400;
        DllInspection Read(byte[] image) => DllInspector.InspectComponent(Write(fixtures, "version-fixture.dll", image));

        Check(Read(DescriptorImageFixture("easy_start", 7, 12, 34)) is { ComponentId: "easy_start", Version: "7.12.34" },
            "Direct component descriptor identity and version were not read.");
        Check(Read(DescriptorImageFixture("core", 12, 0, 567, jump: true)) is { ComponentId: "core", Version: "12.0.567" },
            "Jumped component descriptor identity and version were not read.");
        var shortDescriptor = DescriptorImageFixture("fixture", 7, 12, 34);
        Write32(shortDescriptor, descriptor + 4, 16);
        Check(Read(shortDescriptor) is { Version: null, ComponentId: null }, "Short descriptor supplied metadata.");
        var unknownAbi = DescriptorImageFixture("fixture", 7, 12, 34);
        Write32(unknownAbi, descriptor, 99);
        Check(Read(unknownAbi) is { Version: null, ComponentId: null }, "Unknown descriptor ABI supplied metadata.");
        var badId = DescriptorImageFixture("fixture", 7, 12, 34);
        BinaryPrimitives.WriteUInt64LittleEndian(badId.AsSpan(descriptor + 8, 8), ulong.MaxValue);
        Check(Read(badId) is { Version: null, ComponentId: null }, "Out-of-image component ID supplied metadata.");
        Check(Read(DescriptorImageFixture("invalid.id")) is { ComponentId: null }, "Invalid registry section ID was discovered.");
        Check(Read(PeImage(new() { Export = "LibraryFunction" })) is { Valid: false, ComponentId: null },
            "A native dependency without Describe was admitted as a component.");
        var dynamicGetter = DescriptorImageFixture("fixture", 7, 12, 34);
        dynamicGetter[entry] = 0xC3;
        var unrecognized = Read(dynamicGetter);
        Check(unrecognized is { Valid: true, Version: null, ComponentId: null }, "An unknown getter should remain an admitted export with unknown metadata.");
    }

    internal static byte[] DescriptorImageFixture(string componentId, int major = 0, int minor = 1, int patch = 0, bool jump = false)
    {
        var image = ComponentImageFixture();
        const ulong imageBase = 0x180000000;
        const int rdata = 0x200, rdataRva = 0x1000, textRva = 0x2000;
        const int descriptor = 0x300, entry = 0x400, id = 0x2A0, compatibleGames = 0x2F8, compatibleGame = 0x378;
        byte[] idBytes = Encoding.Unicode.GetBytes(componentId + "\0");
        if (idBytes.Length > compatibleGames - id) throw new ArgumentOutOfRangeException(nameof(componentId));
        void Pointer(int offset, ulong value) => BinaryPrimitives.WriteUInt64LittleEndian(image.AsSpan(offset, 8), value);
        ulong DataAddress(int offset) => imageBase + (uint)(rdataRva + offset - rdata);
        Pointer(0x58 + 24, imageBase); // ImageBase in the PE32+ optional header.
        Write32(image, descriptor, 2);
        Write32(image, descriptor + 4, 104);
        Pointer(descriptor + 8, DataAddress(id));
        Write32(image, descriptor + 16, major);
        Write32(image, descriptor + 20, minor);
        Write32(image, descriptor + 24, patch);
        Write32(image, descriptor + 28, 1);
        Pointer(descriptor + 48, imageBase + textRva + 0x60);
        image[entry + 0x60] = 0xC3;
        Pointer(descriptor + 88, DataAddress(compatibleGames));
        Pointer(compatibleGames, DataAddress(compatibleGame));
        Write32(image, descriptor + 96, 1);
        idBytes.CopyTo(image, id);
        Encoding.Unicode.GetBytes(new string('a', 64) + "\0").CopyTo(image, compatibleGame);

        int getter = entry;
        if (jump)
        {
            getter += 0x20;
            image[entry] = 0xE9;
            Write32(image, entry + 1, getter - entry - 5);
        }
        byte[] returnDescriptor = [0x48, 0x8D, 0x05, 0, 0, 0, 0, 0xC3];
        returnDescriptor.CopyTo(image, getter);
        Write32(image, getter + 3, rdataRva + descriptor - rdata - (textRva + getter - entry + 7));
        return image;
    }

    internal sealed record PeOptions
    {
        internal string Export { get; init; } = DllInspector.InitializeExport;
        internal ushort Machine { get; init; } = 0x8664;
        internal bool Dll { get; init; } = true;
        internal bool Pe32 { get; init; }
        internal bool Managed { get; init; }
        internal bool Forwarder { get; init; }
        internal bool CorruptRva { get; init; }
        internal bool Shutdown { get; init; }
        internal int? Truncate { get; init; }
        internal ExportPlacement ExportPointer { get; init; } = ExportPlacement.Text;
        internal bool ExportDirectoryInHeaders { get; init; }
        internal bool TruncatedSection { get; init; }
        internal bool UnterminatedName { get; init; }
    }

    // Minimal but structurally honest PE32+ image: one read-only .rdata section
    // carrying the export directory and one executable .text section holding the
    // exported code bytes. It lets the tests exercise the static inspector
    // without compiling a native DLL.
    internal static byte[] ComponentImageFixture() => PeImage(new() { Export = "WorldOverhaulComponentDescribe" });

    private static byte[] PeImage(PeOptions options)
    {
        const int Headers = 0x200, RdataRva = 0x1000, RdataRaw = 0x200, TextRva = 0x2000, TextRaw = 0x400, SectionRaw = 0x200;
        int optionalSize = options.Pe32 ? 0xE0 : 0xF0;
        int directoryOffset = options.Pe32 ? 96 : 112;
        byte[] image = new byte[Headers + SectionRaw * 2];
        image[0] = 0x4D; image[1] = 0x5A;
        Write32(image,0x3C,0x40);
        Write32(image,0x40,0x00004550);
        int file = 0x44;
        Write16(image,file,options.Machine);
        Write16(image,file + 2,2);
        Write16(image,file + 16,(ushort)optionalSize);
        Write16(image,file + 18,(ushort)(options.Dll ? 0x2022 : 0x0022));
        int optional = file + 20;
        Write16(image,optional,options.Pe32 ? (ushort)0x010B : (ushort)0x020B);
        Write32(image,optional + 32,0x1000);
        Write32(image,optional + 36,0x200);
        Write32(image,optional + 56,0x3000);
        Write32(image,optional + 60,Headers);
        Write32(image,optional + directoryOffset - 4,16);
        int sections = optional + optionalSize;
        WriteName(image,sections,".rdata");
        Write32(image,sections + 8,SectionRaw);
        Write32(image,sections + 12,RdataRva);
        Write32(image,sections + 16,SectionRaw);
        Write32(image,sections + 20,RdataRaw);
        Write32(image,sections + 36,0x40000040);
        WriteName(image,sections + 40,".text");
        Write32(image,sections + 48,SectionRaw);
        Write32(image,sections + 52,TextRva);
        Write32(image,sections + 56,options.TruncatedSection ? 0x400 : SectionRaw);
        Write32(image,sections + 60,TextRaw);
        Write32(image,sections + 76,0x60000020);

        const int ExportRva = RdataRva, ExportSize = 0x100;
        int directory = RdataRaw, functionTable = directory + 0x50, nameTable = directory + 0x58, ordinalTable = directory + 0x60;
        int dllName = directory + 0x30, firstName = directory + 0x70;
        Write32(image,optional + directoryOffset,options.ExportDirectoryInHeaders ? 0x1F0 : ExportRva);
        Write32(image,optional + directoryOffset + 4,options.ExportDirectoryInHeaders ? 0x40 : ExportSize);
        Write32(image,directory + 0x0C,RdataRva + (dllName - RdataRaw));
        Write32(image,directory + 0x10,1);
        Write32(image,directory + 0x14,options.Shutdown ? 2 : 1);
        Write32(image,directory + 0x18,options.Shutdown ? 2 : 1);
        Write32(image,directory + 0x1C,RdataRva + (functionTable - RdataRaw));
        Write32(image,directory + 0x20,RdataRva + (nameTable - RdataRaw));
        Write32(image,directory + 0x24,RdataRva + (ordinalTable - RdataRaw));
        WriteString(image,dllName,"fixture.dll");
        int requiredAddress = options.CorruptRva ? unchecked((int)0x90000000)
            : options.Forwarder ? ExportRva + 8
            : options.ExportPointer switch { ExportPlacement.Data => RdataRva + 0x180, ExportPlacement.Headers => 0x100, _ => TextRva };
        Write32(image,functionTable,requiredAddress);
        int nameOffset = options.UnterminatedName ? RdataRaw + SectionRaw - 6 : firstName;
        Write32(image,nameTable,RdataRva + (nameOffset - RdataRaw));
        Write16(image,ordinalTable,0);
        int next = WriteString(image,nameOffset,options.Export);
        if (options.Shutdown)
        {
            Write32(image,functionTable + 4,TextRva + 1);
            Write32(image,nameTable + 4,RdataRva + (next - RdataRaw));
            Write16(image,ordinalTable + 2,1);
            WriteString(image,next,DllInspector.ShutdownExport);
        }
        if (options.Forwarder) WriteString(image,RdataRaw + 8,"OTHERDLL.SomeExport");
        if (options.Managed)
        {
            int clr = directory + 0x80;
            Write32(image,optional + directoryOffset + 14 * 8,RdataRva + (clr - RdataRaw));
            Write32(image,optional + directoryOffset + 14 * 8 + 4,72);
            Write32(image,clr,72);
            Write32(image,clr + 16,0x1);
        }
        image[TextRaw] = 0xC3;
        image[TextRaw + 1] = 0xC3;
        int length = options.Truncate is { } truncate ? Math.Min(truncate,image.Length) : image.Length;
        return image[..length];
    }

    private static void Write16(byte[] image,int offset,ushort value) => BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(offset,2),value);
    private static void Write32(byte[] image,int offset,int value) => BinaryPrimitives.WriteUInt32LittleEndian(image.AsSpan(offset,4),(uint)value);
    private static void WriteName(byte[] image,int offset,string name)
    {
        for (int index = 0; index < name.Length; index++) image[offset + index] = (byte)name[index];
    }
    private static int WriteString(byte[] image,int offset,string value)
    {
        WriteName(image,offset,value);
        image[offset + value.Length] = 0;
        return offset + value.Length + 1;
    }
}
