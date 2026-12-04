"""Check the viewer's bundled road shader against an explicitly rotated normal map using native captures."""
import argparse
import json
import math
from pathlib import Path
import subprocess
import tempfile

import numpy as np
from PIL import Image


SIZE = (400, 320)
# Top-down camera centred on the six-metre-wide lane. Exclude the shoulders.
LANE_BOX = (145, 65, 255, 255)
HOURS = (8.0, 16.0)


def materials(work):
    # Each block describes a unit tangent-space vector. Both components vary
    # independently, and reversing the grid gives a different spatial pattern.
    xy = np.array([
        [.72, .38], [-.12, .85], [-.66, -.49], [.2, -.77],
        [-.8, .17], [.52, -.48], [.34, .66], [-.45, -.29],
        [.09, -.85], [-.51, .60], [.72, -.18], [-.22, .42],
        [-.72, -.12], [.25, .8], [.56, -.64], [-.43, .19],
    ]).reshape((4, 4, 2))
    z = np.sqrt(1 - np.sum(xy ** 2, axis=2, keepdims=True))
    vectors = np.concatenate((xy, z), axis=2)
    rgb = np.rint(127.5 * (1 + vectors)).astype(np.uint8).repeat(16, 0).repeat(16, 1)
    turned = rgb[::-1, ::-1]
    Image.new("RGBA", (64, 64), (123, 123, 123, 255)).save(work / "diffuse.dds")
    Image.new("RGBA", (64, 64), (0, 0, 0, 255)).save(work / "specular.dds")
    paths = {}
    for name, spatial_map, invert in (
        ("authored", rgb, ()), ("both", turned, (0, 1)), ("spatial", turned, ()),
        ("red-only", turned, (0,)), ("green-only", turned, (1,)),
    ):
        data = spatial_map.copy()
        for channel in invert:
            data[:, :, channel] = 255 - data[:, :, channel]
        # Lossless DDS preserves the signed-vector equivalence at a half turn.
        Image.fromarray(data).convert("RGBA").save(work / (name + ".dds"))
        path = work / (name + ".mtl")
        path.write_text(f"$SUBMATERIAL lane\n$TEXTURE_MTL 0 diffuse.dds\n"
                        f"$TEXTURE_MTL 1 specular.dds\n$TEXTURE_MTL 2 {name}.dds\n"
                        "$DIFFUSECOLOR 1 1 1 1\n$SPECULARCOLOR 0 0 0 1\n"
                        "$AMBIENTCOLOR 0.4 0.4 0.4 1\n$SPECULARPOWER 20\n$END\n", encoding="ascii")
        paths[name] = path
    return paths


def capture(viewer, root, work, material, degrees, hour):
    name = f"{material.stem}-{degrees}-{hour:g}"
    vertices = [
        dict(x=x, y=10.05, z=z, u=u, v=v, tangentX=0, tangentZ=1)
        for x, z, u, v in ((-3, -9, 0, 0), (3, -9, 1, 0), (3, 9, 1, 3), (-3, 9, 0, 3))
    ]
    lane = dict(id="road-lane", shaderProfile="road", material=str(material), vertices=vertices,
                indices=[0, 2, 1, 0, 3, 2], textureRotationDegrees=degrees)
    commands = [
        dict(command="replaceSurfaceLayers", layers=[lane]),
        dict(command="setEnvironment", shadows=False),
        dict(command="setTime", hour=hour),
        dict(command="setCamera", x=0, y=19, z=0, yaw=0, pitch=-math.pi / 2),
    ]
    startup = work / (name + ".jsonl")
    startup.write_text("".join(json.dumps(dict(id=i, **cmd)) + "\n" for i, cmd in enumerate(commands, 1)),
                       encoding="utf-8")
    target = work / (name + ".png")
    result = subprocess.run([str(viewer), "--game-root", str(root), "--hidden", "--frames", "40",
                             "--width", str(SIZE[0]), "--height", str(SIZE[1]), "--camera-mode", "Off",
                             "--startup", str(startup), "--capture-frame", str(target)],
                            cwd=root, capture_output=True, timeout=90, creationflags=subprocess.CREATE_NO_WINDOW)
    diagnostics = result.stdout + result.stderr
    (work / (name + ".log")).write_bytes(diagnostics)
    if result.returncode or b'"ok":false' in diagnostics:
        raise RuntimeError(f"{name}: {result.returncode} {diagnostics[-1600:]!r}")
    with Image.open(target) as frame:
        assert frame.format == "PNG", (target, frame.format)
        assert frame.size == SIZE, (frame.size, SIZE)
        return np.asarray(frame.crop(LANE_BOX).convert("RGB"), dtype=np.float64)


def difference(left, right):
    return float(np.abs(left - right).mean())


def run(viewer, root, work):
    paths = materials(work)
    rows = []
    for hour in HOURS:
        candidate = capture(viewer, root, work, paths["authored"], 180, hour)
        reference = capture(viewer, root, work, paths["both"], 0, hour)
        spatial = capture(viewer, root, work, paths["spatial"], 0, hour)
        only_red = capture(viewer, root, work, paths["red-only"], 0, hour)
        only_green = capture(viewer, root, work, paths["green-only"], 0, hour)
        row = dict(hour=hour, corrected=difference(candidate, reference),
                   spatial_only=difference(candidate, spatial),
                   red_signal=difference(reference, only_green), green_signal=difference(reference, only_red),
                   missed_red=difference(candidate, only_green), missed_green=difference(candidate, only_red))
        rows.append(row)
        print(json.dumps(row), flush=True)
    (work / "measurements.json").write_text(json.dumps(rows, indent=2), encoding="ascii")
    for channel in ("red", "green"):
        strongest = max(rows, key=lambda row: row[channel + "_signal"])
        assert strongest[channel + "_signal"] >= 4, f"{channel} is not observable: {strongest}"
        assert strongest["missed_" + channel] > strongest["corrected"] + 2, (
            f"The turned lane lacks the expected {channel}-channel inversion: {strongest}")
    for row in rows:
        assert row["corrected"] < 2 and row["corrected"] + 2 < row["spatial_only"], (
            f"The turned lane does not match a physically rotated normal map: {row}")
    print("PASS both normal axes validated against the explicitly corrected DDS")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--viewer", type=Path, required=True)
    parser.add_argument("--game-root", type=Path, required=True)
    parser.add_argument("--output", type=Path, help="Parent directory for the generated test captures")
    args = parser.parse_args()
    if args.output:
        args.output.mkdir(parents=True, exist_ok=True)
    directory = Path(tempfile.mkdtemp(prefix="turned-lane-", dir=args.output)).resolve()
    print(f"Captures and measurements: {directory}", flush=True)
    run(args.viewer.resolve(strict=True), args.game_root.resolve(strict=True), directory)
