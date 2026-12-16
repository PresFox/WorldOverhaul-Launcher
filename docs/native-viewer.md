# Native C3D viewer

[Quick guide for agents generating model and road sheets](native-viewer-sheets.md)

The Building Editor and launcher asset editors share `WorldOverhaul.NativeViewer.exe`. The Windows x64 helper loads the selected game's `C3DDLL64.dll` and media. It can supply a live editor view or run a capture from the command line. Leon maintains the viewer and its Building Editor integration. [Viewer commands and examples](../NativeViewer/README.md)

## What the viewer owns

- **Editor playback.** An optional frame clock drives a truck or train along a prepared lane, track or explicit path. It also drives native NAF clips, particle emitters, wheels, bogies and one live C3D sound event. [Playback commands and moving examples](native-viewer-playback.md)
- **Junction inspection.** The catalogue editor opens on a four-way junction. Choosing an element frames a placed pole and head or signpost and sign face. The camera fits their transformed model bounds at the current viewport aspect ratio. Reset view and catalogue thumbnails use the full junction overview.
- **Models and scenes.** The helper renders NMF models with game materials, lighting, shadows and water. Road, footpath, rail and bridge previews use the launcher's copy of the infrastructure geometry and catalogue readers. Use these same commands for draft and saved definitions so changes in surface, accessories or width are visible as they will be saved. [Native support](../NativeSupport/README.md)
- **Building terrain and editing.** The plain, coast, mountain and border islands retain their heightmap edits for the viewer session. The helper supplies the building scene and camera. The Building Editor owns XML interpretation, component selection, undo and saving. It projects routing guides against the displayed frame so a click can select a bay or place a waypoint. [Building Editor routing](../BuildingEditor/README.md) · [Terrain presets](../NativeViewer/README.md#water-and-terrain-presets)
- **Material comparison.** The same helper photographs a road at dawn, day, dusk and night. For an NMF and MTL pair, it takes ten daytime views and one right-side night view. A named road comparison produces twelve full-resolution PNGs, a contact sheet, per-frame metadata and the material and light reports. The reports distinguish the C3D readbacks from the calibrated luminance the road sheet uses for bloom. Keep the game root, graphics settings, material, camera and phase with comparison evidence. [Capture commands and metadata](../NativeViewer/README.md#generate-a-road-or-model-sheet)

## Development direction

The bridge type editor sends the staged deck, pillar and side-wall assets to
`setBridgeAssetPreview`. The native viewer builds the crossing with the
Infrastructure span planner. Its two dry banks meet the ends of the deck, and
the riverbed determines the depth of each pillar stack. Straight road bridges
use primary spans with secondary pieces at the open ends. Curved types follow
an arc of secondary sections and use the installed road-bridge smoothing
setting. The catalogue thumbnail uses the same scene as the editor.

Use the same C3D helper for standalone captures and embedded previews. Keep building selection and edits in the managed editor, and use the viewer for rendering, camera state and frame capture. Compare renderer changes against matching game captures using the same camera, phase, graphics settings and material. Road sheets use the mid era and grow season and report measured and adapted luminance for each pose. [Frame capture and comparison commands](../NativeViewer/README.md#generate-a-road-or-model-sheet)

## Verification history

| Date and installation | What was verified |
| --- | --- |
| October 2026, previous Dev | The standalone viewer rendered textured terrain and sky through C3D and shut down after a bounded run. [First native smoke check](../NativeViewer/README.md#first-milestone-validation-2026-10-29) |
| November 2026, previous Dev | Island captures checked the ocean horizon, excavation and camera changes. A hidden C3D footpath run widened a draft from 3 m to 5 m while retaining its lamp spacing. [Ocean checks](status/NativeViewer.md#building-island-ocean-and-horizon-2026-11-19) · [Footpath checks](status/NativeViewer.md#footpath-definition-editor-2026-11-21) |
| November 2026, previous tester | The mud-road material sheet contained twelve 2560 × 1600 PNGs with matching frame metadata. The lighting row shared the same phase across poses, while luminance was measured for each pose. [Material and lighting checks](status/NativeViewer.md#material-and-lighting-column-2026-11-26) |
| December 2026, previous Dev | A writable garage with 32 bays exercised component selection and placement in the native scene. The edited INI and legacy XML reopened with the saved coordinates. [Garage check](status/BuildingEditor.md#editing-legacy-components-in-the-viewer-2026-12-02) |
| 5 December 2026, `_WODEV/gameDev`, C3D 1.2.0.9 | The deployed viewer supported mesh picking, cut height and orbit in the Building Editor. The border-island test also exercised terrain digging and reset. All 12 mud-road shots on both 1.2.0.9 and 1.1.1.13 returned identical measured luminance for matching poses, applied the bloom correction and verified restoration of the original adapted luminance. |

The x64 `RelWithDebInfo` helper installed in `gameDev/WorldOverhaul/include` matched the executable in `build/native-viewer/RelWithDebInfo` by SHA-256. The paired sheets, capture metadata and Building Editor interaction log from the compatibility check are in `_WODEV/build/native-viewer/checks/c3d-1.2.0.9-fixed-20261205-142655/`. [Development build](../README.md#development-build-in-_wodev)

For another C3D build, check the exported interfaces and the frame readbacks used by the comparison. Wine/Proton graphics compatibility also remains unverified. [Compatibility notes](../NativeViewer/README.md#compatibility)

The [historical status archive](status/NativeViewer.md) retains the original commands, build hashes, capture locations and limitations for each dated check.
