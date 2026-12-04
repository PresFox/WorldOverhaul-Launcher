# P4-T1 resume 2: port mechanically, function by function; no whole-port deliberation

Your last six responses each ran past 32,000 tokens of private reasoning before writing
anything and were discarded; nothing is in the workspace yet. Your reading of the map,
routing_graph.js, its tests, the format contract and the C# code is still in your context.
The output cap is higher now, but do not lean on it. Work like this:

1. **Do not plan the whole port before writing.** Port routing_graph.js function by function,
   in the file's own order, translating each JS function literally into C# (same names as the
   brief's contract, same order of operations, same numeric formatting through
   `DirectiveValues.FormatNumber(v, 4)`, same messages). Where the JS is ambiguous, pick the
   literal reading and note it in the report; never redesign.
2. **Start now** with `Write` of `Editor\Roads\RoadModel.cs` holding only the usings, the
   `BindKind` / `Binding` / `RoadLines` / `VehicleRoad` records, the constants and an empty
   `RoadModel` class body: at most 80 lines. Build it.
3. Then add one or two JS functions per `Edit` (at most ~120 lines per response), building
   after every few edits. The same for `GraphModel.cs`, `RoadsAnalysis.cs` and the
   `RoadTests*.cs` files (one test section per Edit, registered in `BuildingEditorTests.cs`).
4. Keep private reasoning short: decide, write, build, read the compiler, fix. A response is
   never more than ~120 lines of code plus one or two lines of narration.

Everything else stands as in `docs\agent-work\phase-4\P4-T1-roads-and-graph.md`: the contracts,
the milestone order, the D3 byte-identical block, the verification commands and the report at
`docs\agent-work\phase-4\P4-T1-report.md`. Ownership: only Editor\Roads, Editor\Tests\RoadTests*.cs,
the registration in BuildingEditorTests.cs and the README Roads section. Never delete anything.
