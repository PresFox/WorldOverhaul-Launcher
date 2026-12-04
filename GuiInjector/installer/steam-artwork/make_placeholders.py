"""Deterministic placeholder generator for the five bundled Steam artwork slots.

These files are temporary stand-ins for the real artwork supplied before release.
They are deliberately obvious: a labelled colour field with a diagonal hazard
pattern, no photographic content and no third-party rights. Regenerate them with
`python make_placeholders.py` from this directory.

Only the Python standard library is used. Opaque slots are written as PNG colour
type 2 (RGB, no alpha channel); transparent slots as colour type 6 (RGBA).
"""

from __future__ import annotations

import struct
import zlib
from pathlib import Path

HERE = Path(__file__).resolve().parent

GLYPHS = {
    " ": ("     ",) * 7,
    "-": ("     ", "     ", "     ", "#####", "     ", "     ", "     "),
    ".": ("     ", "     ", "     ", "     ", "     ", " ##  ", " ##  "),
    "x": ("     ", "     ", "#   #", " # # ", "  #  ", " # # ", "#   #"),
    "0": (".###.", "#   #", "#  ##", "# # #", "##  #", "#   #", ".###."),
    "1": ("  #  ", " ##  ", "  #  ", "  #  ", "  #  ", "  #  ", ".###."),
    "2": (".###.", "#   #", "    #", "   #.", "  #..", " #...", "#####"),
    "3": ("#####", "   #.", "  #..", "   #.", "    #", "#   #", ".###."),
    "4": ("   #.", "  ##.", " # #.", "#  #.", "#####", "   #.", "   #."),
    "5": ("#####", "#....", "####.", "    #", "    #", "#   #", ".###."),
    "6": ("  ##.", " #...", "#....", "####.", "#   #", "#   #", ".###."),
    "7": ("#####", "    #", "   #.", "  #..", " #...", " #...", " #..."),
    "8": (".###.", "#   #", "#   #", ".###.", "#   #", "#   #", ".###."),
    "9": (".###.", "#   #", "#   #", ".####", "    #", "   #.", ".##.."),
    "A": (".###.", "#   #", "#   #", "#####", "#   #", "#   #", "#   #"),
    "C": (".###.", "#   #", "#....", "#....", "#....", "#   #", ".###."),
    "D": ("###..", "#  #.", "#   #", "#   #", "#   #", "#  #.", "###.."),
    "E": ("#####", "#....", "#....", "####.", "#....", "#....", "#####"),
    "G": (".###.", "#   #", "#....", "#.###", "#   #", "#   #", ".###."),
    "H": ("#   #", "#   #", "#   #", "#####", "#   #", "#   #", "#   #"),
    "I": ("#####", "  #  ", "  #  ", "  #  ", "  #  ", "  #  ", "#####"),
    "K": ("#   #", "#  #.", "# #..", "##...", "# #..", "#  #.", "#   #"),
    "L": ("#....", "#....", "#....", "#....", "#....", "#....", "#####"),
    "M": ("#   #", "## ##", "# # #", "# # #", "#   #", "#   #", "#   #"),
    "N": ("#   #", "##  #", "# # #", "#  ##", "#   #", "#   #", "#   #"),
    "O": (".###.", "#   #", "#   #", "#   #", "#   #", "#   #", ".###."),
    "P": ("####.", "#   #", "#   #", "####.", "#....", "#....", "#...."),
    "R": ("####.", "#   #", "#   #", "####.", "# #..", "#  #.", "#   #"),
    "S": (".####", "#....", "#....", ".###.", "    #", "    #", "####."),
    "T": ("#####", "  #  ", "  #  ", "  #  ", "  #  ", "  #  ", "  #  "),
    "U": ("#   #", "#   #", "#   #", "#   #", "#   #", "#   #", ".###."),
    "V": ("#   #", "#   #", "#   #", "#   #", "#   #", " # #.", "  #  "),
    "W": ("#   #", "#   #", "#   #", "# # #", "# # #", "## ##", "#   #"),
    "Y": ("#   #", "#   #", " # # ", "  #  ", "  #  ", "  #  ", "  #  "),
}


