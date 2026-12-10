# Managed native-viewer transport regressions

This .NET 8 console app references the Building Editor's production
`BuildingEditor/Editor/Viewport/NativeViewer/NativeViewerClient.cs`. Its own
apphost acts as a sequential newline-JSON child renderer. It never loads C3D,
opens a window, reads game assets or writes an installed configuration.

Build and run from the development installation (PowerShell):

```powershell
$source = 'D:/Steam/steamapps/common/SovietRepublic_Dev/WorldOverhaul/src_launcher/NativeViewer/tests/managed_transport/ManagedTransportTests.csproj'
$output = 'D:/Steam/steamapps/common/SovietRepublic_Dev/WorldOverhaul_build/road-preview-timeout-20261114'
dotnet build $source -c Release --artifacts-path "$output/transport-build"
& "$output/transport-build/bin/ManagedTransportTests/release/WorldOverhaul.NativeViewerTransportTests.exe" --output "$output/transport-results"
```

Run the EXE directly; `dotnet assembly.dll` cannot serve as the fake apphost.
The suite runs independent scenarios concurrently, including a real 16.2-second
road load and real 15-second ordinary timeout. No shortened/injected deadline
replaces those checks. Exit 0 means all scenarios passed; `results.json` records
individual outcomes, and each scenario retains the fake renderer's received
commands for inspection.

Coverage: slow road load with queued ping/resize, pre-send and queued caller
cancellation, immediate in-flight caller cancellation while retaining native
completion ordering, late reply identity, terminal ordinary timeout, process
exit with queued work, retry after a native `ok:false` rejection, and the assembled
rail-class draft and revision-checked focus request payloads.

This is managed transport evidence only. It does not verify native rendering or
claim that a particular installed road loads within the extended deadline.
