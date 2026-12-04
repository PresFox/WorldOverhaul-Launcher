# UI-R12: a very simple particle preview for the building smokes and fountains

> Split on 2026-09-23 (the user asked to share the load across workers): this file is the
> design; the dispatched briefs are `UI-R12a-particle-simulation.md` (the pure half, run in a
> copy of the tree) and `UI-R12b-particle-render.md` (the viewport half, run in the real tree),
> which carry the exact contract both halves compile against. Do not dispatch this file.

## Assignment
Executor: deepseek worker (model deepseek-v4-pro, effort high, max turns 220)
Phase: post-plan UI rounds (user feedback on the Building Editor)
Working directory: C:\Program Files (x86)\Steam\steamapps\common\SovietRepublic_Dev\WorldOverhaul\src\BuildingEditor (edits are accepted only here)
Read-only inputs: C:\Program Files (x86)\Steam\steamapps\common\SovietRepublic_Dev\media_soviet\particleeffect (the game's particle textures; read, never write)
Baseline: no Git in this tree. The tree is as UI-R9 left it (accepted by Fable before this
dispatch): eight modes, the side panel driven by the mode, the Menu window shell, and in the
view strip an `EffectsToggle` (on by default) bound to `ToolState.ShowEffects`, which hides the
`particle`-style markers when off. The Debug build has 0 errors, `--self-test` passes 63/63 and
`--ui-smoke-test` passes every check (read `TotalChecks`). Read the files as they are.
Dependencies: UI-R9 (accepted).
Report path: docs\agent-work\ui-rounds\UI-R12-report.md

## Goal and non-goals
The user (2026-09-23): "build a very simple particle engine to mimic" the game's building
particles: the chimney smokes and the fountains. "It doesn't have to be a perfect copy of the
game's particles, it is more of an example." Research in `research-particles.md`: buildings
place `$PARTICLE <effect> x y z a b`; the effects to mimic are `residential_heating`,
`factory_small_black`, `factory_small_gray`, `factory_small_white`, `factory_medium_black`,
`factory_medium_gray`, `factory_medium_white`, `factory_big_black`, `factory_big_gray`,
`factory_big_white` (smoke: puffs that rise, drift, grow and fade; black uses the dark cloud
atlas, gray and white the light wisp atlas; small / medium / big differ in size, growth and
lifetime) and `fountain1`, `fountain2`, `fountain3` (a white water puff thrown up that falls
back). Everything else (`discharge`, `$PARTICLE_REACTOR`, `$PARTICLE_SNOWREMOVE`, unknown names)
gets no preview: the marker alone, as today.

Goal: every `$PARTICLE` directive with one of the thirteen names above emits an animated
preview in the viewport while the Effects toggle is on: camera-facing textured quads from the
game's own textures, a few dozen particles per emitter, a fixed table of looks tuned by eye,
deterministic simulation, no GL work outside the existing render hooks. Non-goals: no parsing
of the game's particleeffects.ini / particlesystems.ini, no soft particles, no lighting, no
emission conditions, no editing of the two trailing `$PARTICLE` numbers' meaning (they are
ignored by the preview), no change to the marker tools, no new packages.

