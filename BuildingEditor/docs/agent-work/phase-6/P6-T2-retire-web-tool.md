# P6-T2: move what the web tool still owns, then retire it

## Assignment
Executor: deepseek worker (model deepseek-flash, effort high, max turns 200)
Phase: 6 (into the launcher), bundle 2 of 2
Working directory: C:\Program Files (x86)\Steam\steamapps\common\SovietRepublic_Dev\tools
Additional writable directory: C:\Program Files (x86)\Steam\steamapps\common\SovietRepublic_Dev\WorldOverhaul\src\BuildingEditor
Read-only inputs: everything else.
Baseline: P6-T1 accepted (the launcher hosts the editor). Read the BuildingEditor CHECKPOINT.md,
  then `tools\nmf_viewer\README.md`, `tools\nmf_viewer\tools\*.py`, `tools\nmf_viewer\VEHICLE_GRAPH_FORMAT.md`,
  the `samples\` and `samples_material\` folders, and every place outside `tools\nmf_viewer` that
  references it (grep the game root's WorldOverhaul\src, WorldOverhaul\assets, tools, *.md, *.ps1,
  *.py for `nmf_viewer`). No Git.
Dependencies: P6-T1 (done).
Report path: C:\...\WorldOverhaul\src\BuildingEditor\docs\agent-work\phase-6\P6-T2-report.md.

## Goal and non-goals
Goal: nothing the native editor or the mod needs lives in `tools\nmf_viewer` any more: the schema
generators move to `tools\building_schema\` (and still regenerate the two JSONs the editor embeds),
`VEHICLE_GRAPH_FORMAT.md` moves to `WorldOverhaul\src\BuildingEditor\`, the OBJ + official-NMF
sample pairs move to the editor's test fixtures (they are the phase 7 writer's byte-identity
oracle), and every reference is updated. The web tool folder itself is NOT deleted by you: Fable
moves it to `tools\_retired\nmf_viewer` after the parity check (no Git here, so a delete would be
final). Non-goals: any editor code change beyond fixture paths in tests.

## Done when
- D1 `python tools\building_schema\generate_token_schema.py` and `generate_requirements.py` run
  from the new location and produce files byte-identical to `Editor\assets\building_editor\*.json`
  (report the diff result; if the generators read inputs relative to their old folder, fix the
  paths, not the outputs).
- D2 the editor's `--self-test` still passes with the samples at their new path
  (`Editor\Tests\fixtures\samples\...`; `nmf.samples` reads them from there; keep the sample
  count and the OBJ pairing).
- D3 a grep for `nmf_viewer` outside `tools\nmf_viewer` finds only historical mentions in
  status/agent-work documents (list them in the report) and the retirement note you add.
- D4 `tools\building_schema\README.md` says what the generators need (python version, inputs
  under media_soviet, outputs to copy into the editor) in ten lines or fewer.

## Amendments (measured 2026-09-23 06:58; read first)
- The generators' research inputs live under `tools\nmf_viewer\tools\research\` and the embedded
  `Editor\assets\building_editor\building_ini_tokens.json` records their absolute paths in its
  header (`...\tools\nmf_viewer\tools\research\requirements_code.json` and
  `requirements_files.json`). Copy the research inputs to `tools\building_schema\research\`,
  point the generators at them, regenerate, and copy both JSONs into
  `Editor\assets\building_editor\`. D1 therefore reads: the regenerated JSONs equal the embedded
  ones except for those recorded source paths, which now name the new location (show the diff),
  and the editor's `--self-test` stays green with the re-embedded files (its document and schema
  suites read them).
- The editor's places that still point at the web tool: `Editor\Tests\TestSupport.cs` lines
  72-74 (`Fixtures.NmfViewer`, `Fixtures.Samples`, `Fixtures.SamplesMaterial`, used by
  `Editor\Tests\NmfTests.cs` line 89, the `nmf.samples` walk); the comment at line 20 of
  `Editor\WorldOverhaul.BuildingEditor.csproj`; `README.md` lines 3, 126 and 162; `status.md`
  line 193 is the phase 1 entry (historical, leave it). Point `Fixtures.Samples` /
  `SamplesMaterial` at `Editor\Tests\fixtures\samples\samples` and `...\samples_material`
  resolved from the game root (`<game root>\WorldOverhaul\src\BuildingEditor\...`), and make the
  walk report SKIP with a note when that folder is absent (a release machine has no `src`),
  never FAIL.
- For the D3 grep your read access covers `tools`, `WorldOverhaul\src\BuildingEditor`,
  `WorldOverhaul\src\GuiInjector` and `WorldOverhaul\assets`; Fable greps the rest of the game
  root. Deletion is blocked in your sandbox: copy, never move or delete.

## Files and ownership
May create/move: `tools\building_schema\*`, `WorldOverhaul\src\BuildingEditor\VEHICLE_GRAPH_FORMAT.md`,
`WorldOverhaul\src\BuildingEditor\Editor\Tests\fixtures\samples\**`. May change: the editor's
test file that locates the samples, its csproj if the fixtures need a Content/None item, the
editor's README and status.md (retirement note), any file outside `tools\nmf_viewer` that
references the moved files. Must not: delete `tools\nmf_viewer` or anything in it (copy, do not
move, the files out; Fable retires the folder), edit media_soviet, the launcher, the C++ sources.

## Verification
- the two generator runs and the byte comparison (D1)
- `dotnet run --project WorldOverhaul\src\BuildingEditor\App\...csproj -- --self-test` -> green
- the grep of D3

## Budget and stop rules
Up to 200 turns. Never emit more than about 250 lines in one response (the 32,000 output-token
cap discards the whole response): copy files with Copy-Item rather than retyping them, and write
long new files in parts (Write, then appending Edits). Stop and report if a generator needs a
package that is not installed (say which).

## Required return
STATUS; moved/created paths; commands with exit status and salient output; the D3 list; decisions for Fable.
