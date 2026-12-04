# Native C3D viewport adapter

Set the options before attaching `NativeViewerViewport` to an Avalonia window:

```csharp
var viewport = new NativeViewerViewport {
    ViewerExecutable = viewerExe, GameRoot = gameRoot,
    Model = nmfPath, Material = mtlPath,
    CameraMode = NativeViewerCameraMode.Orbit,
    LightControl = true, SeasonControl = true, Interactive = true
};
viewport.Clicked += hit => SelectObject(hit.ObjectId);
viewport.SeasonChanged += season => { /* Update the host's viewing-season selection. */ };
viewport.Failed += error => ShowError(error.Message);
```

Model/material are optional. Camera defaults to Free; LightControl,
SeasonControl and Interactive default to false. Off disables user camera input,
not host commands. Optional StartupCommands remains a native JSONL startup file.
Click and season callbacks from the viewport run on Avalonia's UI thread.
Coordinates in click callbacks are native viewport pixels; world coordinates and
primitive dimensions use scene units, rotations use radians. Primitive IDs belong
to the caller. Primitive update replaces the complete supplied primitive state.

`viewport.Client` exposes model, camera-mode, daylight (0 day through 1 night),
interactive, sphere/box add/update/remove and existing camera/environment commands.
The client also supports standalone hosts through `NativeViewerOptions`; its raw
Clicked callback runs on the protocol reader thread. Do not block that callback.

Lighting and season controls use a native Popup HWND anchored inside the viewport;
ordinary Avalonia overlay layers would render behind the C3D child window. They
close when the native surface detaches. Camera and scene input remain native.
Season selection updates the native terrain, trees and seasonal model materials. The demo accepts --model,
--material and --camera-mode and provides marker add/move/remove controls.

Each viewport owns one child helper. Resize is debounced in physical pixels.
Detaching cancels work and disposes only that helper. Commands are serialized
through acknowledgement. Routine commands have a 15-second response deadline;
asset loads and renderer reconstruction have 120 seconds. Waiting behind another
command does not consume that budget. Cancellation releases the caller immediately,
but a dispatched command still drains its reply before the next command is sent.
A genuine timeout faults the connection and requires reopening the preview;
it is reported as a timeout, separately from caller cancellation.
Startup has 30 seconds, or 120 when loading trees, a road, rail, bridge or model.
Shutdown allows two seconds before terminating
only the owned process. Native Linux Avalonia is unsupported; Windows and the
Windows launcher under Wine/Proton provide HWNDs. Wine/Proton runtime verification
remains separate. Existing editor pages are not switched to this adapter.

Underground defaults to false and is available at startup or through
SetUndergroundAsync. NativeViewerBillboard represents a camera-facing textured
quad with caller ID, texture path, position, size, RGBA colour, visibility,
pickability and depth testing (default true). Add/update/remove use the existing
command channel; click callbacks identify billboards with HitKind `billboard`.
The adapter resolves nonempty texture paths to absolute paths before sending. The demo
accepts --underground and optional --billboard-texture to enable billboard controls.

Billboard Style defaults to Sprite; LampGlow requests native lamp rendering.
Strength defaults to 1. An empty texture path is retained for the native lamp
LIGHTS fallback. Lamp glows use the same IDs, update/remove methods and click
callbacks as sprites. The demo has separate add/remove lamp-glow buttons.

Startup properties: optional `CameraStart = NativeViewerCameraStart.Top`,
`CameraMode = NativeViewerCameraMode.ZoomOnly`, `Lighting = NativeViewerLighting.Night`,
and `Underground = true`. Defaults remain no camera preset, Free, Day, and aboveground.
These are supplied before native initialization; the light overlay starts at the selected lighting value.

The embedded viewport also forwards `ModelShader`, `Terrain` (Flat/River/Coast)
and optional `Water` to the native client. `RoadSourceDefinition` retains the
original asset-resolution location when `Road` points to an unsaved preview copy.
Use `await viewport.SetRoadEraAsync("old")` on the UI thread to synchronize a
host era selector with the native road and overlay; default, old, mid and late are supported.
Programmatic era changes do not raise `EraChanged`; that event reports user clicks.

Set `Season = NativeViewerSeason.Spring` to start on Grow. The optional season
is applied before `Ready`; omitting it preserves the native/startup-command
season. Road editors choose Spring and Mid for their initial view.
`IsLoadingEra` covers queued and active road, rail and bridge era requests. The existing
era overlay shows an animated wheel and “Loading era…” until completion, error
or cancellation; no extra overlay window is created and the group's size stays
fixed. The wheel resumes after a hidden/minimized overlay is shown again.

For a bridge viewport, set `Bridge = definitionPath`, `BridgeEra = "mid"` and
`EraControl = true` before attaching. `Bridge` accepts road_bridge or rail_bridge
definitions and is exclusive with Model, Road and Rail. `BridgeSourceDefinition`
retains the original asset-resolution location for an unsaved preview copy.
The matching `NativeViewerOptions` fields are appended optional parameters:
Bridge, BridgeSourceDefinition, BridgeEra (default), BridgeLength (200 metres)
and BridgeHeight (6 metres). Length must be finite and within 1–1000 metres;
height must be finite and positive and is clamped natively to the authored range.

`viewport.Client.LoadBridgeAsync(definition, era: "mid", length: 200, height: 6,
sourceDefinition: originalPath, preserveView: true)` replaces the current scene
preview while preserving the view when requested. The client also exposes
`SetBridgeEraAsync(string/NativeViewerEra)` and `ClearBridgeAsync()`.
On the UI thread, use `await viewport.SetBridgeEraAsync("late")` to synchronize
the native bridge and era overlay, including its loading indicator. Supported
eras are default, old, mid and late. `EraChanged` reports user selections only;
programmatic changes do not raise it. `Ready` exposes the client and `Failed`
reports errors through the existing viewport callbacks. Bridge load and era
commands use the 120-second asset-loading response deadline.
