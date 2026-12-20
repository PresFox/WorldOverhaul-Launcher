## Settings comparison (20 December 2026)

The standalone updater supports single-file [`compare`](../../GuiInjector/COMPONENT_PACKAGES.md#launcher-settings)
in normal updates and authenticated one-time migrations. It verifies the
packaged defaults against the manifest and merges by key and section. Local
values survive, missing keys receive defaults and unsupported keys are
removed. A missing file receives the complete defaults. An existing file
is checked for concurrent changes before replacement.

Older launchers reject `compare` in a normal manifest before starting the
updater. Upgrade the launcher reader first. An authenticated `migrate.json`
requires an updater that understands its operations and runs only on an
installation without the migration marker.

The isolated x64 Release updater passed 202 self-tests and 32 offline process
checks using a stand-in parent. Both manifest paths covered preflight failure,
preserving player values, removing unsupported keys and retrying an update.
No live Workshop update or game installation was involved.

## Proton shortcut repair (19 December 2026)

After verifying the parent and update package, the non-elevated updater checks
the current installation's Protontricks script before it signals readiness.
The old session may end when the launcher closes. Only the next invocation
uses the repaired command. The new updater must actually start to do this.

The [repair](../../InjectorUpdater/src/proton_shortcut.cpp) derives the
installer's `launch-<key>.sh` name from the game path and Steam app ID. It
matches the ownership marker, launcher, game, prefix and command. It edits
the existing file in place, keeping byte offsets and executable permissions.
The manifest cannot supply the shortcut path or replacement text. Missing,
inaccessible or unrecognized wrappers do not block the update. Check
`logs/updater/updater.log` for the outcome.

The shared desktop, menu and Steam shortcut now runs
`wine ./worldOverhaul.exe` followed by `"${WINESERVER:-wineserver}" -w`
inside Protontricks. Other processes in the same Wine prefix can extend
this wait. The installer and plain Wine launch commands are unchanged.

An isolated x64 Release build passed 189 updater checks. Temporary copies
from the installer covered the reported layout and quoted library names.
Ten simulated Wine path cases passed. In Ubuntu under WSL, both native
and Flatpak script forms passed a wait check and propagated launcher and
wait failures with stand-in runners. A live Workshop update under Proton
with the repaired script remains unverified.

## Shared release version (12 December 2026)

The [launcher release preset](../../tools/BUILD_SCRIPTS.md#launcher-release-preset)
supports `-DWORLD_OVERHAUL_LAUNCHER_VERSION:STRING=x.y.z`. One version now
selects the updater resource, launcher apphost, Injector DLL and generated
baseline. The CMake packaging script checks all three binaries before
replacing a staged output. Deployment stays disabled.

Isolated builds produced file version 2.7.12.0 and product version 2.7.12
for all three binaries. The managed build reused existing native helpers.
The updater returned to 0.3.7.0 when the same build folder was configured
again without the override. The authored baseline stayed at 0.3.7.

## Recursive removal and replacement (12 December 2026)

The standalone updater processes these commands in order. The current managed
reader accepts them in an ordinary launcher `manifest.json`. To upgrade older
launchers, put the directory commands and new asset paths in the authenticated
`migrate.json` and keep the outer manifest compatible with the installed reader.
Replace the example digest with the SHA-256 of the named source file.

```json
[
  { "operation": "remove-dir", "destination": "vfx/launcher/obsolete" },
  { "operation": "create-dir", "destination": "vfx/launcher/empty" },
  {
    "operation": "copy",
    "source": "payload/vfx/launcher/startprices.json",
    "destination": "vfx/launcher/startprices.json",
    "sha256": "<64 hexadecimal characters>"
  }
]
```

`remove-dir` deletes a named directory and all its contents at any level
below WorldOverhaul. A missing directory succeeds. The destination must be
a relative directory path. The installation root, absolute paths, traversal,
wildcards, files and linked entries are rejected. The running updater and
the Workshop source must stay outside the removal tree. The ready handshake
has finished by apply time. A reset covering the active updater log sends
logging to a temporary file. The updater writes its receipt after the commands.

To replace a tree, remove it first, then create the same directory or copy
files into it. The updater checks the tree before handoff and checks delete
access after the launcher closes. `copy` already replaces existing files and
checks the resulting bytes. Recursive removal has no rollback. Do not clear
a tree containing player settings or content that should survive. A failed
apply can leave partial changes, so migration commands must tolerate retries.

The standalone Windows x64 Release build used local version 0.3.11 in
`_WODEV/build/launcher/standalone-updater-migration/Release`. The build
also keeps the test-only timeout argument out of production elevation requests.
Added cases for nested and top-level resets, overwrite, locked files, junctions
and retry. No tests were run. No installation or publication.

## Creating directories (12 December 2026)

The standalone updater accepts this operation in the selected instruction list.

```json
{"operation":"create-dir","destination":"reports/empty"}
```

The destination is relative to the WorldOverhaul installation. The updater
creates missing parents and leaves an existing directory and its contents alone.
Preflight checks the path without creating it. A file in the way, a link,
an unsafe path or a conflict with a file operation stops the update.
The directory may be listed before or after operations on files inside it.

Use `create-dir` in `migrate.json` for a one-time upgrade. Older managed
launchers reject this operation in `manifest.json`.
The isolated version 0.3.10 x64 Release updater compiled with zero warnings
and errors. Directory and migration cases were added but not run. No deployment.

## One-time Workshop migration (12 December 2026)

The standalone updater still accepts the same launcher arguments. The feed,
ready handshake and receipt identify the SHA-256 of the package's `manifest.json`.
Only the updater selects the instructions to apply.

| Installation and Workshop package | Instructions |
|---|---|
| A regular `WorldOverhaul/.migrated` file exists, even if empty | Run `manifest.json`. Ignore migration instructions across all branches and versions. |
| No marker and no migration supplied or declared | Run `manifest.json`. Leave the installation eligible for migration. |
| No marker and an authenticated package-root `migrate.json` | Run only the commands in `migrate.json`. |
| No marker and a missing declared migration, unlisted file, hash mismatch or invalid migration | Stop before handoff. Do not fall back to normal commands. |

Use the same schema 1 injector format, branch, version and minimum installer
version in both documents. Generate the complete migration first. Put one copy
entry like this in the normal manifest, substituting the SHA-256 of the final
`migrate.json` bytes for the placeholder.

```json
{
  "operation": "copy",
  "source": "migrate.json",
  "destination": "include/migrate.json",
  "sha256": "<64 hexadecimal characters>"
}
```

The migration must leave the ordinary launcher files in the state expected
by the normal manifest for the launcher's installed-file check. Do not put
the above copy in the migration itself. The updater handles that record.
An existing marker skips interpretation of the migration. Files still listed
as ordinary copies must remain available and pass their hashes.

After all migration commands succeed, the updater writes `.migrated` atomically
with the migration hash for diagnostics. Only its presence matters. Both
manifests are forbidden from modifying the marker. The updater then stores
`include/migrate.json` and commits its normal receipt. An interruption before
the marker can leave partial changes, so commands must be safe to repeat.
An interruption after the marker allows a normal repair without repeating
migration. The updater rechecks selection after the launcher closes.

The isolated Windows x64 Release build used local version 0.3.10 in
`_WODEV/build/launcher/standalone-updater-migration/Release`. Added process
fixtures for interruption, retry, repeat updates and invalid packages.
Tests were not run. No deployment, publishing or release baseline changes.
The Workshop updater must have a higher file version than the installed one
for older launchers to pick it up.

## Standalone updater file destinations (12 December 2026)

The native updater accepts schema 1 `copy`, `remove` and `appendSetting` for
individual files relative to the WorldOverhaul installation, including root
files and nested assets, tutorials, component binaries and configuration.
Missing parent folders are created for writes. An explicit copy replaces the
entire target file and a removal deletes it. To preserve player choices, use
`appendSetting` with an empty section for flat key=value files. Only an append
to `config/launcher/settings.ini` imports the old launcher settings first.

The updater reserves its executable name, the installer baseline, its receipt,
active log and ready file. Relative paths, link checks, hashes and the existing
handoff remain required. Wildcards are unsupported. Use `remove-dir` for a
recursive removal and `remove` for a file.

The standalone Windows x64 Release build compiled in
`_WODEV/build/launcher/standalone-updater/Release` with a local 0.3.9 version
override. The launcher release baseline is unchanged. No tests, installation or
publication ran.

## Launcher settings relocation (2026-11-16)

appendSetting targets config/launcher/settings.ini exclusively. Its section
must be empty and value must be an explicit string (empty allowed); token keys
and null presence flags are rejected. Keys are ASCII letters/digits/underscores
starting with a letter, matched without case and written lowercase. Additions
use key=value, retaining existing values, comments, BOM and newline style.
Copy/remove still cannot replace settings wholesale.

Before an append can create the new file, the updater carries forward existing
root injector.ini (or the earlier config/gui_injector/injector.ini fallback).
It converts tokens/flags once, retains the source untouched, and installs the
converted file with a no-overwrite move so existing new settings always win.
Legacy and destination paths retain link-free validation. This prevents the
updater from hiding existing choices with a newly appended defaults file.

Isolated RelWithDebInfo build (version 0.3.8) passed 139 native self-checks,
including path ownership, append format, migration, existing-file precedence,
source byte preservation and nested settings creation. Static Win32-only CRT
dependencies verified. Build command: build-updater.ps1 -Configuration
RelWithDebInfo -Version 0.3.8, BuildRoot
WorldOverhaul_build/launcher-settings-20261116/updater-build and OutputRoot
WorldOverhaul_build/launcher-settings-20261116/updater-output. EXE/PDB are under
updater-build/RelWithDebInfo. No deployment, launcher/game launch or publication.

## Read-only update destinations (2026-10-13)

CopyFileReplace and atomic settings/receipt writes now share read-only-aware replacement. They clear only READONLY, preserve other destination attributes, make copied read-only source payloads writable, and restore the original destination attributes if replacement fails. Cleanup preserves the original Win32 error. Failed read-only removal also restores original attributes. No ACL or installation-wide attribute changes.

Validation: Release and test-hook builds passed 127 self-checks; 85 isolated Windows process checks passed (including duplicate launchers). Tests cover read-only sources/destinations, hidden flag preservation, atomic settings writes, locked-file failure/content/attribute restoration and removal. Release artifact: WorldOverhaul_build/updater-readonly-output/worldoverhaul_updater.exe, temporary version 0.3.8. Publication must stamp a newer three-part release version so existing 0.3.8 launchers refresh it. No deployment/publication or live Wine/Proton validation.

## Additional launcher instances (2026-10-13)

After verified parent handoff and exit, the updater revalidates the package, enumerates launcher processes, matches the full executable path to this installation, terminates matching extra instances and waits for exit before applying files. Other installations remain untouched. Process inspection/termination failures abort before file replacement. Toolhelp and process handles are shared by Windows and Wine/Proton within the active prefix; no wineserver shutdown or host-wide process killing. The initiating parent still exits normally under the existing handshake.

Validation: test-hook RelWithDebInfo build, 115 self-checks and 85 Windows isolated process checks passed, including an extra launcher holding a destination DLL and an unrelated installation left running. No live Wine/Proton validation, installation deployment or Workshop publication.

# Injector updater status

## Direct Workshop updates (2026-10-10)

- Independent native static-CRT updater; existing CLI, structured ready handshake and success receipt remain compatible.
- Verifies manifest digest, declared payloads/hashes, version/baseline, parent identity and safe paths before readiness. Waits for the parent to exit, then repeats package verification and applies copy/remove/appendSetting directly in manifest order from Workshop.
- Source and destination hashes checked around every copy. Receipt is written last only on complete success; then launcher restarts.
- No staging, backup, rollback or journal recovery. Old transaction.json and work/backups are ignored and preserved. A failed/partial update can be retried directly. Exit 7 is apply failure. Shipping updater displays the exact failed operation/error after parent exit.
- Existing launcher-only manifest schema and cache/root/reparse boundaries retained. Updater is an extra unlisted Workshop root file, refreshed separately by launcher FileVersion comparison. Launcher manifests cannot copy/remove the updater; native updater has no updater-package hash gate or self replacement.
- Validation: optimized RelWithDebInfo self-tests (115 checks) and isolated process fixtures (79 checks), all passed (parent-held DLL, stale journal, interrupted retry, changed package, timeout, identity, hash, junction and restart cases). Build/test artifacts under WorldOverhaul_build/updater-unlisted; no runtime deployment or live game test.

2026-10-11 diagnostic Wine updater: optional INJECTOR_UPDATER_DIAGNOSTICS CMake flag adds before/after verification/hash/copy/write-probe traces, immediate log flushes, and an unhandled Windows exception filter recording code/address/RIP/RSP to the active log. Diagnostic logging is file-only (no stderr writes after launcher handoff), intentionally testing output-stream lifetime as a possible factor, not a confirmed cause. Normal builds retain stderr behavior. Test hooks OFF. RelWithDebInfo version 0.3.8 build passed 115 self-checks. Tester ZIP at diagnostics/updater-wine-20261011/updater-wine-diagnostic.zip; matching EXE/PDB retained beside it. EXE SHA256 5577c7e9d62e5591e1cf5d0b64e8fe9f7084566c4258070904196881c4082e01. No deployment, release package change or Wine execution. External kills/hangs are not caught; Wine stderr is not captured by this build.
2026-10-11 manual Wine script now detects one open launcher's installation from PE mappings, prefix from its environment, and runner preferring the process executable/preloader over inherited WINELOADER. Retains selected runtime environment only, refuses ambiguity/inaccessibility. Updated diagnostic ZIP; bash syntax and Linux proc fixtures passed under Ubuntu WSL. No live Wine or tester installation execution.

Manual script revision 2: corrects inherited protontricks wrapper priority and WINELOADER routing, logs every stage and helper exit/stdout with Wine diagnostics instead of silent set-e exit. Supplied as manual-updater-test-v2.zip. Bash syntax plus Linux proc/ambiguity and helper-failure fixtures passed (2 tests). Tester observation proves old script stopped before updater invocation; Wine root cause remains unconfirmed.
Manual script revision 3: one valid host context no longer vetoed by an inaccessible additional mapping (tester /steamapps path). Logs ignored candidates; multiple usable contexts still rejected and Windows helper identity checks retained. Linux fixture regression and bash syntax pass. No live Proton validation.
