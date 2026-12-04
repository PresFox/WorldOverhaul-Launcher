# Launcher integration points (map for phase 6)

Source: read-only exploration on 2026-09-22 of `WorldOverhaul\src\GuiInjector` (C#/.NET 8/Avalonia
11.3.21), `WorldOverhaul\release\guiinjector`, `WorldOverhaul\navigation.ini`, the launcher's
`build.ps1`, `installer\build-installer.ps1`, `AGENTS.md`, `status.md`. `<WO>` = the
`WorldOverhaul` folder under the game root. Line numbers as of that date.

## 0. Nothing to collide with
The only "Building editor" string in the launcher is `WorkshopCatalogue.cs:23`
(`new("editor", "Building editor element", "WORKSHOP_ITEMTYPE_BUILDINGEDITOR_ELEMENT")`, a Steam
category; do not reuse the id `editor` for the page). `NmfDimensions.cs` (63 lines) is a separate
minimal NMF bounding-box reader for bridge scaling; leave it alone. No ProjectReference exists yet.

## 1. Menu and navigation
- `Configuration.DefaultMenu` `Configuration.cs:10-16`: home, infrastructure, 9 `infra_*` children,
  workshop, settings, bugreport, diagnostics = 15 entries. Records `Configuration.cs:5-6`:
  `MenuEntry(string Id, string Parent, string Label, string ConfigFolder = "", ComponentBinding? Component = null)`.
- `Configuration.ReadMenu(text)` `:56-106`: `$PAGE id|parent|label|configuration folder` (:74-81);
  id chars `[A-Za-z0-9_]` only (:76) so `building_editor` is legal, `building-editor` is not;
  duplicates rejected (:78); required pages home, workshop, settings, diagnostics (:103-104;
  bugreport is not required, hence the insert-when-missing idiom).
- `Configuration.DefaultMenuText` `:107`; `SaveAtomic(path, contents, expected?)` `:42-54` (UTF-8
  without BOM); `Within(root, relative)` `:26-40`.
- `InjectorConfiguration.FileInRuntimeRoot(runtimeRoot, filename)` `:94-109` accepts only
  injector.ini and navigation.ini.
- Two navigation.ini copies: `<WO>\release\guiinjector\navigation.ini` (17 lines, all pages
  explicit incl. the 9 infra families) and the dev runtime `<WO>\navigation.ini` (7 lines: home,
  workshop, settings, bugreport, diagnostics). Release staging copies only the release copy
  (`build.ps1:15-16`, `:50-52`); AGENTS.md:209, :217-219.
- Insert-when-missing idiom, `MainWindow.LoadMenu` `MainWindow.cs:137-147` (clone lines 143-146):
      if (!menu.Any(x => x.Id == "bugreport")) {
          int index = menu.FindIndex(x => x.Id == "diagnostics");
          menu.Insert(index < 0 ? menu.Count : index, new("bugreport","root","Bug report"));
      }
  Called from the ctor (:55 `log.Run("navigation.load", LoadMenu)`), from Settings() (:306) and
  ConfigurationFiles (:250). Subtree variant `InfrastructurePage.EnsureInfrastructureMenu`
  `InfrastructurePage.cs:31-41` (inserts before `workshop`).
- `MainWindow.Navigate(id)` `MainWindow.cs:174-203` (internal): dirty guard (:176), unknown id ->
  home (:178), `leaveEditor?.Invoke(); EditorFooter(false);` (:179), page reset (:180), breadcrumb +
  heading (:182-183), the `Guard(() => { switch (id) { ... } })` block (:184-202) with cases home,
  workshop, infrastructure, settings, bugreport, diagnostics and a default for `infra_*` and
  child lists.
- A page = `private void <Name>()` on `public sealed partial class MainWindow` in its own file,
  appending to the `page` StackPanel. Builders `MainWindow.cs:93-96`: `Text(value, muted)`,
  `Panel(child)`, `ActionButton(label, action)`, `AsyncButton(label, asyncAction)`; `Guard(Action)`
  :132-136; `SetStatus(string)` :98. Smallest page file: `BranchSettingsPage.cs:1-25`; page with
  helper class: `EditorBuildingsSetting.cs:1-78`; page with state + async: `BugReportPage.cs:9-15,
  17-94, 96-130` (redraw idiom `if (currentPage == "bugreport") Navigate("bugreport");`).
