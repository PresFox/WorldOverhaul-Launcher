# Content catalogue editors

Infrastructure discovers its catalogues under `WorldOverhaul/vfx/infrastructure/content`. Core trees live under `WorldOverhaul/vfx/core/trees`. Each shared editor keeps its draft while the user moves between Appearance and Details. Appearance holds the assets, native preview and object controls. Details holds the name, other catalogue metadata and applicable construction costs. Saving an existing entry preserves its identity.

The editor uses the full launcher window. Select **Appearance** or **Details** in the top bar to switch pages. Model-based entries show their models at the upper left and their native preview at the upper right. The selected model’s materials sit below the model table. Asset-specific controls sit below the viewer, such as lamp positions, bridge limits or wire attachments. Choose **Next** to open Details, then **Save** to publish the entry. **Cancel** is available on either page.

The file table aligns each asset role with its file and action. Import results and validation messages appear directly below the header on either tab. On **Details**, each construction phase shows its quantity basis beside the phase name. Workdays, materials and their editable amounts share one row. Scroll that row horizontally in a narrow window. Use the **1920**, **1950** and **1980** buttons above the construction totals to view prices for that year. Switching price years leaves the recipe quantities intact.

| Catalogue files | Appearance and controls |
|---|---|
| `surfaces/surfaces.json` | Diffuse, specular and normal textures on two adjoining 4.6 m road lanes. Save captures the edited material in the native viewer for the catalogue PNG. |
| `lights/lights.json` | The viewer opens at midnight. Appearance shows the model dimensions in metres, triangle count and placement. Each lamp has position, colour, radius and strength controls beneath the viewer. Selecting a field highlights its lamp in the scene. |
| `props/props.json`, `barriers/barriers.json`, `tree_holes/tree_holes.json` | Roadside assets. A barrier can preview a run of sections at its placement spacing. The authored road top view has its own image. |
| `poles/tram_poles.json`, `poles/trolley_poles.json` | Road transit poles and their wire height. |
| `electricity/electricity.json` | Overhead pylons and underground cables, role and material variants, wire attachments and cable parameters. |
| `heating/heating.json`, `industrial_pipes/industrial_pipes.json`, `conveyors/conveyors.json` | Aboveground pipes and conveyors show their long and short sections joined on pillars. Select a row to edit that part in the assembly. The big heating pipe has an empty short model and shows its long section on two pillars. Underground pipes show the selected pipe or portal. |
| `foot_bridges/foot_bridges.json` | Opening a deck or pillar shows the footbridge that uses it. Its definition supplies the companion models. A part without a matching definition can be previewed on its own. |
| `plumbing/plumbing.json`, `fences/fences.json` | Select a part to edit its model, material and construction recipe. |
| `road_bridges/bridges.json` | The viewer draws the selected bridge type across a river between two banks. Straight bridges show primary spans and secondary end pieces. Curved bridges follow an arc using secondary sections. Select a deck, pillar or railing to edit its model and material. **Appearance** holds alignment, usable deck width and model offsets. In **Details → General**, set the maximum combined lane width and maximum speed. Each construction phase shows its resources and quantities in one row. Saving generates a catalogue preview from the assembled bridge. |
| `factory_connections/factory_connections.json` | Opens on the completed connection. A single ribbon uses the referencing definition’s width and the selected era’s gravel, edges, surface and arrows. Select a directional arrow to inspect one-way markings, a blueprint role to see the planned connection, or foundation or gravel to inspect that layer. |
| `junctions/junctions.json` | Select a traffic light, priority road sign, give way sign or pedestrian crossing signal to see it close up. **Road markings** frames the markings across the junction. **Reset view** shows the full junction. Each model row has X, Y and Z placement controls in metres. Moving a signal head carries its lamps with it. For an era without crossing signals, select the pedestrian pole or head and add its model to begin one. Saving captures the full junction from the overview. |
| Core `trees.json` | Tree model, seasonal materials and forestry settings. Seasonal species offer Grow, Fall and Winter in the preview. |

