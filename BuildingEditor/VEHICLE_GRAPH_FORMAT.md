# WorldOverhaul road tools and their custom INI directives

The **WorldOverhaul road tools** choice in Routing uses the directives described here.
For **Legacy routing** and **Enhanced graph**, see the shared
[buildingGraph format specification](../../src_experimental/building-graph/buildingGraph/GRAPH_FORMAT.md).

> Moved here from the retired web tool (`tools\nmf_viewer\VEHICLE_GRAPH_FORMAT.md`) in phase 6.
> "The viewer" below is this editor, and the behaviour it describes is implemented in
> `Editor\Roads` (`RoadModel`, `GraphModel`, `RoadsAnalysis`); the contract itself is unchanged.

The Routing tab of the Building Editor builds the roads vehicles use inside a building and
generates from them the managed vehicle graph that
`WorldOverhaul/src/roadsTrafficRouting/building_vehicle_graph_authoring.md` asks a building editor to
provide (nodes with a role, directed lanes with a centerline, explicit junctions, ramps that
start where the height starts to change, the parser's reject rules). That note leaves the
token names open; the three tokens below and their argument layout are the viewer's choice
and the contract a parser in the mod has to read. Nothing in the mod reads them yet
(2026-09-19).

The game parser skips the tokens and their continuation lines as unknown words, so a file
with roads and a graph still loads in the game and in the Building Editor.

## Coordinates

Positions are building-local and written in the order every other coordinate in the file
uses: `x y z` with `y` the height, the NMF model's axes. The viewer's fields show them the way
the game's Building Editor does: X, Y (the file's `z`) and Z (the file's `y`, the height).
Numbers carry up to four decimals. "Right of travel" follows the mod's rule
(`building_local_lane_graph.cpp`): for a ground direction `(dx, dz)` the right-hand side is
`(dz, -dx)`.

## Roads: what the user edits

```text
$VEHICLE_ROAD <id> [ONEWAY]
start <x> <y> <z> [CONNECTION <index> | STATION <index> | PARKING <index>]
end <x> <y> <z> [CONNECTION <index> | STATION <index> | PARKING <index>]
curve <x> <y> <z>
width <metres>
speed <km/h>
categories <name> [<name> …]
```

- `id`: a whole number, unique among the roads of the file. The viewer numbers from 1.
- `start` and `end` are the two ends. A binding names the native element the end sits on:
  a road connection (the two-point `$CONNECTION_ROAD*` directive; the index counts every
  two-point `$CONNECTION_*` directive of the file in file order, whatever its kind, the way the
  Connections tab lists them), or a `$VEHICLE_STATION` or `$VEHICLE_PARKING` bay (indexed per
  kind from 0, the convention of the native `_PID` tokens). The viewer writes the binding
  when an end is snapped to the element and puts the end exactly on the connection point or
  the bay's stop point.
- `curve`: the control point of a quadratic curve through the two ends; without it the road
  is straight. The viewer samples a curve every 2 m or so (6 to 40 pieces).
- `ONEWAY`: one lane, from `start` to `end`, on the centerline. A two-way road has a lane
  per direction, each a quarter of the width to the right of its travel.
- `width` (default 7 m), `speed` and `categories` are optional and are copied onto the lanes
  the road produces (a two-way road's lanes get half the width). Category names are uppercased
  words; the mod defines which names exist.
- Tokens after `ONEWAY` on the head line and continuation lines the viewer does not understand
  are kept and reported.

Roads join where their ends share a position (to the millimetre): the viewer snaps an end to
another road's end, cuts a road in two when an end lands on its inside, and cuts two roads that
cross at one level (less than 1.5 m apart in height) so that they meet at a junction. Ends
that merely lie near each other are not joined.

## The generated graph

Whenever a road changes, the viewer rewrites the block below the last road: a comment line
that says so, then the nodes, then the lanes.

```text
$VEHICLE_GRAPH_NODE <id> <x> <y> <z> <role> [<index>]

$VEHICLE_GRAPH_EDGE <id> <from node id> <to node id>
width <metres>
speed <km/h>
categories <name> [<name> …]
<x> <y> <z>
<x> <y> <z>
```

| role | meaning | index |
|---|---|---|
| `LANE` | an ordinary lane endpoint | none |
| `JUNCTION` | a node where lanes branch or merge | none |
| `PORT_IN` | inbound road port, vehicles enter here | the road connection |
| `PORT_OUT` | outbound road port, vehicles leave here | the road connection |
| `STATION` | destination: a vehicle station bay | the `$VEHICLE_STATION` |
| `PARKING` | destination: a vehicle parking bay | the `$VEHICLE_PARKING` |

- A lane's centerline is the start node's position, the `x y z` continuation lines in order,
  then the end node's position; the ends are not repeated in the block. `width`, `speed` and
  `categories` are optional, one per lane. The block ends at the next `$` token; no `end` line
  is written, so the Building Editor's closing `end` stays the last line of the file.
- How the roads become the graph:
  - every road gives one lane per direction (one for a one-way road), with the road's
    samples as intermediate points, and a node at each lane end;
  - at a junction, every lane arriving from one road gets a turn lane to every lane leaving
    on another road, as a curve with five intermediate points; lane ends that coincide (a
    straight continuation) share their node and need no turn;
  - a two-way road that ends free gets a U-turn lane around its end; a one-way road just ends;
  - an end bound to a road connection gets its ports beside the connection point, offset a
    quarter of the road width: the entry to the right of the inbound direction, the exit to the
    right of the outbound one (the mod's "left of outward" and "right of outward"). Only the
    ports a lane uses are written, so a one-way road leaving a connection gets an entry and
    no exit, and its lane meets the port on the centerline;
  - an end bound to a bay gets one destination node on the bay's stop point, where every
    lane arriving ends and every lane leaving starts;
  - a lane end with more than one lane leaving or arriving is a `JUNCTION`, the others are
    `LANE`.
- Ids are renumbered on every generation, so they are not stable across edits; the ports and
  bays are identified by their bindings, not by their ids.

## Validation the viewer reports

Road errors: a missing or malformed `start` or `end`, a bad binding word, a straight road
shorter than 0.1 m, a width or speed that is not a positive number. A road with an error, or
any road shorter than 0.1 m, produces no lanes.

Graph errors (the authoring note's reject conditions, plus what cannot work): a node or lane
id used twice, a lane whose node does not exist or that starts and ends at the same node, a
coordinate, width or speed that is not a number, a port whose connection does not exist or is
not a road, a destination whose bay does not exist, a lane without length, a destination with
no route from any `PORT_IN` or no route to any `PORT_OUT` along the lane directions.

Warnings: a continuation line that is not understood, a node no lane touches, an entry no
lane leaves, an exit no lane reaches, a graph without an entry or without an exit. A
generated graph can only raise the route errors (a bay no road reaches from a connection,
or that cannot get back out) and the missing entry or exit; the others come from
hand-written files.

A file that holds graph directives but no roads (written by hand or by an older version) is
shown as it is and replaced by the generated block once the first road is drawn.

## Example

Two roads from road connection 1 (the file's second connection): a straight one to a
junction and a curved one on to the station bay 0.

```text
$VEHICLE_ROAD 1
start -20 0 0 CONNECTION 1
end -6 0 0

$VEHICLE_ROAD 2
start -6 0 0
end -11 0 16.5 STATION 0
curve 4 0 8
width 6
categories BUS

// Vehicle graph generated by the Building Editor from the roads above; it is rewritten whenever a road changes
$VEHICLE_GRAPH_NODE 1 -20 0 -1.75 PORT_IN 1
$VEHICLE_GRAPH_NODE 2 -20 0 1.75 PORT_OUT 1
…
```
