"""Place and resurface plazas in the scene editor's overhead view."""
from __future__ import annotations

import math
import tkinter as tk
from tkinter import ttk

from PIL import Image, ImageTk

from scene_editor_plazas import plaza_surfaces


_HINTS = {
    "Area": "Drag opposite corners or click for a square. Wheel rotates. Alt + wheel sizes the square.",
    "Line": "Drag a straight strip with round ends. Alt + wheel adjusts its width.",
    "Brush": "Drag to paint freely or click for a circle. Alt + wheel adjusts brush width.",
    "Paint": "Click a plaza to change its surface and tile size. Its shape stays the same.",
}


def _corners(x, z, width, length, yaw):
    a = math.radians(yaw)
    c, s = math.cos(a), math.sin(a)
    return [(x + u*c + v*s, z - u*s + v*c) for u, v in (
        (-width/2, -length/2), (width/2, -length/2), (width/2, length/2), (-width/2, length/2))]


class PlazaTool:
    def __init__(self, editor, label, button):
        self.editor, self.label, self.button = editor, label, button
        self.surfaces = plaza_surfaces(editor.game)
        self.by_id = {s.id: s for s in self.surfaces}
        self.selected = self.by_id.get(15) or (self.surfaces[0] if self.surfaces else None)
        self.swatches = {}
        self.mode = "Area"
        self.width = tk.StringVar(value="6")
        self.tile = tk.StringVar(value="3.5")
        self.yaw = tk.StringVar(value="0")
        self.points = []

    def _swatch(self, surface_id):
        """Cache the catalogue thumbnail and a map colour sampled from the paving at its centre."""
        if surface_id not in self.swatches:
            photo, color = None, "#afa797"
            surface = self.by_id.get(surface_id)
            if surface and surface.preview:
                try:
                    with Image.open(surface.preview) as source:
                        image = source.convert("RGB")
                    image.thumbnail((58, 58), Image.Resampling.LANCZOS)
                    w, h = image.size
                    center = image.crop((w//3, h//3, w-w//3, h-h//3))
                    color = "#%02x%02x%02x" % center.resize((1, 1), Image.Resampling.BOX).getpixel((0, 0))
                    photo = ImageTk.PhotoImage(image)
                except (OSError, ValueError):
                    pass
            self.swatches[surface_id] = photo, color
        return self.swatches[surface_id]

    def options(self):
        panel = self.editor.options
        if self.selected is None:
            self.label(panel, "No installed plaza surfaces found.", color="#a43c31", wraplength=265).pack(fill="x")
            return
        self.pick = self.button(panel, "", self._choose, compound="left", anchor="w", justify="left",
                                wraplength=182)
        self.pick.config(padx=6, pady=3)
        self.pick.pack(fill="x", pady=(0, 5))
        self._surface(self.selected)
        row = tk.Frame(panel, bg=panel["bg"])
        row.pack(fill="x", pady=(0, 4))
        self.modes = {}
        for mode in _HINTS:
            b = self.button(row, mode, lambda m=mode: self._mode(m))
            b.config(padx=3, pady=4)
            b.pack(side="left", fill="x", expand=True, padx=1)
            self.modes[mode] = b

        def field(caption, variable, lo, hi, increment):
            line = tk.Frame(panel, bg=panel["bg"])
            line.pack(fill="x", pady=1)
            self.label(line, caption).pack(side="left")
            box = ttk.Spinbox(line, textvariable=variable, from_=lo, to=hi, increment=increment,
                              width=8, font=("Segoe UI", 10), command=self.editor.refresh_cursor)
            box.bind("<KeyRelease>", self.editor.refresh_cursor)
            box.pack(side="right")
            return box

        self.width_box = field("Width (m)", self.width, .25, 1000, .25)
        self.yaw_box = field("Rotation (°)", self.yaw, 0, 360, 15)
        field("Texture tile (m)", self.tile, .5, 20, .5)
        self._mode(self.mode)

    def _mode(self, mode):
        self.cancel()
        self.mode = mode
        for name, button in self.modes.items():
            button.config(bg="#9ae4bd" if name == mode else "#e4ece8")
        self.editor.hint.config(text=_HINTS[mode])
        self.width_box.config(state="disabled" if mode == "Paint" else "normal")
        self.yaw_box.config(state="normal" if mode == "Area" else "disabled")

    def _surface(self, surface):
        self.selected = surface
        self.pick.config(image=self._swatch(surface.id)[0] or "", text=f"  {surface.name}\n  Choose surface…")

    def _choose(self):
        window = tk.Toplevel(self.editor.root)
        window.title("Choose a plaza surface")
        window.transient(self.editor.root)
        window.configure(bg="#f7f9f6")
        scroll = ttk.Scrollbar(window, orient="vertical")
        canvas = tk.Canvas(window, bg="#f7f9f6", highlightthickness=0, yscrollcommand=scroll.set)
        scroll.config(command=canvas.yview)
        scroll.pack(side="right", fill="y")
        canvas.pack(fill="both", expand=True)
        grid = tk.Frame(canvas, bg=canvas["bg"])
        canvas.create_window(0, 0, anchor="nw", window=grid)

        def choose(surface):
            self._surface(surface)
            window.destroy()

        columns = max(1, min(6, (window.winfo_screenwidth() - 70) // 132))
        for i, surface in enumerate(self.surfaces):
            color = "#9ae4bd" if surface == self.selected else "#e4ece8"
            tile = self.button(grid, surface.name, lambda s=surface: choose(s), color, compound="top",
                               image=self._swatch(surface.id)[0] or "", wraplength=118)
            tile.config(padx=3, pady=3, font=("Segoe UI", 9))
            tile.grid(row=i//columns, column=i%columns, padx=2, pady=2, sticky="nsew")
            grid.columnconfigure(i % columns, minsize=132)
        grid.update_idletasks()
        w, h = grid.winfo_reqwidth(), grid.winfo_reqheight()
        canvas.config(width=w, height=min(h, window.winfo_screenheight()-150), scrollregion=(0, 0, w, h))
        window.bind("<MouseWheel>", lambda e: canvas.yview_scroll(-int(e.delta/120), "units"))
        window.bind("<Escape>", lambda _: window.destroy())
        window.grab_set()
        window.focus_set()

    @staticmethod
    def _number(var, caption, low, high):
        try:
            value = float(var.get().replace(",", "."))
        except ValueError:
            value = math.nan
        if not low <= value <= high:
            raise ValueError(f"{caption} must be between {low:g} and {high:g}.")
        return value

    def wheel(self, steps, event):
        if self.mode == "Paint":
            return
        try:
            if event.state & (0x20000 | 0x8):  # Windows Alt or Tk Mod1
                width = self._number(self.width, "Width", .25, 1000)
                self.width.set(f"{min(1000, max(.25, width + steps * .5)):g}")
            elif self.mode == "Area":
                angle = self._number(self.yaw, "Rotation", 0, 360)
                self.yaw.set(f"{(angle + 15 * steps) % 360:g}")
        except ValueError as exc:
            self.editor.message.config(text=str(exc))

    def _shape(self, point):
        """Return the same dimensions and centreline for both the cursor and the saved shape."""
        width = self._number(self.width, "Width", .25, 1000)
        start = self.points[0] if self.points else point
        if self.mode != "Area":
            points = list(self.points) if self.mode == "Brush" else [start]
            if not points or math.dist(points[-1], point) > .001:
                points.append(point)
            return {"width": width}, points
        yaw = self._number(self.yaw, "Rotation", 0, 360)
        x, z = start
        length = width
        if math.dist(start, point) * self.editor.view.scale >= 2:
            dx, dz = point[0]-x, point[1]-z
            a = math.radians(yaw)
            c, s = math.cos(a), math.sin(a)
            width, length = max(.25, abs(dx*c - dz*s)), max(.25, abs(dx*s + dz*c))
            x, z = x + dx/2, z + dz/2
        return dict(x=x, z=z, width=width, length=length, yaw=yaw), []

    def _draw(self, surface, shape, points, element=None):
        canvas, view = self.editor.canvas, self.editor.view
        preview = element is None
        edge = "#ffe18b" if preview else "#504e44"
        fill = self._swatch(surface)[1]
        style = {"stipple": "gray50"} if preview else {}
        items = []
        if not points:
            corners = [view.screen(*p) for p in _corners(**shape)]
            items.append(canvas.create_polygon(corners, fill=fill, outline=edge, width=2 if preview else 1, **style))
        else:
            path = [view.screen(*p) for p in points]
            width = max(1, shape["width"] * view.scale)
            if len(path) == 1:
                x, y = path[0]
                r = width / 2
                items.append(canvas.create_oval(x-r, y-r, x+r, y+r, fill=fill, outline=edge, **style))
            else:
                for size, color in ((width+2, edge), (width, fill)):
                    items.append(canvas.create_line(path, width=size, fill=color, capstyle="round",
                                                    joinstyle="round", **style))
        self.editor.marker(items, element)

    def _existing(self, element, preview=False):
        points = [(float(p.get("x")), float(p.get("z"))) for p in element.findall("point")]
        shape = {"width": float(element.get("width"))}
        if not points:
            shape.update({k: float(element.get(k, 0)) for k in ("x", "z", "length", "yaw")})
        surface = self.selected.id if preview else int(element.get("surface"))
        self._draw(surface, shape, points, None if preview else element)

    def draw(self):
        for element in self.editor.doc.plazas():
            self._existing(element)

    def _hit(self, event):
        canvas = self.editor.canvas
        for item in reversed(canvas.find_overlapping(event.x, event.y, event.x, event.y)):
            element = self.editor.items.get(item)
            if element is not None and element.tag == "plaza":
                return element
        return None

    def hover(self, event, point):
        if not self.selected:
            return
        if self.mode == "Paint":
            target = self._hit(event)
            self.editor.canvas.configure(cursor="hand2" if target is not None else "crosshair")
            if target is not None:
                self._existing(target, preview=True)
            return
        try:
            shape, points = self._shape(point)
        except ValueError as exc:
            self.editor.position.config(text=str(exc))
            return
        self._draw(self.selected.id, shape, points)
        description = (f"{shape['width']:.2f} × {shape['length']:.2f} m   ·   {shape['yaw']:g}°"
                       if not points else f"Width {shape['width']:g} m")
        self.editor.position.config(text=description)

    def _material(self):
        tile = self._number(self.tile, "Texture tile size", .5, 20)
        return {"surface": str(self.selected.id), "tileSize": f"{tile:g}"}

    def press(self, event, point):
        if not self.selected:
            return
        if self.mode != "Paint":
            self.points = [point]
            return
        target = self._hit(event)
        if target is None:
            self.editor.message.config(text="Click an existing plaza to change its surface.")
            return
        try:
            changed = self.editor.doc.update_plaza(target, self._material())
            self.editor.draw()
            self.editor.message.config(text="Surface updated." if changed else "This plaza already uses those settings.")
        except ValueError as exc:
            self.editor.message.config(text=str(exc))

    def drag(self, event):
        if self.points and self.mode == "Brush":
            point = self.editor.cursor_point(event)
            if self.editor.inside(point) and math.dist(self.points[-1], point) * self.editor.view.scale >= 2:
                self.points.append(point)
        self.editor.hover(event)

    def release(self, event):
        if not self.points:
            return
        try:
            if event is None or not self.editor.inside(point := self.editor.cursor_point(event)):
                self.editor.message.config(text="Plaza cancelled. Release inside the map.")
                return
            shape, points = self._shape(point)
            values = self._material()
            values.update({k: f"{v:.9g}" for k, v in shape.items()})
            self.editor.doc.add_plaza(values, points)
            self.editor.draw()
            self.editor.message.config(text=f"{self.selected.name} placed. Ctrl + Z to undo.")
        except ValueError as exc:
            self.editor.message.config(text=str(exc))
        finally:
            self.cancel()

    def cancel(self):
        self.points = []
        self.editor.canvas.delete("cursor")
