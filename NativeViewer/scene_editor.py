"""Visual scene authoring for the WorldOverhaul NativeViewer."""
from __future__ import annotations

import argparse
from concurrent.futures import ThreadPoolExecutor
import math
from pathlib import Path
import tempfile
import tkinter as tk
from tkinter import filedialog, messagebox, simpledialog, ttk

from PIL import ImageTk

from render_film import ViewerProcess
from scene_editor_assets import catalogue
from scene_editor_document import SceneDocument
from scene_editor_map import View, arc_points, paths, terrain_image, visible_terrain

INK, QUIET, PAPER, NAVY, MINT = "#172f32", "#496364", "#f7f9f6", "#162d31", "#9ae4bd"
FONT = "Segoe UI"
TOOLS = {
    "tree": ("Trees", "#287551", "Click to plant one tree. Drag to plant a row."),
    "erase": ("Erase", "#ac4942", "Click a tree, road or railway to remove it. Undo restores it."),
    "raise": ("Raise", "#986029", "Click for one lift or drag to build a ridge. Shift reverses the brush."),
    "lower": ("Lower", "#316f94", "Click to dig or drag to cut a valley. Shift reverses the brush."),
    "road": ("Road", "#41565c", "Click the start and end. Keep clicking to extend. Right-click to finish."),
    "railway": ("Rail", "#784b3b", "Click the start and end. Keep clicking to extend. Right-click to finish."),
}


class Preview:
    """One native window per editor, with its own disposable drafts."""

    def __init__(self, game, exe):
        self.game, self.exe = game, exe
        self.client = self.temp = None

    def show(self, draft, camera, visible=True):
        try:
            if self.client and self.client.process.poll() is not None:
                self.close()
            scene = Path(draft.name) / "preview.xml"
            if self.client is None:
                self.client = ViewerProcess(self.exe, self.game, scene, 1200, 750)
            else:
                self.client.command("loadScene", file=str(scene))
            if self.temp:
                self.temp.cleanup()
            self.temp = draft
            send = self.client.command
            send("setInput", enabled=True)
            if camera:
                send("setCamera", **camera)
            send("play")
            if visible:
                send("setVisible", visible=True)
        finally:
            if self.temp is not draft:
                draft.cleanup()

    def close(self):
        if self.client:
            self.client.close()
            self.client = None
        if self.temp:
            self.temp.cleanup()
            self.temp = None


def button(parent, text, action, bg="#e4ece8", fg=INK, **options):
    return tk.Button(parent, text=text, command=action, bg=bg, fg=fg, bd=0, relief="flat",
                     activebackground="#bee8d8", activeforeground=INK, padx=12, pady=7,
                     cursor="hand2", font=(FONT, 10, "bold"), **options)


def label(parent, text, size=10, color=INK, bold=False, **options):
    return tk.Label(parent, text=text, font=(FONT, size, "bold" if bold else "normal"),
                    fg=color, bg=parent["bg"], anchor="w", justify="left", **options)


def emblem(canvas, kind, color):
    """Small vector symbols that stay sharp without a symbol font."""
    def line(*points, **opts):
        canvas.create_line(*points, fill=color, width=2, **opts)
    if kind == "tree":
        canvas.create_polygon(25, 10, 15, 23, 19, 23, 12, 32, 38, 32, 31, 23, 35, 23, fill=color)
        line(25, 30, 25, 38)
    elif kind == "erase":
        canvas.create_polygon(12, 27, 27, 11, 38, 21, 24, 36, 20, 36, outline=color, fill="", width=2)
        line(20, 20, 31, 29)
        line(20, 36, 39, 36)
    elif kind in ("raise", "lower"):
        line(11, 34, 20, 26, 29, 34, 35, 30, 40, 34)
        line(26, 23 if kind == "raise" else 10, 26, 10 if kind == "raise" else 23, arrow="last")
    elif kind == "railway":
        for x in (19, 31):
            line(x, 10, x, 38)
        for y in range(13, 37, 7):
            line(14, y, 36, y)
    elif kind == "road":
        line(13, 37, 19, 10)
        line(37, 37, 31, 10)
        line(25, 37, 25, 10, dash=(5, 4))


