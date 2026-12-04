"""Open isolated buildings through the desktop editor and inspect its native viewport PNGs."""
import argparse
from pathlib import Path
import shutil
import subprocess
import tempfile
import xml.etree.ElementTree as ET

from PIL import Image, ImageChops


def stage_building(media, root, name):
    folder = root / name
    folder.mkdir()
    if name == "garages3":
        garage = media / "cwc/buildings/garages3"
        material = garage.parent / "garages1"
        shutil.copyfile(garage / "building.ini", folder / "building.ini")
        # This private package contains the CWC model and its shared sibling material.
        shutil.copyfile(garage / "1.nmf", folder / "model.nmf")
        shutil.copyfile(material / "1.mtl", folder / "material.mtl")
        shutil.copyfile(material / "garage.dds", folder / "garage.dds")
    else:
        shutil.copyfile(media / "buildings_types/busstop.ini", folder / "building.ini")
        shutil.copyfile(media / "buildings/busstop.nmf", folder / "model.nmf")
        shutil.copyfile(media / "buildings/busstop.mtl", folder / "material.mtl")
    (folder / "renderconfig.ini").write_text(
        "$TYPE_WORKSHOP\nMODEL model.nmf\nMATERIAL material.mtl\nEND\n", encoding="ascii")
    return folder


def capture(editor, viewer, game, folder, path):
    cmd = ["dotnet", str(editor)] if editor.suffix.lower() == ".dll" else [str(editor)]
    cmd += ["--game-root", str(game), "--native-viewer", str(viewer),
            "--building", str(folder), "--screenshot", str(path)]
    result = subprocess.run(cmd, capture_output=True, timeout=60, text=True, errors="replace")
    if result.returncode or not path.is_file():
        raise RuntimeError(f"Native editor capture failed for {folder.name} ({result.returncode}): "
                           f"{result.stdout}\n{result.stderr}")
    with Image.open(path) as image:
        assert image.format == "PNG" and min(image.size) >= 128, (path, image.size)
        return image.convert("RGB")


def marker_mask(image, color):
    # These are the opaque route overlay's bay and inbound-door guide colors.
    # Restrict the mask to the solid stroke cores, independent of edge antialiasing.
    channels = [band.point(lambda value, expected=expected: 255 if abs(value - expected) <= 5 else 0)
                for band, expected in zip(image.split(), color)]
    return ImageChops.multiply(ImageChops.multiply(channels[0], channels[1]), channels[2])


def check_invalid_sidecar(editor, viewer, game, folder, path, baseline, work):
    source = path.read_bytes()
    try:
        broken = ET.parse(path)
        broken.find("lanes/lane").set("to", "missing-node")
        broken.write(path, encoding="utf-8", xml_declaration=True)
        fallback = capture(editor, viewer, game, folder, work / "busstop-invalid.png")
        for color in ((82, 255, 128), (255, 186, 46)):
            before = marker_mask(baseline, color).histogram()[255]
            after = marker_mask(fallback, color).histogram()[255]
            assert abs(before - after) < 8, "An invalid sidecar displayed route markers"
    finally:
        path.write_bytes(source)


def run(editor, viewer, game, samples, output):
    output.mkdir(parents=True, exist_ok=True)
    work = Path(tempfile.mkdtemp(prefix="routing-viewport-", dir=output))
    for name in ("busstop", "garages3", "ramp_demo"):
        folder = stage_building(game / "media_soviet", work, name)
        original_ini = (folder / "building.ini").read_bytes()
        baseline = capture(editor, viewer, game, folder, work / f"{name}-building.png")
        fixture = (Path(__file__).parent / "fixtures/routing" if name == "ramp_demo" else samples) / f"{name}.graph.xml"
        sidecar = folder / fixture.name
        shutil.copyfile(fixture, sidecar)
        view = capture(editor, viewer, game, folder, work / f"{name}-routing.png")
        for color in ((82, 255, 128), (255, 186, 46)):
            before = marker_mask(baseline, color).histogram()[255]
            after = marker_mask(view, color).histogram()[255]
            assert after >= before + 8, (name, color, before, after)
        assert sidecar.read_bytes() == fixture.read_bytes()
        assert (folder / "building.ini").read_bytes() == original_ini
        if name == "busstop":
            check_invalid_sidecar(editor, viewer, game, folder, sidecar, baseline, work)
        if name == "ramp_demo":
            # Keep the topology and horizontal coordinates fixed. An overlay that
            # projects every graph point onto the floor would draw identical guides.
            flat = ET.parse(fixture)
            for element in flat.iter():
                for attribute in ("height", "y"):
                    if attribute in element.attrib:
                        element.set(attribute, "0")
            flat.write(sidecar, encoding="utf-8", xml_declaration=True)
            flat_view = capture(editor, viewer, game, folder, work / "ramp_demo-flat.png")
            bay_color = (255, 186, 46)
            raised_markers = ImageChops.difference(marker_mask(view, bay_color),
                                                   marker_mask(flat_view, bay_color)).histogram()[255]
            assert raised_markers >= 20, f"Upper bay kept the same screen position ({raised_markers} changed pixels)"
            shutil.copyfile(fixture, sidecar)
            graph_only = work / "graph-only" / "ramp_demo"
            graph_only.mkdir(parents=True)
            (graph_only / "building.ini").write_text("end\n", encoding="ascii")
            shutil.copyfile(fixture, graph_only / "graph.xml")
            grid = capture(editor, viewer, game, graph_only, work / "ramp_demo-grid.png")
            for color in ((82, 255, 128), (255, 186, 46)):
                assert marker_mask(grid, color).histogram()[255] >= 8, "Missing routing markers on model-free grid"
        print(f"PASS {name}: {work / f'{name}-routing.png'}")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    for option in ("editor", "viewer", "game-root", "samples", "output"):
        parser.add_argument("--" + option, type=Path, required=True)
    args = parser.parse_args()
    run(args.editor.resolve(strict=True), args.viewer.resolve(strict=True), args.game_root.resolve(strict=True),
        args.samples.resolve(strict=True), args.output.resolve())
