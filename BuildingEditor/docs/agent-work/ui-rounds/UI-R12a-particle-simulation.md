# UI-R12a: the particle looks, the simulation and the textures (the pure half of the particle preview)

## Assignment
Executor: deepseek worker (model deepseek-v4-pro, effort high, max turns 120)
Phase: post-plan UI rounds (user feedback on the Building Editor)
Working directory: the scratchpad COPY of the editor tree that the launcher passes as the working
directory (`…\scratchpad\ui12a\BuildingEditor`; edits are accepted only there). It is a full copy
of `WorldOverhaul\src\BuildingEditor` without `bin`, `obj`, `logs` and `test-work`; it restores
and builds on its own. Fable copies your files into the real tree afterwards.
Read-only inputs: C:\Program Files (x86)\Steam\steamapps\common\SovietRepublic_Dev\media_soviet\particleeffect
(the game's particle textures; read, never write).
Baseline: no Git. The copy is the tree as UI-R9 left it, accepted by Fable: the Debug build has
0 errors and `--self-test --game-root "C:\Program Files (x86)\Steam\steamapps\common\SovietRepublic_Dev"`
passes 63/63. Read the files as they are.
Dependencies: none for your code. A sibling worker (UI-R12b) writes the GL pass, the timer and
the UI wiring in the real tree at the same time, coding against the contract below, so the
contract has to be implemented exactly as written (names, namespaces, signatures, semantics).
Report path: docs\agent-work\ui-rounds\UI-R12a-report.md (inside the copy).

## Goal and non-goals
The user (2026-09-23): "build a very simple particle engine to mimic" the game's building
particles: the chimney smokes and the fountains; "it doesn't have to be a perfect copy of the
game's particles, it is more of an example." Research in `docs\agent-work\ui-rounds\research-particles.md`
(sections 1, 2, 4 and the addendum 5); the whole design in `UI-R12-particle-preview.md`, of
which this brief is the pure half (its sections A, B, the texture decoding of C, and the
self-tests of E).

Goal: a pure, deterministic particle layer with no Avalonia or GL types: a look table for the
thirteen effect names, a seeded simulation that turns emitters into camera-facing quads, the
four game textures decoded into `RgbaImage`s with a generated fallback sprite, and four
self-tests. Non-goals: no rendering, no timer, no ToolState or window changes, no README (the
sibling does those), no parsing of the game's particleeffects.ini / particlesystems.ini, no new
packages.

## Contract (implement exactly; the sibling worker compiles against it)
All in namespace `WorldOverhaul.BuildingEditor.Viewport`, files under `Editor\Viewport\`,
`Vector3` is `System.Numerics.Vector3`, `RgbaImage` is the existing
`WorldOverhaul.BuildingEditor.Formats.RgbaImage(int Width, int Height, byte[] Rgba)`.

```csharp
public enum ParticleTexture { FactoryBlack, FactoryGray, FactoryWhite, MudWater }
public enum ParticleCurve { Linear, Square, Sqrt }     // u, u², √u of the life fraction

public sealed record ParticleLook(
    ParticleTexture Texture, int Frames,
    float WidthStart, float WidthEnd, float Lifetime, float SpawnInterval, int PerSpawn,
    float Speed, float ConeDegrees, float SpeedJitter, Vector3 Acceleration,
    ParticleCurve SizeCurve, ParticleCurve ColourCurve,
    float TintStart, float TintEnd, float AlphaStart, float AlphaEnd,
    float RotationSpeed, float RotationSpread, float SpawnRadius, bool KillBelowOrigin)
{
    public float WidthAt(float u);   // lerp(WidthStart, WidthEnd, SizeCurve(u)), u clamped to 0..1
    public float TintAt(float u);    // lerp(TintStart, TintEnd, ColourCurve(u))
    public float AlphaAt(float u);   // lerp(AlphaStart, AlphaEnd, ColourCurve(u))
}

public static class ParticleLooks
{
    public static ParticleLook? For(string effect);      // the thirteen names below, case-sensitive like the game; null otherwise (also for null/empty)
    public static IReadOnlyList<string> Names { get; }   // the thirteen names in the table's order
}

public readonly record struct ParticleEmitterSpec(int Key, Vector3 Origin, string Effect);

public readonly record struct ParticleQuad(
    Vector3 Center, float HalfSize, float Rotation, int Frame, int Frames,
    ParticleTexture Texture, Vector3 Tint, float Alpha);

public sealed class ParticleSimulation
{
    public ParticleSimulation(int seed);
    public void SetEmitters(IReadOnlyList<ParticleEmitterSpec> emitters);
    public void Step(float dt);
    public bool IsIdle { get; }         // true when there are no emitters
    public int EmitterCount { get; }
    public int LiveCount { get; }       // live particles over all emitters
    public List<ParticleQuad> Quads(Vector3 cameraPosition, Vector3 cameraRight, Vector3 cameraUp);
}

public static class ParticleTextures
{
    public static string FileName(ParticleTexture texture);   // "factory_black.dds", "factory_gray.dds", "factory_white.dds", "mudwater.dds"
    public static int Frames(ParticleTexture texture);        // 4, 4, 4, 1: the factory atlases are 4x1 (frame i covers u in [i/4, (i+1)/4], v 0..1), mudwater is one frame
    public static RgbaImage? TryLoad(string mediaRoot, ParticleTexture texture, out string? error);
        // reads <mediaRoot>\particleeffect\<FileName> and decodes it with DdsImage.Decode; returns null and a one-line error
        // (missing file, decode exception message) instead of throwing
    public static RgbaImage FallbackSprite();
        // 64x64, white, soft and round: alpha 1 at the centre falling off smoothly to 0 at radius 30 px, the outermost
        // pixel ring fully transparent; RGB white everywhere (straight alpha, not premultiplied)
}
```

## Done when
- UI-R12a-A: `Editor\Viewport\ParticleLook.cs` holds the enums, the record and `ParticleLooks`
  with this table as the only place with tuning numbers (the user wants to tune it there):

  | Look | Texture | Width start -> end (m) | Life (s) | Interval (s) | Per spawn | Speed | Cone | Acceleration (x y z) | Curves size / colour | Tint | Alpha | Rotation |
  | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
  | residential_heating | FactoryBlack | 1 -> 12 | 3.0 | 0.35 | 1 | 0.3 | 180 | 1.35 1.8 1.35 | Square / Sqrt | 0.47 -> 1 | 1 -> 0 | 0.09 |
  | factory_small_black / _gray / _white | Black / Gray / White | 1.5 -> 18 | 4.5 | 0.2 | 1 | 0.3 | 180 | 1.35 1.8 1.35 | Square / Sqrt | 0.47 -> 1 | 1 -> 0 | 0.09 |
  | factory_medium_black / _gray / _white | Black / Gray / White | 2 -> 36 | 7.2 | 0.2 (white and gray 0.25) | 1 | 0.3 | 180 | 1.35 1.8 1.35 | Square / Sqrt | 0.47 -> 1 | 1 -> 0 | 0.09 |
  | factory_big_black / _gray / _white | Black / Gray / White | 3 -> 60 | 9.5 | 0.2 | 1 | 0.3 | 180 | 1.35 1.8 1.35 | Square / Sqrt | 0.47 -> 1 | 1 -> 0 | 0.09 |
  | fountain1 / fountain2 / fountain3 | MudWater | 0.6 -> 5 | 1.7 | 0.05 / 0.04 / 0.05 | 2 | 21 / 30 / 36 | 6 | 0 -36 0 | Linear / Linear | 1 -> 1 | 1 -> 0 | 0.6 |

  All: `SpeedJitter` 0.3, `SpawnRadius` 0.25 (fountains 0.3), `RotationSpread` 0.6 (fountains
  0.4), `KillBelowOrigin` true for the fountains only, `Frames` = `ParticleTextures.Frames(Texture)`.
  The thirteen names, in order: residential_heating, factory_small_black, factory_small_gray,
  factory_small_white, factory_medium_black, factory_medium_gray, factory_medium_white,
  factory_big_black, factory_big_gray, factory_big_white, fountain1, fountain2, fountain3.
  `discharge`, `factory_small_while` (a typo in one game file) and anything else give null.
- UI-R12a-B: `Editor\Viewport\ParticleSimulation.cs`. `SetEmitters`: an emitter whose `Key` and
  `Effect` are unchanged keeps its live particles and takes the new origin for future spawns;
  a changed effect resets that emitter; keys not in the new list are dropped; specs whose effect
  `ParticleLooks.For` does not know are ignored (they count in neither `EmitterCount` nor
  `LiveCount`). `Step(dt)`: dt clamped to 0..0.1 s, negative or NaN treated as 0. Per emitter a
  spawn accumulator that starts at `SpawnInterval` (so the first step spawns) gains dt and, while
  it is at least `SpawnInterval`, spawns `PerSpawn` particles and loses `SpawnInterval`. A new
  particle: position = origin + a random offset inside the box of half-extent `SpawnRadius`;
  velocity = `Speed * (1 + jitter)` with jitter uniform in ±`SpeedJitter`, along a random
  direction within `ConeDegrees` of +y (uniform in the cone; 180 = any direction); frame uniform
  in 0..Frames-1; rotation uniform in ±`RotationSpread`·π; rotation speed `RotationSpeed` with a
  random sign; age 0. Each step for every particle: `v += Acceleration * dt`, `p += v * dt`,
  `rotation += rotationSpeed * dt`, `age += dt`; a particle is removed when `age >= Lifetime`, or
  when `KillBelowOrigin` and `p.y < origin.y`. Cap per emitter: `ceil(Lifetime / SpawnInterval)
  * PerSpawn + PerSpawn` live particles; when a spawn would exceed it, the oldest particle of that
  emitter is recycled. All randomness from one `System.Random(seed)` so two simulations with the
  same seed and the same calls are identical. `Quads(cameraPosition, cameraRight, cameraUp)`:
  one quad per live particle with `Center` = p, `HalfSize` = `WidthAt(u) / 2`, `Rotation`,
  `Frame`, `Frames`, `Texture`, `Tint` = (t, t, t) with t = `TintAt(u)`, `Alpha` = `AlphaAt(u)`,
  u = age / Lifetime; sorted far to near (descending distance from `cameraPosition`; cameraRight
  and cameraUp are accepted for the sibling's billboard maths and may go unused here). Allocate
  only the returned list per call (keep particle storage in reusable arrays or lists).
- UI-R12a-C: `Editor\Viewport\ParticleTextures.cs` as in the contract, using
  `Formats.DdsImage.Decode(bytes, sourceName)` and `File.ReadAllBytes`; `TryLoad` never throws.
- UI-R12a-D: tests in `Editor\Tests\ParticleTests.cs` (static methods, one per check, in the
  style of `Editor\Tests\ViewportTests.cs`), registered in `Editor\Tests\BuildingEditorTests.cs`
  after the existing entries as `("particles.looks", …)`, `("particles.sim", …)`,
  `("particles.quads", …)`, `("particles.textures", …)`, so `--self-test` reports 67 checks:
  - `particles.looks`: the thirteen names resolve and `Names` lists exactly them in order;
    `discharge`, `factory_small_while`, `Fountain1` and `""` give null; every look has positive
    widths, lifetime, interval and per-spawn; small < medium < big in `WidthEnd` and `Lifetime`
    for the black variants; the fountains have `Acceleration.Y < 0` and `KillBelowOrigin`;
    `WidthAt(0) == WidthStart`, `WidthAt(1) == WidthEnd`, `WidthAt` is non-decreasing over
    u = 0, 0.1, …, 1 for every look; `AlphaAt(1) == 0` for every smoke; `Frames` matches
    `ParticleTextures.Frames`.
  - `particles.sim` (seed 1, steps of 0.033 s): one `factory_medium_black` emitter at the origin
    (1, 0, 2) holds exactly 5 live particles after 30 steps; after 20 s of steps `LiveCount`
    never exceeds the cap `ceil(7.2 / 0.2) * 1 + 1 = 37`; at t ≈ 7.0 s the highest quad is more
    than 20 m above the origin and its x and z exceed the origin's by more than 10 m each (the
    smoke rises and drifts along +x and +z); one `fountain1` emitter stepped for 3 s never yields
    a quad below its origin height and its highest quad over the run lies between 2.5 and 11 m
    above the origin; `SetEmitters` again with the same key and effect but a moved origin keeps
    `LiveCount`, with a changed effect resets it to 0 for that emitter; a spec with effect
    `discharge` is ignored (`EmitterCount` 0, `IsIdle` true); two simulations with the same seed
    and the same steps return equal quad lists (sequence equality of the records).
  - `particles.quads`: with two emitters at different distances from a camera at (0, 50, 100)
    after 2 s, the returned distances to the camera are non-increasing along the list; every
    quad has `HalfSize > 0`, `Alpha` in 0..1, `Frame` in `0..Frames-1`, `Frames ==
    ParticleTextures.Frames(Texture)`; an idle simulation returns an empty list.
  - `particles.textures`: when the run has a game root (`--game-root`, or the discovered one; see
    how `BuildingEditorTests` hands it to the checks and the skipped-with-a-note convention) the
    four files decode with the sizes 1024x256 (factory_black), 128x32 (factory_gray),
    128x32 (factory_white) and 512x512 (mudwater) and `Rgba.Length == Width * Height * 4`;
    without a game root the file part is skipped with a note; always: `FileName` gives the four
    names, `TryLoad` on a folder that does not exist returns null with a non-empty error, and the
    fallback sprite is 64x64 with alpha 255 at the centre pixel (32, 32), alpha 0 on every pixel
    of the outermost ring, alpha strictly decreasing along the row y = 32 from x = 32 to x = 62.
- UI-R12a-E: `dotnet build` 0 errors and no new warnings; `--self-test --game-root …` 67/67,
  0 skipped; the report.

## Context to read
- `docs\agent-work\ui-rounds\research-particles.md` (sections 1, 2, 4, 5) and
  `docs\agent-work\ui-rounds\UI-R12-particle-preview.md` (the whole design; you build A, B,
  the decode part of C and the self-tests of E).
- `Editor\Formats\DdsImage.cs` (`RgbaImage`, `Decode`), `Editor\Sources\GameRoot.cs`
  (`MediaRoot(gameRoot)`), `Editor\Tests\BuildingEditorTests.cs` (registration, how the game
  root reaches the checks, the skipped-with-a-note convention), `Editor\Tests\ViewportTests.cs`
  (the style of pure checks) and `Editor\Tests\TestSupport.cs` (`GameRoot`, `MediaRoot`).

## Files and ownership
May change: `Editor\Tests\BuildingEditorTests.cs` (the four registrations only).
May create: `Editor\Viewport\ParticleLook.cs`, `Editor\Viewport\ParticleSimulation.cs`,
`Editor\Viewport\ParticleTextures.cs`, `Editor\Tests\ParticleTests.cs`,
`docs\agent-work\ui-rounds\UI-R12a-report.md`.
Must not change: everything else in the copy (no viewport, ToolState, window, README, csproj or
lock-file changes). Never: delete anything, add packages, edit image files, touch files outside
the working directory, write to the read-only input.

## Implementation freedom
The random distribution inside the cone, the particle storage layout and the easing details are
yours within the table's values and the semantics above. Keep the look table the only place
with tuning numbers.

## Verification (run by the worker; Fable reruns the main command once)
Working directory: the copy passed by the launcher.
- `dotnet build App\WorldOverhaul.BuildingEditor.App.csproj -c Debug` -> "Build succeeded", 0 errors, no new warnings.
- `dotnet run --project App\WorldOverhaul.BuildingEditor.App.csproj -c Debug --no-build -- --self-test --game-root "C:\Program Files (x86)\Steam\steamapps\common\SovietRepublic_Dev"` -> "67/67 checks, 0 failed, 0 skipped", exit 0.
No UI smoke test run is needed here (nothing in the UI changes).
Allow rules needed: PowerShell(dotnet:*), PowerShell(Get-ChildItem:*), PowerShell(Get-Content:*),
PowerShell(Select-String:*), PowerShell(Test-Path:*), PowerShell(New-Item:*),
PowerShell(Copy-Item:*), PowerShell(Get-Item:*), PowerShell(Measure-Object:*).

## Budget, checkpoint and stop rules
Turn budget 120. Order of work: (1) `ParticleLook.cs`; (2) `ParticleSimulation.cs`;
(3) `ParticleTextures.cs`; (4) `ParticleTests.cs` and the registrations; (5) the build, the
self-test run, the report. Build and test only at the end: do not run `dotnet build` or the
self-test while (1) to (4) are being written (the user asked for this to shorten the rounds);
then run the build once, fix the compile errors, run the self-test once, fix what failed and
rerun it. Never write more than about 250 lines of code in one response: write a file in parts
(Write, then Edit appends of at most ~200 lines). If a check outside your scope fails for a
reason you cannot fix within the "may change" list, stop and report it with the failing
assertion text. Report missing contracts, unsafe conflicts, unavailable environment or repeated
failures instead of inventing requirements. No nested agents, no permission changes, no commits,
merges or deploys.

## Required return
The report from the role prompt: STATUS, task and workspace, changed paths and behaviour, each
verification command with exit status and result, outstanding risks and decisions for Fable,
resume checkpoint if unfinished. Write it to the report path and repeat it in your reply. Only
Fable accepts.
