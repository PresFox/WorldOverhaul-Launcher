# UI-R12b: the particle GL pass, the animation timer, the ToolState wiring and the smoke check (the viewport half of the particle preview)

## Assignment
Executor: deepseek worker (model deepseek-v4-pro, effort high, max turns 160)
Phase: post-plan UI rounds (user feedback on the Building Editor)
Working directory: C:\Program Files (x86)\Steam\steamapps\common\SovietRepublic_Dev\WorldOverhaul\src\BuildingEditor (edits are accepted only here)
Read-only inputs: none to read with your tools (the game textures are read by the running editor
from `media_soviet\particleeffect\` under the discovered game root).
Baseline: no Git in this tree. The tree is as UI-R9 left it (accepted by Fable): eight modes,
the side panel driven by the mode, the Menu window shell, and in the view strip an
`EffectsToggle` (on by default) bound to `ToolState.ShowEffects`, which hides the
`particle`-style markers when off. The Debug build has 0 errors, `--self-test` passes 63/63 and
`--ui-smoke-test` passes every check (read `TotalChecks`). Read the files as they are.
Dependencies: UI-R12a, built at the same time by a sibling worker in a copy of this tree. It
delivers `Editor\Viewport\ParticleLook.cs`, `ParticleSimulation.cs`, `ParticleTextures.cs`,
`Editor\Tests\ParticleTests.cs` and four registrations in `Editor\Tests\BuildingEditorTests.cs`
(self-tests 63 -> 67). Fable copies those five files into this tree while you work. You code
against the contract below and never create or edit those five files. Before your build step,
run `Test-Path Editor\Viewport\ParticleSimulation.cs`: if it is false, write the report with
STATUS `waiting_for_UI-R12a` (listing your changed paths and what is left: the build, the two
suites, the README check) and stop; Fable resumes your session when the files are in.
Report path: docs\agent-work\ui-rounds\UI-R12b-report.md

## Goal and non-goals
The user (2026-09-23): "build a very simple particle engine to mimic" the game's building
particles; "it doesn't have to be a perfect copy of the game's particles, it is more of an
example." The whole design is `docs\agent-work\ui-rounds\UI-R12-particle-preview.md`; this
brief is its viewport half (sections C, D, the smoke check of E, the `--screenshot` step and
the README of F). Goal: every `$PARTICLE` directive whose effect the look table knows emits an
animated preview in the viewport while the Effects toggle is on: camera-facing textured quads
from the game's own textures drawn in one small GL pass, a 33 ms timer that only runs while
there is something to animate, the emitters derived from the particle markers. Non-goals: no
change to the pure layer (the sibling's files), no soft particles, no lighting, no marker tool
changes, no new packages.

## Contract delivered by UI-R12a (compile against this; do not redefine any of it)
All in namespace `WorldOverhaul.BuildingEditor.Viewport`; `Vector3` is `System.Numerics.Vector3`;
`RgbaImage` is `WorldOverhaul.BuildingEditor.Formats.RgbaImage(int Width, int Height, byte[] Rgba)`.

```csharp
public enum ParticleTexture { FactoryBlack, FactoryGray, FactoryWhite, MudWater }
public enum ParticleCurve { Linear, Square, Sqrt }
public sealed record ParticleLook(ParticleTexture Texture, int Frames, float WidthStart, float WidthEnd, float Lifetime,
    float SpawnInterval, int PerSpawn, float Speed, float ConeDegrees, float SpeedJitter, Vector3 Acceleration,
    ParticleCurve SizeCurve, ParticleCurve ColourCurve, float TintStart, float TintEnd, float AlphaStart, float AlphaEnd,
    float RotationSpeed, float RotationSpread, float SpawnRadius, bool KillBelowOrigin)
{ public float WidthAt(float u); public float TintAt(float u); public float AlphaAt(float u); }
public static class ParticleLooks { public static ParticleLook? For(string effect); public static IReadOnlyList<string> Names { get; } }
public readonly record struct ParticleEmitterSpec(int Key, Vector3 Origin, string Effect);
public readonly record struct ParticleQuad(Vector3 Center, float HalfSize, float Rotation, int Frame, int Frames,
    ParticleTexture Texture, Vector3 Tint, float Alpha);          // Tint is straight grey (t,t,t); Alpha straight, not premultiplied
public sealed class ParticleSimulation
{
    public ParticleSimulation(int seed);
    public void SetEmitters(IReadOnlyList<ParticleEmitterSpec> emitters);   // unknown effects are ignored; same Key+Effect keeps its particles
    public void Step(float dt);                                             // dt clamped to 0..0.1 s
    public bool IsIdle { get; }  public int EmitterCount { get; }  public int LiveCount { get; }
    public List<ParticleQuad> Quads(Vector3 cameraPosition, Vector3 cameraRight, Vector3 cameraUp);  // sorted far to near
}
public static class ParticleTextures
{
    public static string FileName(ParticleTexture texture);   // factory_black.dds, factory_gray.dds, factory_white.dds, mudwater.dds
    public static int Frames(ParticleTexture texture);        // 4, 4, 4, 1; frame i of a 4x1 atlas covers u in [i/4, (i+1)/4], v 0..1
    public static RgbaImage? TryLoad(string mediaRoot, ParticleTexture texture, out string? error);  // <mediaRoot>\particleeffect\<file>; null + error, never throws
    public static RgbaImage FallbackSprite();                  // 64x64 white soft round sprite, straight alpha
}
```
The thirteen known effects: residential_heating, factory_small/medium/big × black/gray/white,
fountain1, fountain2, fountain3. `factory_medium_black` spawns one puff every 0.2 s with a
7.2 s life; `fountain1` throws two drops every 0.05 s.

## Done when
- UI-R12b-A: the pass, `Editor\Viewport\BuildingViewport.Particles.cs` (a partial of
  `BuildingViewport`). One small particle program (per vertex: position 3, uv 2, colour 4;
  the fragment colour = texture × colour with premultiplied output, the same blend state as
  the decal program; depth test on, `DepthMask(0)`; no culling), one dynamic VBO filled per
  frame from `Quads(cameraPosition, right, up)` (the four corners from the camera's right and up
  vectors scaled by `HalfSize` and rotated by `Rotation` in the billboard plane; uv from `Frame`
  / `Frames` of the atlas; vertex colour = (Tint × Alpha, Alpha)), drawn after the decals and
  before the lines, handles and labels so the editing gizmos stay readable, in runs of
  consecutive quads sharing a texture (at most four draw calls). Textures: on first need,
  `ParticleTextures.TryLoad(mediaRoot, t, out error)` for the four textures off the GL thread
  (like the material decoding in `BuildingScene`), each missing one replaced by
  `ParticleTextures.FallbackSprite()` with the error logged once through `EditorLog`; uploaded
  in the GL hooks with `UploadTexture`, dropped on context loss and recreated like the
  materials. Every GL call stays inside the existing init / render / deinit hooks and their
  try/catch; the frame's state save and restore covers the new state. The media root reaches the
  viewport through a new public `BuildingViewport.MediaRoot` property (string?, null = no game
  textures, fallback sprites only), which `EditorWindow` sets once from its game root where it
  hands the viewport its scene (one assignment; that is the only allowed change to
  `EditorWindow.cs`).
- UI-R12b-B: wiring and animation. `public void SetParticleEmitters(IReadOnlyList<ParticleEmitterSpec> emitters)`
  on `BuildingViewport` hands the emitters to its `ParticleSimulation` (seed 12345);
  `internal int ParticleEmitterCount` and `internal bool IsParticleTimerActive` for the tests;
  `internal void AdvanceParticles(float seconds)` steps the simulation without the timer (used
  by `--screenshot`). `ToolState` derives the emitters every time it rebuilds its markers
  (`Key` = the directive line, `Origin` = the marker's point, `Effect` = the directive's first
  argument, only for `$PARTICLE` directives) and calls `SetParticleEmitters`; with `ShowEffects
  == false` it passes an empty list. A 33 ms `DispatcherTimer` in the viewport runs only while
  the simulation is not idle, the GL context is initialised (never in the headless tests, which
  take the banner path) and the control is attached to a visible window; each tick steps the
  simulation by the elapsed `Stopwatch` time and calls `RequestNextFrameRendering()`; the timer
  stops when the list becomes empty, the window hides or minimises, or the control detaches
  (follow the `StartMoveTimer` / `StopMoveTimer` pattern). Dragging a particle marker moves its
  emitter's origin without restarting it (same key and effect).
- UI-R12b-C: `--screenshot` (App\Program.cs and whatever window hook it needs) calls
  `AdvanceParticles(0.5f)` before the readback so a few puffs exist in the capture.
- UI-R12b-D: UI smoke `ui.effects.preview` in `Editor\Tests\UiSmokeTests.cs` (`TotalChecks` + 1):
  after `window.AddDirective("$PARTICLE")` with its effect set to `factory_medium_black` through
  the document (see how other checks set a directive's argument), `Host.Viewport.ParticleEmitterCount`
  is 1 and `IsParticleTimerActive` is false (headless); clicking `EffectsToggle` off makes the
  count 0; on again 1; setting the effect to `discharge` makes it 0; the added directive is
  undone at the end and the window is left clean.
- UI-R12b-E: README gains a "Particle preview" paragraph (which effects, the look table's role
  in `ParticleLook.cs`, the Effects toggle, the fallback sprite, the game files it reads, the
  `--screenshot` step); `dotnet build` 0 errors and no new warnings, `--self-test` 67/67 (the
  sibling's checks included), `--ui-smoke-test` all checks; the report.

## Context to read
- `docs\agent-work\ui-rounds\UI-R12-particle-preview.md` (the design) and
  `research-particles.md` sections 2 and 4 (what the game draws).
- `Editor\Viewport\BuildingViewport.cs` (the move timer pattern `StartMoveTimer` /
  `StopMoveTimer` ~434-450, `Scene`, `RequestNextFrameRendering`, attach / detach) and
  `Editor\Viewport\BuildingViewport.Render.cs` (`OnOpenGlInit` / `OnOpenGlRender` /
  `OnOpenGlDeinit`, the programs, `UploadTexture` ~316, the decal pass ~395-409 with
  `DepthMask(0)` and its blend state, the frame order, the state save and restore, the readback
  for `--screenshot`).
- `Editor\Viewport\GlBindings.cs`, `Editor\Viewport\GlProgram` (a program and its shader header
  per GL version), `Editor\Viewport\ViewportCamera.cs` (position, right and up vectors or how to
  derive them from the view matrix), `Editor\Viewport\BuildingScene.cs` (texture decoding off
  the UI thread), `Editor\EditorLog.cs`.
- `Editor\Sources\GameRoot.cs` (`MediaRoot(gameRoot)`), `Editor\Ui\EditorWindow.cs` (where the
  game root and the viewport meet), `Editor\Ui\ToolState.cs` (the refresh that rebuilds the
  markers, `ShowEffects`, the marker's point and `Line`), `Editor\Objects\MarkerModel.cs`
  (`Marker`, the `particle` style), `Editor\Tests\UiSmokeTests.cs` (`ui.effects`-style checks,
  `AddDirective`, `TotalChecks`), `App\Program.cs` (`--screenshot`), `README.md` (the viewport
  and Effects paragraphs).

## Files and ownership
May change: `Editor\Viewport\BuildingViewport.cs`, `Editor\Viewport\BuildingViewport.Render.cs`
(only to call the particle pass at the right point of the frame and in the hooks),
`Editor\Ui\ToolState.cs` (only the emitter derivation), `Editor\Ui\EditorWindow.cs` (only the
`MediaRoot` assignment), `Editor\Tests\UiSmokeTests.cs`, `App\Program.cs` (only the
`--screenshot` step), `README.md`.
May create: `Editor\Viewport\BuildingViewport.Particles.cs`,
`docs\agent-work\ui-rounds\UI-R12b-report.md`, `test-work\`.
Must not change: the sibling's five files (`Editor\Viewport\ParticleLook.cs`,
`ParticleSimulation.cs`, `ParticleTextures.cs`, `Editor\Tests\ParticleTests.cs`,
`Editor\Tests\BuildingEditorTests.cs`) and everything else, in particular
`Editor\Viewport\GlBindings.cs`, `Editor\Viewport\ViewportOverlay.cs`, `Editor\Formats\*`,
`Editor\Document\*`, `Editor\Objects\*`, `Editor\Sources\*`, the other `Editor\Ui\EditorWindow*.cs`
files, `Editor\assets\**`, both `.csproj` files and both `packages.lock.json`, `build.ps1`,
`status.md`, `docs\` other than your report.
Never: delete anything, add packages, edit image files, touch files outside the working directory.

## Implementation freedom
The shader source, the VBO layout, how the camera's right and up vectors are obtained, and how
the timer's stopwatch is kept are yours. Keep every tuning number out of this half (the look
table is the sibling's).

## Verification (run by the worker after the sibling's files are in; Fable reruns the main command once)
Working directory: C:\Program Files (x86)\Steam\steamapps\common\SovietRepublic_Dev\WorldOverhaul\src\BuildingEditor
- `Test-Path Editor\Viewport\ParticleSimulation.cs` -> True (else stop as described above).
- `dotnet build App\WorldOverhaul.BuildingEditor.App.csproj -c Debug` -> "Build succeeded", 0 errors, no new warnings.
- `dotnet run --project App\WorldOverhaul.BuildingEditor.App.csproj -c Debug --no-build -- --self-test` -> "67/67 checks, 0 failed, 0 skipped", exit 0.
- `dotnet run --project App\WorldOverhaul.BuildingEditor.App.csproj -c Debug --no-build -- --ui-smoke-test test-work\ui-smoke` -> "<TotalChecks + 1>/<TotalChecks + 1> checks, 0 failed, 0 skipped", exit 0.
Required test case: `ui.effects.preview` as in D; every existing check stays green.
Allow rules needed: PowerShell(dotnet:*), PowerShell(Get-ChildItem:*), PowerShell(Get-Content:*),
PowerShell(Select-String:*), PowerShell(Test-Path:*), PowerShell(New-Item:*),
PowerShell(Copy-Item:*), PowerShell(Get-Item:*), PowerShell(Measure-Object:*).

## Budget, checkpoint and stop rules
Turn budget 160. Order of work: (1) the pass file with the program, VBO and textures; (2) the
hooks in `BuildingViewport.Render.cs`, `SetParticleEmitters`, the timer and `AdvanceParticles`;
(3) the ToolState derivation and the `MediaRoot` assignment; (4) `ui.effects.preview` and the
`--screenshot` step; (5) the `Test-Path` gate, then the build, the two suites, README, the
report. Build and test only at the end: do not run `dotnet build`, `--self-test` or
`--ui-smoke-test` while (1) to (4) are being written (the user asked for this to shorten the
rounds); then run the build once, fix the compile errors, run each suite once, fix what failed
and rerun only the failing suite. Never write more than about 250 lines of code in one response:
write a file in parts (Write, then Edit appends of at most ~200 lines). If a check outside your
scope fails for a reason you cannot fix within the "may change" list, stop and report it with
the failing assertion text. Report missing contracts, unsafe conflicts, unavailable environment
or repeated failures instead of inventing requirements. No nested agents, no permission changes,
no commits, merges or deploys.

## Required return
The report from the role prompt: STATUS, task and workspace, changed paths and behaviour, each
verification command with exit status and result, outstanding risks and decisions for Fable,
resume checkpoint if unfinished. Write it to the report path and repeat it in your reply. Only
Fable accepts.
