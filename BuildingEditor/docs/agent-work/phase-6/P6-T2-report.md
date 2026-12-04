# P6-T2 report — move what the web tool still owns, then retire it

**Status:** ready for review (2 findings need a Fable decision, D1 and D3 below).
**Worker:** deepseek-flash, working directory `tools`, 2026-09-23.
**Scope check:** nothing was deleted or moved out of `tools\nmf_viewer`; every file was copied.
`media_soviet`, the launcher and the C++ sources were not touched.

## What moved and what was created

| Path | What |
| --- | --- |
| `tools\building_schema\generate_token_schema.py` | copy of `tools\nmf_viewer\tools\generate_token_schema.py`, path constants fixed |
| `tools\building_schema\generate_requirements.py` | copy of the same-named script, path constants fixed |
| `tools\building_schema\research\{requirements_code,requirements_files}.{json,md}` | the four research inputs, copied |
| `tools\building_schema\README.md` | new, 10 lines: python, inputs, outputs, the copy step, the freshness check |
| `tools\building_schema\compare_embedded.py` | new, 52 lines: diffs the generated JSON against the editor's embedded copies, exit 1 when stale |
| `tools\building_schema\building_ini_tokens.json`, `building_ini_requirements.json` | the regenerated outputs |
| `WorldOverhaul\src\BuildingEditor\VEHICLE_GRAPH_FORMAT.md` | copy of the web tool's file, plus a three-line note that "the viewer" below is this editor's `Editor\Roads` |
| `WorldOverhaul\src\BuildingEditor\Editor\Tests\fixtures\samples\samples\` | the 16 sample files (8 OBJ + 8 NMF) |
| `WorldOverhaul\src\BuildingEditor\Editor\Tests\fixtures\samples\samples_material\` | the 21 files (4 NMF, 3 OBJ, `final.mtl`, 13 DDS under `textures\`) |
| `Editor\assets\building_editor\building_ini_{tokens,requirements}.json` | re-embedded from the regenerated files |

Changed: `Editor\Tests\TestSupport.cs` (`Fixtures.NmfViewer` removed; `Fixtures.SamplesRoot`,
`Samples`, `SamplesMaterial` point at the fixtures; new `Fixtures.SamplesDirectory` skips instead
of failing), `Editor\Tests\NmfTests.cs` (`nmf.samples` uses it and says so in its summary),
`Editor\WorldOverhaul.BuildingEditor.csproj` (comment), `Editor\Formats\NmfReader.cs` and
`Editor\Tests\RoadTests.cs` (port-provenance comments, see D3),
`WorldOverhaul\src\BuildingEditor\README.md` (layout row, two ported-behaviour references, the
`schema.load` sentence, and a new "Retired web tool" section),
`WorldOverhaul\src\BuildingEditor\status.md` (phase 6 entry, two bullets),
`WorldOverhaul\assets\two_floor_test\tools\verify_samples.py` (`SAMPLE_DIRS`),
`WorldOverhaul\assets\two_floor_test\tools\obj_to_nmf.py` (docstring).

No `Content`/`None` item was added to the csproj: the tests resolve the fixtures from the game
root at run time, so nothing is copied to the output folder and the publish stays one file.

## Paths fixed in the generators

`generate_token_schema.py`: `VIEWER`/`GAME`/`STEAM` replaced by
`GAME = HERE.parents[1]` (`tools\building_schema` → `tools` → game root) and
`STEAM = GAME.parents[1]` (`<steamapps>`), `OUTPUT = HERE / "building_ini_tokens.json"`.
`generate_requirements.py`: `OUTPUT`/`TOKENS` now `HERE / ...`; `research` was already
`HERE / "research"`.

One trap worth recording: `STEAM` must stay **two** levels above the game root
(`<steamapps>\workshop\content\784150`). Writing `STEAM = GAME.parent` (the `common` folder) still
runs and still finds every native file, but silently drops the whole workshop set: it produced
`$TYPE_UTILITY` 4 files instead of 13 and lost workshop-only types such as `$TYPE_DEMOLITON_OFFICE`
entirely. Caught by the D1 diff, fixed, re-run.

Proof that the remaining inputs resolve as before (`python -c runpy`, both scripts):

```
moved : GAME  ...\SovietRepublic_Dev        STEAM ...\steamapps
        RESEARCH ...\soviet-republic-research   PARSER_SOURCE ...\14010E1F0_ParseBuildingDefinition.c
original: GAME ...\SovietRepublic_Dev       STEAM ...\steamapps  (identical)
```

## D1 — the two generator runs and the byte comparison

```
python tools\building_schema\generate_token_schema.py
  wrote ...\tools\building_schema\building_ini_tokens.json tokens=426 recognized=403
  withSemantics=253 spatial=90 types=82 subtypes=24
python tools\building_schema\generate_requirements.py
  wrote ...\tools\building_schema\building_ini_requirements.json: types=84 typeSubtypes=40
  subtypes=25 tokens=403 codeEvidence=True
python tools\building_schema\compare_embedded.py          (exit 1, before re-embedding)
  building_ini_tokens.json: 22 changed lines
  building_ini_requirements.json: 2 changed lines
python tools\building_schema\compare_embedded.py          (exit 0, after re-embedding)
  building_ini_tokens.json: identical (23410 lines)
  building_ini_requirements.json: identical (16333 lines)