class Editor:
    def __init__(self, root, game, exe):
        self.root, self.game = root, game
        self.doc = SceneDocument(game, 300)
        self.view = View(self.doc.size)
        self.assets = catalogue(game)
        self.asset_index = dict.fromkeys(self.assets, 0)
        self.widths = {a.value: a.width for a in self.assets["road"]}
        self.preview = Preview(game, exe)
        self.worker = ThreadPoolExecutor(max_workers=1)
        self.pending = None
        self.tool = "tree"
        self.anchor = self.pan_origin = self.stroke = None
        self.grid = tk.BooleanVar(value=True)
        self.snap = tk.BooleanVar(value=True)
        self.radius = tk.DoubleVar(value=24)
        self.strength = tk.DoubleVar(value=2)
        self.spacing = tk.DoubleVar(value=8)
        self.turn = tk.DoubleVar(value=0)
        self.terrain = self.photo = None
        self.items = {}
        root.geometry("1220x820")
        root.minsize(910, 680)
        root.configure(bg=NAVY)
        root.option_add("*TCombobox*Listbox.font", (FONT, 10))
        root.protocol("WM_DELETE_WINDOW", self.close)
        self.layout()
        self.select("tree")
        self.fit()

    def layout(self):
        root = self.root
        bar = tk.Frame(root, bg=NAVY, padx=16, pady=12)
        bar.pack(fill="x")
        label(bar, "Scene editor", 15, "white", True).pack(side="left", padx=(0, 24))
        for name, action in [("New", self.new), ("Example", self.example), ("Open", self.open), ("Save", self.save),
                             ("Save as", lambda: self.save(True))]:
            button(bar, name, action, "#284348", "white").pack(side="left", padx=2)
        self.preview_btn = button(bar, "Preview in 3D", self.preview_scene, MINT)
        self.preview_btn.pack(side="right", padx=(12, 0))
        self.redo_btn = button(bar, "Redo", lambda: self.history(True), "#284348", "white")
        self.undo_btn = button(bar, "Undo", self.history, "#284348", "white")
        for b in (self.redo_btn, self.undo_btn):
            b.pack(side="right", padx=2)

        side = tk.Frame(root, bg=PAPER, width=308)
        side.pack(fill="y", side="left")
        side.pack_propagate(False)
        header = tk.Frame(side, bg=PAPER)
        header.pack(fill="x", padx=18, pady=(18, 12))
        label(header, "Tools", 13, bold=True).pack(side="left")
        self.size_label = label(header, "", 10, QUIET)
        self.size_label.pack(side="right")
        group = tk.Frame(side, bg=PAPER)
        group.pack(padx=14, fill="x")
        self.tiles = {}
        for i, key in enumerate(TOOLS):
            tile = tk.Canvas(group, height=48, width=130, highlightthickness=0, cursor="hand2")
            tile.grid(row=i // 2, column=i % 2, padx=4, pady=4, sticky="ew")
            group.columnconfigure(i % 2, weight=1)
            tile.bind("<Button-1>", lambda _, k=key: self.select(k))
            self.tiles[key] = tile
        self.hint = label(side, "", 10, QUIET, wraplength=265)
        self.hint.pack(fill="x", padx=18, pady=(10, 12))
        tk.Frame(side, height=1, bg="#d9e3de").pack(fill="x", padx=18)
        self.options = tk.Frame(side, bg=PAPER)
        self.options.pack(fill="x", padx=18, pady=12)
        bottom = tk.Frame(side, bg="#e9f0ec", padx=18, pady=14)
        bottom.pack(side="bottom", fill="x")
        self.summary = label(bottom, "", 10, QUIET)
        self.summary.pack(fill="x", pady=(0, 8))
        button(bottom, "Import heightmap…", self.import_map, "#d3e2db").pack(fill="x")

        body = tk.Frame(root, bg="#253e40")
        body.pack(fill="both", expand=True)
        controls = tk.Frame(body, bg="#253e40", padx=12, pady=8)
        controls.pack(fill="x")
        self.filename = label(controls, "", 10, "#e5f1ee", True)
        self.filename.pack(side="left")
        for title, action in [("Fit", self.fit), ("+", lambda: self.zoom(1.3)), ("−", lambda: self.zoom(1 / 1.3))]:
            button(controls, title, action, "#385657", "white").pack(side="right", padx=2)
        self.zoom_label = label(controls, "", 10, "#c2d7d1")
        self.zoom_label.pack(side="right", padx=10)
        tk.Checkbutton(controls, text="Grid", variable=self.grid, command=self.draw, bg=controls["bg"],
                       selectcolor=NAVY, fg="white", activeforeground=MINT, activebackground=controls["bg"],
                       font=(FONT, 10)).pack(side="right", padx=6)
        foot = tk.Frame(body, bg=NAVY, padx=14, pady=8)
        foot.pack(side="bottom", fill="x")
        self.position = label(foot, "", 9, MINT)
        self.position.pack(side="right")
        self.message = label(foot, "Wheel to zoom   ·   Middle-drag to pan   ·   Esc to finish", 9, "#d3e5e2")
        self.message.pack(side="left")
        self.canvas = tk.Canvas(body, bg="#203638", highlightthickness=0, cursor="crosshair")
        self.canvas.pack(fill="both", expand=True)
        for gesture, handler in [("<Configure>", self.resize), ("<Motion>", self.hover),
                                 ("<Button-1>", self.press), ("<B1-Motion>", self.drag),
                                 ("<ButtonRelease-1>", self.release), ("<Button-3>", self.cancel),
                                 ("<Button-2>", self.pan_start), ("<B2-Motion>", self.pan_move),
                                 ("<MouseWheel>", lambda e: self.zoom(1.2 if e.delta > 0 else 1 / 1.2, e)),
                                 ("<Leave>", lambda _: self.canvas.delete("cursor"))]:
            self.canvas.bind(gesture, handler)
        for key, action in [("<Control-n>", self.new), ("<Control-o>", self.open), ("<Control-s>", self.save),
                            ("<Control-Shift-S>", lambda: self.save(True)), ("<Control-z>", self.history),
                            ("<Control-y>", lambda: self.history(True)), ("<F5>", self.preview_scene),
                            ("<Escape>", self.cancel)]:
            root.bind(key, lambda _, f=action: f())

    def slider(self, text, variable, lo, hi, step=1):
        row = tk.Frame(self.options, bg=PAPER)
        row.pack(fill="x", pady=(6, 0))
        label(row, text, 10, bold=True).pack(side="left")
        tk.Scale(self.options, variable=variable, from_=lo, to=hi, resolution=step, orient="horizontal",
                 bg=PAPER, fg=INK, troughcolor="#d6e5df", highlightthickness=0, bd=0, sliderlength=18,
                 activebackground="#5a9c8d", font=(FONT, 10)).pack(fill="x", pady=(0, 5))

    def select(self, tool):
        self.cancel()
        self.tool = tool
        for key, tile in self.tiles.items():
            name, color, _ = TOOLS[key]
            active = tool == key
            tile.delete("all")
            tile.configure(bg=color if active else "#e6ede9")
            emblem(tile, key, "white" if active else color)
            tile.create_text(48, 24, text=name, font=(FONT, 11, "bold"), anchor="w", fill="white" if active else INK)
        self.hint.config(text=TOOLS[tool][2])
        for child in self.options.winfo_children():
            child.destroy()
        if tool in self.assets:
            choices = self.assets[tool]
            label(self.options, {"tree": "Tree species", "road": "Road type", "railway": "Rail type"}[tool],
                  10, bold=True).pack(fill="x", pady=(0, 5))
            picker = ttk.Combobox(self.options, state="readonly", font=(FONT, 10), height=14,
                                  values=[a.label for a in choices])
            picker.pack(fill="x", ipady=5, pady=(0, 6))
            if choices:
                picker.current(self.asset_index[tool])
                picker.bind("<<ComboboxSelected>>", lambda _: self.asset_index.update({tool: picker.current()}))
            else:
                label(self.options, "No installed choices found.", color="#a43c31").pack(fill="x")
        if tool == "tree":
            self.slider("Row spacing (m)", self.spacing, 3, 35)
        elif tool in ("raise", "lower"):
            self.slider("Brush radius (m)", self.radius, 3, min(100, self.doc.size / 2))
            self.slider("Height per pass (m)", self.strength, .5, 10, .5)
        elif tool in ("road", "railway"):
            self.slider("Bend (degrees)", self.turn, -150, 150, 5)
            row = tk.Frame(self.options, bg=PAPER)
            row.pack(fill="x", pady=6)
            button(row, "Straight", lambda: self.turn.set(0)).pack(side="left")
            tk.Checkbutton(row, text="Snap ends", variable=self.snap, bg=PAPER, fg=INK,
                           font=(FONT, 10)).pack(side="right")
            label(self.options, "Hold Shift for 45° angles.", 9, QUIET).pack(fill="x", pady=5)

    def resize(self, event):
        self.view.width, self.view.height = event.width, event.height
        self.draw()

    def fit(self):
        self.view = View(self.doc.size, self.canvas.winfo_width(), self.canvas.winfo_height())
        self.draw()

    def zoom(self, amount, event=None):
        u, v = (event.x, event.y) if event else (self.view.width / 2, self.view.height / 2)
        self.view.zoom_at(u, v, amount)
        self.draw()

    def pan_start(self, event):
        self.pan_origin = (event.x, event.y)

    def pan_move(self, event):
        if self.pan_origin:
            u, v = self.pan_origin
            self.view.pan((u - event.x) / self.view.scale, (event.y - v) / self.view.scale)
            self.pan_start(event)
            self.draw()

    def draw(self):
        c, view = self.canvas, self.view
        if view.width < 5 or view.height < 5:
            return
        c.delete("all")
        self.items.clear()
        if self.terrain is None:
            self.terrain = terrain_image(self.doc)
        u, v, cropped = visible_terrain(self.terrain, view)
        self.photo = ImageTk.PhotoImage(cropped)
        c.create_image(u, v, anchor="nw", image=self.photo)
        left, top, right, bottom = view.bounds()
        division = next(d for d in (1, 2, 5, 10, 20, 50, 100, 200, 500, 1000)
                        if d * view.scale >= 45)
        if self.grid.get():
            n = int(view.size / (2 * division))
            for i in range(-n, n + 1):
                u, v = view.screen(i * division, i * division)
                color = "#7e9f71" if i else "#6c8c62"
                if 0 < u < view.width:
                    c.create_line(u, top, u, bottom, fill=color)
                if 0 < v < view.height:
                    c.create_line(left, v, right, v, fill=color)
        c.create_rectangle(left, top, right, bottom, outline="#adc3a1")
        self.ends = []
        counts = {"road": 0, "railway": 0}
        for element, points in paths(self.doc):
            kind = element.tag
            counts[kind] += 1
            self.ends.extend([(kind, points[0]), (kind, points[-1])])
            coords = [view.screen(*p) for p in points]
            if kind == "road":
                width = max(6, self.widths.get(element.get("definition"), 9.2) * view.scale)
                styles = [(width + 2, "#c8c6ae", None), (width, "#49565a", None), (1.5, "#f5eac5", (7, 5))]
            else:
                width = max(6, 4.5 * view.scale)
                styles = [(width + 2, "#634c3b", None), (width, "#c6b59d", None),
                          (width * .65, "#453b39", None), (width * .34, "#ccb396", (3, 3))]
            for w, color, dash in styles:
                item = c.create_line(coords, width=w, fill=color, dash=dash, joinstyle="round")
                self.items[item] = element
        trees = 0
        for tree, x, z in self.doc.trees():
            u, v = view.screen(x, z)
            trees += 1
            r = max(3.5, min(22, 2.8 * view.scale))
            if not (-r < u < view.width + r and -r < v < view.height + r):
                continue
            for du, dv, size, color in [(1.4, 2, r, "#648055"), (0, 0, r, "#23583c"),
                                         (-.15*r, -.18*r, r*.65, "#41834e")]:
                self.items[c.create_oval(u+du-size, v+dv-size, u+du+size, v+dv+size,
                                         fill=color, outline="")] = tree
        self.draw_context()
        # Scale bar stays readable at any zoom.
        y = view.height - 44
        c.create_rectangle(12, y - 22, 40 + division * view.scale, y + 15, fill=NAVY, outline="")
        c.create_text(24, y - 8, text=f"{division} m", fill="white", anchor="w", font=(FONT, 9))
        c.create_line(24, y + 2, 24, y + 6, 24 + division * view.scale, y + 6,
                      24 + division * view.scale, y + 2, fill="white", width=2)
        if self.anchor:
            u, v = view.screen(*self.anchor)
            c.create_oval(u-5, v-5, u+5, v+5, fill="#ffe391", outline=NAVY, width=2)
        self.size_label.config(text=f"{view.size:g} × {view.size:g} m")
        self.summary.config(text=f"Trees  {trees}     Roads  {counts['road']}     Railways  {counts['railway']}")
        self.zoom_label.config(text=f"{view.zoom:.0%}")
        title = self.doc.path.name if self.doc.path else "Untitled scene"
        self.root.title(f"{'*' if self.doc.dirty else ''}{title} — WorldOverhaul Scene Editor")
        self.filename.config(text=title[:30] + ("  •" if self.doc.dirty else ""))
        self.undo_btn.config(state="normal" if self.doc.undo_available else "disabled")
        self.redo_btn.config(state="normal" if self.doc.redo_available else "disabled")

    def draw_context(self):
        # Context taken from an existing XML scene remains read-only.
        c, view = self.canvas, self.view
        for element in self.doc.root.findall("./vegetation/*"):
            if element.tag not in ("grass", "grove"):
                continue
            x, z = (float(element.get(axis, 0)) for axis in ("x", "z"))
            if "radius" in element.attrib:
                w = h = float(element.get("radius"))
                shape = c.create_oval
            else:
                w, h = float(element.get("width", 0))/2, float(element.get("length", 0))/2
                shape = c.create_rectangle
            shape(*view.screen(x-w, z+h), *view.screen(x+w, z-h), outline="#3d6445", width=2, dash=(5, 4))
        for tag in ("buildings/building", "infrastructure/junction"):
            for element in self.doc.root.findall(tag):
                u, v = view.screen(float(element.get("x", 0)), float(element.get("z", 0)))
                c.create_rectangle(u-5, v-5, u+5, v+5, fill="#a87d45", outline=PAPER)
                c.create_text(u+8, v, anchor="w", text=element.get("id"), fill=INK)

    def cursor_point(self, event):
        x, z = self.view.world(event.x, event.y)
        if self.tool in ("road", "railway"):
            if self.snap.get():
                for kind, point in self.ends:
                    if kind == self.tool and math.dist(point, (x, z)) * self.view.scale < 11:
                        return point
            if self.anchor and event.state & 1:
                a, b = self.anchor
                angle = round(math.atan2(x - a, z - b) / (math.pi / 4)) * math.pi / 4
                length = math.hypot(x - a, z - b)
                x, z = a + length * math.sin(angle), b + length * math.cos(angle)
        return x, z

    def inside(self, point):
        return max(map(abs, point)) <= self.doc.size / 2 + 1e-6

    def hover(self, event):
        c, view = self.canvas, self.view
        c.delete("cursor")
        point = x, z = self.cursor_point(event)
        if not self.inside(point):
            self.position.config(text="")
            return
        u, v = view.screen(x, z)
        h = self.doc.heights
        y = h[round((.5 - z/view.size)*(len(h)-1)), round((.5 + x/view.size)*(len(h)-1))]
        self.position.config(text=f"X {x:.1f}    Z {z:.1f}    Height {y:+.1f} m")
        r = 6
        if self.tool in ("raise", "lower"):
            r = self.radius.get() * view.scale
        elif self.anchor:
            points = arc_points(self.anchor, point, self.turn.get())
            coords = [view.screen(*p) for p in points]
            c.create_line(coords, fill=NAVY, width=5, tags="cursor")
            c.create_line(coords, fill="#ffe18b", width=2, dash=(8, 4), tags="cursor")
            length = sum(math.dist(a, b) for a, b in zip(points, points[1:]))
            c.create_text(u+13, v-12, text=f"{length:.1f} m", fill=NAVY, font=(FONT, 11, "bold"),
                          anchor="w", tags="cursor")
        c.create_oval(u-r, v-r, u+r, v+r, outline=INK, width=3, tags="cursor")
        c.create_oval(u-r, v-r, u+r, v+r, outline="#fff7d1", width=1, tags="cursor")

    def cancel(self, event=None):
        self.anchor = self.stroke = None
        self.canvas.delete("cursor")
        self.message.config(text="Wheel to zoom   ·   Middle-drag to pan   ·   Esc to finish")
        self.draw()

    def press(self, event):
        self.canvas.focus_set()
        point = self.cursor_point(event)
        if not self.inside(point):
            return
        tool = self.tool
        if tool in self.assets and not self.assets[tool]:
            self.message.config(text="No matching assets in this installation.")
            return
        if tool in ("road", "railway") and self.anchor is None:
            self.anchor = point
            self.message.config(text="Choose an end point. Right-click or Esc finishes the line.")
            self.draw()
            return
        target = self.hit(event) if tool == "erase" else None
        if tool == "erase" and target is None:
            return
        self.doc.checkpoint()
        try:
            if tool in ("road", "railway"):
                asset = self.assets[tool][self.asset_index[tool]]
                self.doc.add_segment(tool, asset.value, *self.anchor, *point, self.turn.get(), asset.height)
                self.anchor = point
                self.message.config(text="Click again to extend. Right-click or Esc finishes the line.")
            elif tool == "erase":
                self.doc.remove(target)
            else:
                self.stamp(point, event.state & 1)
                self.stroke = point
            self.draw()
            self.hover(event)
        except ValueError as exc:
            self.message.config(text=str(exc))

    def hit(self, event):
        u, v = event.x, event.y
        hits = self.canvas.find_overlapping(u-4, v-4, u+4, v+4)
        return next((self.items[i] for i in reversed(hits) if i in self.items), None)

    def stamp(self, point, reverse):
        if self.tool == "tree":
            self.doc.add_tree(*point, self.assets["tree"][self.asset_index["tree"]].value)
        else:
            sign = 1 if self.tool == "raise" else -1
            self.doc.brush(*point, self.radius.get(), self.strength.get() * sign * (-1 if reverse else 1))
            self.terrain = None

    def drag(self, event):
        if self.stroke is None:
            self.hover(event)
            return
        point = self.cursor_point(event)
        if not self.inside(point):
            return
        step = self.spacing.get() if self.tool == "tree" else self.radius.get() * .28
        try:
            distance = math.dist(point, self.stroke)
            if distance >= step:
                start = self.stroke
                for n in range(1, int(distance / step) + 1):
                    self.stroke = tuple(a + (b-a) * (n * step / distance) for a, b in zip(start, point))
                    self.stamp(self.stroke, event.state & 1)
                self.draw()
        except ValueError as exc:
            self.message.config(text=str(exc))
            self.stroke = None
            self.draw()
        self.hover(event)

    def release(self, event):
        self.stroke = None

    def history(self, redo=False):
        changed = self.doc.redo() if redo else self.doc.undo()
        if changed:
            self.terrain = None
            self.cancel()

    def confirm_changes(self):
        if not self.doc.dirty:
            return True
        answer = messagebox.askyesnocancel("Unsaved scene", "Save changes to this scene first?", parent=self.root)
        return self.save() if answer else answer is False

    def replace(self, doc):
        self.doc = doc
        self.terrain = None
        self.anchor = self.stroke = None
        self.fit()
        self.select(self.tool)

    def new(self):
        size = simpledialog.askinteger("New scene", "World width in metres (64–4000)", initialvalue=300,
                                       minvalue=64, maxvalue=4000, parent=self.root)
        if size and self.confirm_changes():
            self.replace(SceneDocument(self.game, size))

    def example(self):
        self.open(Path(__file__).with_name("tests") / "valley_scene.xml")

    def open(self, path=None):
        path = path or filedialog.askopenfilename(parent=self.root, title="Open scene",
                                                  filetypes=[("Scene XML", "*.xml")])
        if not path or not self.confirm_changes():
            return
        try:
            doc = SceneDocument(self.game)
            doc.load(Path(path))
            list(paths(doc))
            list(doc.trees())
            if doc.path == Path(__file__).resolve().with_name("tests") / "valley_scene.xml":
                # Examples are editable drafts. The first save always asks for a new file.
                doc.path = None
            self.replace(doc)
        except (OSError, ValueError) as error:
            messagebox.showerror("Could not open scene", str(error), parent=self.root)

    def save(self, save_as=False):
        target = None if save_as else self.doc.path
        if not target:
            target = filedialog.asksaveasfilename(parent=self.root, title="Save scene with its heightmap",
                                                  filetypes=[("Scene XML", "*.xml")], defaultextension=".xml")
        if not target:
            return False
        try:
            self.doc.save(Path(target))
            self.draw()
            self.message.config(text="Saved scene and heightmap together.")
            return True
        except (OSError, ValueError) as error:
            messagebox.showerror("Could not save scene", str(error), parent=self.root)
            return False

    def import_map(self):
        path = filedialog.askopenfilename(parent=self.root, title="Import an 8 or 16-bit grayscale PNG",
                                          filetypes=[("Grayscale heightmap", "*.png")])
        if not path:
            return
        minimum = simpledialog.askfloat("Heightmap", "Black pixel elevation in metres", initialvalue=0,
                                        minvalue=-500, maxvalue=499.99, parent=self.root)
        if minimum is None:
            return
        maximum = simpledialog.askfloat("Heightmap", "White pixel elevation in metres",
                                        initialvalue=min(500, minimum + 40), minvalue=minimum + .001,
                                        maxvalue=500, parent=self.root)
        if maximum is None:
            return
        try:
            self.doc.import_heightmap(Path(path), minimum, maximum)
            self.terrain = None
            self.cancel()
            self.fit()
            self.select("raise")
        except (OSError, ValueError) as error:
            messagebox.showerror("Could not import terrain", str(error), parent=self.root)

    def draft(self):
        stage = tempfile.TemporaryDirectory(prefix="WO-scene-")
        try:
            self.doc.export(Path(stage.name) / "preview.xml")
        except Exception:
            stage.cleanup()
            raise
        # The map centre and zoom choose which part of the world opens in 3D.
        camera = None
        if self.doc.root.find("cameras/camera") is None:
            span = self.doc.size / self.view.zoom
            x, z = self.view.x, self.view.z
            heights = self.doc.heights
            row = round((.5 - z/self.doc.size)*(len(heights)-1))
            col = round((.5 + x/self.doc.size)*(len(heights)-1))
            ground = 10 + float(heights[row, col])
            height = max(9, span * .68, 10 + float(heights.max()) - ground + 4)
            back = max(10, span * .78)
            camera = dict(x=x, y=ground + height, z=z-back, yaw=0, pitch=-math.atan2(height, back), fov=55)
        return stage, camera

    def preview_scene(self):
        if self.pending:
            return
        try:
            draft, camera = self.draft()
        except (OSError, ValueError) as error:
            messagebox.showerror("Could not prepare preview", str(error), parent=self.root)
            return
        self.preview_btn.config(text="Opening…", state="disabled")
        self.message.config(text="Preparing the 3D view. You can keep editing.")
        self.pending = self.worker.submit(self.preview.show, draft, camera)
        self.root.after(120, self.check_preview)

    def check_preview(self):
        if not self.pending.done():
            self.root.after(120, self.check_preview)
            return
        task, self.pending = self.pending, None
        self.preview_btn.config(text="Preview in 3D", state="normal")
        try:
            task.result()
            self.message.config(text="3D preview ready. Press F5 to refresh it after changes.")
        except Exception as error:
            self.message.config(text="Preview failed. Your scene is still open.")
            messagebox.showerror("NativeViewer preview", str(error), parent=self.root)

    def close(self):
        if self.confirm_changes():
            self.worker.submit(self.preview.close)
            self.worker.shutdown(wait=False)
            self.root.destroy()


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("scene", nargs="?", type=Path)
    parser.add_argument("--example", action="store_true", help="Open the editable valley example")
    parser.add_argument("--game-root", type=Path, default=Path(__file__).resolve().parents[3] / "gameDev")
    parser.add_argument("--viewer", type=Path)
    args = parser.parse_args()
    game = args.game_root.resolve()
    exe = args.viewer or game / "WorldOverhaul/include/WorldOverhaul.NativeViewer.exe"
    root = tk.Tk()
    if not exe.is_file() or not (game / "media_soviet").is_dir():
        root.withdraw()
        folder = filedialog.askdirectory(title="Choose the game folder containing WorldOverhaul")
        if not folder:
            return
        game = Path(folder)
        exe = args.viewer or game / "WorldOverhaul/include/WorldOverhaul.NativeViewer.exe"
        if not exe.is_file():
            messagebox.showerror("Scene editor", f"NativeViewer could not be found in {game}.")
            return
        root.deiconify()
    editor = Editor(root, game, exe.resolve())
    if args.scene:
        editor.open(args.scene)
    elif args.example:
        editor.example()
    root.mainloop()


if __name__ == "__main__":
    main()
