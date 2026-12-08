# Launcher feed backend

GitHub Pages serves the public launcher feeds from the private `PresFox/WorldOverhaul-Launcher` repository. The Pages workflow stages the four JSON documents and the index page from `website/site`. The source tree, build artifacts and local settings stay outside the published directory.

| File | Purpose |
| --- | --- |
| [version.json](https://presfox.github.io/WorldOverhaul-Launcher/version.json) | Schema 5 launcher release and Stable/Beta component catalogues |
| [workshop.json](https://presfox.github.io/WorldOverhaul-Launcher/workshop.json) | Schema 4 shared content requirements and incompatibilities |
| [news.json](https://presfox.github.io/WorldOverhaul-Launcher/news.json) | Home news |
| [updates.json](https://presfox.github.io/WorldOverhaul-Launcher/updates.json) | Release announcements |

## Release data

The two keys in `branches` are `stable` and `beta`. Each has a `components` object keyed by component ID. Core supplies the root Loader and its own component DLL. Other component DLLs install at their registered paths in `bin/` or `bin-exp/`. Both channels begin with Core, Infrastructure, Diagnostics and Dronecam. Each DLL entry records its installed path, numeric version and SHA-256. The initial snapshots use the five binaries from the development installation.

A component with `published: false` describes a development snapshot. Its DLL versions and hashes are useful before its Workshop package is published. Leave unknown Workshop IDs and package versions empty. Promote a component only after the actual Workshop item, package version, manifest and binaries agree. A channel with any unpublished component is unavailable for player installation. Development mode can continue to use local components.

The shared installer entry is `injector`. The shared launcher Workshop item is `launcherPackage`. An unpublished installer or launcher item has empty fields. `releaseUrl` is the public release page when available. `backupBackendUrl` is empty until a public mirror serving the same schema is available. The optional banner and bug-report endpoint remain shared across channels.

## Publishing

Edit the appropriate file under `website/site` and run the following from the launcher repository root.

```powershell
python website/scripts/validate.py
python website/scripts/test_validate.py
```

[The Pages workflow](../.github/workflows/pages.yml) validates pull requests. A qualifying push to `main` or a manual dispatch validates the same files and deploys a Pages artifact. Verify the public documents without GitHub authentication after deployment. Installer and Steam Workshop publication are separate release operations.
