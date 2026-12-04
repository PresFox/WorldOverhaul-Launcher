# Research: the game's building particle effects, and imitating them in the editor

Date: 2026-09-23. Asked by the user: "research the game's different particles for buildings and
see or we can create something that looks like them inside the editor". Read-only research over
the installed game files and the `soviet-republic-research` decompilation (manifests and analysis
docs; the decompiled C3D functions listed in
`analysis\particles\PARTICLE_EFFECT_EXTENSION_OPTIONS.md`). No game or editor code was changed.

## 1. Where the game defines them

- Building.ini attaches an effect with `$PARTICLE <effect> x y z a b` (the schema's `particle`
  enum has 15 names; two more tokens use a fixed effect: `$PARTICLE_REACTOR x y z` and
  `$PARTICLE_SNOWREMOVE x y z a b`). `x y z` is a local position in the model frame (x, y up, z). The building parser
  (`SOVIET64.exe!0x14010E1F0`) reads the name, three floats and two more floats and keeps them
  as an attachment record (position, effect pointer, two spawn modifiers). The two trailing
  floats reach `C3D_PARTICLEFFECT::SpawnParticles` as its two float modifiers, which scale
  size/lifetime and source alpha downstream (the exact mapping is in section 5). Native usage:
  280 attachments use `1 1`, 51 use `1.0 1.0`, 9 use `0.5 0.5`.
- The effect recipes live in `media_soviet\particleeffect\particleeffects.ini`
  (`$PARTICLEEFFECT <name>`: `$SPAWNFREQ`, one or more `$EFFECTPART` with `$PARTICLESYSTEM
  <ident>`, `$SPAWNPARTICLES n` and an `$EMITTER` block) and the particle appearance in
  `media_soviet\particleeffect\particlesystems.ini` (`$PARTICLESYSTEM` with `IDENT`, `TEXTURE
  <file> <framesX> <framesY>`, colours, sizes, lifetime, gravity, rotation, interpolation modes,
  soft-particle settings). Both are loaded at game start by the C3D particle library
  (`C3DDLL64.dll!0x1800C11D0`); 51 systems and 49 effects ship. Fields are read in a fixed order,
  so a definition block is a record, not a free key/value list.