- Sidebar `BuildNavigation()` `MainWindow.cs:148-172` renders every menu entry (nav buttons
  Classes "nav", Padding 10,9, FontSize 14/13); `MarkSelection()` :173. Shell :57-69 (columns
  "200,*"), footer row 100 (:70), page MaxWidth 944 (:22), Text MaxWidth 904 (:93).
- `$IS_DEV`: parsed `InjectorConfiguration.cs:196-199`, `InjectorSettings.IsDev` :11, active in the
  dev `<WO>\injector.ini:1`; consumers BranchSettingsPage.cs:12, ReleaseUpdatePage.cs:19,
  WorkshopRulesSync.cs:66-85; AGENTS.md:420-424. The Building editor page is for everyone (user
  decision): no gating.

## 2. App bootstrap
- `Program.cs` (101 lines): `Main` :12-76 switch table: --branch-test :15, --self-test :16
  (`SelfTests.Run()`), --test-definition-exports :17, --test-definition-live-saves :18,
  --road-layout-ui-test :19, --validate-road-layouts :20, --sync-* :21-41, --steam-* :42-62,
  --ui-smoke-test :63 (`SelfTests.RunUi(args)`), else `BuildApp().StartWithClassicDesktopLifetime`
  :64-75. `Argument(args, key)` :78-82. `BuildApp()` :83 =
  `AppBuilder.Configure<InjectorApp>().UsePlatformDetect().LogToTrace()`. `InjectorApp` :87-105:
  `Initialize` sets `RequestedThemeVariant = Light`, `Styles.Add(new FluentTheme())`,
  `AvaloniaXamlLoader.Load(this)`; `OnFrameworkInitializationCompleted` :95-104 creates
  `new MainWindow(Program.Argument(desktop.Args ?? [], "--game-root"))` (:99) and wires
  `Dispatcher.UIThread.UnhandledException` (:100-101). Game root discovery
  `Configuration.DiscoverGameRoot()` `Configuration.cs:18-24`.
- `SelfTests.cs` (141 lines): `Run()` :20-65 (fixture root :22; :26 asserts
  `menu.Count == 15 && menu.Count(x => x.Parent == "infrastructure") == 9 ...` "Default hierarchy";
  suites registered :42-60 as flat calls `XTests.Run(root)`, async ones with
  `.GetAwaiter().GetResult()`; summary :61; exit 0 / 1 with the exception on stderr :64).
  `RunUi(args)` :67-140: `--game-root` required :69, `--output` default :70, suppress flags :74-75,
  bootstrap :76 `Program.BuildApp().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).SetupWithoutStarting();`,
  window :77, page loop :78-95 over `new[] { "home", "workshop", "settings", "bugreport", "diagnostics" }`
  (fixed 1200x900, `CreamContentArea` 1000x900 at (200,0), no "Action failed" in the log, text
  overflow check, per-page screenshots for workshop/settings/bugreport :90), ui-smoke.png :102-103,
  RunUi suites :104-115, final line :137 "PASS: five native UI pages at fixed 1200x900 ...".
  Suites use a file-local `private static void Check(bool, string)` that throws and end with
  `Console.WriteLine("PASS: ...")` (`InstalledDllVersionTests.cs:1-55`).
- `SessionLog.cs` (151 lines): `Current` :10, `FilePath` :34 = `Within(runtimeRoot, "logs/gui_injector.log")`
  (:40), `Write(string)` :54-81, `WriteException(stage, ex)` :82-83, `RunAsync`/`Run` :85-102,
  prefixes HANDLED / ERROR / FIRST_CHANCE / FATAL / WARNING; MainWindow field `log` :20, created
  :45, re-created :302, disposed :81.

## 3. Windows
- Window subclasses (all modal via ShowDialog): MainWindow (:15, ctor :42, `Width = 1200; Height = 900;
  CanResize = false; CenterScreen` :54), RoadIconDialog (`RoadIconDialog.cs:8-27`, 600x205, the
  cleanest template), MatchingBridgeDialog (`:8-54`, resizable 610x600, close guard :17
  `Closing += (_, e) => { if (working) e.Cancel = true; }`, bitmap disposal :16), NewBridgeDialog,
  RoadLaneDialog. Call site `InfrastructureEditorPage.cs:56`
  `await new RoadIconDialog().ShowDialog<RoadIconChoice>(this)`.
