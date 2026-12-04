# Editor load/save compatibility audit — 20 October 2026

## Original audit scope and evidence

Audit of current launcher source against development-installation definitions and catalogues. No source changes, builds, deployment or installed-definition saves. This report is the only new project file. Source review was supplemented by read-only inventory and in-memory calls against the existing `WorldOverhaul_build/mod-config-check/WorldOverhaul.Injector.dll`; those calls do not establish installed-launcher or live-game behaviour. No full Commit test was performed. Thus listing successfully is not a clean save round-trip certificate.

188 definitions across the ten routed families loaded with zero listing errors in the existing verification assembly: roads 18, road bridges 31, footpaths 7, foot bridges 2, rails 13, rail bridges 22, electricity 43, heating 6, pipes 12, fences 34. There are another 18 definition-bearing files in other directories (including connections) not covered by those routes. Tool additions are multi-entry files and were excluded from duplicate-singleton counts.

## High priority findings

### A. Save validator skips catalogue resolution

`native/definition_validator.cpp:46-49` calls `ParseDefinition` and asset binding directly. Production `../../src/infrastructureNew/infrastructure_registry.cpp:5083-5085` first calls `LowerCatalogueDefinition`. Catalogue selectors in foot bridges/plumbing, and heating/electricity model sets, therefore do not receive the required translation in the editor validator. Rebuilding this source alone would not fix the discrepancy. Profile validation at helper lines13-23 has the same direct-parse concern.

`DefinitionSaveCatalogueTests.cs:7-8` tests preparation only, not Commit. Asset cleanup (`DefinitionSave.cs:159,177`) trusts this helper's required-asset output; therefore correct dependency resolution must be part of the fix, not merely relaxing parser rejection. No incorrect asset deletion was performed or observed during this audit.

### B. Era-based lights fail to load

All eight current light groups put model, material, preview and lamps under their era blocks. `RoadContentLibrary.cs:65,302` requires root `preview`; the existing verification assembly reproduced `Missing preview.`. Edit (`:78-81,200-204`) and `RoadContentEditorDialog.cs:73-81,124-127` also use root fields. New light creation (`RoadContentLibrary.cs:70-72`) still produces the obsolete flat schema. Existing flat test fixtures do not cover this migration.

### C. Category writers can duplicate valid syntax

`InfrastructureDefinitions.cs:115-119` reads case-insensitively. `DefinitionDraft.cs:48,56-63` only handles suffix flags and replaces uppercase text case-sensitively. Native parsing also permits value syntax. In-memory reproduction using the verification assembly:

```text
$CATEGORY FENCE  -> $CATEGORY FENCE + $CATEGORY_FENCE
$category_fence -> $category_fence + $CATEGORY_FENCE
$CATEGORY_FENCE -> $CATEGORY_FENCE
```

Equivalent risk applies to subcategory. Current definition inventory found duplicate identical category flags in:
- `config/infrastructure/road_bridges/custom/road_bridge_concrete_643/definition.ini`
- `config/infrastructure/road_bridges/custom/road_highway_3lanes/definition.ini` (lines9 and126)

No duplicate subcategory was found in current single-definition files. The original producer of those two duplicates is not established. `RoadLayoutDraft.cs:355` preserves existing identical duplicates because it only invokes normalization when the first flag differs.

### D. Prefix token removal can corrupt newer directives

`AdvancedInfrastructureSettings.cs:23` (`SettingsTokens.Remove`) lacks a token boundary. `CoreSettings.cs:111` removes SKILL before SKILL_CONDITION. Exact .NET regex reproduction in memory:

```text
Before:
$SKILL SKILL_RAIL_CRANE 1
$SKILL_CONDITION SKILL_RAIL_CRANE TARGET_ALLOWS_RAIL_CRANE_TUNNELING
After:
_CONDITION SKILL_RAIL_CRANE TARGET_ALLOWS_RAIL_CRANE_TUNNELING
```

Current config inventory contains zero SKILL_CONDITION occurrences in367 files. This is a demonstrated compatibility defect for that new token, not proof of existing installed corruption. Fix the shared exact-token removal mechanism.

### E. Surface save replaces rendered previews even on unrelated edits

`SurfaceLibrary.Catalogue.cs:120` unconditionally regenerates the preview with `Preview(d.DiffusePath)`. `SurfaceLibrary.cs:253-261` converts diffuse DDS pixels directly to PNG. Rename or construction edits therefore replace the authored in-game-matched preview. Original previews should survive unrelated changes; appearance changes need the appropriate rendering path.

## Road/footpath semantic gaps

- Construction deltas are missing. `RoadLayoutDraft.cs:292,356-364` preserves every existing phase, even when surfaces/lights/poles change. This preserves manual costs but never subtracts the old selection contribution and adds the new one. `Recipe()` at201 is used only for new definitions without phases.
- Blueprint regeneration is absent from `DefinitionSave.cs:22-44`; lane/surface changes retain existing `blueprint.dds` and its token. Example: native road_asphalt.
- Matching bridge creation loses light catalogue identity: `MatchingBridge.cs:53` does not copy `CatalogueId`. Export at `RoadLayoutDraft.cs:286-289` falls back to MODEL/MATERIAL/LAMP blocks, losing the era-aware link.
- Layout block reconstruction drops unrecognized directives outside lane blocks: `RoadLayoutDraft.cs:103-109,367-374`. Current files use only the recognized ADD_LINES there, so this is an identified future-token loss path, not a current named lost token. Unknown lane tokens are retained in Extra. Comments inside rebuilt blocks are lost; marking configurations collapse to one outside and one interior style.

## Generic editor gaps

