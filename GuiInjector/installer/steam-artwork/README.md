# Steam artwork slots

Five PNGs are bundled and installed into `<InstallFolder>/steam-artwork/`. The
Windows custom actions and the Linux helper both read them from that installed
folder, so the MSI is the single source of truth and no separate Linux download
is required. The `.run` helper keeps its existing MSI-plus-embedded-Python
shape.

| file | Steam grid name (written by the installer) | intended use |
| --- | --- | --- |
| `cover.png` | `<shortcut id>p.png` | vertical/capsule cover |
| `landscape.png` | `<shortcut id>.png` | wide grid image |
| `hero.png` | `<shortcut id>_hero.png` | hero banner |
| `logo.png` | `<shortcut id>_logo.png` | transparent logo/wordmark |
| `icon.png` | `<shortcut id>_icon.png` | square shortcut icon |

`<shortcut id>` is the unsigned decimal shortcut id stored in the per-user
state file, never a SteamGridDB or store app id. The id and the recorded
artwork hashes live outside the WorldOverhaul runtime tree, so a clean release
does not invalidate them.

## Current contents

These are the final artwork files supplied from
`C:/projects/BlenderAssets/Artwork/steam/<slot>/final.png`, copied without
resizing or re-encoding. The `portrait` source maps to `cover.png`; the other
source folder names match their installed filenames. Dimensions and format:

- `cover.png` 600x900, opaque
- `landscape.png` 920x430, opaque
- `hero.png` 1920x620, opaque
- `logo.png` 1280x464 with transparency
- `icon.png` 256x256 with transparency

`make_placeholders.py` is retained as a development utility only. Do not run it
over these final assets when preparing a release.

## Ownership rules

The installer writes these files only into the selected user's
`userdata/<account>/config/grid/` folder, next to the shortcut it created. A
file the user replaced is never overwritten implicitly: the installer compares
the on-disk hash with the hash it recorded, and only an explicit restore action
(or a first install) writes over it. Uninstall removes only artwork whose hash
still matches the recorded installed hash.
