"""Prepare viewer JSONL from a catalogue lamp without modifying source assets."""
import argparse
import json
from pathlib import Path

parser = argparse.ArgumentParser()
parser.add_argument("catalogue", type=Path)
parser.add_argument("identifier")
parser.add_argument("output", type=Path)
args = parser.parse_args()
data = json.loads(args.catalogue.read_text(encoding="utf-8-sig"))
entry = next(e for e in data["lights"] if str(e["id"]) == args.identifier)
commands = []
for index, lamp in enumerate(entry["lamps"], 1):
    rgb = lamp.get("color", [255, 255, 255])
    strength = float(lamp.get("strength", 1))
    radius = float(lamp["radius"])
    if len(rgb) != 3 or any(not 0 <= c <= 255 for c in rgb) or not 0 <= strength <= 100000 or not 0 < radius <= 50000:
        raise ValueError("Invalid catalogue lamp colour, strength or radius")
    color = dict(zip(("r", "g", "b"), (c / 255 for c in rgb)), a=1)
    position = dict(x=lamp["offset_x"], y=lamp["offset_y"], z=lamp["offset_z"])
    for style, size, point in [("lampGlow", 1.2, position), ("groundLight", radius * 2, dict(position, y=0))]:
        commands.append(dict(id=len(commands)+1, command="addBillboard", billboard=dict(
            id=f"{style}-{index}", style=style, texture="", position=point,
            width=size, height=size, color=color, strength=strength,
            depthTest=True, visible=True, pickable=style=="lampGlow")))
args.output.parent.mkdir(parents=True, exist_ok=True)
args.output.write_text("".join(json.dumps(c)+"\n" for c in commands), encoding="utf-8")
print(f"Prepared {len(entry['lamps'])} lamps from {entry['name']}")