## Done when
- UI-R12-A: `Editor\Viewport\ParticleLook.cs` (pure). `ParticleLook` record: `Texture`
  (`ParticleTexture { FactoryBlack, FactoryGray, FactoryWhite, MudWater }`), `Frames` (4 for the
  factory atlases laid out 4x1, 1 for mudwater), `SizeStart`, `SizeEnd` (quad width in metres),
  `Lifetime` (s), `SpawnInterval` (s), `PerSpawn`, `Speed` (initial speed, m/s), `ConeDegrees`
  (half angle around straight up; 180 = any direction), `SpeedJitter` (0..1 fraction),
  `Acceleration` (constant, m/s², a Vector3: the smoke's upward lift and its sideways wind, the
  fountain's gravity), `SizeCurve` and `ColourCurve` (`ParticleCurve { Linear, Square, Sqrt }`:
  `u`, `u²`, `√u` of the life fraction), `TintStart`, `TintEnd` (grey 0..1 multiplied into the
  texture), `AlphaStart`, `AlphaEnd`, `RotationSpeed` (rad/s, random sign), `RotationSpread`
  (initial angle within ± this fraction of π), `SpawnRadius` (m), `KillBelowOrigin` (bool: the
  particle dies when it falls below the emitter height; fountains). `ParticleLooks.For(string
  effect)` returns the look for the thirteen names (case-sensitive like the game) and null
  otherwise; `ParticleLooks.Names` lists them. Starting values, derived from the game's
  definitions read through the decompilation (research-particles.md, addendum) and rounded;
  widths are scaled down from the game's for the editor (the game's big plumes reach 80 m);
  keep every number in this one table so the user can tune it:

  | Look | Texture | Width start -> end (m) | Life (s) | Interval (s) | Per spawn | Speed | Cone | Acceleration (x y z) | Curves size / colour | Tint | Alpha | Rotation |
  | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
  | residential_heating | FactoryBlack | 1 -> 12 | 3.0 | 0.35 | 1 | 0.3 | 180 | 1.35 1.8 1.35 | Square / Sqrt | 0.47 -> 1 | 1 -> 0 | 0.09 |
  | factory_small_* | Black / Gray / White | 1.5 -> 18 | 4.5 | 0.2 | 1 | 0.3 | 180 | 1.35 1.8 1.35 | Square / Sqrt | 0.47 -> 1 | 1 -> 0 | 0.09 |
  | factory_medium_* | Black / Gray / White | 2 -> 36 | 7.2 | 0.2 (white and gray 0.25) | 1 | 0.3 | 180 | 1.35 1.8 1.35 | Square / Sqrt | 0.47 -> 1 | 1 -> 0 | 0.09 |
  | factory_big_* | Black / Gray / White | 3 -> 60 | 9.5 | 0.2 | 1 | 0.3 | 180 | 1.35 1.8 1.35 | Square / Sqrt | 0.47 -> 1 | 1 -> 0 | 0.09 |
  | fountain1 / 2 / 3 | MudWater | 0.6 -> 5 | 1.7 | 0.05 / 0.04 / 0.05 | 2 | 21 / 30 / 36 | 6 | 0 -36 0 | Linear / Linear | 1 -> 1 | 1 -> 0 | 0.6 |

  All: `SpeedJitter` 0.3, `SpawnRadius` 0.25 (fountains 0.3), `RotationSpread` 0.6 (fountains
  0.4), `KillBelowOrigin` true for the fountains only. Over the life fraction `u`: width =
  `lerp(WidthStart, WidthEnd, SizeCurve(u))`, tint and alpha = `lerp(start, end,
  ColourCurve(u))`. Speed is the initial speed along a random direction within the cone (the
  smoke's 180° cone with a tiny speed is what the game does: its upward drift comes from the
  acceleration, not from the spawn direction).
