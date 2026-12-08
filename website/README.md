# Launcher feed backend

GitHub Pages serves the public launcher feeds from the private `PresFox/WorldOverhaul-Launcher` repository. The Pages workflow stages the two JSON documents and the index page from `website/site`.

| File | Purpose |
| --- | --- |
| [version.json](https://presfox.github.io/WorldOverhaul-Launcher/version.json) | Schema 5 launcher and component packages, Workshop requirements and exclusions, backend settings and optional banner |
| [news.json](https://presfox.github.io/WorldOverhaul-Launcher/news.json) | Home news and release announcements |

## Release data

The two keys in `branches` are `stable` and `beta`. Each has a `components` object keyed by component ID. Core supplies the root Loader and its own component DLL. Other component DLLs install at their registered paths in `bin/` or `bin-exp/`. Both channels begin with Core, Infrastructure, Diagnostics and Dronecam. Each DLL entry records its installed path, numeric version and SHA-256. The initial snapshots use the five binaries from the development installation.

A component with `published: false` describes a development snapshot. Its DLL versions and hashes are useful before its Workshop package is published. Leave unknown Workshop IDs and package versions empty. Promote a component only after the actual Workshop item, package version, manifest and binaries agree. A channel with any unpublished component is unavailable for player installation. Development mode can continue to use local components.

`launcherPackage` identifies the launcher Workshop item used by both channels. Supply its `workshopId`, three-part `version` and `manifestSha256` together when the package is published. Until then, leave all three fields empty. `backupBackendUrl` is empty until a public mirror serving the same schema is available. The optional banner and bug-report endpoint apply to both channels.

The shared Workshop rules are required at the top level of `version.json`.

| Field | Contents |
| --- | --- |
| `requiredWorkshopIds` | Required content items, each with `type` set to `content` and an `id` such as `"123"`. |
| `incompatibleWorkshopIds` | IDs of incompatible Workshop items, as decimal strings. Each ID must be unique across both content lists and distinct from every assigned runtime package ID. |

## News and announcements

Publish release announcements as ordinary items in `news.json`. The feed holds up to **100 items** and up to **1 MiB** of JSON. Give each item a unique `id` (up to 120 UTF-16 code units), a `title` (200) and a `summary` (20,000). A character outside Unicode’s basic multilingual plane, such as most emoji, counts as two units.

Write `publishedAt` with a calendar date, uppercase `T`, hours, minutes, seconds and a time zone. Use uppercase `Z` for UTC or an offset up to ±14:00. Fractional seconds may have one to seven digits, as in `2026-12-08T14:30:00.1234567+01:00`. The optional `articleUrl` and `imageUrl` fields accept HTTPS links up to 2,048 UTF-16 code units, without credentials or fragments.

## Publishing

Edit the appropriate file under `website/site` and run the following from the launcher repository root.

```powershell
python website/scripts/validate.py
python website/scripts/test_validate.py
```

[The Pages workflow](../.github/workflows/pages.yml) validates pull requests. A qualifying push to `main` or a manual dispatch validates the same files and deploys a Pages artifact. Verify the public documents without GitHub authentication after deployment. Installer and Steam Workshop publication are separate release operations.
