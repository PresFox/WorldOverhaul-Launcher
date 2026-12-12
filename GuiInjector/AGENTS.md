# GuiInjector instructions

The workspace and WorldOverhaul parent instructions apply here. This directory
is the source home for the future player-facing WorldOverhaul launcher and
injector GUI. Creating this directory does not implement or replace the current
DebugInjector workflow.

The **Injector** is the executable GUI program being developed here. It owns
installation preparation and Workshop file copying, starts or locates the
selected game, and injects the **Loader**, WorldOverhaulLoader.dll. The Loader
runs inside the game and loads and initializes the installed packages and
components.

## Transparency is a design requirement

We are building a legitimate, inspectable game modification tool. Do not hide
its files, processes, loaded modules, actions, or purpose from Windows, security
software, or the player. No security shortcuts, disguised behavior, or unusual
workarounds to make injection succeed.

- Use documented Windows APIs and conventional loading of an identifiable DLL
  from disk. Keep the mechanism straightforward and auditable.
- Do not introduce stealth injection, manual/reflective mapping, process
  hollowing, module unlinking, identity spoofing, or security-monitor evasion.
- Do not pack, encrypt, or obfuscate executable payloads to conceal behavior or
  change an antivirus verdict. Ordinary installer compression is acceptable.
- Never disable or weaken antivirus, Defender, SmartScreen, UAC, logging, or
  other security controls. Do not add exclusions, remove quarantine markers,
  strip download-origin metadata, or advise players to bypass protection as
  the installation or troubleshooting procedure.
- When Windows or security software blocks an operation, stop that operation
  and explain what failed. Do not silently retry using a more intrusive method.
- Do not add silent startup registration, scheduled tasks, services, drivers,
  background persistence, or unrelated bundled software. Ordinary visible
  installer registration and user-selected application shortcuts are allowed.

## Target and permissions

- Make the selected game installation and intended launch/injection action
  clear in the GUI. Injection must follow a deliberate player action.
- Validate the executable's absolute installation path, architecture, and
  supported build before injection. A process basename alone is insufficient.
- Bind operations to the validated process instance and the selected Loader's
  absolute path. Do not expose an arbitrary process/DLL injection utility.
  The user removed exact Loader fingerprint enforcement. Validate the installed
  Loader's presence/x64 PE format and hold its file during injection; do not
  require a source-code hash update when rebuilding the Loader. The supported
  game hash and Steam binding checks remain separate and unchanged.
- Request only the access rights required for the documented operation. Do not
  automatically elevate the launcher or enable debug privileges as a fallback.
  If installation needs elevation, use the normal visible Windows prompt for
  that specific installation operation; explain why it is needed.
- Do not replace Steam DLLs, game executables, or system DLLs to obtain loading.
- Do not terminate unrelated processes or another game installation. Do not
  terminate an existing game session without the player's explicit instruction.
- The development installation for this checkout is `_WODEV/gameDev`. Build
  paths and deployment options are documented in the repository README.

## Agreed distribution and ownership

- The launcher/injector is intended to be open source on GitHub and distributed
  through GitHub Releases in a signed installer, together with the Loader DLL.
  This does not declare the complete WorldOverhaul project open source.
- Steam Workshop distributes WorldOverhaul.dll and the required mod resources.
- The Injector synchronizes those Workshop release files into the installed
  WorldOverhaul runtime directory and validates the complete installation before
  injecting WorldOverhaulLoader.dll. It owns copying, update progress, and
  installation errors, in accordance with the parent instructions.
- The Loader consumes the prepared runtime tree inside the game. Workshop
  synchronization belongs to the Injector, not the injected Loader DLL or the
  runtime components. This is an agreed requirement, not a claim of implemented
  behavior.
- Generated .state files are runtime-owned and automatically created when
  absent. Do not package, generate, reset, synchronize, or require them in the
  launcher. Preserve existing state and user configuration during normal updates.
- Keep loaded DLL updates subject to the existing restart requirement. Do not
  introduce runtime hot reload through the installer or GUI.

## Release integrity and installation

- Sign and timestamp the release installer and distributed executable/DLL
  payloads using the project's trusted publisher identity. EV is not required
  by this design. Keep signing credentials out of source control and artifacts.
- Do not promise antivirus approval or warning-free installation because a file
  is signed, open source, hosted on GitHub/Workshop, or wrapped in an installer.
- Verify publisher signatures and release integrity before executing or loading
  distributed code. Hash metadata must have an authenticated trust source;
  a hash bundled beside an untrusted file is not proof of publisher identity.
- Define the compatible launcher, Loader, and package versions explicitly and
  reject incompatible or incomplete installations with actionable diagnostics.
- Restrict installed/copied files to the declared release contents and intended
  destination roots. Reject path traversal and writes through links escaping
  those roots. Preserve user-owned files and avoid partially activated updates.
- Use supported redistributable runtime dependencies for player releases; do
  not ship development/debug CRT dependencies. Release builds still require the
  explicit authorization specified by the parent instructions.
- Provide clear installation destinations and an uninstall path. Uninstall must
  remove only owned installation content; preserve saves and user data by default.
- Handle suspected false positives through diagnosis and vendor submission of
  the actual release artifact, with authorization for any external upload.
  Never change the loading technique to evade a detection.

## Observable operation and handoff

