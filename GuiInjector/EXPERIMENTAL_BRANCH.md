# Experimental runtime distribution

The launcher has one update channel, independent of Stable, Beta and Experimental.
For compatibility with already published schema-4 feeds, the universal launcher
payload is read from the existing `branches.stable.injector` slot. The beta injector slot
remains parseable for older clients but is not selected by this launcher.
Changing the mod branch does not select a different launcher. An old beta launcher
receipt migrates to the universal payload without changing the selected mod branch.

Preparation checks the launcher first. Only after that gate succeeds does
Experimental fetch `experimental.json`, next to the configured version feed URL
(and through the configured backup). Stable and Beta never request it.
Experimental feed errors block preparation; they do not fall back to classic DLLs.

## Experimental feed contract

Schema 1 has exactly `schemaVersion: 1` and a `components` object. Each component
uses the existing `workshopId`, `version`, and `dlls` fields. Each DLL entry has
`path`, `version`, and `sha256`. Component IDs are not restricted to classic
Core/Infrastructure. A `core` component must declare a DLL under `bin-exp/`, and
exactly one component must declare root `WorldOverhaulLoader.dll`.
The core binary name is taken from the package registry; `core.dll` is not hardcoded.

The component manifests must supply exactly one single-file `wo_packages.ini`
operation (`copy-only` or `update`, with its source and SHA256). It is reconciled,
not blindly copied. Every supplied registry binary must be declared in the feed.
Example registry structure (use the actual published binary names):

```ini
[loader]
debugMode=0

[component.core]
binary=bin-exp/wo_core.dll
delay=0
loadOrder=0
enabled=1
```

Updates track the previously supplied registry in launcher-owned preparation
metadata. They refresh supplied binary mappings while preserving third-party
registrations and local enabled/delay/loadOrder settings; core stays enabled.
Unknown local registrations cannot be silently taken over by a package.
Classic `configuration.ini` remains separate and is used again on Stable/Beta.
Inactive experimental files are retained when returning to a classic branch.

Third-party import/toggle requires Experimental plus `$DLL_ALLOWED`. Imports are
registered disabled in `wo_packages.ini`; static inspection requires the
experimental descriptor export, without executing the DLL.

`$launchDebug` on Experimental uses `WorldOverhaul_build_experimental/main` and
the core binary specified in the registry, with matching DLL/PDB files. It never
falls back to classic development binaries. `$IS_DEV` still skips package writes.

No experimental endpoint or Workshop packages are published by this source change.
Publish the compatible launcher first, then the actual experimental feed/payloads.
Preparation failures keep Play unavailable. The existing installer is not a full
filesystem transaction: interruption during file replacement can leave a partial
installation requiring Resync; it must not be launched manually in that state.