- Textures under `media_soviet\particleeffect\`: `factory_black.dds` (DXT5, 1024x256 = four
  256x256 frames of a dark puffy cloud), `factory_gray.dds` and `factory_white.dds` (DXT3,
  128x32 = four 32x32 frames of a light wisp), `mudwater.dds` (DXT3, 512x512, one white splash
  puff, used by the fountains and the discharge), plus the non-building ones (big_smoke,
  heatnoise, fire, iskra, rockfall, rumble_*, water, snow, rain). The editor's `DdsImage.Decode`
  already reads DXT1/3/5, so these load without new code.
- The shader `media_soviet\shaders_d3d11\default_particles.inix` is a compiled D3D11 effect.
  Its reflection strings show the model: techniques `Look`, `LookLight`, `LookLightRGB`,
  `LookLightSmooth`, `LookLightRGBSmooth`, `LookDepthWrite`, `LookSmooth`, `LookHeat`,
  `LookVolumeFog`, `Normal`; constants `BillBoardDirection`, `ParticleMatrix`, per-batch arrays
  `mArray[50]`, `mColorFrameArray[50]`, `mRotationArray[50]`, `mColorRGBFrameArray[50]`,
  `FrameStepX/Y` (atlas stepping), `LightEmitting`, `SmoothLength`, `DepthOffset`,
  `DepthProjMatrix`; states `NoCullRS`, `NoZWriteDS` / `NoZEnableNoZWriteDS`, blend states
  `AlphaBlending` and `AlphaBlendingOne` (additive for light-emitting systems). So: camera-facing
  quads, 50 per draw, per-particle colour, frame and rotation, alpha blended without depth
  writes, optional soft-particle fade against the depth buffer.

## 2. The building effects (the `particle` enum) and their native use

| Effect | Native attachments | System | Texture (frames) | Colour src -> dst | Base size src -> dst | Life (ms) | Gravity (x y z) |
| --- | --- | --- | --- | --- | --- | --- | --- |
| residential_heating | 65 | residential_heating | factory_black (4x1) | ff777777 -> ffffff | 0.35 -> 0.35 | 3000 | .0015 .002 .0015 |
| factory_small_gray | 58 | factory_small_gray | factory_gray (4x1) | ff777777 -> ffffff | 0.5 -> 0.5 | 4500 | same |
| factory_small_white | 48 | factory_small_white | factory_white (4x1) | same | 0.5 -> 0.5 | 4500 | same |
| factory_medium_black | 41 | factory_medium_black | factory_black | same | 1 -> 1 | 7200 | same |
| factory_medium_gray | 34 | factory_medium_gray | factory_gray | same | 1 -> 1 | 7200 | same |
| factory_big_black | 29 | factory_big_black | factory_black | same | 1 -> 2 | 9500 | same |
| factory_medium_white | 19 | factory_medium_white | factory_white | same | 1 -> 1 | 7200 | same |
| factory_big_gray | 11 | factory_big_gray | factory_gray | same | 2 -> 2 | 9500 | same |
| factory_big_white | 10 | factory_big_white | factory_white | same | 2 -> 2 | 9500 | same |
| factory_small_black | 7 | factory_small_black | factory_black | same | 0.5 -> 0.5 | 4500 | same |
| fountain1 / fountain2 / fountain3 | 9 / 4 / 1 | fountain | mudwater (1x1) | ffffffff -> ffffff | 0.3 -> 2.5 | 1700 | 0 -.04 0 |
| discharge | 3 | discharge | mudwater | ffffffff -> ffffff | 1.3 -> 3.5 | 1000 | 0 -.04 0 |
| factory_small_while | 1 (a typo in one native file) | none | | | | | |

Smoke systems share: `ROTATIONSPEED 0.003`, `RANDROTATION 1` with factor 0.6,
`INTERPOLATIONMODE 1`, `COLORINTERPOLATIONMODE 3`, `DEACCELERATEFACTOR 0`, `LIGHTEMITTING 0`,
`SMOOTHLENGTH` 1..6 and `DEPTHOFFSET` -0.3..-2.5 growing with the size class, `DISABLESORTING 0`.
The fountain system: `ROTATIONSPEED 0.02`, `FLIPMODE 1`, `INTERPOLATIONMODE 0`,
`COLORINTERPOLATIONMODE 0`, `SMOOTHLENGTH 0.1`, `MAXNUMPARTICLES 30000`.

Emitters (from `particleeffects.ini`):

| Effect | SPAWNFREQ | Particles per spawn | Type | Dimension | Angle factor | Spawn dir calc / rand | Spawn power min..max (mode) | Src frame | Src size mul (mode) | Dst size mul (mode) |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| factory_* (all nine) | 200 (medium_white and medium_gray: 250) | 1 | 1 | 0.25 | 0.5 | 1 / 0.8167 | 0..0.02 (2) | 0..3 (1) | 1..1.7 (2) | 18..23 (1) |
| residential_heating | 350 | 1 | 1 | 0.25 | 0.5 | 1 / 0.8167 | 0..0.02 (2) | 0..3 (1) | 1..1.7 (2) | 18..23 (1) |
| fountain1 / 2 / 3 | 50 / 40 / 50 | 2 | 3 | 0.3 | 0.2917 | 0 / 0.025 | 0..0.7 / 0..1.0 / 0..1.2 (0) | 0 | 1 (0) | 1 / 1 / 1..1.5 (0) |
| discharge | 50 | 1 | 1 | 0.3 | 0.2917 | 0 / 0.025 | 0..0.5 (0) | 0 | 1 (0) | 1 (0) |

`$SPAWNFREQ` is an interval in the engine's millisecond-style timer domain (a larger value means
fewer spawn opportunities), per the research repo's reading of effect Refresh
(`0x1800BFBC0`). The steady-state particle counts are therefore small: a factory chimney holds
about 36 live particles (one per 200 ms over 7.2 s), a residential chimney about 9, a fountain
about 68 (two per 50 ms over 1.7 s).

The game only emits under gameplay conditions (the building works, is not paused, the camera is
within about 1000 m in the monument example); an editor preview would emit continuously, which
is what a modder placing a chimney wants to see.

## 3. Semantics from the decompilation

(Filled in from the C3D functions: emitter Initialize `0x1800BD2C0`, system Initialize
`0x1800BDA80`, SpawnParticles `0x1800BFFD0`, SpawnOneParticle `0x1800C0900`, system
SpawnParticle `0x1800BF6F0`, the per-system update and the render preparation. Pending at the
time of writing; see the addendum at the end of this file.)

## 4. Can the editor draw something that looks like them? Yes

Decision (user, 2026-09-23 16:20): "It doesn't have to be a perfect copy of the game's
particles, it is more of an example"; ignore `discharge`, `$PARTICLE_REACTOR`,
`$PARTICLE_SNOWREMOVE` and the typo name; "build a very simple particle engine to mimic the
others". The round is `UI-R12-particle-preview.md`: a fixed look table in code (no parsing of
the game's definition files), a deterministic simulation, the game's four textures with a
generated fallback sprite, one billboard pass, a 33 ms timer gated by the Effects toggle. The
design below is the fuller version this was cut from.

The viewport already has everything except a particle pass: an on-demand GL frame loop
(`RequestNextFrameRendering`), a `DispatcherTimer` pattern for continuous frames while a key is
held (`BuildingViewport.StartMoveTimer`, 16 ms), texture upload (`UploadTexture`), a decal
program drawing textured alpha quads with `DepthMask(0)`, `BlendFuncSeparate` for the
premultiplied swapchain, and the DDS decoder for the game's textures.

Proposed design (one worker round, "particle preview"; not dispatched, waits for the user):

- `Editor\Formats\ParticleDefinitions.cs` (pure): parse the game's two ini files read-only into
  `ParticleSystemDef` and `ParticleEffectDef` records (only the fields the preview uses; unknown
  fields skipped by name; the sequential field order respected). Loaded once per session from
  `media_soviet\particleeffect\`; when a file or a texture is missing the preview falls back to
  a built-in default that matches factory_medium_black, so the editor never depends on the game
  files being present.
- `Editor\Viewport\ParticleSimulation.cs` (pure, deterministic with a seeded RNG): one emitter per
  `$PARTICLE` attachment (position, effect, the two modifiers), fixed 33 ms steps, a ring buffer
  per emitter sized from spawn rate x lifetime, per particle: position, velocity, age, size
  multipliers, frame, rotation and rotation speed. Update = the recipe of section 3 (gravity,
  deceleration, size and colour interpolation, alpha fade). Output per frame: a sorted list of
  quads (centre, half size, rotation, frame, RGBA) grouped by texture.
- `Editor\Viewport\BuildingViewport.Particles.cs` (GL): one program (position + uv + colour,
  billboard axes from the camera), one dynamic VBO per texture, depth test on, depth write off,
  standard alpha blend (premultiplied output like the decals), drawn after the alpha meshes and
  before the decals and lines, sorted back to front within a frame (the smoke systems set
  `DISABLESORTING 0`). Soft-particle depth fade is optional; the first cut skips it (the editor
  has no depth texture bound; `DEPTHOFFSET` can be approximated by nudging the quad toward the
  camera by that distance, which is what the value does visually: chimneys draw in front of
  their stacks).
- Animation: a 33 ms `DispatcherTimer` in the viewport runs only while the Effects toggle is on,
  the scene has at least one particle attachment and the window is visible; it stops when the
  window is hidden or minimised, when the toggle is off, and in the headless tests. Each tick
  steps the simulation and requests one frame. The Effects toggle (`ToolState.ShowEffects`,
  landing in UI-R9) is the single switch.
- Tests: pure tests for the definition parser on the real files (counts 51 / 49, the
  factory_medium_black values above) and on a truncated copy (fallback), for the simulation
  (spawn cadence, particle count bound, size and colour at 0 %, 50 %, 100 % of life, sort order),
  and one smoke check that the timer is idle headless and that `ShowEffects` false clears the
  batch. A `--screenshot` of the fixture with one `$PARTICLE factory_medium_black` on the ramp
  for the eye check.
- Cost: about one worker round (250 turns) plus Fable's GL review; the risk is the exactness of
  the motion units (section 3), which only affects how fast the smoke rises and grows, not
  whether the preview reads as the game's smoke. Judged by a side-by-side with an in-game
  screenshot of a factory chimney; the sizes at the end of life (base 1-2 m times 18-23) are
  what makes the big plumes look right.

## 5. Addendum: decompiled semantics (C3DDLL64.dll, read 2026-09-23)

From the C3D functions in the research repo (system Initialize `0x1800BDA80`, emitter Initialize
`0x1800BD2C0`, SpawnParticles `0x1800BFFD0`, SpawnOneParticle `0x1800C0900`, system
SpawnParticle `0x1800BF6F0`, the per-system update `0x1800BE3D0`, the sorter `0x1800C2C30`, the
render `0x1800C2E50`); field offsets were matched to the ini field order.

- Time: a particle's age grows by `1000 / frame_rate` per frame, so `LIFETIME` is wall-clock
  milliseconds (stored as uint16, 7200 = 7.2 s); `$SPAWNFREQ` uses the same accumulation.
- Motion, with `k = 30 / frame_rate` per frame (so every value is "per 30 Hz tick"): `v += k *
  GRAVITY * m1`, `p += k * m1 * v`, plus a component-wise constant friction `DEACCELERATEFACTOR`
  (0 everywhere in the shipped data). `GRAVITY` is therefore an acceleration; `SPAWNPOWER` is the
  initial speed in metres per tick. In SI units: smoke `G = (0.0015, 0.002, 0.0015)` per tick² =
  `(1.35, 1.8, 1.35) m/s²` (the x/z part is the wind), initial speed at most 0.02 per tick = 0.6
  m/s; over 7.2 s a factory puff rises about 47 m. Fountain1: initial speed 0.7 per tick = 21
  m/s, `G.y = -0.04` per tick² = -36 m/s², apex about 6 m after 0.58 s; the particles pass below
  the origin before their 1.7 s life ends (faded by then).
- Emitter types: 0 point; 1 box of half-extent `DIMENSION` (all chimneys); 2 ragged sphere; 3
  cone/disc around the caller's direction shaped by `ANGLEFACTOR` (fountains); 4 rays; 5 flat
  patch. Initial direction: with `SPAWNDIR_CALC 1` it is the spawn offset's direction
  (isotropic for a box), else the caller's direction (buildings pass straight up); then
  `dir = normalize(dir + RANDFACTOR * randomUnit)`. `ANGLEFACTOR` only shapes types 3 and 4.
  So a chimney puff's upward motion comes from the acceleration, not from its spawn direction.
- Ranges (`*_MIN/_MAX/_MODE`): mode 0 = the MAX value; mode 1 = uniform between MIN and MAX;
  mode 2 = MIN + (MAX - MIN) * d with d = |offset| / DIMENSION (up to 1.73 in a box). A quirk:
  the DSTSIZE mode-2 branch tests the SRCSIZE mode.
- Size: `src = SRCSIZE * pick(EMITTER_SRCSIZE) * m1`, `dst = DSTSIZE * pick(EMITTER_DSTSIZE) *
  m1`, `size = lerp(src, dst, f(u))` with `u = age / life` and `f` by `INTERPOLATIONMODE`: 0 `u`,
  1 `u²`, 2 `u³`, 3 `√u`, 4 `u^¼`. The size is a world-space extent of a camera-facing quad
  whose local corners are ±1, so it is most likely the half-width (a factory_medium_black puff:
  half-width 1..2.2 m growing to 18..23 m).
- Colour: only the red byte and the alpha byte of `SRCCOLOR` / `DSTCOLOR` are used (red is
  broadcast to RGB as a grey tint); `grey = lerp(SRC.r, DST.r, g(u))`, `alpha = lerp(SRC.a,
  DST.a, g(u))` with `g` by `COLORINTERPOLATIONMODE` (same five curves). `DSTCOLOR ffffff` means
  alpha 0 at the end of life, which is the only fade-out; the `*FADEINTIME` fields are fade-ins
  and are 0 everywhere. Smoke: grey 0x77 -> 0xff, alpha 1 -> 0 with `√u`; size with `u²`.
- Frame: when SRCFRAME == DSTFRAME and the atlas has several cells, a uniformly random cell is
  chosen at spawn and kept for life (the chimney atlases: one of four puffs).
- Rotation: initial angle uniform in ±π * RANDROTATIONFACTOR when RANDROTATION is set; speed
  `ROTATIONSPEED` radians per tick (0.003 = 0.09 rad/s for smoke, 0.02 = 0.6 rad/s for water).
- Rendering: camera-facing quads, 50 per draw, per-particle position + size, packed colour +
  frame and rotation; depth write off, no culling; alpha blending (`LIGHTEMITTING` changes the
  ambient term, not the blend); soft-particle fade over `SMOOTHLENGTH` metres of depth
  difference with `DEPTHOFFSET` biasing the depth (negative = toward the camera) in the "Smooth"
  techniques only. Sorting is back to front by the emitter's distance along the horizontal
  camera forward (all puffs of one chimney share a key, newer ones drawing behind older ones).
- The two `$PARTICLE` trailing floats: `m1` scales the spawn offset, both sizes, the lifetime
  and the motion (a combined size / speed / duration scale); `m2` scales the source alpha
  only. Buildings pass `1 1` almost everywhere.

The UI-R12 look table converts these to SI units and rounds them; widths are scaled down
from the game's, which reach 80 m for the big plumes.
