# Content catalogue contract

Runtime root: `WorldOverhaul/vfx/infrastructure/content`.

| Category | Authoritative file | Entry array |
|---|---|---|
| Surfaces | `surfaces/surfaces.json` | `surfaces` |
| Lights | `lights/lights.json` | `lights` |
| Props | `props/props.json` | `props` |
| Markings | `markings/markings.json` | `markings` |

These are the only JSON files beneath `content`. Asset directories contain models,
textures, previews and generated materials, not individual entry JSON files.
`asset_directory` resolves relative to the category directory; entry asset filenames
resolve relative to that directory. Marking assets resolve directly under `markings`.

- Common identity: `id`, `name`, `source`; explicit `native: false` permits deletion.
- Surfaces: diffuse/spec/bump, material and preview assets, render channel,
  `construction_phases` and construction metadata.
- Lights: model/material/textures/preview, `dimensions`, `lamps` with
  `offset_x`, `offset_y` (height), `offset_z`, `radius`, and inline construction.
- Props: `type` (`barrier`, `tram`, `trolley`, `other`), model/material/textures,
  `dimensions`, `preview`, `preview_top`, and inline construction. Pole entries
  include their lane token/render channel. The same props JSON also contains
  `lane_types` for default tram/trolley lane metadata and construction without a
  selected pole; no external special-lanes catalogue is needed.
- Markings: token, preview, colour/style, texture, width, stripe and gap lengths.
  Direction arrows are texture entries rather than `$ADD_LINES` profiles.

`material_definition` is an ordered JSON array of MTL lines. It owns all material
values, texture slots, submaterials and otherwise unknown directives. Existing MTL
files are derivatives; they must not override JSON when editing or exporting.
Explicitly importing an MTL captures its complete definition into JSON. Generated
MTL texture references are rewritten together with copied textures. Native-media
texture references resolve under the game's `media_soviet` directory.

The marking INI at `config/infrastructure/_profiles/line_profiles.ini` is a generated
runtime derivative of markings JSON. Editable construction data is inline, not an
external `special_lanes.json` reference. Unknown entry and root metadata survive
catalogue saves, including `lane_types`; external edits prevent stale drafts saving.

Parser fallback assets (track DDS files, default poles, wires and similar defaults)
remain directly under `vfx/infrastructure`. They are not moved into this library.
Road definitions continue to own their exported asset copies; catalogue updates
use the existing confirmation and propagation paths.