- Launcher audience modes use `UiAudience.MinimumMode` to mark controls for
  Player, ContentEditor or ContentCreator. Persist the selected
  mode as `ui_mode` in `config/launcher/settings.ini`; first use asks for a choice and
  Settings can change it later. First use replaces the main window content with
  LauncherModePage, hiding the sidebar and preparation footer; saving restores
  that same content. Do not open a separate mode-selection window or choose a
  mode automatically. Player sees gameplay controls. ContentEditor adds definition
  editing, and ContentCreator adds asset creation and advanced settings. Apply
  the minimum level to the outermost shared group. Tag children with a higher
  minimum separately. Changing mode updates visibility immediately and preserves
  ordinary styling, independent visibility conditions and disabled states.

- Home news reads news_url using the shared bounded HTTPS/backup feed helper,
  independently of Steam/preparation readiness. Schema 1 items use id, title,
  publishedAt (ISO timestamp with timezone), summary (full plain-text body).
  Show newest first with local date, paragraph breaks and separate bordered
  cards below the 150-high hero. Never render news as executable HTML. Refresh
  failures retain posts already loaded in this session; do not block Play or
  clear valid posts on malformed/unreachable data. A validated empty items list
  clears them. No persistent news cache or optional article/image rendering yet.

- Launcher settings belong in `WorldOverhaul/config/launcher/settings.ini`,
  loaded by InjectorConfiguration. Use flat `key=value`, lower_snake_case keys,
  and explicit boolean values (written 0/1; true/false also read). There are no
  active `$TOKEN` settings or sections. Repeated collection keys retain their
  existing value grammar. `language=en` is saved now but does not change language
  or process culture yet. See LAUNCHER_SETTINGS.md for the file contract.
  If the new file is absent, migrate root injector.ini (then the earlier
  config/gui_injector location) once, preserving identity, preferences, comments,
  encoding and line endings. Retain the old file untouched; the new file always
  takes precedence. Installer seeding and updater additions must preserve this
  migration. Keep atomic conflict-checked saves. Navigation remains in root
  navigation.ini; component configuration syntax is unchanged.
- Current branch contract (2026-09-15) supersedes the legacy feed and DLL
  distribution descriptions below: version.json schema 3 supplies Stable/Beta
  component Workshop IDs, exact package versions and DLL paths/versions/SHA-256.
  Optional banner/Bughook stay top-level. workshop.json schema 4 contains content
  objects {id: string, type: content} and incompatible string IDs only.
  Stable is the default; release_branch stores the selection. Preparation and
  footer Resync refresh both feeds, atomically persist the combined requirements
  and DLL metadata, and verify sources before replacing installed DLLs, including
  downgrades. DLL paths resolve through package manifests, retaining all normal
  copy-only definition preservation. The Loader now comes from
  the Core Workshop package; the standalone Workshop Manager is retired and its
  filter is built into the Loader. Root configuration.ini remains injector-owned.
  Pending previous component IDs persist until successful installation and
  confirmed Steam unsubscribe (callback 1315); required content is never retired.
  Do not unsubscribe arbitrary non-selected subscriptions. Development mode skips
  component subscription/download/install/retirement and keeps local DLLs.
  Feed failure prevents Play; legacy parsers remain for metadata compatibility
  but branch preparation requires schema 3. No live Steam changes in offline tests.
