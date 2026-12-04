# T2 resume 1: your previous response was aborted

What happened: after 38 turns of reading, your next response exceeded the harness limit of
32,000 output tokens and was discarded. No file was written; the workspace is exactly the
accepted T1 state (both projects build, self-test 12/12). Your reading is still in this
session's context, so continue the T2 brief (docs\agent-work\phase-1\T2-viewport.md) from its
first milestone.

Rules for the rest of this task:
1. One large file per response, never more than about 350 lines in a single Write. Write a
   longer class as several partial files (`BuildingViewport.Render.cs`, `BuildingViewport.Input.cs`,
   ...) or create the file with its first part and append the rest with Edit calls in later
   responses.
2. Keep prose short; the report at the end is the only long text.
3. Build after every two or three files (`dotnet build Editor\WorldOverhaul.BuildingEditor.csproj`)
   so a mistake is found early, and run `--self-test` once the scene and bindings tests exist.
4. Everything else in the brief stands, including the build.ps1 fix, the `--screenshot` run as
   your only windowed run, and the report to docs\agent-work\phase-1\T2-report.md.
Start now with Editor\Viewport\GlBindings.cs.