- UI-R12-B: `Editor\Viewport\ParticleSimulation.cs` (pure, no Avalonia or GL types).
  `ParticleEmitterSpec(int Key, Vector3 Origin, string Effect)`; `ParticleSimulation(int seed)`
  with `SetEmitters(IReadOnlyList<ParticleEmitterSpec>)` (an emitter whose `Key` and `Effect`
  are unchanged keeps its live particles and takes the new origin for future spawns; others are
  created or dropped), `Step(float dt)` (dt clamped to 0..0.1 s; per emitter an accumulator
  spawns `PerSpawn` particles every `SpawnInterval`; a particle starts at the origin plus a
  random offset within `SpawnRadius` (a box of that half-extent), with velocity = `Speed * (1
  ± SpeedJitter)` along a random direction within `ConeDegrees` of +y, a random frame, a random
  rotation within `RotationSpread` and a rotation speed with random sign; each step `v +=
  Acceleration * dt`, `p += v * dt`, `age += dt`; dead at `Lifetime`, or as soon as `p.y` drops
  below the emitter's origin when `KillBelowOrigin` is set), a per-emitter cap of
  `ceil(Lifetime / SpawnInterval) * PerSpawn + PerSpawn` live particles (the oldest is recycled
  when exceeded), `Random(seed)` for everything random so runs are reproducible, `IsIdle`
  (no emitters), `LiveCount`. `Quads(Vector3 cameraPosition, Vector3 cameraRight, Vector3
  cameraUp)` returns the frame's `ParticleQuad(Vector3 Center, float HalfSize, float Rotation,
  int Frame, ParticleTexture Texture, Vector3 Tint, float Alpha)` list sorted far to near
  (descending distance to the camera). No per-frame allocations beyond the returned list.
- UI-R12-C: the viewport pass, `Editor\Viewport\BuildingViewport.Particles.cs`. A small
  particle program (position 3, uv 2, colour 4 per vertex; premultiplied output and the same
  blend state as the decal program; depth test on, `DepthMask(0)`; no culling), one dynamic VBO
  filled per frame from the quads (the four corners from the camera's right and up vectors,
  rotated by the particle's rotation in the billboard plane; uv from the frame index of a 4x1
  atlas or the whole texture; colour = tint * alpha, alpha), drawn after the decals and before
  the lines, handles and labels so the editing gizmos stay readable, in runs of consecutive
  quads sharing a texture. Textures: the four files of the read-only input decoded through
  `DdsImage.Decode` on first use (off the GL thread, like materials) and uploaded in the GL
  hooks with `UploadTexture`; a missing or unreadable file falls back to a generated 64x64 soft
  round sprite (radial alpha, white) so the preview never fails; the fallback is logged once
  through `EditorLog`. Every GL call stays inside the existing init / render / deinit hooks and
  their try/catch; handles are dropped on context loss and recreated like the materials.
- UI-R12-D: wiring and animation. `BuildingViewport.SetParticleEmitters(IReadOnlyList<ParticleEmitterSpec>)`
  (public) hands the emitters to the simulation; `ParticleEmitterCount` and
  `IsParticleTimerActive` (internal, for tests). `ToolState` derives the emitters on every
  refresh from its `particle`-style markers: `Key` = the directive line, `Origin` = the
  marker's point, `Effect` = the directive's first argument, only for `$PARTICLE` directives
  whose effect `ParticleLooks.For` knows; with `ShowEffects == false` the list is empty. A
  33 ms `DispatcherTimer` in the viewport runs only while the simulation has emitters, the GL
  context is initialised (never in the headless tests, which take the banner path) and the
  control is attached to a visible window; each tick steps the simulation by the elapsed
  `Stopwatch` time (clamped) and calls `RequestNextFrameRendering()`; the timer stops when the
  list becomes empty, the window hides or minimises, or the control detaches. Dragging a
  particle marker moves its emitter's origin without restarting it.
- UI-R12-E: tests. Self-tests (`Editor\Tests\ParticleTests.cs`, registered in
  `BuildingEditorTests`): `particles.looks` (the thirteen names resolve, `discharge` and
  `factory_small_while` do not, sizes and lifetimes positive, small < medium < big in size and
  life, fountains have negative gravity), `particles.sim` (seeded: one factory_medium_black
  emitter after 1.0 s of 33 ms steps holds 5 live particles; after 20 s the count never exceeds
  the cap; a particle's size grows monotonically and its alpha is 0 at the end of life; a
  fountain1 particle's height rises about 6 m above its origin and the particle is gone (killed
  below the origin) before its lifetime ends; a smoke particle after its full life has risen
  more than 20 m and drifted along +x and +z;
  `SetEmitters` with the same key and effect keeps `LiveCount`, a changed effect resets it;
  two simulations with the same seed produce identical quads), `particles.quads` (the far-to-near
  order for a given camera; the uv rectangle of frame 2 of a 4x1 atlas is u 0.5..0.75, v 0..1;
  the four corners of a quad lie in the billboard plane at the right distance), `particles.textures`
  (when a game root is discoverable the four DDS files decode with the expected sizes 1024x256,
  128x32, 128x32, 512x512; else skipped with a note; the fallback sprite is 64x64 with a
  transparent border and an opaque centre). UI smoke `ui.effects.preview` (new): after
  `window.AddDirective("$PARTICLE")` with its effect set to `factory_medium_black` through the
  document, `Host.Viewport.ParticleEmitterCount` is 1 and `IsParticleTimerActive` is false
  (headless); clicking `EffectsToggle` off makes the count 0; on again 1; setting the effect to
  `discharge` makes it 0; the added directive is undone at the end. `TotalChecks` grows by one.
- UI-R12-F: `dotnet build` 0 errors and no new warnings, `--self-test` 67/67, `--ui-smoke-test`
  all checks; README gains a "Particle preview" paragraph (which effects, the look table's
  role, the Effects toggle, the fallback sprite, the game files it reads); the report.

## Contracts
- `ParticleLook`, `ParticleTexture`, `ParticleLooks.For` / `Names`, `ParticleEmitterSpec`,
  `ParticleSimulation` (`SetEmitters`, `Step`, `Quads`, `IsIdle`, `LiveCount`), `ParticleQuad`
  as in A and B, all in namespace `WorldOverhaul.BuildingEditor.Viewport`, no Avalonia types.
- `BuildingViewport.SetParticleEmitters`, `ParticleEmitterCount`, `IsParticleTimerActive`.
- `ToolState.ShowEffects` (from UI-R9) stays the switch; names and public surfaces from the
  earlier rounds are kept. `--screenshot` renders the particles of the first simulated frame
  (one `Step(0.5f)` before the readback so a few puffs exist) so Fable can eye-check a capture.
- Read-only input files: `factory_black.dds`, `factory_gray.dds`, `factory_white.dds`,
  `mudwater.dds` under `media_soviet\particleeffect\`, resolved from the game root the editor
  already discovers (`GameRoot.MediaRoot`).

## Context to read
- `docs\agent-work\ui-rounds\research-particles.md` (what the game does; sections 1, 2 and 4).
- `Editor\Viewport\BuildingViewport.cs` (the move timer pattern `StartMoveTimer` /
  `StopMoveTimer` ~lines 434-450, `Scene`, `RequestNextFrameRendering`, attach / detach) and
  `BuildingViewport.Render.cs` (`OnOpenGlInit` / `OnOpenGlRender` / `OnOpenGlDeinit`, the
  programs, `UploadTexture` ~316, the decal pass ~395-409 with `DepthMask(0)` and its blend
  state, the frame order, the state save and restore, the readback for `--screenshot`).
- `Editor\Viewport\GlBindings.cs`, `Editor\Viewport\GlProgram` (how a program and its shader
  header per GL version are built), `Editor\Viewport\ViewportCamera.cs` (position, right and up
  vectors or how to derive them from the view matrix), `Editor\Viewport\BuildingScene.cs`
  (material texture decoding off the UI thread).
- `Editor\Formats\DdsImage.cs` (`Decode`), `Editor\GameRoot.cs` (`MediaRoot`, `Discover`).
- `Editor\Ui\ToolState.cs` (the refresh that rebuilds `_markers`, `ShowEffects`, the marker's
  point and `Line`), `Editor\Objects\MarkerModel.cs` (`Marker`, the `particle` style).
- `Editor\Tests\BuildingEditorTests.cs` (registration, the skipped-with-a-note convention),
  `Editor\Tests\ViewportTests.cs` (the style of viewport-level pure tests), `Editor\Tests\UiSmokeTests.cs`
  (`ui.effects`-style checks, `AddDirective`, how a directive's argument is set through the
  document), `App\Program.cs` (`--screenshot`).
- `README.md`: the viewport and Effects paragraphs.

## Files and ownership
May change: `Editor\Viewport\BuildingViewport.cs`, `Editor\Viewport\BuildingViewport.Render.cs`
(only to call into the particle pass at the right point of the frame and the hooks),
`Editor\Ui\ToolState.cs` (only the emitter derivation), `Editor\Tests\BuildingEditorTests.cs`,
`Editor\Tests\UiSmokeTests.cs`, `App\Program.cs` (only the `--screenshot` step), `README.md`.
May create: `Editor\Viewport\ParticleLook.cs`, `Editor\Viewport\ParticleSimulation.cs`,
`Editor\Viewport\BuildingViewport.Particles.cs`, `Editor\Tests\ParticleTests.cs`,
`docs\agent-work\ui-rounds\UI-R12-report.md`, `test-work\`.
Must not change: everything else, in particular `Editor\Viewport\GlBindings.cs`,
`Editor\Viewport\ViewportOverlay.cs`, `Editor\Formats\*`, `Editor\Document\*`, `Editor\Objects\*`,
`Editor\Sources\*`, `Editor\Ui\EditorWindow*.cs`, `Editor\assets\**`, both `.csproj` files and
both `packages.lock.json`, `build.ps1`, `status.md`, `docs\` other than your report.
Never: delete anything, add packages, edit image files, touch files outside the working
directory, write to the read-only input.

## Implementation freedom
The shader source, the VBO layout, how the camera's right and up vectors reach the simulation,
the random distribution inside the cone, and the exact easing are yours within the table's
values. Keep the look table the only place with tuning numbers so the user can adjust it.

## Verification (run by the worker; Fable reruns the main command once)
Working directory: C:\Program Files (x86)\Steam\steamapps\common\SovietRepublic_Dev\WorldOverhaul\src\BuildingEditor
- `dotnet build App\WorldOverhaul.BuildingEditor.App.csproj -c Debug` -> "Build succeeded", 0 errors, no new warnings.
- `dotnet run --project App\WorldOverhaul.BuildingEditor.App.csproj -c Debug --no-build -- --self-test` -> "67/67 checks, 0 failed, 0 skipped" (63 + the four particle checks; `particles.textures` may report skipped without a game root), exit 0.
- `dotnet run --project App\WorldOverhaul.BuildingEditor.App.csproj -c Debug --no-build -- --ui-smoke-test test-work\ui-smoke` -> "<TotalChecks + 1>/<TotalChecks + 1> checks, 0 failed, 0 skipped", exit 0.
Required test cases: as in E. Every existing check stays green.
Allow rules needed: PowerShell(dotnet:*), PowerShell(Get-ChildItem:*), PowerShell(Get-Content:*),
PowerShell(Select-String:*), PowerShell(Test-Path:*), PowerShell(New-Item:*),
PowerShell(Copy-Item:*), PowerShell(Get-Item:*), PowerShell(Measure-Object:*).

## Budget, checkpoint and stop rules
Turn budget 220. Milestones: (1) `ParticleLook` + `ParticleSimulation` and their tests
`particles.looks`, `particles.sim`, `particles.quads`; (2) the textures and the fallback sprite,
`particles.textures`; (3) the GL pass and the timer; (4) the ToolState wiring and
`ui.effects.preview`; (5) the `--screenshot` step, README, report. Build and test only at the
end: do not run `dotnet build`, `--self-test` or `--ui-smoke-test` while milestones 1 to 4 are
being written (the user asked for this to shorten the rounds). When all the code and tests are
written, run the Debug build once and fix the compile errors, then run `--self-test` once and
`--ui-smoke-test` once, fix what failed, and rerun only the failing suite; those runs are the
verification below. Never write more than about 250 lines of code in one response: write a file
in parts (Write, then Edit appends of at most ~200 lines). Take milestone 1 as a small concrete
first step. If a check outside your scope fails for a reason you cannot fix within the "may
change" list, stop and report it with the failing assertion text. Report
missing contracts, unsafe conflicts, unavailable environment or repeated failures instead of
inventing requirements. No nested agents, no permission changes, no commits, merges or deploys.

## Required return
The report from the role prompt: STATUS, task and workspace, changed paths and behaviour, each
verification command with exit status and result, outstanding risks and decisions for Fable,
resume checkpoint if unfinished. Write it to the report path and repeat it in your reply. Only
Fable accepts.