Under **Element settings**, the car icon groups **Wait**, **Pause (optional)** and **Go**. A crossing also has a pedestrian group with **Wait** and **Go**. Selecting a phase lights only the lamps listed in its table. For example, on the Mid native crossing, **Pedestrian Go** lights the left and right green lamps. Edit each lamp’s face and X, Y and Z offsets in metres. **Choose emissive DDS** applies to the selected group and phase in this era. Choosing a texture in an empty phase adds its first lamp. Use **Signal glow** below the lamps to adjust the head’s glow. A crossing group with an explicit glow uses its own value.

Choose **Road markings** to change the pedestrian crossing, stop line and give-way teeth for the current era. Each row accepts PNG, JPEG or DDS. Landscape images rotate 90° clockwise during import. The viewer shows the draft textures on the junction. Save the catalogue entry to publish them. A missing texture leaves its marking unpainted.

## Open an existing asset from the command line

Run the installed launcher with `--edit-asset <catalogue> <asset>`. For example, from the WorldOverhaul folder:

```powershell
.\worldOverhaul.exe --edit-asset surfaces Brick
```

The asset can be its catalogue reference (for example, `brick_lane_3`) or a unique display name. Enclose names containing spaces in quotes. The catalogue is the JSON filename without its extension, except that road bridge types use `road_bridges`. Add `--game-root "<game directory>"` to select another installation.

The command opens the asset on Appearance. Shared assets keep their usual save confirmation, and native electricity models open as editable copies.

The model table lists each part's filename, measured dimensions and triangle count. Click a model to outline its row and see its **Material settings** in the lower-left corner. For road bridge types the complete bridge stays in view while you work on the selected part. The **Submaterial** dropdown lists the names in the selected MTL, even for a single named block. The selected block shows the texture files referenced by the material. Infrastructure model editors also offer strength adjustments. For trees, select a season to inspect that season's material and maps.

In the light editor, XYZ shows the world position stored in the NMF. For a model with multiple objects, the first drawable object's world origin is the reference. Type coordinates or use the arrows to move the whole static model and its lamps together. White axes meet at world zero in the preview. The catalogue's placement height is independent of the model coordinates. To move a single lamp, edit its own XYZ fields. Y sets height.

In the light editor, **Next** opens Details. **Save** generates a side image and a scaled top image for each distinct era appearance and publishes them with the light. An era set to **Use Mid appearance** shares Mid's previews.

## Rail classes

Open **Infrastructure → Asset editors → Rail classes** and select a class. **Appearance** shows its track, regular and chain signals, and the equipment selected by the class. Select ballast, rails, sleeper model, sleeper material, overhead wires, catenary poles, signals or tram poles to inspect that part. **Overview** frames the full railway again. The era selector changes the appearance used for inspection and editing.

The selected section exposes its catalogue choice and the controls for that asset. For example, the sleeper model has a model importer, ballast has texture slots, and catenary has mast placement and wire attachment coordinates. Changing a railway asset stages a class-specific catalogue copy. Tram poles belong to the shared road-tram catalogue. Selecting a tram pole displays it next to the track, and saving an edit updates its shared entry for the selected era.

**Details** holds the class dimensions, operating limits, compatibility and required construction phases. **Save** validates the staged class and its edited assets together. To open a class directly, use `worldOverhaul.exe --edit-asset rail_classes CONVENTIONAL_WOOD`. Use the profile ID when two classes share a display name.

## Replace a catalogue model

Choose **Edit texture** in **Material settings** to open the model dialog with the selected model, material and submaterial loaded. Pick the texture you want to change and apply it to the draft. Save the catalogue entry to publish the edit.

