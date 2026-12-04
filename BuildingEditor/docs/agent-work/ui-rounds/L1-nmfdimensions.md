# L1: the launcher's NmfDimensions reads `fromObj` files the way the game does (no 4-byte alignment after the index stream)

## Assignment
Executor: deepseek worker (model deepseek-v4-pro, effort high, max turns 60)
Phase: launcher follow-up to the Building Editor's UI-R8 (the editor now writes NMF files with any triangle count)
Working directory: C:\Program Files (x86)\Steam\steamapps\common\SovietRepublic_Dev\WorldOverhaul\src\GuiInjector (edits are accepted only here)
Read-only inputs: C:\Program Files (x86)\Steam\steamapps\common\SovietRepublic_Dev\WorldOverhaul\src\BuildingEditor\Editor\Formats\NmfReader.cs (the loader-faithful reader; read, never edit)
Baseline: no Git in this tree. The launcher builds Debug with 0 errors and its `--self-test` passes.
Dependencies: none (UI-R8 in the editor is independent).
Report path: C:\Program Files (x86)\Steam\steamapps\common\SovietRepublic_Dev\WorldOverhaul\src\BuildingEditor\docs\agent-work\ui-rounds\L1-report.md

## Goal and non-goals
`NmfDimensions.cs` (`Parse` and `ScaleWidth`) locates a mesh's position stream at record + 0x100 +
indices * 2 and, for `fromObj` files only, rounds that offset up to a multiple of 4
(`positions=(positions+3)&~3`). The game's loader does not: it advances by exactly the stream
size (see the summary of `NmfReader.cs`, the editor's loader-faithful reader, and its comment
"Draw groups are packed with no padding"). For a mesh with an odd triangle count (index stream not
a multiple of 4 bytes) the launcher therefore reads the wrong floats: the dimensions are wrong and
`ScaleWidth` scales the wrong bytes. Until now this never surfaced because the editor's writer
refused odd triangle counts; with UI-R8 it writes them, and the official converter's files were
never guaranteed even either.

Goal: `Parse` and `ScaleWidth` use the unpadded offset for both signatures, with a self-test that
proves it on an odd index count. Non-goals: no other change to the NMF handling, no change to the
editor, no new packages, no change to `build.ps1` or the installer.

## Done when
- L1-A: in `NmfDimensions.cs` the two alignment statements are gone (`if(!native)positions=(positions+3)&~3;`
  in `ScaleWidth`, `if(converted)positions=(positions+3)&~3L;` in `Parse`); the position stream
  starts at record + 0x100 + indices * 2 for `fromObj` and `B3DMH` alike. The file's leading
  comment says so ("streams are packed with no padding, as the game's loader reads them").
- L1-B: `InfrastructureEditTests` (the synthetic `fromObj` mesh near the end of its direct-edit
  check, `byte[] mesh=new byte[88+256+112]`) gains a second synthetic mesh with an odd index
  count: 2 vertices, 3 indices (`U(88+0xEC,3)`), the three uint16 indices at 88+0x100, and the
  two vertices' positions written at 88+0x100+6 = 350 (so the record needs 6 more bytes and the
  header lengths follow). Assert `NmfDimensions.Parse` returns the same width / height / length
  as for the even mesh, that `ScaleWidth(mesh,1.25)` scales the width and leaves height and
  length, and that a copy of the same bytes with the positions written at the padded offset 352
  instead is NOT read as those dimensions (so the test fails if the alignment ever returns). One
  new "PASS:" line names the odd-count check.
- L1-C: `dotnet build WorldOverhaul.Injector.csproj -c Debug` 0 errors and no new warnings;
  `dotnet run --project WorldOverhaul.Injector.csproj -c Debug --no-build -- --self-test` exits 0
  with every existing PASS line plus the new one; `status.md` in this folder gets one bullet
  ("Fable / DeepSeek (2026-09-23): NmfDimensions no longer aligns the fromObj position stream …");
  the report written.

## Contracts
- `NmfDimensions.Parse(byte[])`, `Read(string)` and `ScaleWidth(byte[], double)` keep their
  signatures and every other check (record lengths, flags 0x4013A, vertex limits, the trailing
  native boundary rule).
- Nothing else in the launcher changes behaviour.

## Context to read
- `NmfDimensions.cs` (all of it: 63 lines).
- `InfrastructureEditTests.cs`: the synthetic mesh at the end of the direct-edit check and the
  `Check` / `Reject` helpers; `SelfTests.cs` for how checks are listed and what `--self-test` prints.
- The read-only `NmfReader.cs` in the editor: the summary comment and the cursor arithmetic
  around "indexOffset = cursor; cursor += (long)indexCount * 2".
- `status.md` (this folder): the bullet style of the latest entries.

## Files and ownership
May change: `NmfDimensions.cs`, `InfrastructureEditTests.cs`, `status.md`.
May create: the report at the report path (outside this folder, in the editor's docs; that one
path is allowed), nothing else.
Must not change: everything else in `src\GuiInjector`, anything under `src\BuildingEditor`
except the report file, `build.ps1`, `build-installer.ps1`, the csproj and lock files, `release\`.
Never: delete anything, add packages, run `build.ps1 -Deploy`, touch files outside the working
directory except the report.

## Implementation freedom
How the odd-count synthetic bytes are laid out is yours as long as the assertions in B hold.

## Verification (run by the worker; Fable reruns the main command once)
Working directory: C:\Program Files (x86)\Steam\steamapps\common\SovietRepublic_Dev\WorldOverhaul\src\GuiInjector
- `dotnet build WorldOverhaul.Injector.csproj -c Debug` -> "Build succeeded", 0 errors, no new warnings.
- `dotnet run --project WorldOverhaul.Injector.csproj -c Debug --no-build -- --self-test` -> exit 0, the PASS lines including the new odd-count line.
Allow rules needed: PowerShell(dotnet:*), PowerShell(Get-ChildItem:*), PowerShell(Get-Content:*),
PowerShell(Select-String:*), PowerShell(Test-Path:*), PowerShell(Get-Item:*).

## Budget, checkpoint and stop rules
Turn budget 60. Milestones: (1) the two alignment statements removed, build green; (2) the
odd-count self-test; (3) status.md and the report. If the self-test fails outside your scope,
stop and report the failing line. No nested agents, no permission changes, no commits, merges or
deploys.

## Required return
The report from the role prompt: STATUS, task and workspace, changed paths and behaviour, each
verification command with exit status and result, outstanding risks, resume checkpoint if
unfinished. Write it to the report path and repeat it in your reply. Only Fable accepts.
