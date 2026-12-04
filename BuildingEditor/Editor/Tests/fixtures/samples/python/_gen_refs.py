"""One-off generator for the phase 7 D2 references: re-runs the Python writer
(obj_to_nmf.py) over every sample OBJ and writes <stem>.py.nmf beside this script.

Run from anywhere (Python 3.14.6). The .py.nmf files are checked in as fixtures so the
C# writer can be compared against the Python writer byte for byte without Python at test
time.
"""
from __future__ import annotations

import sys
from pathlib import Path

TOOLS = Path(r"C:\Program Files (x86)\Steam\steamapps\common\SovietRepublic_Dev\WorldOverhaul\assets\two_floor_test\tools")
sys.path.insert(0, str(TOOLS))
from obj_to_nmf import convert  # noqa: E402

ROOT = Path(__file__).resolve().parent.parent
OUT = ROOT / "python"
OUT.mkdir(parents=True, exist_ok=True)

count = 0
for d in ("samples", "samples_material"):
    for obj in sorted((ROOT / d).glob("*.obj")):
        target = OUT / (obj.stem + ".py.nmf")
        try:
            convert(obj, target)
            count += 1
        except Exception as exc:  # noqa: BLE001
            print(f"FAILED {obj.name}: {exc}")
print(f"generated {count} references into {OUT}")