**Change model** and **Add model** open an empty import window for the selected part and appearance. Choose a GLB to generate the NMF and its same-name game MTL from the embedded materials. For an OBJ, you can select a Wavefront MTL to convert. For an NMF, you can select a game MTL. You can also build the material by selecting a submaterial and assigning its diffuse texture in the table. Specular and bump maps are optional.

The texture table accepts PNG, JPEG and DDS. Each map can be square or have a power-of-two aspect ratio in either orientation, such as 512 × 1024 or 2048 × 512. The editor converts image inputs to game DDS. A 1024 × 1000 image fails validation and the previous selection stays in place.

**Use model** attaches the replacement to the open catalogue draft for preview and further editing. **Cancel** in the import window keeps the previous selection. Discarding the catalogue entry removes its staged files. Only **Save** on the catalogue entry publishes its model, material and textures in the entry’s asset directory and adds or updates its category JSON.

## Start a new item

Choose **Create new**, then **Start blank** to open an unnamed draft. **Copy definition** starts the same editor with the selected item’s assets. An amber exclamation mark identifies a required setting or appearance that needs attention. The corresponding tab carries the same mark. Hover over it for the reason. For model entries, choose **Next** to finish the details and save.

For a new era-enabled item, complete Mid and then select Old and Late. Each can have its own assets or use **Use Mid appearance**. Switching that choice off before saving restores that era’s draft. A tree with seasonal materials uses Grow, Fall and Winter instead.

A new surface needs a name and a diffuse texture. **Add texture** and **Change texture** accept PNG, JPEG and DDS. Choose an image with a 1:4 or 1:8 width-to-height ratio, such as 512 × 2048 or 512 × 4096. The editor rotates horizontal strips into portrait orientation and reports any conversion to game DDS. A diffuse image below 512 pixels wide or 2048 pixels tall after rotation shows a quality warning. You can still use it.

Custom specular and bump maps must cover the same strip as the diffuse map. For example, a 512 × 2048 diffuse and a 256 × 1024 bump both have a 1:4 ratio. The standard blank maps work with either ratio. To switch an existing surface to a different ratio, select **Use blank** on its custom companion maps, change the diffuse, then add the new companions.

You can preview the appearance before naming it. **Save** captures the native preview, publishes the new asset folder under `surfaces/` and adds its entry to `surfaces.json`. **Cancel** discards the draft and its imported textures.

## Materials, eras and costs

An entry’s asset directory is relative to the catalogue folder. Its model and material references are relative to that asset directory. Within an MTL, native-media texture directives resolve under the selected installation’s `media_soviet`. MTL-relative directives resolve beside the material. Some older catalogues also carry a `material_definition` array of MTL lines. The editor uses the entry’s referenced MTL and preserves the format expected by that catalogue when it saves.

Model material adjustments are scoped to the selected role, named submaterial and appearance. Diffuse and specular gains produce real MTL colour values. Normal strength produces a derived DDS and retains a copy of the original normal for later adjustments. Models that reference the same physical asset can have independent appearances when the catalogue gives them separate material fields.

Era-enabled records expose Old, Mid and Late. The game also reads `era.default` with eras disabled and as its fallback. Saving writes Mid into that slot. Old and Late keep their own assets and recipes. Construction amounts retain their authored quantity basis, such as a metre of span, a fence mesh quantity or a bridge support.

Infrastructure reads `$ADD_LINES` entries directly from `vfx/infrastructure/content/markings/markings.json`. The marking editor saves changes to the catalogue and its assets. The definition and marking editors leave any existing `config/infrastructure/_profiles/line_profiles.ini` untouched. Road definitions continue to own their exported asset copies and use their existing confirmation and propagation paths.

## Bridge type offsets

**Deck support depth** sets the distance in metres from the deck reference height down to the pillar tops. **Road surface offset** raises or lowers the driving surface in a road bridge definition. The type editor previews the structural models. Bridges with railing models also expose their left and right offsets from the deck centre. Edits take effect in the open draft and are written to the type's catalogue overrides on **Save**.