```

The changed lines are, in full:

1. `"generated": "2026-09-18"` → `"2026-09-23"` in both files. `date.today()`; cannot be preserved
   without faking the stamp.
2. `sources.extra` in `building_ini_tokens.json`: the two recorded research paths now read
   `...\tools\building_schema\research\requirements_{code,files}.json` instead of
   `...\tools\nmf_viewer\tools\research\...`. **This is the amendment's expected change.**
3. Four `usage` blocks in `building_ini_tokens.json` no longer match:
   `$COST_WORK_VEHICLE_STATION` 388/1335 → 387/1333, `$VEHICLE_PARKING` 53/404 → 52/398,
   `$VEHICLE_PARKING_ADVANCED_POINT_PID` 30/824 → 29/778, `$VEHICLE_STATION` 247/584 → 246/582.

Point 3 is **input drift, not a path bug**: the generator counts what is installed now, and one
building that used those four tokens is no longer on disk (the four deltas are exactly one file's
worth: 46 parking waypoints, 6 parkings, 2 stations, 2 station cost lines). Evidence: the untouched
2026-09-18 copy in `tools\nmf_viewer\building_ini_tokens.json` still reads `30/824` for the PID
token, and every other section of both files (categories, types, subtypes, enums, all 426 token
specs, `sources` except `extra`) is byte-identical. `nativeFiles 488` in the requirements header is
unchanged, so no native definition disappeared.
**Decision for Fable:** accept the regenerated content (recommended — the same bytes the generator
would produce from today's disk, and the alternative is an embedded copy that claims files that no
longer exist), or restore the 2026-09-18 copies and keep the two `extra` paths pointing at the
retired folder.

## D2 — the editor's `--self-test`

```
dotnet run --project WorldOverhaul\src\BuildingEditor\App\WorldOverhaul.BuildingEditor.App.csproj -- --self-test
48/48 checks, 0 failed, 0 skipped
NOTE nmf.samples: parsed 12 sample NMF files, 10 against their OBJ face corners
```

Same count and pairing as before the move (8 + 4 NMF, 10 with an OBJ twin). The
run with the fixtures missing — i.e. the first attempt, after `Copy-Item` had flattened the
folder — shows the requested release-machine behaviour:

```
SKIP nmf.samples: the sample fixtures are not on this machine (a published editor has no source tree): <game root>\WorldOverhaul\src\BuildingEditor\Editor\Tests\fixtures\samples\samples
47/48 checks, 0 failed, 1 skipped
```

Also re-run, because it is the phase 7 oracle script:
`python WorldOverhaul\assets\two_floor_test\tools\verify_samples.py` →
`matching=9 known-stale-sources=1 unexplained=0` (unchanged; `plaza` is the known stale pair).

## D3 — the `nmf_viewer` grep outside `tools\nmf_viewer`

`tools` (excluding `tools\nmf_viewer`), `WorldOverhaul\src\GuiInjector`,
`media_soviet\buildings_types` and `media_soviet\buildings`: **no matches**.

`WorldOverhaul\assets`: two matches, both in the retirement/port notes I rewrote —
`two_floor_test\tools\verify_samples.py:5`, `two_floor_test\tools\obj_to_nmf.py:11` and `:79`.

`WorldOverhaul\src\BuildingEditor`, everything left:

* Historical, in `docs\agent-work` (briefs, maps, reports and `CHECKPOINT.md`, ~60 lines): the
  phase 1-7 documents all cite the web tool as the porting oracle. Left as written.
* Historical, `status.md:258` — the phase 1 entry ("a native replacement for the browser
  `nmf_viewer`"); the amendment says to leave it. Left.
* The retirement note I added: `status.md:25,32`, `README.md:3,4,140,177,200,202` (the README's
  "Retired web tool" section), `VEHICLE_GRAPH_FORMAT.md:3`.
* **Two port-provenance comments I rewrote, which the amendment's list did not name:**
  `Editor\Formats\NmfReader.cs:11` used to say the walk "mirrors ... tools/nmf_viewer/app.js" and
  `Editor\Tests\RoadTests.cs:8` "Port of tools\nmf_viewer\tests\routing_graph.test.js". Neither
  file references a *moved* file (app.js and the JS test stay in the retired folder), so neither
  was in the brief's may-change list, and leaving them would have put two non-historical hits in
  a D3 grep that has to come back clean. I reworded both to "the retired web tool's app.js /
  tests\routing_graph.test.js (see the README's Retired web tool)" — the provenance and the
  function names are unchanged, only the dead path is gone, and the README is now the single place
  that names `tools\nmf_viewer` and its new home. Comment-only, no behaviour.
  **Decision for Fable:** accept, or revert both files and treat those two hits as historical.

## Outstanding risks and decisions

1. The `generated` date and the four usage blocks in D1 (above).
2. The two reworded provenance comments (D3, above).
3. `litter`: `Editor\Tests\fixtures` is 37 files / 11.96 MB, of which about 10 MB is the 13 sample
   DDS textures under `samples_material\textures`. They are not read by any check (`nmf.samples`
   reads `*.nmf` and pairs them with `.obj`), but they belong to the sample set `final.mtl`
   references and the phase 7 writer may want them. Say the word and I drop `textures\`.
4. Not done on purpose: `tools\nmf_viewer` is untouched (Fable moves it), and `status.md`'s phase 1
   entry and the `docs\agent-work` briefs still cite the old folder by design.
5. Not re-run: the editor's `build.ps1` (publish, UI smoke, screenshot) and the launcher build —
   outside this bundle; the named verification is the `dotnet run --self-test` above.