class Canvas:
    """RGBA canvas; every row is always four bytes per pixel."""

    def __init__(self, width: int, height: int, background):
        self.width, self.height = width, height
        self.rows_data = [bytearray(bytes(background) * width) for _ in range(height)]

    def put(self, x: int, y: int, colour) -> None:
        if 0 <= x < self.width and 0 <= y < self.height:
            self.rows_data[y][x * 4:x * 4 + 4] = bytes(colour)

    def box(self, left: int, top: int, right: int, bottom: int, colour) -> None:
        left, right = max(0, left), min(self.width, right)
        top, bottom = max(0, top), min(self.height, bottom)
        if left >= right or top >= bottom:
            return
        run = bytes(colour) * (right - left)
        for y in range(top, bottom):
            self.rows_data[y][left * 4:right * 4] = run

    def stripes(self, colour, period: int = 72, band: int = 30) -> None:
        run_cache = {}
        for y in range(self.height):
            row = self.rows_data[y]
            x = -(y % period)
            while x < self.width:
                left, right = max(0, x), min(self.width, x + band)
                if left < right:
                    run = run_cache.get(right - left)
                    if run is None:
                        run = run_cache[right - left] = bytes(colour) * (right - left)
                    row[left * 4:right * 4] = run
                x += period

    def text(self, value: str, x: int, y: int, scale: int, colour) -> None:
        cursor = x
        for character in value:
            glyph = GLYPHS.get(character) or GLYPHS.get(character.upper())
            if glyph is None:
                raise ValueError("no placeholder glyph for " + repr(character))
            for row, pattern in enumerate(glyph):
                for column, mark in enumerate(pattern):
                    if mark == "#":
                        self.box(cursor + column * scale, y + row * scale,
                                 cursor + (column + 1) * scale, y + (row + 1) * scale, colour)
            cursor += 6 * scale

    def rows(self, alpha: bool):
        if alpha:
            return [bytes(row) for row in self.rows_data]
        packed = bytearray(self.width * self.height * 3)
        for index, row in enumerate(self.rows_data):
            base = index * self.width * 3
            for x in range(self.width):
                packed[base + x * 3:base + x * 3 + 3] = row[x * 4:x * 4 + 3]
        return [bytes(packed[y * self.width * 3:(y + 1) * self.width * 3]) for y in range(self.height)]


def write_png(path: Path, canvas: Canvas, alpha: bool) -> None:
    colour_type = 6 if alpha else 2
    raw = b"".join(b"\x00" + row for row in canvas.rows(alpha))

    def chunk(tag: bytes, data: bytes) -> bytes:
        return struct.pack(">I", len(data)) + tag + data + struct.pack(">I", zlib.crc32(tag + data) & 0xFFFFFFFF)

    png = b"\x89PNG\r\n\x1a\n"
    png += chunk(b"IHDR", struct.pack(">IIBBBBB", canvas.width, canvas.height, 8, colour_type, 0, 0, 0))
    png += chunk(b"IDAT", zlib.compress(raw, 9))
    png += chunk(b"IEND", b"")
    path.write_bytes(png)


def opaque(path: Path, width: int, height: int, background, accent, lines) -> None:
    canvas = Canvas(width, height, (background[0], background[1], background[2], 255))
    canvas.stripes((accent[0], accent[1], accent[2], 255))
    white = (255, 255, 255, 255)
    canvas.box(0, 0, width, 6, white)
    canvas.box(0, height - 6, width, height, white)
    canvas.box(0, 0, 6, height, white)
    canvas.box(width - 6, 0, width, height, white)
    scale = max(2, min(width // 130, height // 60))
    top = (height - ((len(lines) * 8 - 1) * scale)) // 2
    for index, line in enumerate(lines):
        used = (len(line) * 6 - 1) * scale
        canvas.text(line, (width - used) // 2, top + index * 8 * scale, scale, white)
    write_png(path, canvas, False)


def transparent(path: Path, width: int, height: int, accent, lines, scale) -> None:
    canvas = Canvas(width, height, (0, 0, 0, 0))
    top = (height - ((len(lines) * 8 - 1) * scale)) // 2
    for index, line in enumerate(lines):
        used = (len(line) * 6 - 1) * scale
        canvas.text(line, (width - used) // 2, top + index * 8 * scale, scale, accent)
    canvas.box(0, 0, width, 4, accent)
    canvas.box(0, height - 4, width, height, accent)
    canvas.box(0, 0, 4, height, accent)
    canvas.box(width - 4, 0, width, height, accent)
    write_png(path, canvas, True)


def main() -> None:
    opaque(HERE / "cover.png", 600, 900, (32, 54, 92), (46, 77, 128), ["DUMMY", "ARTWORK", "COVER", "600x900"])
    opaque(HERE / "landscape.png", 920, 430, (92, 32, 40), (130, 46, 56), ["DUMMY ARTWORK", "LANDSCAPE", "920x430"])
    opaque(HERE / "hero.png", 1920, 620, (24, 72, 56), (36, 100, 78), ["DUMMY ARTWORK", "HERO", "1920x620", "PLACEHOLDER ONLY"])
    transparent(HERE / "logo.png", 1280, 720, (74, 116, 196, 255), ["DUMMY", "ARTWORK", "LOGO"], 10)
    transparent(HERE / "icon.png", 256, 256, (74, 116, 196, 255), ["DUMMY", "ICON"], 4)
    for name in ("cover.png", "landscape.png", "hero.png", "logo.png", "icon.png"):
        print("wrote", name, (HERE / name).stat().st_size, "bytes")


if __name__ == "__main__":
    main()