- Legacy hosted workshop.json contract: authoritative required/incompatible lists
  using schemaVersion 3: requiredWorkshopIds contains objects with decimal-string
  id and type exactly "component" or "content"; components additionally require
  an exact version, while content has no custom version. incompatibleWorkshopIds contains
  decimal-string IDs. Persist required types in launcher settings as
  required_workshop_id=<id> COMPONENT <version> or <id> CONTENT. Legacy bare local IDs mean CONTENT.
  Compare ID/type/version mappings so version-only changes are saved. Missing or invalid
  JSON types reject the whole update, preserving prior configuration.
  Synchronise when
  compatibility_url is configured. Validate the complete response before changing
  either list; compare sets and skip unchanged writes. Preserve unrelated INI
  data, the separate whitelist and last valid settings on failure/conflict.
  The user has authorised automatically subscribing to missing required IDs
  through the existing Steam DLL connection. Check current Steam subscriptions,
  await and validate subscription results, and report failures/timeouts. Do not
  unsubscribe. Preparation synchronizes required CONTENT
  into the component INI's separate $REQUIRED_CONTENT_ID list, never the optional
  $WORKSHOP_ID whitelist. Remove current required IDs left in that whitelist by
  the old injector. Preparation also removes previously selected optional IDs that
  the validated catalogue now marks incompatible and logs those removals. Other
  optional selections and Steam subscriptions are preserved. Replace/clear the required
  list from the successfully validated requirements, preserving
  $LOAD_WORKSHOP_WIP (absent means 0). COMPONENT IDs are not automatically admitted.
  Required content displays a label, not a toggle or optional-whitelist count.
  The Workshop filter is built into WorldOverhaulLoader and is not a launcher
  component. Policy stays config/workshopmanager/workshop_manager.ini; preparation
  enforces $ENABLED 1 and preserves compatible optional selections and WIP state, but never
  rewrites configuration.ini or reinserts the retired standalone
  bin/workshopManager.dll registration. Cached metadata naming that reserved
  path (a stale [component.workshopmanager] section, a branch_dll entry, or an
  installed-DLL listing) is ignored rather than migrated, reinserted or
  reported. Core remains enabled inside WorldOverhaul.dll. Validate Core and the
  policy INI before Play; this is not
  proof of live hook readiness.
  Components navigation lists the selected branch's component IDs from version.json.
  Display Enabled or Disabled below each name using the registered file and flag.
  When a listed DLL or registration is missing, display Disabled and explain it on
  the component's page. Use the last validated catalogue for the same installation
  and feed when offline. Registered <component ID>.menu files provide settings
  on Stable and Beta with the existing save/conflict guards. Missing
  menus show an informational page, or built-in Diagnostics settings. Discovery
  does not edit registrations. The droneCam page saves component activation in
  wo_packages.ini with branch, preparation and external-edit guards. Separate
  player switches write tutorials and hints to config/dronecam/settings.ini as
  1 or 0. Both default to enabled. A supplied .menu opens under Additional
  component settings. Changes apply at the next game launch.
  Do not reuse the third-party SetEnabled policy for bundled components or expose
  a wired Core-disable switch. Core's overview has one header with a session-only
  enable/disable selection; activation wiring is explicitly deferred. Do not save
  this selection into Core settings or component registrations. The Core header
  spans the full content width flush with the top; inset the settings body only.
  Other pages retain their normal padding. Core has no right-hand tools sidebar.
  Use the shared settings renderer in three full-width blocks for Player,
  ContentEditor, and ContentCreator. The Core player configuration header
  aligns Back, the prominent title, and a teal right-hand Hide settings /
  Show settings button with a white direction chevron. That button and the
  Core Editor configuration block require ContentEditor mode or higher.
  Player mode keeps the player settings open while the disclosure is hidden.
  Returning to a higher tier restores its remembered state.
  All three blocks use the same disclosure control. Their bodies start open
  until the player changes them. Remember each settings block’s last open or
  closed state for that installation across navigation and launcher restarts. Hiding
  a block preserves its controls and pending edits.
  Settings and configuration pages have Back
  and autosave valid changes after a short debounce, with a synchronous flush on
  navigation or close. Preserve atomic conflict checks, BOM, validation and failed
  changes. Opening controls must not write their displayed defaults. Definition
  and catalogue editors keep their explicit draft save workflow. General settings
  contains enhanced visuals, local editor buildings and independent tutorial and
  hint switches. Each switch writes 1 or 0 and displays as enabled if absent. Core Editor configuration
  contains foreign worker wages and automatic building LODs, including the autoLodMinTriangles
  slider (positive whole triangles, absent defaults to 15000, preserved until
  edited and saved). Core creator configuration exposes the six Underground
  settings with authored defaults displayed without writing on open.
  UndergroundEdge uses the tight/clear dropdown. Preserve existing values for
  the six unexposed former developer toggles when saving Core settings.
  Core has no Appearance or Everyday settings heading, top save
  notice or per-field Default buttons. Option titles are larger and semibold,
  with separate readable help explaining
  the concrete effect or use case rather than repeating the title.
  Omit next-map-load reminders from Core option descriptions.
  The ToolLocker subsection sits directly below Era within the player block.
  Its white Enable ToolLocker checkbox row sets toolLockerEnabled
  (absent means enabled) through Core autosave and enables the ToolLocker feature.
  Explain that players can temporarily or permanently hide buildings and tools
  from the game interface: cabinet for one save, safe across games.
  Edit toollocker is enabled only for actual
  tool-name entries in config/core/toollocker.state, excluding comments/format
  header. The explicit restore editor removes selected permanent locks with
  conflict-checked atomic saving, preserving comments, version and other lines.
  Do not generate an absent state file or clear it when the toggle is disabled.
  Edit toollocker uses the shared blue action style and aligns right. Its DLC
  subsection queries SteamApps008 through the isolated --steam-dlcs helper:
  GetDLCCount/BGetDLCDataByIndex supply names/AppIDs and BIsDlcInstalled gates
  every tile. This path does not enumerate or mutate Workshop content. Use Steam
  Store header artwork with a disposable cache and local icon fallback; omit
  the subsection when no installed, mapped DLC has an image. Never infer game
  DLC numbers from Steam enumeration order: verified mappings are 2499360 -> 2,
  3334790 -> 3 and 3333420 -> 4 (depot manifests' media_soviet/dlcN paths).
  Unmapped products cannot be toggled. Offer independent selections with visibly
  greyed selected states. Autosave the existing hideDLC comma-separated list, preserving
  valid saved IDs without visible icons. Explain that DLC buildings and tools
  can also be hidden temporarily within a save game.
  Put the DLC selector and artwork in a white Core control row. Below that row,
  a neutral informational note explains that only buildings
  and tools disappear from menus while the DLC stays enabled, using hiding Early
  Start buildings on a later-era map as the example.
  Cancel pending metadata/artwork work and dispose images on page leave;
  discovery never changes settings. Cache artwork only, never installed status.
  Current settings omit road arrows, railway construction and electricity overrides.
  The three Core configuration blocks share a header background. General
  settings, Era, and ToolLocker share their own subsection header background.
  Use white control rows with neutral borders throughout.
  Explain worker and infrastructure appearance changes as the game year advances
  using larger, dark body text. Enable the era system is a
  separate white setting row with a checkbox and description below the examples,
  not a toggle in the block heading. The timeline heading, track and year-range
  cards sit in another shared white ComponentSettingsRow with matching padding
  and border so the whole timeline is clearly a control. ToolLocker uses the
  same checkbox-row and section-heading styling. The era reader validates only eraOn and the
  old/mid/late ranges; unrelated empty Core settings must not block the timeline
  or era autosaving. Retain validation of malformed or discontinuous era ranges.
  Catalogue examples start collapsed behind a paper-coloured View example button, then
  View another cycles same-item Old/Mid/Late previews loaded lazily from the
  selected installation. Dispose images on change and page leave. Set your eras
  below introduces one 1850–2020 timeline with two ordered year
  boundaries replaces raw range text fields. Save contiguous old/mid/late ranges
  through the shared settings draft; opening the timeline must not rewrite dates.
  Core Editor configuration starts with Edit construction. Core creator
  configuration starts with a two-column grid for Edit Citizens, Edit Sounds,
  Edit particle effects, and Edit animations. All five retain the shared disabled
  Coming soon treatment and follow their configuration block's visibility.
  The era track uses the
  available width; keep handles and endpoint captions within its bounds.
  Diagnostics uses distribution/bin-exp/diagnostics.menu.
  Infrastructure shares Core's full-width component header and three independent
  Player, ContentEditor, and ContentCreator configuration blocks. The Player
  header includes Back and a ContentEditor Show/Hide button. Each block uses
  its minimum audience level, white settings rows and matching sand subsection headers.
  Infrastructure autosaves through BeginAdvancedSettings, preserving comments,
  unknown keys, BOM, conflict checks and failed drafts. Player configuration
  contains General settings for click-to-build, tutorials and hints, then Road, Rail,
  Electricity, Traffic and Logging. Write edited switches in infrastructure/settings.ini
  as 1 or 0. The component also reads existing on/off rows. Equipment
  design selectors and the native-placement override were removed from this UI
  by request; preserve their existing INI entries without reading or editing them.
  Electricity also exposes border_connection_capacity_mw: show the native 18 MW
  when absent without writing it on open; edited values must be finite and at least
  18 MW. Preserve an existing value until changed. The four performance-log switches
  live in the Logging subsection.
  The Content editors grid in Infrastructure Editor configuration lists the seven
  definition groups followed by Rail classes. Show the Rail classes shortcuts in
  Content editors, Asset editors and Create content as disabled with a Coming soon
  caption. Rail definitions can still select an existing class. Road bridges share a catalogue
  with roads and footpaths. Railway bridges share a catalogue with railways.
  Both catalogues have a separate type filter for each icon. The Content editors cards omit the
  Foot bridges shortcut. Cancellable counts follow the group route.
  The Asset editors grid in Infrastructure creator configuration is discovered from immediate
  content/<group>/*.json catalogues plus Core's trees.json. Reuse existing asset
  editor entry points; show unavailable editors as disabled Coming soon buttons.
  Skip linked entries. Group the installed Barriers, Street furniture and Tree
  holes editors under Street furniture, and Tram poles and Trolley poles under
  Tram & trolley poles. Each still edits its own catalogue.
  When their catalogues are installed, show separate Factory connections, Heating,
  Industrial pipes and Plumbing buttons. Each opens its family in the shared
  catalogue editor. Keep Ballast, Markings, Overlays, Rail catenaries, Rail
  materials, Rail wires, Sleeper materials and Sleeper models off this grid.
  Create content uses the same discovered asset groups, icons and availability,
  with a short caption on each active card. Include installed Markings there.
  Back returns through any group to the originating overview and focuses the card.
  Configure basic traffic behavior spans the Configuration row below Content
  editors. The Advanced Configuration grid in
  Infrastructure creator configuration contains Rendering, Tool settings
  and any optional component-menu button. Infrastructure
  overview grids use compact paper-coloured cards based on Create content.
  Center the white pictograms on individual coloured squares with the dark
  caption on the line below. Content groups use the 18 authored colour tiles
  from docs/content/art-and-design/launcher-infrastructure-white-icons-r02.
  TileNames controls their presentation independently of the navigable Families.
  Each Content editors card has a visible paragraph under its title. Ground
  the examples in definitions the editor can open and describe what the
  author can customise. Let the paragraph wrap and the card grow to fit.
  The road card shows the road, pedestrian and road bridge icons. The railway
  card shows the rail and railway bridge icons. Use the subject palette for asset editors and a common
  steel blue for configuration. Expose descriptions through automation help
  text and draw a visible ring for keyboard focus. Unavailable editors keep
  a muted card, subdued icon tile and visible Coming soon label.
  Use forest green
  for Add/Create/Copy/Save, deep steel blue for Edit, paper for secondary actions,
  red for loss of work and brass for Play. Use ComponentSettingsRow to enclose
  each option's label, help and control together.
  Keep Infrastructure's existing always-enabled activation state;
  this layout does not implement enable/disable wiring.
  The Traffic subsection contains the Player controls for stuck vehicle warnings
  and recovery, snow slowdown, surface walking speeds, pedestrian speed and the
  walking time budget. Edit existing traffic.ini directives in place. Other Player controls
  use settings.ini. Back, navigation, and close must flush both files independently.
  The Traffic submenu retains the Infrastructure title band and always-enabled
  indicator. It uses Editor and Creator blocks and returns to Infrastructure
  with Back in the Editor header. Editor has driving, lane changes,
  overtaking, motorcycle overrides, and traffic lights. Each motorcycle row
  compares the shared road-vehicle value with the calculated motorcycle value
  using car and motorcycle icons. Use one -75% to +75% slider per setting.
  Read existing fixed deltas relative to the shared value and preserve their
  original tokens until edited. Creator has the fleet
  speed cap. Developer switches, limits, and diagnostics stay in traffic.ini.
  Editing a visible option must preserve developer values.
  Player configuration exposes rail_dynamics under Rail and traffic_overlay under Traffic.
  An absent rail_dynamics means off. An absent traffic_overlay means on. Enabling the
  road debug overlay reveals its configuration button. The submenu edits route_debug.ini
  with bounded numeric sliders, startup switches and a panel shortcut picker. Changes
  save automatically. Preserve older files in which traffic lights follow the startup
  route mode until the player sets a separate preference.
  Required Workshop components display a managed-by-launcher label and count as
  required, without joining the optional whitelist or required content policy.
  Local WIP uses one independent on/off checkbox on Settings. Policy edits are
  saved for the next game launch and preserve existing Play readiness. Do not
  ask for a restart when the game has not started, or require preparation again
  merely for a valid whitelist/WIP save. A running game retains its loaded policy.
  Subscription success is separate from completed download/installation.
  Wait for DownloadItemResult and current installed state before reading updated
  files. Component preparation uses manifest copy-only/update/remove operations;
  preserve copy-only definitions and generated state; explicit update operations
  replace listed configuration files even during normal preparation. Config removal
  remains prohibited. Reject overlapping destinations,
  stage/hash sources before mutation, and keep Play disabled until verification.
  Settings Reset definitions to defaults requires confirmation and overrides copy-only preservation
  for that run, restoring manifest-supplied files. Never persist this override
  or use it during automatic/normal preparation; existing path/state guards apply.
  Root configuration.ini and WorldOverhaulLoader.dll are injector-owned and must
  not be included in component release payloads. Release preparation uses
  tools/release_component.py with an explicit recipe and already-built DLL inputs.
  It must not configure or compile another WorldOverhaul source checkout.
  ID 0 is a draft, never a publishable identity.
  The package contract and recipe are in COMPONENT_PACKAGES.md. Do not package
  or upload invented Workshop IDs; publish expected versions only after Steam.
- backend_url is the HTTPS directory base for relative news_url, updates_url
  version_url and compatibility_url values. Defaults use the World Overhaul GitHub Pages
  base with news.json, updates.json and workshop.json. Resolve after complete
  parsing, independent of token order; retain relative text on preference/rule
  saves. Empty feed values disable that feed; legacy absolute HTTPS URLs remain
  supported. Reject relative paths without a base or escaping its directory.
- version.json schema 1 contains version, downloadUrl and backupBackendUrl.
  Empty downloadUrl means no advertised release. Backup is a backend directory,
  not a second download link. Refresh at preparation and through --sync-version;
  save validated metadata as latest_injector_version, injector_download_url and
  backup_backend_url without rewriting unrelated config. This does not install
  executable updates. Version refresh failure retains last metadata and is logged.
  Shared BackendFeed enforces HTTPS/HTTP200/1MiB/15s-per-endpoint/no redirects.
  Version/Workshop feeds may fall back to the persisted backup, preserving the
  relative path; external absolute overrides are not remapped. Cancellation never
  retries, and invalid data on both endpoints never clears stored settings.
- Preserve existing user INIs during builds/deployment. Generate defaults only
  when missing, and retain active settings when a reload fails validation.
  Installer policy: package config/launcher/settings.ini and navigation.ini from release/guiinjector.
  The Releaser's explicit Clean release option is the exception to preservation:
  its MSI permanently removes the complete validated WorldOverhaul destination
  before installing, including all configuration and state. Default off; only
  for non-beta Injector/DLL releases. Show the destructive policy in MSI/Linux
  setup. Ordinary updates and all uninstalls still preserve user data. Never
  test cleaning against the real development or tester installation.
  Install launcher settings only when absent and no legacy settings need migration,
  preserving them across upgrades/uninstall.
  Replace navigation.ini with the release copy on installation/upgrade, even when
  edited. Release staging must carry forward the authored release-folder copies,
  never harvest these defaults from the development runtime.
  First configuration load generates a random injector_guid in launcher settings;
  backfill older valid files only when absent, preserving other settings. Keep
  existing GUIDs across reloads, preferences and backend updates. Reject invalid,
  empty or duplicate values rather than silently changing identity. Initialization
  is serialized per config path. The ID is sent only with a user-submitted bug
  report; never send automatic telemetry.
- Publish the Windows injector self-contained for win-x64 with its .NET 8
  runtime. Deploy the complete publish tree, including native/runtime files and
  subdirectories. Published entry point is worldOverhaul.exe; the managed entry
  assembly, DLLs, runtime and diagnostic helpers live in include/ beside it.
  The SDK CreateAppHost task binds include/WorldOverhaul.Injector.dll, using
  normal .NET hosting rather than a wrapper process or custom DLL resolution.
  The root `build.ps1` defaults to RelWithDebInfo, stages the complete package
  under `_WODEV/build/launcher`, and installs the launcher runtime in gameDev.
  `GuiInjector/build.ps1` also supports standalone packaging and explicit deployment.
  Use Release when explicitly requested. Run offline self-tests through the published executable;
  a global dotnet invocation does not validate the bundled apphost. Runtime
  bundling does not establish Wine/Proton compatibility; test that separately.

- Linux installer source is installer/linux_installer.py plus the install-linux.sh
  bootstrap template. The Windows MSI builder calls write-linux-helper.ps1 to
  embed the Python source and exact MSI filename/SHA256 into one release .sh;
  never publish the bare template or require players to download its Python source.
  Normal setup uses no arguments. Preserve guided Proton/Wine selection, explicit
  Steam root/prefix propagation, Protontricks version/preflight checks and matching
  shortcut environments. MSI retains file validation, transaction and upgrade
  ownership; helper uses basic MSI UI after reviewing choices. No automatic runner
  fallback, dependency installation, persistent Flatpak permission overrides or
  shortcut trust changes. Validate with fake runners before Linux runtime testing.
  Public Linux releases use a Makeself .run containing the exact MSI and helper.
  The Windows Releaser dispatches package-linux.yml in world-overhaul-backend,
  waits for the matching successful run, verifies its receipt and downloaded
  bundle, then publishes MSI + .run. GitHub packaging never publishes a release
  or runs an installation. Keep the draft unpublished on failed verification.
  Makeself options precede `--`; helper options follow it. Workflow authoring is
  in the backend repository; MSI build tooling remains Windows-only.

- Successful preparation remains valid through game launch and a normal exit.
  Play uses that state and the existing executable/Loader checks; it does not repeat
  Steam/manifest preparation. A running game temporarily disables Play. Failed
  preparation, changed installation/reloaded configuration and crashes invalidate it.
  Settings exposes WIP/editor-building toggles, Check and repair installation,
  confirmed Reset definitions to defaults, and a collapsed installation editor.
  Sidebar, page and footer controls are disabled during preparation. Technical
  paths and configuration reload belong in Diagnostics.
  Settings also shows installed DLL file versions: root Loader plus distinct
  binary mappings in Loader package/component sections, including disabled
  components. Read file resources without loading DLLs; do not use feed versions
  or list retired/unconfigured binaries. Refresh rereads disk. Missing files and
  files without version metadata must have explicit labels, never guessed values.
  Workshop download attempts stop after 60 seconds without increasing downloaded
  bytes, including queued items and missing completion confirmation. Polls, state
  changes and changing totals do not reset that timer. Retain the overall timeout,
  callback/current-state requirements and full diagnostics; a stall keeps the
  launcher open for retry and does not terminate Steam.
- Keep the GUI responsive during installation, launch, and injection. Use
  bounded waits and report timeouts accurately; a timeout is not success.
- Steam connection/init failures must show an owned error dialog with exactly
  "Please make sure Steam is running and logged in" and an OK button, then close
  the launcher after acknowledgement. Keep full helper stderr/exception details
  in diagnostics, separate from the typed user-facing error. Do not classify
  malformed content/manifests or generic download rejection as connection loss
  without connection evidence. Never automatically start/restart/login to Steam.
- Distinguish installation, process launch, Loader injection, Loader readiness,
  component initialization, and confirmed game behavior in UI status and logs.
  A loaded module alone does not prove successful initialization.
- Observe the exact Process created by the injector until exit or launcher
  closure, including injection failures. Retain its handle until both observation
  and launch/injection finish; cancellation must not terminate the game. Do not
  reattach by process name or PID. Crash prompts require known fatal exception
  exit status or a changed Loader crash.txt matching the PID and session UTC
  interval. Old reports and ordinary nonzero exits are not proof of a crash.
  Yes opens Bug report; No dismisses. Neither sends anything automatically.
- Record useful paths, versions, stages, and errors locally without credentials
  or unnecessary personal information. No automatic telemetry or crash uploads;
  external transmission requires explicit user authorization.
  Injector first-chance capture is always enabled, capped at 1,000 events per
  session, with no Settings toggle. Legacy first_chance values are accepted
  for compatibility but do not disable capture. Suppress raw first-chance
  capture within bug-report transport to avoid logging webhook credentials;
  normal capture resumes afterwards and sanitized failures remain user-visible.
- Derive the launcher form's issue title from up to five categories (fallback Bug report).
  Save username edits immediately and keep drafts on failure. Both report origins use
  the LLNN code, session ID and title for the Discord thread. Use the first 2,000
  characters of report.txt for the post and include the complete text in the ZIP.
  Upload selected screenshots both inside the ZIP and alongside it. Keep the 8 MiB
  screenshot limit, combined 10-file and 24 MiB bounds, and category-to-forum tag mapping.
- Bug report is an explicit Submit action using version.json Bughook. Remember
  discord_username in config/launcher/settings.ini. Include launcher and game logs defaults
  on. For launcher reports snapshot the live logs/world_overhaul_loader.txt and write
  JSONL for every severity of 2 or higher and the last 10,000 entries. Include available
  gui_injector.log, error_log.txt, game-root log.html and recent crash_*.txt, crash.txt and
  crash.dmp in the same ZIP. Disclose the selected crash files in the form. Preserve
  source logs and screenshots after submission. Logs opt-out excludes all logs and dumps.
  Keep oversized packages explicit. Include the selected release branch and enabled DLL versions.
  Keep drafts on failure, suppress Discord mentions,
  require message confirmation and never automatically retry a POST. Use fake
  HTTP for tests; do not post test reports to the real webhook without approval.
  Launcher log is logs/gui_injector.log, overwritten on a new session. Loader
  uses world_overhaul_loader.txt per session and crash.txt/crash.dmp per crash.
  Steam helpers stream their diagnostics into the parent launcher log instead
  of opening/truncating it. Preserve first-chance versus handled/fatal outcomes,
  operation/stage timings, item states and callback confirmation in diagnostics;
  never treat logging changes as permission to relax Steam readiness checks.
- Close handles and clean up owned resources safely on failure. Do not free
  resources still in use by a remote operation merely because a wait timed out.
- Consult the maintained DebugInjector and Loader sources and the authoritative
  launcher research before implementation. Legacy injectors are reference only.
  Research entry: soviet-republic-research/analysis/gui/
  LAUNCHER_STEAM_WORKSHOP_AND_INJECTOR_ENVIRONMENT.md (workspace-relative).
- Keep current behavior and direction in `docs/launcher.md` and dated verification
  records in `docs/status/GuiInjector.md`, both relative to the repository root.
  Identify the installation and the checks performed when recording results.

- Workshop uses 50-item pages, a background lightweight metadata index for large
  libraries, and bounded cancellable preview loading for the visible page only.
  Enable all spans all eligible optional mods, preserving required/incompatible
  policy. Keep the complete last card and pager reachable in the full-height listing.
- Keep progress updates in the UI, but throttle repeated file/byte diagnostics
  to 30-second summaries while retaining stage changes, failures and completion.

- To omit a definition from launcher editing lists, put `##EDIT_EXCLUDE##` on
  the first line of its INI, in exactly that case and with no surrounding spaces.
  The marker covers every entry supplied by that file, including copy choices.
  Other definitions can still reference those entries. Enablement is independent.

- Infrastructure is a definition browser, separate from the removed Components
  UI. Its eight family pages use installed config/infrastructure definitions,
  50-item pages and local icons. Disabled items remain visible. Edit opens the basic definition editor.
  Toggles use the zero-argument $DISABLED flag, preserve unrelated text, reject
  external-write conflicts and busy preparation, and apply next game launch.
  Native/custom definitions are included; settings/profiles without INTERNAL_NAME
  are not cards. Do not infer units from a token name: walking speed is percent.

- Infrastructure definition lists and Rail classes use the same responsive tile
  grid. In Content creator mode the first tile is Create new. In Player and
  Content editor modes the grid starts with the first matching entry.

- Create new uses one shared NewContentDialog: copy-or-blank prompt, compact
  selectable name/image grid, and a pinned Cancel / Start blank / Copy definition
  footer. Do not add a preliminary choice modal or source dropdown. Prefer the
  entry's top preview (including declared Mid/default artwork), then its icon.
  Blank choices use intrinsic or authored blank templates, never a populated
  existing definition disguised as a blank. Keep required subtype choices in the
  chooser where practical. Preserve audience gates on asset creation.
  Copy definition copies a chosen family definition folder into its matching custom
  tier, preserving assets and enable state. Append a unique random _000.._999
  INTERNAL_NAME suffix and ` - Copy` to NAME_STR. Remove native MAINTYPE/SUBTYPE
  from the copy. Stage outside infrastructure discovery; never overwrite source
  or existing destinations. Reject links, stale sources and multi-definition
  folders. Roads, footpaths and road bridges now use RoadLayoutDraft for repeated
  lane/light/phase blocks; preserve unrelated mesh and identity content.

- Road-bridge Start blank asks for a library type with its icon, then
  opens an unsaved inline draft from surfaces/bridges/<type>/<definition>.
  No name is prefilled; a valid name must be entered in Settings before Save.
  No definition folder is created until parser-validated Save. Remove native IDs,
  assign a unique identity, resolve starting surfaces through their catalogue
  and generate the initial icon. Matching bridges use the same library draft
  before applying the source road layout. Keep source/library files unchanged.
  Matching-bridge selection reuses the normal bridge cards; incompatible width,
  speed or tram/trolley capability leaves a card visible but disabled with reasons.
  Recheck those limits before opening an unsaved bridge editor. A card selects one
  type directly; never save from the chooser. Name and both speeds start empty;
  render-only defaults keep the preview working, and Save requires valid inputs.
  Keep copied local assets detached and retained across edits until explicit Save.
  Both bridge choosers include a disabled ContentCreator-only Create new bridge
  type tile until its model/type editor is implemented. Preserve the road's lane order,
  settings, markings and attached objects, removing tree blocks and their holes;
  bridge crossings stay blocked. Fit full deck width through usableDeck.
  NativeViewerClient and NativeViewerViewport own startup checks and the actual
  ready handshake. The shared viewport warns on startup failure and then closes
  its editor; never stop the game. Set its inherited
  CloseEditorOnInitializationFailure callback on inline editor roots and on
  windows with discard guards; default is containing-window closure. Do not
  duplicate preflight checks or warnings in individual previews. Road and ordinary
  bridge editors keep editing and Save disabled until Initialization succeeds.
  Later definition/asset errors remain recoverable preview errors.
  Existing bridges retain their own structural assets during width edits;
  explicit type changes replace them with library parts. ALLOW_MERGE belongs
  to the library type (concrete/prefab), never an editable launcher toggle.
  PRIMARY_MODEL_SIDE/SECONDARY_MODEL_SIDE and their MATERIAL_SIDE companions
  use exact runtime token names. Keep side meshes unscaled; multiply both signed
  SIDE_OFFSETS by the primary-deck width factor. Recompute from original offsets
  on each edit, retaining asymmetry. Remove obsolete merge/side tokens on a type
  change; parser dependency cleanup removes unused side assets on Save.

- The basic editor supports display name, PNG icon import and a family-specific
  whitelist of existing direct scalar fields. Preserve identities, complex lane
  blocks, comments and base COST_RESOURCE lines. Cost slider 10–200% in 10%
  steps saves COST_BUILD_MODIFY 0.1–2.0 (absent defaults to 1.0). Show phase and
  resource preview beneath the slider. Runtime support is assigned separately;
  do not claim this launcher change implements native construction scaling.

- Model imports use BuildingEditor.Ui.ModelImportDialog and its shared conversion
  pipeline; do not add per-screen OBJ/GLB readers, texture converters or warning
  dialogs. OBJ explicitly asks for the source Wavefront MTL. Retain returned
  ModelImportFiles until the receiving editor saves/closes, then dispose them.
  Static asset targets pass allowAnimations:false and display that omission.
  The importer writes NMF, native MTL, DDS and selected supported NAF clips; it
  does not infer game animation actions. Keep output detached until existing Save.

- Definition changes remain in memory until Save. Every infrastructure family
  validates an isolated candidate with the packaged launcher-owned parser
  helper before replacing the live INI. Keep catalogue asset filenames and copy/
  overwrite on successful Save; generated icons use icon.png. Remove unused
  model/material/texture/icon files using the parser's dependency list, retaining
  unrelated mesh dependencies, notes and backups. Back up replaced/removed files
  outside definition discovery and roll back on write failures. Only explicit
  test exports use <definition>_injector.bak review saves. Every definition has
  its own folder; reject a Save when another definition INI shares that folder.
  Do not implement shared-folder dependency ownership. Keep icon_basic.png for
  non-layout editing/automatic electric overlays and save final icons as icon.png.
  Icon fallback follows the
  configured ICON through definition, VFX and native media search roots.
  COST_BUILD_MODIFY is canonical; accept the earlier
  BUILD_COST_MODIFY spelling only as a migration fallback and remove it on Save.
  Footpaths have one lane and at most one left/right lighting block, radius 3 m.
  Ground footpaths share the road editor window and native viewer. Their first
  tab contains Basic settings and Lane layout. The General lane uses
  BOTH directions. New paths give pedestrians and service vehicles access
  and crossing. Preserve pedestrian-only longitudinal access on existing
  paths with trees or furniture. Those paths allow service vehicles to cross.
  Display the permissions as read-only icons. The lane count,
  type and direction have no editing controls. Ground footpaths can carry a
  catalogue barrier on their General lane. Roads require a divider for a
  barrier. New footpath barriers start half their width inside the left edge.
  Load the surface, lighting and barrier catalogues for ground footpaths.
  Older flat catalogues use string asset IDs.
  Generate ground-footpath icons from the committed native preview. Frame
  about 15 m of path with a nearby authored detail, then reduce the photo to the
  96 px catalogue icon. For an authored tree placement use the white tree
  from vfx/infrastructure/icon_overlays/tree.png in the lower-right corner.
  Stage the icon in the draft until Save.
  Road bridges block all crossings and omit crossing controls. Full deck width is
  combined lane width divided by the catalogue usableDeck fraction (default 1).
  max_width_m limits combined lane width; reject over-limit edits before mutation.
  Primary/secondary/pillar share the primary-derived X factor.
  Road-bridge SURFACE_VERTICAL_OFFSET is hidden catalogue geometry: finite
  signed metres above the deck origin, absent means zero. Preserve it on Save
  and replace it with the selected type's value on a type change. It is separate
  from DECK_VERTICAL_OFFSET pillar support depth. NativeViewer raises the lane
  course and attachments, without an additional fixed structural-model drop.
  Generated road-layout icons do not require icon_basic.png.
  Footpaths use bare lane blocks because the current parser reserves
  ROAD_LAYOUT_START/END for roads and road bridges. Publish builds the validator
  from the launcher-owned NativeSupport reader library. No build inputs may come
  from another WorldOverhaul source checkout. Update the owned parser deliberately
  when formats change; never silently save if the helper is missing, times out or
  rejects the candidate.

- Road bridges expose BRIDGE_MAXIMUM_GRADE (percent, zero allowed) and
  BRIDGE_MINIMUM_RADIUS (metres, strictly positive, curved types only) in Advanced
  edits. No maximum-radius control. Display defaults from template/native type
  metadata and the shared editor fallback contract; serialize missing visible
  defaults on Save. Hide the legacy MAX_SLOPE_COMPONENT/MAX_SAMPLE_TURN_ANGLE.
  Enforce catalogue maximum speed, derive residential category from pedestrian
  access and regular/electric subcategory from lane supports. Bridge icons reuse
  Mid-era road icon artwork with the full icon_stamp composited last at 96x96;
  no manual icon action or model/texture section in the ordinary bridge editor.
  Rail bridges display the selected rail class's bridge limits read-only;
  never write these tokens into a rail-bridge definition or edit shared profiles.
  A road bridge with the active IS_RAMP presence flag has only Basic settings
  and Construction cost: no layout editor, advanced section or model editor.

- PNG icon picker accepts square images only (1–4096px, up to 8 MiB). Prepare
  icons internally as 96x96 RGBA with an 8px transparent border, fitting visible
  artwork within 80x80 without stretching. Trim pre-existing transparent margins
  to avoid double padding. Preview prepared bytes; import only on Save.

- `is_dev=1` in config/launcher/settings.ini enables development mode. In that mode,
  skip Workshop component manifests/copying/updating/removing files and their
  release-hash validation, even for forced refresh. Installer Apply also checks
  the file before staging. Keep Steam content/subscription handling and local
  launch validation. Never add the active flag to normal release defaults.

- `dll_allowed=1` is an opt-in boolean in config/launcher/settings.ini.
  Settings exposes an enable-third-party-DLL-support checkbox that persists this
  flag with normal write-conflict and busy-operation guards. Everyone can browse
  Third-party DLLs under Components. List registrations whose IDs are absent from
  the selected release catalogue and count their enabled flags. The opt-in allows
  imports and enable/disable changes. Import standalone native
  x64 Loader components into bin without overwriting existing files; register
  enabled with a loadOrder after existing components. Protect packaged and
  launcher-managed registrations. Inspect candidate PE files and exports only;
  never execute or load a selected DLL to check compatibility. Static checks do
  not prove dependency resolution, ABI compatibility or runtime behavior.
  Enable/disable changes apply at the next game launch. Keep the flag absent
  from active release defaults and preserve unrelated configuration content.

- Infrastructure dropdown filters derive from active definition directives, combine
  with text search, reset pagination, and expose removable chips in the search
  area. Status supports Enabled/Disabled for every family. Reuse those facets
  for card tags; never infer capabilities from display names.

- Definition editing is an inline launcher page, not a modal window. Hide and
  collapse the Play footer while editing, restore it only on Home, and return
  Save/Cancel to the family list. Sidebar navigation discards unsaved edits.
- The Building editor launcher navigation entry was removed by user request;
  do not reinsert it from defaults or older navigation files. The retained
  Building editor integration is the deliberate exception to the inline rule: it
  opens the standalone BuildingEditor in a separate resizable window (handed the
  launcher's game root, live-or-cached Steam inventory and session log), never
  inside the launcher shell. Keep inline definition editing and the Building
  editor page distinct; the editor window reuses on a second open and the
  launcher's close guard defers to `EditorWindow.TryCloseAsync()` when it has
  unsaved edits.
