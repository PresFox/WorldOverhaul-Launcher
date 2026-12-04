# P4-T1 resume: your last response was discarded (32,000 output-token cap)

Your previous response tried to write a whole source file in one go and exceeded the 32,000
output-token maximum, so it was discarded: nothing has been written to the workspace yet, and
everything you read (the map, routing_graph.js, its tests, the format contract, the Document
and Objects code, the test harness) is still in your context. Continue the P4-T1 brief
(`docs\agent-work\phase-4\P4-T1-roads-and-graph.md`) from here with one hard rule:

- **Never emit more than about 250 lines of code in one response.** Create each file with its
  first part (`Write`, at most ~250 lines: usings, records, constants and the first methods),
  then extend it with `Edit` calls that each append at most ~200 lines (replace the file's last
  closing brace with the next methods plus the brace). Build after each file is complete.
  RoadModel.cs, GraphModel.cs and the test files will each take several responses; that is
  expected. A response that also carries long prose counts against the same cap, so keep the
  narration to one or two lines.

Everything else in the brief stands: the contracts, the milestone order (RoadModel parse/write +
section 1 checks; geometry + section 2; GraphModel generate + sections 3-7; cutting/moving +
section 8; block writing + section 9; hand-written graphs + section 10; analysis adapter), the
verification commands, the report at `docs\agent-work\phase-4\P4-T1-report.md`, and the
ownership rules (no changes outside Editor\Roads, Editor\Tests\RoadTests*.cs,
BuildingEditorTests.cs registration, README Roads section). Deletion is blocked in your sandbox;
never try to delete anything.