- Changing an electricity model writes only that selector (`InfrastructureEditorPage.cs:208-217`), leaving a potentially incompatible ELECTRICITY_VARIANT. The UI has no variant selector to repair it; catalogue lowering uses the old variant with the new model.
- Additional families are not routed by `InfrastructureDefinitions.cs:9`: airports, cableways, conveyors, factory connections, industrial pipes, foot tunnels and road tunnels. Some mappings already exist in DefinitionCatalogueReferences but are unreachable through the family list.
- Unknown top-level directives generally survive because DefinitionDraft starts from source text. Missing controls are distinct from loss: SAMPLE_DISTANCE, TEXTURE_V_SCALE, MAX_CROSS_SLOPE_ANGLE, PORTAL_TERRAIN_THRESHOLD, PILLAR_STACK_LIMIT, MAX_RUN_LENGTH, TRACK_VERTICAL_OFFSET and other newer fields are not fully exposed.

## Content and settings coverage

| Editor | Result |
|---|---|
| Surfaces (24) | Unknown top-level JSON retained; preview overwrite defect above. Phase metadata preservation is positional: removing an earlier phase may lose unexposed metadata on a later one (`SurfaceLibrary.cs:349-355`). |
| Lights (8 groups) | Era migration blocks loading and editing; new entries use obsolete schema. |
| Props (11) | Existing flat schema loads; cloning preserves unknown fields. Creation still offers tram/trolley despite relocation to transport catalogues. |
| Markings (5,4 editable lines) | Existing JSON cloned, blueprint and unknown fields retained. Direction arrow deliberately excluded. Generated profile is authoritative output. |
| Electricity (41) | Existing clone-based save retains variants, construction and unknown fields. Prior isolated tests cover save/reopen; this audit did not repeat saves. |
| Rail classes | Existing blocks preserve added directives, but controls cover older fields. New profiles lack the newer catalogue selections/settings; current-profile creation validation needs coverage. |
| Core phases/skills | Shared prefix-removal corruption path above. |
| Infrastructure settings | Unknown directives retained. Malformed known lines can be missed and a second token appended (`InfrastructureSettingsConfiguration.cs:6,11,18-20`). |
| Traffic/tool settings | Unknown directives retained. Known-value inline comments can be rejected or stripped (`SettingsTokens.Read/Set`, TrafficSettingsDraft.Validate); not completely lossless. |
| Third-party config pages | Changed-key updates preserve unrelated content, encoding and newlines; no clear new defect found. Existing parser/document/headless suite covers this. |

## Recommended repair order

1. Reuse production catalogue lowering in save validation, verify dependencies before cleanup.
2. Make classification read/write/removal share exact-token, case-insensitive semantics; preserve comments and remove existing duplicates deliberately.
3. Migrate light content editor to era groups and protect authored surface previews.
4. Preserve opaque directives in reconstructed blocks; repair matching-bridge light identity and model/variant transitions.
5. Complete construction delta and blueprint generation paths.
6. Add missing-family/new-field controls and real-catalogue round-trip tests, including Commit against isolated fixtures.

All code references without a prefix are relative to this report's GuiInjector directory. The findings above describe the original audit; see the repair record below.

## Repair record — 20 October 2026

Implemented after authorization to fix the findings:

- Production save helper now constructs the existing catalogue snapshot, lowers selectors and validates asset/blueprint/domain bindings. Rail profiles bind current catalogue assets; staging includes their local rail DDS dependencies and detects external changes.
- Classification reads accept value and suffix forms case-insensitively. Save normalizes category/subcategory duplicates. Shared settings removal matches complete tokens; edits retain inline comments. Malformed known infrastructure settings reject rather than append another occurrence.
- Light content editor supports all four eras, preserves untouched era JSON/assets, and creates physical era copies. Airport lights may legitimately omit previews and streetlight anchors. Props no longer offer relocated tram/trolley types.
- Surface saves retain authored previews on unrelated edits; appearance edits share the editor rendering calculation. Unknown construction phase metadata follows its phase through reorder/removal.
- Road and footpath selection changes apply construction contribution deltas to existing totals; opaque layout/lane/phase extensions survive. Matching bridges retain light catalogue IDs. Edited road/footpath layouts generate blueprint.dds from authored surface blueprint DDSs. Negative costs are floored at zero if manually reduced totals are smaller than a removed contribution.
- Additional definition families are routed; newer scalar controls and electricity appearance selection are exposed. Rail-class creation inherits full profiles and its editor exposes current geometry/assets.

Verification output: WorldOverhaul_build/editor-audit-fixes (separate Debug output). Managed build: zero warnings/errors. Native definition validator built separately under WorldOverhaul_build/editor-audit-native.

Passed offline validation:

- Production native helper against copied definitions in 14 families: electricity, rails, rail bridges, foot bridges, heating, pipes, fences, airports, conveyors, industrial pipes, factory connections, road tunnels, foot tunnels and cableways.
- Shared token/settings/Core tests, classification variants/duplicate handling and real-catalogue rail-class create/save/re-save checks.
- Surface suite including actual catalogue preview roundtrip, legacy copied-material propagation, unknown metadata, invalid inputs and external changes.
- Light suite: all eight current groups and four eras, edit/copy/new, optional airport previews/anchors and conflicts.
- Road construction deltas, repeated/reverted edits, extension preservation and generated DDS decode.
- Current copied road, footpath and rail production Commit/reopen, required assets, second no-op save, and unchanged source INI hashes.
- Headless rail-class UI navigation, added controls and cancel/discard preservation.

No deployment, installed-definition/catalogue edits or live-game testing. Offline catalogue identity handles do not exercise C3D/rendering. Older broad content test fixtures still assume flat light entries and relocated tram/trolley props; the dedicated current-schema suite supplies the relevant coverage here.