- No modeless secondary window exists yet; the Building editor window is the first. Activate
  idiom `GameSessionPage.cs:59-61`: `if (WindowState == Minimized) WindowState = Normal; Activate();`.
- `MainWindow.Closing` :80 (cancels while saving, asks `ConfirmDefinitionLeave(Close)` when
  `definitionDirty?.Invoke()`, cancels while busy); `Closed` :81 (leaveDefinitionEditor, lifetime
  cancel, dispose previews/icons/logo/log). Precedent fields `InfrastructureEditorPage.cs:11-14`
  (`savingDefinition`, `definitionDirty`); unsaved-changes guard :19-29; footer collapse :16-18 +
  `MainWindow.cs:77`, `:179`.
- DPI: no manifest DPI declaration (`app.manifest` 6 lines); render DPI in tests `new Vector(96, 96)`.
- Theme: `Program.cs:91-92` Light + FluentTheme; `InjectorApp.axaml:3` global Window style
  `FontFamily="Segoe UI" FontSize="14" Background="#EFE8D8" Foreground="#302D26"` applies to every
  Window in the process, so the hosted EditorWindow changes look; class styles :4-12 (Button
  CornerRadius 2 Padding 12,9; Button.nav; Button.play #9C352A 21pt; TextBlock.muted #706855 12pt;
  TextBlock.heading 26pt; Border.panel #F8F3E8 / #CEC4AD); accents #9C352A, #43483C/#454C3C,
  #FFF4D8, #F0E9D8. Icon `AssetLoader.Open(new Uri("avares://WorldOverhaul.Injector/world-overhaul-icon.ico"))` :52-53.
- AGENTS.md:431-433 "Definition editing is an inline launcher page, not a modal window" is scoped
  to infrastructure definition editing; the Building editor's separate resizable window (1500x950
  min 1100x700 vs the immovable 1200x900 shell) is a deliberate, user-approved departure that the
  brief and status entry must state.

## 4. Steam inventory hand-over
- Field `MainWindow.cs:34` `private SteamResult? inventory;`; written at :56 (ctor, ReadCache,
  may be null), :302 (installation change -> null), `WorkshopPage.cs:63` (RefreshWorkshop),
  `WorkshopRulesSync.cs:53`, `:81`.
- Types `SteamInventory.cs:9-13`; installed rule `WorkshopCatalogue.cs:33`.
- Read without re-querying: `WorkshopPage.cs:78-89` (summary text, `ReferenceEquals(indexedInventory, inventory)`
  guard, `WorkshopCatalogue.Read(inventory, details: false)`); fields :16-19, :30.
- `WorkshopCatalogue.Read(SteamResult, bool details = true)` :27, `ReadItem` :28, categories :16-26,
  `Cache` :106, `ReadCache` :107-115.

## 5. Build and release
- Launcher `build.ps1` (101 lines): `param([switch]$Deploy, [ValidateSet('Debug','Release')] $Configuration = 'Debug')`;
  paths :6-11 (`$buildRoot = <game>\WorldOverhaul_build\GuiInjector`); Release preflight :13-23
  (asserts the two release ini files); cmake :24-25; publish :26-31
  `dotnet publish $projectPath -c $Configuration -r win-x64 --self-contained true -o $publishRoot`
  (no --locked-mode anywhere; lock files regenerate on restore); workshopManager copy :33-35;
  validation gate :36-43 runs the published `worldOverhaul.exe --self-test` via Start-Process with
  redirected logs (`$buildRoot\self-test.<Config>.stdout.log`), throws on non-zero; `--ui-smoke-test`
  is not run by build.ps1 (by hand); Release staging :44-71; `-Deploy` (Debug only) :72-98 copies
  the publish tree over `<WO>\`.
- `installer\build-installer.ps1` (126 lines): `$required` :41 (worldOverhaul.exe,
  WorldOverhaulLoader.dll, configuration.ini, injector.ini, navigation.ini, README.txt,
  bin/workshopManager.dll, include/WorldOverhaul.Injector.dll, include/...runtimeconfig.json,
  include/hostfxr.dll, include/coreclr.dll, include/Avalonia.dll); whitelist regex :45 with
  `include/[^:]+` (any file under include/ passes); signing loop :57-66 with the hard-coded array
  :60 `@('worldOverhaul.exe','WorldOverhaulLoader.dll','bin/workshopManager.dll','include/WorldOverhaul.Injector.dll')`
  (a new DLL ships unsigned unless added); navigation.ini as CompanionFile of the exe :87-89,
  :97-99; SHA-256 manifest :122.
- `WorldOverhaul.Injector.csproj`: ItemGroup :22-31 (4 PackageReferences 11.3.21, 3
  AvaloniaResource globs :27-29, 1 Content :30); `RestorePackagesWithLockFile` :18; targets
  `BuildDefinitionValidator` :32-35, `ArrangeInjectorPublishLayout` :36-49 (everything except the
  apphost -> flat `include/`; errors on PublishSingleFile :40), `CreateInjectorPublishHost` :50-57.
  `release\guiinjector\include` holds 215 files, 0 subfolders (av_libglesv2.dll, libSkiaSharp.dll,
  SkiaSharp.dll, HarfBuzzSharp, Avalonia.Skia.dll, coreclr, hostfxr, hostpolicy, clrjit, msquic,
  MicroCom.Runtime.dll ...). A ProjectReference output flows through ResolvedFileToPublish into
  include/ automatically. The Editor library references only Avalonia + Avalonia.Headless 11.3.21,
  `AllowUnsafeBlocks`, `DebugType embedded`, lock file present: composes cleanly.
- The editor's `build.ps1:12-15` throws if `WorldOverhaul.BuildingEditor.dll` lands beside
  `buildingEditor.exe` in `<WO>\`; `include/` is a different folder.

## 6. Conventions
- GuiInjector AGENTS.md: :114-121 (typed settings in the existing loader, no new preference
  files), :207-219 (preserve user INIs; release copies come from release/guiinjector), :226-237
  (run offline self-tests through the published exe), :257-264, :275 (responsive GUI, bounded
  waits), :293-300 (local logs, no telemetry), :327-328, :333-335 (rolling status.md; planned vs
  implemented vs deployed vs live-verified), :420-424, :431-433.
- WorldOverhaul AGENTS.md: :233-241 (`#` comments, `$TOKEN VALUE`, UTF-8 without BOM), :655-664
  (`<WO>\status.md` dashboard vs `src\<component>\status.md`), :677-684 (status = current truth,
  evidence levels never promoted), :696-708 (docs with an operational role only).
- `GuiInjector\status.md` (1,080 lines): newest entry on top as `## <Short title> (YYYY-MM-DD)`
  with 2-5 bullets ending in a validation-evidence sentence; `Updated:` marker :1072; `## Current`
  :1074+ whose first bullet (:1076-1078) lists the pages ("Home, Workshop, Settings, Bug report
  and Diagnostics").
- Tests run by hand or through `build.ps1`; no CI. `worldOverhaul.exe --ui-smoke-test --game-root <root> --output <dir>\ui-smoke.png`.
  Reflection helpers for private MainWindow members `LauncherWorkflowTests.cs:58-63`; owned-dialog
  assertion :75-78; every dialog and testable control gets a `Name`.

## 7. Edits a new page forces (checklist)
1. `Configuration.DefaultMenu` gains `new("building_editor", "root", "Building editor")` between
   workshop and settings; `SelfTests.cs:26` count 15 -> 16.
2. `MainWindow.LoadMenu` insert-when-missing for `building_editor` before `settings`.
3. `MainWindow.Navigate` case `"building_editor": BuildingEditorPage(); break;`.
4. `release\guiinjector\navigation.ini` gains `$PAGE building_editor|root|Building editor|` after
   workshop (the dev runtime file is covered by the insert).
5. `SelfTests.RunUi` page loop :78 gains "building_editor"; wording :137 ("six native UI pages").
6. `build-installer.ps1:60` signing array gains `'include/WorldOverhaul.BuildingEditor.dll'`;
   `$required` :41 gains it too.
7. `WorldOverhaul.Injector.csproj` gains the ProjectReference; lock file regenerates.
8. `GuiInjector\status.md` entry + `## Current` bullet; `GuiInjector\AGENTS.md` note on the separate
   editor window; `WorldOverhaul\status.md` dashboard line.
