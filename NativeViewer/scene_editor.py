"""Visual scene authoring for the WorldOverhaul NativeViewer."""
from __future__ import annotations

import argparse
from concurrent.futures import ThreadPoolExecutor
import math
from pathlib import Path
import random
import tempfile
import tkinter as tk
from tkinter import filedialog, messagebox, simpledialog, ttk

from PIL import ImageTk

from render_film import ViewerProcess
from scene_editor_assets import catalogue
from scene_editor_building_geometry import building_geometry
from scene_editor_building_map import dimensions, draw_footprint, draw_socket
from scene_editor_buildings import building_asset, installed_buildings
from scene_editor_building_preview import load_building_preview
from scene_editor_camera import CameraTool, draw_camera, opening_view
from scene_editor_crossings import crossing_groups
from scene_editor_document import SceneDocument, TREE_LIMIT
from scene_editor_junction_dialog import open_junction_dialog
from scene_editor_junction_map import draw_junction, junction_arms
from scene_editor_junctions import find_joins
from scene_editor_light_tool import LightTool
from scene_editor_plaza_tool import PlazaTool
from scene_editor_map import Track, View, arc_points, paths, plan_line, terrain_image, visible_terrain
from scene_editor_mcp import EditorBridge
from scene_editor_station_map import station_targets, station_approach, beam_ends, connection_profile
from scene_editor_station_ports import station_ports
from scene_editor_trees import PlantingGround, TreeBrush, TreeMap, row_points
from scene_editor_train_dialog import TrainDialog

INK, QUIET, PAPER, NAVY, MINT = "#172f32", "#496364", "#f7f9f6", "#162d31", "#9ae4bd"
FONT = "Segoe UI"
TOOLS = {
    "tree": ("Trees", "#287551", "Click to plant one tree. Drag for a freehand row. Mix lets you pick multiple species."),
    "erase": ("Erase", "#ac4942", "Click an item to remove it. Erase crossings and signals before their lines."),
    "raise": ("Raise", "#986029", "Click for one lift or drag to build a ridge. Shift reverses the brush."),
    "level": ("Level", "#587337", "Click to level the circle to its centre height. Drag to keep that height across the whole stroke."),
    "lower": ("Lower", "#316f94", "Click to dig or drag to cut a valley. Shift reverses the brush."),
    "road": ("Road", "#41565c", "Draw into or across a road to join. Click T or X to set traffic lights."),
    "footpath": ("Path", "#95602a", "Click to start a footpath, roll the wheel to bend and click to lay it. Right-click to finish."),
    "railway": ("Rail", "#784b3b", "Click a station socket to start or finish a track. Scroll to bend. Right-click to finish."),
    "building": ("Building", "#70557f", "Choose a building and click to place it. Scroll to rotate before placing."),
    "light": ("Lights", "#935914", "Click to place or edit. Drag to move. Shift-click copies settings. Wheel rotates. Ctrl + wheel zooms."),
    "plaza": ("Plaza", "#88503b", "Choose a surface and drag to pave an area."),
    "signal": ("Signals", "#176d69", "Click a rail to place a signal. The arrow shows train direction."),
    "upgrade": ("Upgrade", "#285995", "Pick a replacement and click a highlighted section. Ctrl+Z undoes one change."),
    "water": ("Water", "#146b91", "Water fills the whole scene below this level. Waves can reach flat shores."),
    "camera": ("Camera", "#126483", "Click the camera position, then click where it should look. Esc cancels placement."),
}
TERRAIN_TOOLS = ("raise", "level", "lower")
LINE_TOOLS = ("road", "railway", "footpath")
LINE_NAMES = {"road": "Road", "railway": "Rail", "footpath": "Footpath"}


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
            # Use a finer real-time clock for smooth motion on fast displays.
            # The separate offline film renderer chooses its own time base.
            send("setPlaybackClock", fps=120)
            send("play")
            if visible:
                send("setVisible", visible=True)
        finally:
            if self.temp is not draft:
                draft.cleanup()

    def reload(self, path):
        """Refresh only an existing preview, using the original XML and its relative assets."""
        if not self.client or self.client.process.poll() is not None:
            self.close()
            return False
        send = self.client.command
        playing = send("getState")["playback"]["playing"]
        send("loadScene", file=str(path), preserveView=True)
        if self.temp:
            self.temp.cleanup()
            self.temp = None
        if playing:
            send("play")
        return True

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
    elif kind == "level":
        line(10, 23, 40, 23)
        line(25, 7, 25, 20, arrow="last")
        line(25, 39, 25, 26, arrow="last")
    elif kind == "railway":
        for x in (19, 31):
            line(x, 10, x, 38)
        for y in range(13, 37, 7):
            line(14, y, 36, y)
    elif kind == "footpath":
        canvas.create_oval(23, 6, 30, 13, fill=color, outline=color)
        line(13, 23, 18, 17, 25, 16, 31, 23, 37, 23)
        line(25, 16, 22, 26, 30, 31, 31, 39)
        line(22, 26, 18, 34, 12, 38)
    elif kind == "road":
        line(13, 37, 19, 10)
        line(37, 37, 31, 10)
        line(25, 37, 25, 10, dash=(5, 4))
    elif kind == "upgrade":
        line(12, 24, 25, 11, 38, 24)
        line(12, 36, 25, 23, 38, 36)
    elif kind == "camera":
        canvas.create_rectangle(10, 15, 32, 33, fill=color, outline=color)
        canvas.create_polygon(32, 22, 41, 16, 41, 32, 32, 26, fill=color)
        canvas.create_oval(16, 19, 26, 29, fill=canvas["bg"], outline="")
    elif kind == "water":
        for y in (16, 25, 34):
            line(10, y, 17, y-6, 25, y, 33, y+6, 40, y, smooth=True)
    elif kind == "building":
        line(12, 36, 12, 11, 28, 11, 28, 36, 12, 36)
        line(28, 21, 38, 21, 38, 36, 28, 36)
        for y in (16, 22, 28):
            line(16, y, 19, y)
            line(21, y, 24, y)
    elif kind == "plaza":
        canvas.create_rectangle(10, 10, 40, 37, outline=color, width=2)
        for y in (19, 28):
            line(10, y, 40, y)
        for x, y in ((25, 10), (18, 19), (32, 19), (25, 28)):
            line(x, y, x, y+9)
    elif kind == "light":
        canvas.create_oval(15, 8, 35, 28, fill=color, outline=color)
        line(20, 31, 30, 31)
        line(22, 35, 28, 35)
        for a,b,x,y in ((8,18,11,18),(39,18,42,18),(12,5,15,8),(35,8,38,5)):
            line(a,b,x,y)
    elif kind == "signal":
        canvas.create_rectangle(18, 7, 32, 29, outline=color, width=2)
        for y in (14, 23):
            canvas.create_oval(22, y-3, 28, y+3, fill=color, outline="")
        line(25, 29, 25, 37)
        line(18, 37, 32, 37)


class Editor:
    def __init__(self, root, game, exe):
        self.root, self.game = root, game
        self.doc = SceneDocument(game, 300)
        self.view = View(self.doc.size)
        self.assets = catalogue(game)
        self.asset_index = dict.fromkeys(self.assets, 0)
        self.upgrade_kind = "road"
        self.widths = {a.value: a.width for kind in LINE_TOOLS for a in self.assets[kind]}
        self.building_cache = {}
        self.building = None
        self.rotation = tk.DoubleVar(value=0)
        self.aspect = tk.StringVar(value="red")
        self.reverse = tk.BooleanVar(value=False)
        self.light_tool = LightTool(self, label, button)
        self.plaza_tool = PlazaTool(self, label, button)
        self.preview = Preview(game, exe)
        self.worker = ThreadPoolExecutor(max_workers=1)
        self.pending = None
        self.tool = "tree"
        self.anchor = self.pan_origin = self.stroke = None
        self.grid = tk.BooleanVar(value=True)
        self.snap = tk.BooleanVar(value=True)
        self.radius = tk.DoubleVar(value=24)
        self.level_height = None
        self.level_changed = False
        self.strength = tk.DoubleVar(value=2)
        self.spacing = tk.DoubleVar(value=8)
        self.tree_mode = "Single"
        self.tree_mix = ()
        self.tree_radius = tk.IntVar(value=35)
        self.tree_density = tk.IntVar(value=200)
        self.tree_brush = self.row_ground = None
        self.erase_mode = "Single item"
        self.spring_mode = False
        self.spring_index = None
        self.tree_map = None
        self.erase_count = 0
        self.row_offset = 0.
        self.turn = tk.DoubleVar(value=0)
        self.parallel = tk.BooleanVar(value=False)
        self.separation = tk.StringVar()
        self.start_yaw = self.last_pointer = None
        self.station_start = self.rail_level = None
        self.beam_levels = {}
        self.beam_start, self.beam_end, self.snapped_end = tk.StringVar(), tk.StringVar(), tk.StringVar()
        self.beam_panel = None
        self.sockets = []
        self.terrain = self.photo = None
        self.items = {}
        self.tracks = {}
        self.roads = {}
        self.footpaths = {}
        self.line_maps = {"road": self.roads, "railway": self.tracks, "footpath": self.footpaths}
        self.junction_buttons = []
        self.join_cache = None
        self.ends = []
        root.geometry("1220x820")
        root.minsize(910, 680)
        root.configure(bg=NAVY)
        root.option_add("*TCombobox*Listbox.font", (FONT, 10))
        root.protocol("WM_DELETE_WINDOW", self.close)
        self.layout()
        self.select("tree")
        self.fit()
        try:
            self.bridge = EditorBridge(root, self.reload_from_disk)
        except OSError as error:
            self.bridge = None
            self.message.config(text=f"Scene reload via MCP unavailable: {error}")

    def layout(self):
        root = self.root
        bar = tk.Frame(root, bg=NAVY, padx=16, pady=12)
        bar.pack(fill="x")
        label(bar, "Scene editor", 15, "white", True).pack(side="left", padx=(0, 24))
        for name, action in [("New", self.new), ("Example", self.example), ("Open", self.open), ("Save", self.save),
                             ("Save as", lambda: self.save(True)), ("Trains…", self.edit_trains)]:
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
        header.pack(fill="x", padx=18, pady=(12, 6))
        label(header, "Tools", 13, bold=True).pack(side="left")
        self.size_label = label(header, "", 10, QUIET)
        self.size_label.pack(side="right")
        group = tk.Frame(side, bg=PAPER)
        group.pack(padx=14, fill="x")
        self.tiles = {}
        rows = (("tree", "light", "erase"), TERRAIN_TOOLS, LINE_TOOLS,
                ("building", "plaza", "signal"), ("upgrade", "water", "camera"))
        for column in range(6):
            group.columnconfigure(column, weight=1, uniform="tools")
        for row, keys in enumerate(rows):
            span = 6 // len(keys)
            for i, key in enumerate(keys):
                tile = tk.Canvas(group, height=36, width=1, highlightthickness=0, cursor="hand2")
                tile.grid(row=row, column=i*span, columnspan=span, padx=4, pady=2, sticky="ew")
                tile.bind("<Button-1>", lambda _, k=key: self.select(k))
                self.tiles[key] = tile
        self.hint = label(side, "", 10, QUIET, wraplength=265)
        self.hint.pack(fill="x", padx=18, pady=6)
        tk.Frame(side, height=1, bg="#d9e3de").pack(fill="x", padx=18)
        self.options = tk.Frame(side, bg=PAPER)
        self.options.pack(fill="x", padx=18, pady=7)
        bottom = tk.Frame(side, bg="#e9f0ec", padx=18, pady=8)
        bottom.pack(side="bottom", fill="x")
        self.summary = label(bottom, "", 9, QUIET)
        self.summary.pack(fill="x", pady=(0, 8))
        button(bottom, "Import heightmap…", self.import_map, "#d3e2db").pack(fill="x")

        body = tk.Frame(root, bg="#253e40")
        body.pack(fill="both", expand=True)
        controls = tk.Frame(body, bg="#253e40", padx=12, pady=8)
        controls.pack(fill="x")
        self.refresh_btn = button(controls, "Refresh XML", self.refresh_xml, "#385657", "white",
                                  state="disabled", disabledforeground="#99b3ae")
        self.refresh_btn.pack(side="right", padx=(12, 0))
        for title, action in [("Fit", self.fit), ("+", lambda: self.zoom(1.3)), ("−", lambda: self.zoom(1 / 1.3))]:
            button(controls, title, action, "#385657", "white").pack(side="right", padx=2)
        self.zoom_label = label(controls, "", 10, "#c2d7d1")
        self.zoom_label.pack(side="right", padx=10)
        tk.Checkbutton(controls, text="Grid", variable=self.grid, command=self.draw, bg=controls["bg"],
                       selectcolor=NAVY, fg="white", activeforeground=MINT, activebackground=controls["bg"],
                       font=(FONT, 10)).pack(side="right", padx=6)
        # Let a long file name shrink before it can crowd out the map controls.
        self.filename = label(controls, "", 10, "#e5f1ee", True)
        self.filename.pack(side="left", fill="x", expand=True)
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
                                 ("<MouseWheel>", self.wheel),
                                 ("<Leave>", self.leave_canvas)]:
            self.canvas.bind(gesture, handler)
        for key, action in [("<Control-n>", self.new), ("<Control-o>", self.open), ("<Control-s>", self.save),
                            ("<Control-Shift-S>", lambda: self.save(True)), ("<Control-z>", self.history),
                            ("<Control-y>", lambda: self.history(True)), ("<F5>", self.preview_scene),
                            ("<Escape>", self.cancel)]:
            root.bind(key, lambda _, f=action: f())

    def slider(self, text, variable, lo, hi, step=1, command=None):
        row = tk.Frame(self.options, bg=PAPER)
        row.pack(fill="x", pady=(6, 0))
        label(row, text, 10, bold=True).pack(side="left")
        tk.Scale(self.options, variable=variable, from_=lo, to=hi, resolution=step, orient="horizontal", command=command,
                 bg=PAPER, fg=INK, troughcolor="#d6e5df", highlightthickness=0, bd=0, sliderlength=18,
                 activebackground="#5a9c8d", font=(FONT, 10)).pack(fill="x", pady=(0, 5))

    def select(self, tool):
        previous = self.tool
        self.cancel()
        if tool == "upgrade" and self.tool in LINE_TOOLS:
            self.upgrade_kind = self.tool
        self.tool = tool
        for key, tile in self.tiles.items():
            name, color, _ = TOOLS[key]
            active = tool == key
            tile.delete("all")
            tile.configure(bg=color if active else "#e6ede9")
            emblem(tile, key, "white" if active else color)
            tile.scale("all", 0, 0, .68, .78)
            tile.create_text(30, 18, text=name, font=(FONT, 9, "bold"),
                             anchor="w", fill="white" if active else INK)
        self.hint.config(text=TOOLS[tool][2])
        for child in self.options.winfo_children():
            child.destroy()
        if tool in LINE_TOOLS:
            choices = self.assets[tool]
            title = LINE_NAMES[tool] + " type"
            self.line_info = label(self.options, title, 10, bold=True)
            self.line_info.pack(fill="x", pady=(0, 4))
            picker = ttk.Combobox(self.options, state="readonly", font=(FONT, 10), height=14,
                                  values=[a.label for a in choices])
            picker.pack(fill="x", ipady=4, pady=(0, 4))
            if choices:
                picker.current(self.asset_index[tool])
                picker.bind("<<ComboboxSelected>>", lambda _: self.choose_asset(picker.current()))
            else:
                label(self.options, "No installed choices found.", color="#a43c31").pack(fill="x")
        if tool == "upgrade":
            self.upgrade_options()
        elif tool == "camera":
            self.camera_tool = CameraTool(self, label, button)
        elif tool == "light":
            self.light_tool.options()
        elif tool == "plaza":
            self.plaza_tool.options()
        elif tool == "water":
            self.water_options()
        elif tool == "tree":
            self.tree_options()
        elif tool == "erase":
            self.erase_options()
        elif tool in TERRAIN_TOOLS:
            # Cover all four samples beneath the centre even on a large, coarse map.
            cell = self.doc.size / (len(self.doc.heights) - 1)
            self.radius_min = max(3, math.ceil(math.sqrt(2)*cell)) if tool == "level" else 3
            self.radius_max = min(100, int(self.doc.size / 2))
            self.slider("Brush radius (m)", self.radius, self.radius_min, self.radius_max)
            if tool == "level":
                label(self.options, "Wheel sizes the brush · Ctrl + wheel zooms", 9, QUIET).pack(fill="x")
            else:
                self.slider("Height per pass (m)", self.strength, .5, 10, .5)
        elif tool == "signal":
            label(self.options, "Rail signal", 10, bold=True).pack(fill="x")
            row = tk.Frame(self.options, bg=PAPER)
            row.pack(fill="x", pady=6)
            for value, text, color in [("red", "Red", "#aa403d"), ("green", "Green", "#217356")]:
                tk.Radiobutton(row, text=text, value=value, variable=self.aspect, font=(FONT, 10, "bold"),
                               command=self.refresh_cursor, bg=PAPER, fg=color).pack(side="left", padx=5)
            tk.Checkbutton(self.options, text="Reverse train direction", variable=self.reverse,
                           command=self.refresh_cursor, bg=PAPER, fg=INK, font=(FONT, 10)).pack(anchor="w")
            label(self.options, "Red stops approaching trains. Green lets them pass.", 9, QUIET,
                  wraplength=265).pack(fill="x", pady=8)
        elif tool == "building":
            self.building_label = label(self.options, "", 10, bold=True, wraplength=265)
            self.building_label.pack(fill="x", pady=(0, 5))
            self.show_building()
            button(self.options, "Choose building…", self.choose_building, "#e5def0").pack(fill="x")
            button(self.options, "Browse for renderconfig.ini…", self.browse_building).pack(fill="x", pady=5)
            self.slider("Rotation (degrees)", self.rotation, 0, 360, 1, self.refresh_cursor)
        elif tool in LINE_TOOLS and self.assets[tool]:
            row = tk.Frame(self.options, bg=PAPER)
            row.pack(fill="x", pady=2)
            tk.Checkbutton(row, text="Parallel pair", variable=self.parallel, bg=PAPER, fg=INK,
                           command=self.toggle_pair, font=(FONT, 10, "bold")).pack(side="left")
            label(row, "m apart", 9, QUIET).pack(side="right", padx=(4, 0))
            self.spacing_box = ttk.Spinbox(row, textvariable=self.separation, width=5, increment=.5,
                                           font=(FONT, 10), command=self.refresh_cursor)
            self.spacing_box.pack(side="right")
            self.spacing_box.bind("<KeyRelease>", self.refresh_cursor)
            self.slider("Bend (degrees)", self.turn, -180, 180, 5, self.refresh_cursor)
            row = tk.Frame(self.options, bg=PAPER)
            row.pack(fill="x", pady=2)
            button(row, "Straight", self.straight).pack(side="left")
            tk.Checkbutton(row, text="Snap ends", variable=self.snap, bg=PAPER, fg=INK,
                           command=self.toggle_snap, font=(FONT, 10)).pack(side="right")
            if tool == "railway":
                self.build_beam_panel()
            self.choose_asset(self.asset_index[tool])
        overlays = ("camera", "light", "plaza", "water")
        if tool in overlays or (tool != "railway" and (previous == "railway" or previous in overlays)):
            self.draw()

    def select_erase_mode(self, mode):
        self.erase_mode = mode
        self.select("erase")

    @property
    def erasing_trees(self):
        return self.tool == "erase" and self.erase_mode == "Tree brush"

    def erase_options(self):
        row = tk.Frame(self.options, bg=PAPER)
        row.pack(fill="x", pady=(0, 5))
        for mode in ("Single item", "Tree brush"):
            active = self.erase_mode == mode
            button(row, mode, lambda m=mode: self.select_erase_mode(m),
                   TOOLS["erase"][1] if active else "#e4ece8", "white" if active else INK,
                   width=10).pack(side="left", fill="x", expand=True, padx=1)
        if self.erasing_trees:
            self.hint.config(text="Click or drag to clear planted trees only. Ctrl+Z restores the whole stroke.")
            self.slider("Eraser radius (m)", self.tree_radius, 5, 150, 1, self.refresh_cursor)
            label(self.options, "Wheel sizes the brush · Ctrl + wheel zooms", 9, QUIET).pack(fill="x")

    def select_tree_mode(self, mode):
        self.tree_mode = mode
        self.select("tree")

    def tree_species(self):
        return self.tree_mix or (self.assets["tree"][self.asset_index["tree"]].value,)

    def tree_options(self):
        choices = self.assets["tree"]
        if not choices:
            label(self.options, "No installed trees found.", color="#a43c31").pack(fill="x")
            return
        row = tk.Frame(self.options, bg=PAPER)
        row.pack(fill="x")
        for mode in ("Single", "Brush", "Line"):
            active = self.tree_mode == mode
            button(row, mode, lambda m=mode: self.select_tree_mode(m),
                   TOOLS["tree"][1] if active else "#e4ece8", "white" if active else INK,
                   width=6).pack(side="left", fill="x", expand=True, padx=1)
        picker_row = tk.Frame(self.options, bg=PAPER)
        picker_row.pack(fill="x", pady=6)
        button(picker_row, "Mix…", self.choose_tree_mix, "#d1e8dc").pack(side="right", padx=(5, 0))
        picker = ttk.Combobox(picker_row, state="readonly", font=(FONT, 10), height=15,
                              values=[a.label for a in choices])
        picker.pack(side="left", fill="x", expand=True, ipady=4)
        if self.tree_mix:
            picker.set(f"Mixed · {len(self.tree_mix)} species")
        else:
            picker.current(self.asset_index["tree"])
        picker.bind("<<ComboboxSelected>>", lambda _: self.choose_asset(picker.current()))
        if self.tree_mode == "Brush":
            self.hint.config(text="Click for one circle or drag to paint. Density is measured in trees per hectare.")
            settings = (("Radius (m)", self.tree_radius, 5, 150, 1),
                        ("Trees / ha", self.tree_density, 10, 1000, 10))
        else:
            if self.tree_mode == "Line":
                self.hint.config(text="Click the start and end. Keep clicking to extend. Shift snaps to 45°. Esc finishes.")
            settings = (("Spacing (m)", self.spacing, 2, 40, 1),)
        for title, variable, lo, hi, step in settings:
            row = tk.Frame(self.options, bg=PAPER)
            row.pack(fill="x", pady=2)
            label(row, title, 9, bold=True, width=12).pack(side="left")
            label(row, "", 10, width=5, textvariable=variable).pack(side="right")
            tk.Scale(row, variable=variable, from_=lo, to=hi, resolution=step, orient="horizontal",
                     showvalue=False, command=self.refresh_cursor, bg=PAPER, troughcolor="#d6e5df",
                     highlightthickness=0, bd=0, sliderlength=18, length=120).pack(fill="x", expand=True)
        if self.tree_mode == "Brush":
            label(self.options, "Wheel sizes the brush · Ctrl + wheel zooms", 9, QUIET).pack(fill="x", pady=3)

    def choose_tree_mix(self):
        window = tk.Toplevel(self.root, bg=PAPER, padx=16, pady=14)
        window.title("Choose tree species")
        window.transient(self.root)
        label(window, "Tree mix", 13, bold=True).pack(fill="x")
        label(window, "Tick one or more species. Each has an equal chance at every planting spot.",
              color=QUIET).pack(fill="x", pady=(2, 10))
        bar = tk.Frame(window, bg=PAPER)
        bar.pack(side="bottom", fill="x", pady=(12, 0))
        choices = self.assets["tree"]
        selected = self.tree_species()
        flags = [tk.BooleanVar(window, value=a.value in selected) for a in choices]

        def accept():
            indices = [i for i, flag in enumerate(flags) if flag.get()]
            if not indices:
                return
            self.asset_index["tree"] = indices[0]
            self.tree_mix = tuple(choices[i].value for i in indices) if len(indices) > 1 else ()
            window.destroy()
            self.select("tree")

        def refresh():
            count = sum(flag.get() for flag in flags)
            confirm.config(text=f"Use selected ({count})", state="normal" if count else "disabled")

        button(bar, "Cancel", window.destroy).pack(side="left")
        confirm = button(bar, "Use selected", accept, MINT)
        confirm.pack(side="right")
        panel = tk.Frame(window, bg=PAPER)
        panel.pack(fill="both", expand=True)
        tabs = ttk.Notebook(panel) if len(choices) > 36 else None
        if tabs:
            tabs.pack(fill="both", expand=True)
        for i, (asset, flag) in enumerate(zip(choices, flags)):
            if i % 36 == 0:
                grid = tk.Frame(tabs or panel, bg=PAPER)
                if tabs:
                    tabs.add(grid, text=f"{i+1}–{min(i+36, len(choices))}")
                else:
                    grid.pack(fill="both", expand=True)
            tk.Checkbutton(grid, text=asset.label, variable=flag, command=refresh, anchor="w",
                           bg=PAPER, fg=INK, font=(FONT, 10), activebackground="#e0ede5").grid(
                               row=i % 12, column=i % 36 // 12, sticky="ew", padx=(0, 14), pady=1)
        refresh()
        window.bind("<Return>", lambda _: accept())
        window.bind("<Escape>", lambda _: window.destroy())
        window.grab_set()
        window.focus_set()

    def select_water_mode(self, springs):
        self.spring_mode = springs
        self.select("water")

    def water_options(self):
        modes = tk.Frame(self.options, bg=PAPER)
        modes.pack(fill="x", pady=(0, 5))
        for springs, text in ((False, "Sea level"), (True, "Springs")):
            active = self.spring_mode == springs
            mode = button(modes, text, lambda s=springs: self.select_water_mode(s),
                          TOOLS["water"][1] if active else "#e4ece8", "white" if active else INK)
            mode.config(pady=3)
            mode.pack(side="left", fill="x", expand=True, padx=1)
            if springs:
                self.spring_tab = mode
                self.update_spring_count()
        if self.spring_mode:
            self.spring_options()
            return
        level = self.doc.world.get("waterLevel")
        status = "Off" if level is None else f"{level} m"
        label(self.options, f"Current water level   ·   {status}", bold=True).pack(fill="x")
        row = tk.Frame(self.options, bg=PAPER)
        row.pack(fill="x", pady=6)
        label(row, "Level (m)").pack(side="left")
        self.water_level = tk.StringVar(value=level or "0")
        field = ttk.Spinbox(row, textvariable=self.water_level, from_=-500, to=500, increment=.1,
                            width=10, font=(FONT, 10))
        field.pack(side="right", ipady=3)
        field.bind("<Return>", lambda _: self.apply_water())
        self.clear_shore = tk.BooleanVar(value=False)
        tk.Checkbutton(self.options, text="Raise low land to 0.5 m above water", variable=self.clear_shore,
                       bg=PAPER, fg=INK, font=(FONT, 10)).pack(anchor="w")
        row = tk.Frame(self.options, bg=PAPER)
        row.pack(fill="x", pady=6)
        button(row, "Apply level", self.apply_water, TOOLS["water"][1], "white").pack(side="left", expand=True, fill="x")
        button(row, "Remove level", lambda: self.apply_water(remove=True),
               state="disabled" if level is None else "normal").pack(side="right", padx=(6, 0))

    def apply_water(self, remove=False):
        try:
            level = None if remove else float(self.water_level.get().replace(",", "."))
            changed = self.doc.set_water_level(level, clear_shore=self.clear_shore.get())
        except ValueError:
            self.message.config(text="Enter a level from −500 to 500 m. Allow 0.5 m for raised land.")
            return
        self.terrain = None
        self.select("water")
        self.message.config(text="Water updated. Ctrl+Z to undo." if changed else "Water level unchanged.")

    def update_spring_count(self):
        self.imported_water = self.doc.root.find("flowingWater[@initial]") is not None
        prefix = "+" if self.imported_water else ""
        self.spring_tab.config(text=f"Springs ({prefix}{len(self.doc.springs())})")

    def spring_options(self):
        self.hint.config(text="Map springs are fixed. Click to add or edit extra springs." if self.imported_water
                         else "Click the map to add a spring or a blue dot to edit it. F5 previews the flow.")
        section = self.doc.root.find("flowingWater")
        settings = section.attrib if section is not None else {}
        self.spring_fields = {}
        for key, title, initial, low, high, step in (
                ("flow", "Flow (m³/s)", "20", .01, 100000, 1),
                ("radius", "Radius (m)", "3", 0, self.doc.size / 2, .5),
                ("speed", "All springs · speed (×)", settings.get("speed", "1"), .1, 60, .1),
                ("warmup", "All springs · warmup (s)", settings.get("warmup", "0"), 0, 3600, 10)):
            row = tk.Frame(self.options, bg=PAPER)
            row.pack(fill="x", pady=1)
            label(row, title).pack(side="left")
            var = self.spring_fields[key] = tk.StringVar(value=initial)
            box = ttk.Spinbox(row, textvariable=var, from_=low, to=high, increment=step, width=10, font=(FONT, 10))
            box.pack(side="right")
            box.bind("<Return>", lambda _: self.spring_apply.invoke())
        row = tk.Frame(self.options, bg=PAPER)
        row.pack(fill="x", pady=(5, 0))
        self.spring_apply = button(row, "Apply changes", self.set_spring, TOOLS["water"][1], "white", state="disabled")
        self.spring_apply.pack(side="left", fill="x", expand=True)
        self.spring_remove = button(row, "Remove", self.remove_spring, state="disabled")
        self.spring_remove.pack(side="right", padx=(6, 0))
        self.reset_spring_selection()

    def reset_spring_selection(self):
        self.spring_index = None
        self.spring_apply.config(text="Apply timing" if self.imported_water else "Apply changes",
                                 state="normal" if self.imported_water else "disabled")
        self.spring_remove.config(state="disabled")

    def draw_springs(self):
        editing = self.tool == "water" and self.spring_mode
        for index, spring in enumerate(self.doc.springs()):
            u, v = self.view.screen(float(spring.get("x")), float(spring.get("z")))
            radius = float(spring.get("radius", 0)) * self.view.scale
            if editing and radius > 7:
                self.canvas.create_oval(u-radius, v-radius, u+radius, v+radius, outline="#144c6b", dash=(4, 3))
            selected = editing and index == self.spring_index
            marker = self.canvas.create_oval(u-6, v-6, u+6, v+6, fill="#08739e",
                                             outline="#ffdc72" if selected else "white", width=3 if selected else 2)
            self.items[marker] = spring
            if editing:
                self.canvas.create_text(u, v-9, text=f"{spring.get('flow')} m³/s", anchor="s",
                                        fill="#0c3649", font=(FONT, 9, "bold"))

    def select_spring(self, spring):
        self.spring_index = self.doc.springs().index(spring)
        for key in ("flow", "radius"):
            self.spring_fields[key].set(spring.get(key, "0"))
        self.spring_apply.config(text="Apply changes", state="normal")
        self.spring_remove.config(state="normal")
        self.draw()
        self.message.config(text="Edit this spring and apply changes. Click elsewhere to add another.")

    def set_spring(self, point=None):
        index = self.spring_index if point is None else None
        try:
            fields = {k: var.get().strip().replace(",", ".") for k, var in self.spring_fields.items()}
            if self.doc.set_spring(point, index=index, **fields):
                if point is None and index is None:
                    self.draw()
                else:
                    self.update_spring_count()
                    self.select_spring(self.doc.springs()[index if index is not None else -1])
                self.message.config(text="Water updated. F5 restarts the preview.")
        except ValueError as exc:
            self.message.config(text=str(exc))

    def remove_spring(self):
        self.doc.remove(self.doc.springs()[self.spring_index], checkpoint=True)
        self.select("water")
        self.message.config(text="Spring removed. Ctrl+Z to undo.")

    def upgrade_options(self):
        row = tk.Frame(self.options, bg=PAPER)
        row.pack(fill="x", pady=(0, 8))
        for kind in LINE_TOOLS:
            active = kind == self.upgrade_kind
            button(row, TOOLS[kind][0], lambda k=kind: self.select_upgrade(k),
                   TOOLS["upgrade"][1] if active else "#e4ece8", "white" if active else INK,
                   width=5).pack(side="left", fill="x", expand=True, padx=1)
        choices = self.assets[self.upgrade_kind]
        label(self.options, "Replace with", 10, bold=True).pack(fill="x", pady=(0, 4))
        if not choices:
            label(self.options, "No installed choices found.", color="#a43c31").pack(fill="x")
            return
        self.upgrade_picker = ttk.Combobox(self.options, state="readonly", font=(FONT, 10), height=14,
                                           values=[a.label for a in choices])
        self.upgrade_picker.pack(fill="x", ipady=4)
        self.upgrade_picker.current(self.asset_index[self.upgrade_kind])
        self.upgrade_picker.bind("<<ComboboxSelected>>", self.choose_upgrade)
        self.upgrade_info = label(self.options, "", 10, QUIET, wraplength=265)
        self.upgrade_info.pack(fill="x", pady=6)
        self.choose_upgrade()

    def select_upgrade(self, kind):
        self.upgrade_kind = kind
        self.select("upgrade")

    def choose_upgrade(self, event=None):
        kind = self.upgrade_kind
        self.asset_index[kind] = self.upgrade_picker.current()
        asset = self.assets[kind][self.asset_index[kind]]
        details = {"road": "Click a road section or junction.", "footpath": "Click a footpath.",
                   "railway": "Click a raised guideway." if asset.height else "Click a ground track."}[kind]
        if asset.min_radius:
            details += f"  Min. radius {asset.min_radius:g} m."
        self.upgrade_info.config(text=details)
        self.refresh_cursor()

    def upgrade_target(self, event):
        # Pick by centreline within the selected mode. A crossing marker,
        # signal or the neighbouring track of a pair can cover the line.
        kind = self.upgrade_kind
        accepted = ("road", "junction") if kind == "road" else (kind,)
        u, v = event.x, event.y
        hits = self.canvas.find_overlapping(u-4, v-4, u+4, v+4)
        candidates = {self.items[i] for i in hits if i in self.items and self.items[i].tag in accepted}
        point = self.view.world(u, v)
        lines = self.line_maps[kind]

        def distance(element):
            if element.tag == "junction":
                return 0.
            return lines[element.get("id")].project(point, margin=0)[0]

        eligible = (e for e in candidates if e.tag == "junction" or e.get("id") in lines)
        return min(eligible, key=lambda e: (distance(e), e.get("id", "")), default=None)

    def show_upgrade(self, event):
        target = self.upgrade_target(event)
        self.canvas.configure(cursor="hand2" if target is not None else "crosshair")
        if target is None:
            self.position.config(text="")
            return
        kind = self.upgrade_kind
        current = target.get("definition", "")
        name = next((a.label for a in self.assets[kind] if a.value == current), Path(current).stem)
        self.position.config(text=f"{target.get('id')}    {name}")
        if target.tag == "junction":
            centre = float(target.get("x", 0)), float(target.get("z", 0))
            strokes = [(centre, p) for p in junction_arms(target)]
        else:
            line = self.line_maps[kind][target.get("id")]
            strokes = [arc_points(line.start, line.at(line.length/2)[:2], math.degrees(line.turn))]
        for points in strokes:
            pixels = [self.view.screen(*p) for p in points]
            self.canvas.create_line(pixels, fill=NAVY, width=6, tags="cursor")
            self.canvas.create_line(pixels, fill="#ffe18b", width=3, tags="cursor")

    def apply_upgrade(self, event):
        target = self.upgrade_target(event)
        kind = self.upgrade_kind
        if target is None or not self.assets[kind]:
            self.message.config(text="Click a road or junction." if kind == "road" else f"Click a {kind}.")
            return
        asset = self.assets[kind][self.asset_index[kind]]
        try:
            changed = self.doc.upgrade(target, kind, asset, self.widths)
        except ValueError as exc:
            self.position.config(text="")
            self.message.config(text=str(exc))
            return
        if changed:
            self.join_cache = None
            self.draw()
            self.hover(event)
            self.message.config(text="Section upgraded. Ctrl+Z to undo.")
        else:
            self.message.config(text="This section already uses that type.")

    def show_building(self):
        name = self.building.label.split(" [", 1)[0] if self.building else "No building selected"
        text = name[:52] + ("…" if len(name) > 52 else "")
        if self.building:
            text += "\n" + dimensions(building_geometry(self.game, self.building.value))
        self.building_label.config(text=text)

    def browse_building(self):
        path = filedialog.askopenfilename(parent=self.root, title="Choose a building render configuration",
                                          filetypes=[("Building configuration", "renderconfig.ini"), ("INI", "*.ini")])
        if path:
            try:
                self.building = building_asset(self.game, Path(path).resolve())
                self.show_building()
            except (OSError, ValueError) as error:
                messagebox.showerror("Could not load building", str(error), parent=self.root)

    def choose_building(self):
        buildings = [(asset, f"{asset.label} {asset.value}".casefold())
                     for asset in installed_buildings(self.game, cache=self.building_cache)]
        window = tk.Toplevel(self.root, bg=PAPER, padx=16, pady=12)
        window.title("Choose building")
        window.transient(self.root)
        label(window, "Search by building, source, save folder or Workshop ID", 11, bold=True).pack(fill="x")
        query = tk.StringVar()
        search = ttk.Entry(window, textvariable=query, font=(FONT, 11))
        search.pack(fill="x", pady=8, ipady=4)
        bar = tk.Frame(window, bg=PAPER)
        bar.pack(side="bottom", fill="x", pady=(10, 0))
        details = label(window, "", 9, QUIET, wraplength=630)
        details.pack(side="bottom", fill="x", pady=(6, 0))
        content = tk.Frame(window, bg=PAPER)
        content.pack(fill="both", expand=True)
        preview_panel = tk.Frame(content, bg="white", width=340, height=250,
                                  highlightthickness=1, highlightbackground="#d8e1dc")
        preview_panel.pack(side="right", fill="y", padx=(12, 0))
        preview_panel.pack_propagate(False)
        preview_image = tk.Label(preview_panel, bg="white", fg=QUIET, wraplength=280, font=(FONT, 10))
        size_label = tk.Label(preview_panel, bg="white", fg=INK, font=(FONT, 10, "bold"))
        size_label.pack(side="bottom", pady=(0, 10))
        preview_image.pack(fill="both", expand=True, padx=8, pady=8)
        scroll = ttk.Scrollbar(content)
        scroll.pack(side="right", fill="y")
        listing = tk.Listbox(content, width=52, height=15, bg="white", fg=INK, font=(FONT, 10),
                             selectbackground="#366f67", exportselection=False, yscrollcommand=scroll.set)
        listing.pack(side="left", fill="both", expand=True)
        scroll.config(command=listing.yview)
        matches = []
        preview_photo = None

        def selected():
            return matches[listing.curselection()[0]] if listing.curselection() else None

        def accept(event=None):
            if selected():
                self.building = selected()
                self.show_building()
                window.destroy()

        def show_path(event=None):
            nonlocal preview_photo
            asset = selected()
            details.config(text=asset.value if asset else "No matches. Try another name or browse for a file.")
            image = load_building_preview(self.game, asset) if asset else None
            size_label.config(text=dimensions(building_geometry(self.game, asset.value)) if asset else "")
            if image is None:
                preview_photo = None
                preview_image.config(image="", text="Preview unavailable")
            else:
                preview_photo = ImageTk.PhotoImage(image)
                preview_image.config(image=preview_photo, text="")

        def update(*_):
            words = query.get().casefold().split()
            matches[:] = [asset for asset, text in buildings if all(w in text for w in words)]
            listing.delete(0, "end")
            if matches:
                listing.insert("end", *(a.label for a in matches))
                index = matches.index(self.building) if self.building in matches else 0
                listing.selection_set(index)
                listing.activate(index)
                listing.see(index)
            confirm.config(state="normal" if matches else "disabled")
            show_path()

        button(bar, "Cancel", window.destroy).pack(side="left")
        confirm = button(bar, "Select building", accept, MINT)
        confirm.pack(side="right")
        listing.bind("<<ListboxSelect>>", show_path)
        listing.bind("<Double-Button-1>", accept)
        window.bind("<Return>", accept)
        window.bind("<Escape>", lambda _: window.destroy())
        query.trace_add("write", update)
        update()
        window.grab_set()
        search.focus_set()

    def build_beam_panel(self):
        self.beam_panel = tk.Frame(self.options, bg=PAPER)
        self.beam_title = label(self.beam_panel, "", 10, bold=True)
        self.beam_title.pack(fill="x", pady=(5, 3))
        row = tk.Frame(self.beam_panel, bg=PAPER)
        row.pack(fill="x")
        for caption, var in (("Start", self.beam_start), ("End", self.beam_end)):
            label(row, caption, 10).pack(side="left", padx=(0, 5))
            box = ttk.Spinbox(row, textvariable=var, width=7, increment=.25,
                              font=(FONT, 10), command=self.refresh_cursor)
            box.pack(side="left", padx=(0, 10))
            box.bind("<KeyRelease>", self.refresh_cursor)
            if var is self.beam_start:
                self.start_box = box
            else:
                self.end_box = box

    def lock_beam_start(self, level, point, continuing=False):
        # A placement following a saved endpoint or station starts at its exact
        # world elevation, even on uneven terrain. The fields show metres.
        height = f"{level - self.doc.height_at(*point):.6g}"
        if continuing or self.beam_end.get() == self.beam_start.get():
            self.beam_end.set(height)
        self.beam_start.set(height)
        self.start_box.config(state="disabled")
        self.rail_level = level

    def show_snapped_end(self, height=None):
        if self.beam_panel is None or not self.beam_panel.winfo_exists():
            return
        if height is not None:
            self.snapped_end.set(f"{height:.6g}")
            self.end_box.config(textvariable=self.snapped_end, state="disabled")
        elif self.end_box.instate(["disabled"]):
            self.end_box.config(textvariable=self.beam_end, state="normal")

    def leave_canvas(self, event):
        self.canvas.delete("cursor")
        self.show_snapped_end()
        self.last_pointer = None

    def choose_asset(self, index):
        self.asset_index[self.tool] = index
        if self.tool == "tree":
            self.tree_mix = ()
            return
        if self.tool not in LINE_TOOLS:
            return
        asset = self.assets[self.tool][index]
        self.separation.set(f"{asset.parallel_spacing or asset.width + .5:g}")
        self.spacing_box.configure(from_=max(.1, asset.width), to=self.doc.size)
        title = LINE_NAMES[self.tool] + " type"
        self.line_info.config(text=title + (f"   ·   Min. radius {asset.min_radius:g} m" if asset.min_radius else ""))
        if self.tool == "railway":
            if asset.height:
                self.beam_title.config(text=f"Beam height (m)   ·   Max. grade {asset.max_grade:g}%")
                for box in (self.start_box, self.end_box):
                    box.config(from_=asset.min_height, to=asset.max_height, state="normal")
                self.beam_start.set(f"{asset.height:g}")
                self.beam_end.set(self.beam_start.get())
                self.beam_panel.pack(fill="x")
            else:
                self.beam_panel.pack_forget()
        self.toggle_pair()

    def toggle_snap(self):
        if self.station_start:
            self.cancel()
        else:
            self.draw()
            self.refresh_cursor()

    def toggle_pair(self):
        if self.start_yaw is not None or self.rail_level is not None:
            self.cancel()
        self.spacing_box.config(state="normal" if self.parallel.get() else "disabled")
        if self.tool == "railway":
            self.draw()
        self.refresh_cursor()

    def straight(self):
        self.turn.set(0)
        self.refresh_cursor()

    def refresh_cursor(self, *_):
        if self.last_pointer:
            self.hover(self.last_pointer)

    def line_plan(self, point):
        asset = self.assets[self.tool][self.asset_index[self.tool]]
        distance = 0.
        if self.parallel.get():
            try:
                distance = float(self.separation.get().replace(",", "."))
            except ValueError:
                distance = 0.
            if not 0 < distance <= self.doc.size:
                raise ValueError("Choose a positive spacing within the map.")
        if target := self.socket_at(point):
            return station_approach(self.anchor, target, asset, self.station_start, self.start_yaw, distance)
        return plan_line(self.anchor, point, self.turn.get(), asset.width, asset.min_radius,
                         distance, self.start_yaw)

    def plan_run(self, point):
        """Check the same station alignment and height for the cursor and click."""
        asset = self.assets[self.tool][self.asset_index[self.tool]]
        plan = self.line_plan(point)
        start = end = 0.
        if asset.height:
            try:
                start, end = (float(field.get().replace(",", ".")) for field in (self.beam_start, self.beam_end))
            except ValueError:
                raise ValueError("Enter beam heights in metres.") from None
            if not math.isfinite(start) or not math.isfinite(end):
                raise ValueError("Enter beam heights in metres.")
        return plan, connection_profile(self.doc, asset, plan, self.station_start, self.socket_at(point),
                                        self.rail_level, self.beam_level_at(plan.end), start, end)

    def beam_level_at(self, point):
        if self.tool == "railway" and self.snap.get() and not self.parallel.get():
            return self.beam_levels.get(tuple(round(value, 5) for value in point))

    def wheel(self, event):
        steps = round(event.delta / 120) or (1 if event.delta > 0 else -1)
        if event.state & 4:
            self.zoom(1.2 ** steps, event)
        elif self.tool == "level":
            if self.stroke is None:
                self.radius.set(max(self.radius_min, min(self.radius_max, self.radius.get() + steps * 2)))
        elif self.erasing_trees or (self.tool == "tree" and self.tree_mode == "Brush"):
            if self.stroke is None:
                self.tree_radius.set(max(5, min(150, self.tree_radius.get() + steps * 2)))
        elif self.anchor is not None and self.tool in LINE_TOOLS:
            bend = self.turn.get()
            try:
                effective = self.line_plan(self.cursor_point(event)).bend
                if (bend - effective) * steps < 0:
                    bend = math.copysign(math.ceil(abs(effective) / 5) * 5, effective)
            except ValueError:
                pass
            self.turn.set(max(-180, min(180, bend + steps * 5)))
        elif self.tool == "building" and self.building:
            self.rotation.set((self.rotation.get() + steps * 15) % 360)
        elif self.tool == "light":
            self.light_tool.rotate(steps)
        elif self.tool == "plaza":
            self.plaza_tool.wheel(steps, event)
        else:
            self.zoom(1.2 ** steps, event)
        self.hover(event)
        return "break"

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
        for lines in self.line_maps.values():
            lines.clear()
        self.junction_buttons.clear()
        self.sockets.clear()
        self.beam_levels.clear()
        self.plaza_tool.draw()
        for element in self.doc.root.findall("buildings/building"):
            self.draw_building(float(element.get("x", 0)), float(element.get("z", 0)),
                               float(element.get("yaw", 0)), element)
        counts = dict.fromkeys(LINE_TOOLS, 0)
        for element, points in paths(self.doc):
            kind = element.tag
            counts[kind] += 1
            self.ends.extend([(kind, points[0]), (kind, points[-1])])
            coords = [view.screen(*p) for p in points]
            if element.get("id"):
                self.line_maps[kind][element.get("id")] = Track.from_path(element, points)
            if kind == "road":
                width = max(3, self.widths.get(element.get("definition"), 9.2) * view.scale)
                styles = [(width + 2, "#c8c6ae", None), (width, "#49565a", None), (1.5, "#f5eac5", (7, 5))]
            elif kind == "footpath":
                width = max(2, (self.widths.get(element.get("definition")) or 3) * view.scale)
                styles = [(width+2, "#856947", None), (width, "#f0d7a4", None)]
            else:
                width = (self.widths.get(element.get("definition")) or 3) * view.scale
                styles = ([(width + 1, "#634c3b", None), (width, "#c6b59d", None),
                           (width * .65, "#453b39", None), (width * .34, "#ccb396", (3, 3))]
                          if width >= 4 else [(max(1, width), "#453b39", None)])
            for w, color, dash in styles:
                item = c.create_line(coords, width=w, fill=color, dash=dash, joinstyle="round")
                self.items[item] = element
        if self.tool == "railway" and self.snap.get() and self.assets["railway"]:
            asset = self.assets["railway"][self.asset_index["railway"]]
            if asset.height:
                self.beam_levels = beam_ends(self.doc, asset, self.tracks)
        if self.tree_map is None or not self.tree_map.matches(self.doc):
            self.tree_map = TreeMap(self.doc)
        self.tree_layer = c.create_image(0, 0, anchor="nw")
        self.refresh_tree_layer()
        self.draw_context()
        self.light_tool.draw()
        self.draw_springs()
        if opening := opening_view(self.doc):
            draw_camera(c, view, *opening[:2], selected=self.tool == "camera")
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
        buildings = len(self.doc.root.findall("./buildings/building"))
        signals = len(self.doc.root.findall("./infrastructure/signal"))
        crossings = len(self.crossing_markers)
        junctions = len(self.doc.root.findall("./infrastructure/junction"))
        self.summary.config(text=f"Trees {self.doc.tree_count()}   Roads {counts['road']}   Rails {counts['railway']}   Paths {counts['footpath']}   T/X {junctions}\n"
                                 f"Buildings {buildings}   Signals {signals}   Crossings {crossings}\n"
                                 f"Lights {len(self.doc.lights())}   Plazas {len(self.doc.plazas())}")
        self.zoom_label.config(text=f"{view.zoom:.0%}")
        title = self.doc.path.name if self.doc.path else "Untitled scene"
        self.root.title(f"{'*' if self.doc.dirty else ''}{title} — WorldOverhaul Scene Editor")
        self.filename.config(text=title[:30] + ("  •" if self.doc.dirty else ""))
        self.undo_btn.config(state="normal" if self.doc.undo_available else "disabled")
        self.redo_btn.config(state="normal" if self.doc.redo_available else "disabled")

    def refresh_tree_layer(self):
        if self.tree_map.elements:
            self.tree_photo = ImageTk.PhotoImage(self.tree_map.image(self.view))
            self.canvas.itemconfigure(self.tree_layer, image=self.tree_photo)
        else:
            self.tree_photo = None

    def draw_tree(self, tree, x, z):
        u, v = self.view.screen(x, z)
        r = TreeMap.radius(self.view)
        if not (-r < u < self.view.width + r and -r < v < self.view.height + r):
            return
        layers = [(0, 0, r, "#23583c")]
        if r >= 3:
            layers.insert(0, (1.4, 2, r, "#648055"))
            layers.append((-.15*r, -.18*r, r*.65, "#41834e"))
        for du, dv, size, color in layers:
            item = self.canvas.create_oval(u+du-size, v+dv-size, u+du+size, v+dv+size, fill=color, outline="")
            self.items[item] = tree

    def draw_context(self):
        # Groves and grass are read-only context.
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
        self.draw_junctions()
        c.tag_raise("roof")
        if self.sockets:
            rail_ends = [end for kind, end in self.ends if kind == "railway"]
            for target in self.sockets:
                connected = all(any(math.dist((p.x, p.z), end) < .02 for end in rail_ends) for p in target.ports)
                draw_socket(c, view, target, connected)
        self.crossing_markers = {}
        for pairs, point in crossing_groups(self.doc, self.roads, self.tracks, self.widths):
            u, v = view.screen(*point)
            self.crossing_markers[pairs[0]] = pairs
            self.marker([c.create_oval(u-7, v-7, u+7, v+7, fill="#ffd377", outline=NAVY),
                         c.create_line(u-4, v-4, u+4, v+4, fill=NAVY, width=2),
                         c.create_line(u-4, v+4, u+4, v-4, fill=NAVY, width=2)], pairs[0])
        for element in self.doc.root.findall("infrastructure/signal"):
            track = self.tracks.get(element.get("railway"))
            if track:
                self.draw_signal(track, float(element.get("station", 0)), element.get("aspect", "red"),
                                 element.get("reverse") in ("true", "1"), element)

    def draw_junctions(self):
        c, view = self.canvas, self.view
        junctions = self.doc.root.findall("infrastructure/junction")
        for element in junctions:
            width = self.widths.get(element.get("definition")) or 9.2
            self.marker(draw_junction(c, view, element, width), element)
            self.ends.extend(("road", end) for end in junction_arms(element))
            u, v = view.screen(float(element.get("x", 0)), float(element.get("z", 0)))
            self.junction_buttons.append((u, v, element, None))

        # Reopening an older drawing must never silently rebuild its roads.
        # Offer each unconverted contact as a one-click editable suggestion.
        network = (tuple(self.roads.items()), tuple(junctions))
        if self.join_cache != network:
            self.suggestions = list(find_joins(self.doc, self.widths))
            self.join_cache = network
        for plan in self.suggestions:
            u, v = view.screen(*plan.centre)
            c.create_oval(u-15, v-15, u+15, v+15, fill="#ffdb8d", outline=NAVY, width=2, dash=(4, 2))
            c.create_text(u, v, text=plan.kind+"+", fill=NAVY, font=(FONT, 10, "bold"))
            self.junction_buttons.append((u, v, plan.preview(), plan))

    def junction_at(self, event):
        if self.anchor is not None or self.stroke is not None or self.tool in ("erase", "water", "tree", "level", "camera", "footpath", "light", "plaza"):
            return None
        for u, v, element, pending in reversed(self.junction_buttons):
            if math.hypot(u-event.x, v-event.y) <= 15:
                return element, pending
        return None

    def marker(self, items, element):
        for item in items:
            if element is None:
                self.canvas.addtag_withtag("cursor", item)
            else:
                self.items[item] = element

    def draw_building(self, x, z, yaw, element=None):
        config = self.building.value if element is None else self.doc.building_config(element)
        model = building_geometry(self.game, config)
        self.marker(draw_footprint(self.canvas, self.view, model, config, x, z, yaw,
                                   element is None, compact=self.tool == "railway"), element)
        if element is None:
            self.position.config(text=dimensions(model))
        elif self.tool == "railway" and self.snap.get() and self.assets["railway"]:
            asset = self.assets["railway"][self.asset_index["railway"]]
            ports = station_ports(self.game, config, x, z, yaw)
            base = self.doc.height_at(x, z) + float(element.get("y", 0))
            self.sockets.extend(station_targets(ports, element.get("id"), base, asset, self.parallel.get()))

    def socket_at(self, point):
        if self.tool == "railway" and self.snap.get():
            return next((s for s in self.sockets if s.point == point and s.point != self.anchor), None)

    def draw_signal(self, track, station, aspect, reverse, element=None):
        c = self.canvas
        x, z, yaw = track.at(station)
        u, v = self.view.screen(x, z)
        sign = -1 if reverse else 1
        dx, dy = sign * math.sin(yaw), -sign * math.cos(yaw)
        a, b = u - dy*13, v + dx*13
        edge = "#ffe18b" if element is None else PAPER
        color = "#ef4949" if aspect == "red" else "#3adb89"
        self.marker([c.create_line(u, v, a, b, fill=NAVY, width=2),
                     c.create_line(a, b, a+19*dx, b+19*dy, fill=NAVY, width=3, arrow="last"),
                     c.create_oval(a-7, b-7, a+7, b+7, fill=NAVY, outline=edge, width=2),
                     c.create_oval(a-4, b-4, a+4, b+4, fill=color, outline="")], element)

    def nearest_track(self, point):
        if not self.tracks:
            return None
        distance, station, key = min((*track.project(point), key) for key, track in self.tracks.items())
        if distance <= max(1.5, 12 / self.view.scale):
            return key, station
        return None

    def cursor_point(self, event):
        x, z = self.view.world(event.x, event.y)
        if self.tool == "railway" and self.snap.get():
            nearest = min(self.sockets, key=lambda s: math.dist(s.point, (x, z)), default=None)
            if nearest and math.dist(nearest.point, (x, z)) * self.view.scale <= 10:
                # Don't jump to an adjacent platform while still over the starting socket.
                return (x, z) if nearest.point == self.anchor else nearest.point
        if (self.tool in LINE_TOOLS or self.tool == "tree" and self.tree_mode == "Line") and self.start_yaw is None:
            if self.tool != "tree" and self.snap.get():
                nearest = min(((math.dist(point, (x, z)), point) for kind, point in self.ends
                               if kind == self.tool and point != self.anchor), default=None)
                if nearest and nearest[0] * self.view.scale < 11:
                    return nearest[1]
            if self.anchor and event.state & 1:
                a, b = self.anchor
                angle = round(math.atan2(x - a, z - b) / (math.pi / 4)) * math.pi / 4
                length = math.hypot(x - a, z - b)
                x, z = a + length * math.sin(angle), b + length * math.cos(angle)
        return x, z

    def inside(self, point):
        return max(map(abs, point)) <= self.doc.size / 2 + 1e-6

    def hover(self, event):
        self.last_pointer = event
        c, view = self.canvas, self.view
        c.delete("cursor")
        self.show_snapped_end()
        if self.tool == "upgrade":
            self.show_upgrade(event)
            return
        junction = self.junction_at(event)
        c.configure(cursor="hand2" if junction else "crosshair")
        if junction:
            self.position.config(text="Create junction" if junction[1] else "Edit traffic lights")
            return
        point = x, z = self.cursor_point(event)
        if not self.inside(point):
            self.position.config(text="")
            return
        u, v = view.screen(x, z)
        y = self.doc.height_at(x, z)
        self.position.config(text=f"X {x:.1f}    Z {z:.1f}    Height {y:+.1f} m")
        if self.tool == "light":
            self.light_tool.hover(event, point)
            return
        if self.tool == "plaza":
            self.plaza_tool.hover(event, point)
            return
        target = self.socket_at(point)
        if self.anchor and self.beam_levels and self.beam_level_at(point) is not None:
            self.show_snapped_end(self.beam_level_at(point) - y)
        if target:
            draw_socket(c, view, target, False, active=True)
            c.configure(cursor="hand2")
            if self.anchor and self.assets["railway"][self.asset_index["railway"]].height:
                self.show_snapped_end(target.level - y)
            if self.anchor is None:
                detail = f"Pair · {target.spacing:g} m apart" if target.spacing else f"Track {target.ports[0].number}"
                if self.assets["railway"][self.asset_index["railway"]].height:
                    detail += f"    Beam {target.level - y:.2f} m"
                self.position.config(text=f"{target.building}    {detail}")
                return
        if self.tool == "water":
            if self.spring_mode:
                target = self.hit(event)
                if target is not None and target.tag == "spring":
                    c.configure(cursor="hand2")
                else:
                    try:
                        radius = float(self.spring_fields["radius"].get().replace(",", "."))
                    except ValueError:
                        return
                    if 0 <= radius <= self.doc.size / 2:
                        r = max(6, radius * view.scale)
                        color = "#146b91" if max(abs(x), abs(z)) + radius <= self.doc.size/2 else "#ac4942"
                        c.create_oval(u-r, v-r, u+r, v+r, outline=color, width=2, tags="cursor")
            return
        r = 6
        if self.tool == "camera" and self.anchor:
            draw_camera(c, view, self.anchor, point, selected=True, preview=True)
            self.position.config(text=f"Look here   ·   Distance {math.dist(self.anchor, point):.1f} m")
            return
        if self.erasing_trees:
            r = self.tree_radius.get() * view.scale
            self.position.config(text=f"Tree eraser    Radius {self.tree_radius.get()} m")
        elif self.tool == "tree" and self.tree_mode == "Brush":
            radius = self.tree_radius.get()
            r = radius * view.scale
            count = max(1, round(math.pi * radius**2 * self.tree_density.get() / 10000))
            self.position.config(text=f"Radius {radius} m    ≈ {count} trees on clear land")
        elif self.tool == "tree" and self.anchor:
            points, _ = self.tree_row(point)
            c.create_line(*view.screen(*self.anchor), u, v, fill=NAVY, width=3, tags="cursor")
            c.create_line(*view.screen(*self.anchor), u, v, fill="#ffe18b", width=1, tags="cursor")
            for spot in points:
                a, b = view.screen(*spot)
                c.create_oval(a-3, b-3, a+3, b+3, fill="#f3ffb3", outline=NAVY, tags="cursor")
            self.position.config(text=f"{math.dist(self.anchor, point):.1f} m    {len(points)} trees")
        elif self.tool in TERRAIN_TOOLS:
            r = self.radius.get() * view.scale
            if self.tool == "level":
                target = f"Centre {y:+.2f} m" if self.level_height is None else f"Locked {self.level_height:+.2f} m"
                self.position.config(text=f"{target}    Radius {self.radius.get():g} m")
                c.create_oval(u-3, v-3, u+3, v+3, fill="#fff7d1", outline=INK, tags="cursor")
        elif self.tool == "building" and self.building:
            self.draw_building(x, z, self.rotation.get())
            return
        elif self.tool == "signal":
            found = self.nearest_track(point)
            if found:
                key, station = found
                self.draw_signal(self.tracks[key], station, self.aspect.get(), self.reverse.get())
                self.position.config(text=f"{key}    Station {station:+.1f} m")
                return
        elif self.tool == "railway" and not self.anchor:
            if found := self.nearest_track(point):
                self.position.config(text=f"{found[0]}    X {x:.1f}    Z {z:.1f}    Height {y:+.1f} m")
        elif self.anchor:
            try:
                plan, profile = self.plan_run(point)
            except ValueError as exc:
                self.position.config(text=str(exc))
                return
            lines = [[view.screen(*p) for p in arc_points(a, b, plan.bend)] for a, b in plan.segments]
            for coords in lines:
                c.create_line(coords, fill=NAVY, width=4, tags="cursor")
            for coords in lines:
                c.create_line(coords, fill="#ffe18b", width=1.5, dash=(8, 4), tags="cursor")
            u, v = view.screen(*plan.end)
            info = f"{plan.length:.1f} m    {plan.bend:+.1f}°"
            if plan.bend:
                radius = "Inner R" if len(lines) == 2 else "R"
                info += f"    {radius} {plan.inner_radius:.1f} m"
                if not target and not math.isclose(plan.bend, self.turn.get()):
                    info += "  (limit)"
            if target:
                info += "    Join station"
            if profile:
                start, end = profile.heights[0]
                info += f"    {start:.2f} → {end:.2f} m   {profile.grade:+.2f}%"
            self.position.config(text=info)
        c.create_oval(u-r, v-r, u+r, v+r, outline=INK, width=3, tags="cursor")
        c.create_oval(u-r, v-r, u+r, v+r, outline="#ff8275" if self.erasing_trees else "#fff7d1",
                      width=1, tags="cursor")

    def cancel(self, event=None):
        if self.spring_index is not None:
            self.reset_spring_selection()
        self.light_tool.cancel()
        self.plaza_tool.cancel()
        if self.erase_count:
            self.tree_map.erased.fill(False)
            self.erase_count = 0
        self.anchor = self.stroke = None
        self.level_height = None
        self.level_changed = False
        self.tree_brush = self.row_ground = None
        self.row_offset = 0.
        self.start_yaw = self.last_pointer = None
        self.station_start = self.rail_level = None
        self.show_snapped_end()
        if self.beam_panel is not None and self.beam_panel.winfo_exists():
            self.start_box.config(state="normal")
        if hasattr(self, "spacing_box") and self.spacing_box.winfo_exists():
            self.spacing_box.config(state="normal" if self.parallel.get() else "disabled")
        self.canvas.delete("cursor")
        self.position.config(text="")
        self.message.config(text="Wheel to zoom   ·   Middle-drag to pan   ·   Esc to finish")
        self.draw()

    def tree_row(self, point):
        points, offset = row_points(self.anchor, point, self.spacing.get(), self.row_offset)
        ground = self.row_ground
        return [p for p in points if ground.clear(p) and not ground.crowded(p)], offset

    def plant_row(self, point):
        if self.anchor is None:
            self.row_ground = PlantingGround(self.doc, self.widths)
            self.anchor = point
            self.message.config(text="Click the end of the row. Shift snaps to 45°.")
            self.draw()
            return
        points, offset = self.tree_row(point)
        if not points:
            self.message.config(text="No open planting spots here. Try a longer row or move to clear land.")
            return
        species = self.tree_species()
        self.doc.add_trees((*p, random.choice(species)) for p in points)
        for spot in points:
            self.row_ground.occupy(spot)
        self.anchor, self.row_offset = point, offset
        self.draw()
        self.message.config(text=f"Planted {len(points)} trees. Click to extend or Esc to finish.")

    def paint_trees(self, point):
        brush = self.tree_brush
        remaining = TREE_LIMIT - self.doc.tree_count()
        first = not brush.planted
        placements = brush.paint(point, remaining)
        if placements:
            added = self.doc.add_trees(placements, checkpoint=first)
            if first:
                self.draw()
            else:
                # Only paint new dots during a stroke. Refresh the full count on release.
                for tree, (x, z, _) in zip(added, placements):
                    self.draw_tree(tree, x, z)
        if len(placements) >= remaining:
            self.message.config(text=f"Tree limit reached ({TREE_LIMIT:,}). Erase trees or undo the stroke.")
        elif brush.planted:
            self.message.config(text=f"Planted {brush.planted} trees. Ctrl+Z undoes the stroke.")
        else:
            self.message.config(text="No open planting spots. Try clear land or a larger brush.")

    def erase_trees(self, point):
        count = self.tree_map.sweep(self.stroke or point, point, self.tree_radius.get())
        self.stroke = point
        if count != self.erase_count:
            self.erase_count = count
            self.refresh_tree_layer()
        self.message.config(text=f"Clearing {count:,} trees. Release to apply or Esc to cancel.")

    def level_to_centre(self, point):
        if self.stroke is None:
            self.level_height = self.doc.height_at(*point)
            self.level_changed = False
        if self.doc.level(self.stroke or point, point, self.radius.get(), self.level_height,
                          checkpoint=not self.level_changed):
            self.level_changed = True
            self.terrain = None
            self.draw()
        self.stroke = point

    def press(self, event):
        self.canvas.focus_set()
        if self.tool == "upgrade":
            self.apply_upgrade(event)
            return
        junction = self.junction_at(event)
        if junction:
            self.last_pointer = None
            open_junction_dialog(self, *junction)
            return
        point = self.cursor_point(event)
        if not self.inside(point):
            return
        tool = self.tool
        if tool == "water":
            if self.spring_mode:
                target = self.hit(event)
                if target is not None and target.tag == "spring":
                    self.select_spring(target)
                else:
                    self.set_spring(point)
            return
        if tool == "light":
            self.light_tool.press(event, point)
            return
        if tool == "plaza":
            self.plaza_tool.press(event, point)
            return
        if tool == "camera":
            if self.anchor is None:
                self.anchor = point
                self.message.config(text="Click the point to look at. Esc cancels.")
                self.draw()
            else:
                self.camera_tool.place(self.anchor, point)
            return
        if tool in self.assets and not self.assets[tool]:
            self.message.config(text="No matching assets in this installation.")
            return
        if tool in LINE_TOOLS and self.anchor is None:
            self.station_start = self.socket_at(point)
            self.anchor = point
            if tool == "railway" and self.assets[tool][self.asset_index[tool]].height:
                level = self.station_start.level if self.station_start else self.beam_level_at(point)
                if level is not None:
                    self.lock_beam_start(level, point)
            if self.station_start:
                self.start_yaw = self.station_start.heading
                if self.station_start.spacing:
                    self.separation.set(f"{self.station_start.spacing:.8g}")
                    self.spacing_box.config(state="disabled")
                self.message.config(text="Station aligned   ·   Move for length   ·   Wheel to steer")
            else:
                self.message.config(text="Wheel to bend   ·   Ctrl + wheel to zoom   ·   Esc to finish")
            self.draw()
            return
        if self.erasing_trees:
            self.erase_trees(point)
            self.hover(event)
            return
        target = self.hit(event) if tool == "erase" else None
        if tool == "erase" and target is None:
            return
        try:
            if tool == "level":
                self.level_to_centre(point)
                self.hover(event)
                return
            if tool == "tree" and self.tree_mode == "Line":
                self.plant_row(point)
                return
            if tool == "tree" and self.tree_mode == "Brush":
                self.tree_brush = TreeBrush(self.doc, self.widths, self.tree_radius.get(),
                                            self.tree_density.get(), self.tree_species())
                self.stroke = point
                self.paint_trees(point)
                self.hover(event)
                return
            if tool in LINE_TOOLS:
                asset = self.assets[tool][self.asset_index[tool]]
                plan, profile = self.plan_run(point)
                arrival = self.socket_at(point)
                added = self.doc.add_run(tool, asset.value, plan.segments, plan.bend, asset.height,
                                         widths=self.widths, heights=profile.heights if profile else None)
                if profile and arrival and self.station_start and arrival.building == self.station_start.building:
                    for span in added:
                        span.set("pillars", "none")
                self.station_start = None
                if profile:
                    self.show_snapped_end()
                    self.lock_beam_start(profile.end_level, plan.end, continuing=True)
                if arrival:
                    self.cancel()
                    self.message.config(text="Connected to station. Click another socket to continue.")
                    return
                if any(e.tag == "junction" for e in added):
                    self.cancel()
                    self.message.config(text="Joined roads. Click T or X to edit traffic lights.")
                    return
                self.anchor = plan.end
                if self.parallel.get():
                    self.start_yaw = plan.end_yaw
                    self.spacing_box.config(state="disabled")
                    self.message.config(text="Move to set length   ·   Wheel to steer   ·   Esc to finish")
                else:
                    self.start_yaw = None
                    self.message.config(text="Click to extend   ·   Wheel to bend   ·   Esc to finish")
            elif tool == "building":
                if self.building is None:
                    raise ValueError("Choose a building first.")
                self.doc.add_building(self.building.value, *point, self.rotation.get(), checkpoint=True)
                self.message.config(text="Building placed. Scroll to rotate the next one.")
            elif tool == "signal":
                found = self.nearest_track(point)
                if not found:
                    raise ValueError("Click close to a railway to attach a signal.")
                self.doc.add_signal(*found, self.aspect.get(), self.reverse.get(), checkpoint=True)
                self.message.config(text=f"Signal placed on {found[0]}.")
            elif tool == "erase":
                self.doc.remove_many(self.crossing_markers.get(target, (target,)), checkpoint=True)
                self.message.config(text="Removed. Ctrl + Z to undo.")
            else:
                self.doc.checkpoint()
                self.stamp(point, event.state & 1)
                self.stroke = point
            self.draw()
            if tool not in LINE_TOOLS and tool not in ("building", "signal"):
                self.hover(event)
            else:
                self.last_pointer = None
        except ValueError as exc:
            self.message.config(text=str(exc))

    def hit(self, event):
        u, v = event.x, event.y
        for r in (0, 4):
            hits = self.canvas.find_overlapping(u-r, v-r, u+r, v+r)
            targets = []
            for item in reversed(hits):
                if item == self.tree_layer:
                    tree = self.tree_map.nearest(self.view, u, v, r)
                    if tree is not None:
                        targets.append(tree)
                elif item in self.items:
                    targets.append(self.items[item])
            if targets:
                if targets[0].tag in LINE_TOOLS:
                    lines = self.line_maps[targets[0].tag]
                    same = [e for e in targets if e.tag == targets[0].tag and e.get("id") in lines]
                    if same:
                        return min(same, key=lambda e: lines[e.get("id")].project(self.view.world(u, v))[0])
                return targets[0]
        return None

    def stamp(self, point, reverse):
        if self.tool == "tree":
            self.doc.add_tree(*point, random.choice(self.tree_species()))
        elif self.tool in ("raise", "lower"):
            sign = 1 if self.tool == "raise" else -1
            self.doc.brush(*point, self.radius.get(), self.strength.get() * sign * (-1 if reverse else 1))
            self.terrain = None

    def drag(self, event):
        if self.tool == "plaza":
            self.plaza_tool.drag(event)
            return
        if self.stroke is None:
            self.hover(event)
            return
        point = self.cursor_point(event)
        if not self.inside(point):
            return
        step = self.spacing.get() if self.tool == "tree" else self.radius.get() * .28
        try:
            if self.tool == "level":
                self.level_to_centre(point)
                self.hover(event)
                return
            if self.erasing_trees:
                self.erase_trees(point)
                self.hover(event)
                return
            if self.tree_brush:
                self.paint_trees(point)
                self.hover(event)
                return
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
        if self.tool == "plaza":
            self.plaza_tool.release(event)
            return
        if self.tool == "light" and self.light_tool.pressed is not None:
            self.light_tool.release(event)
            return
        if self.tool == "level" and self.stroke is not None:
            if event is not None and self.inside(point := self.cursor_point(event)) and point != self.stroke:
                self.level_to_centre(point)
            if self.level_changed:
                self.message.config(text=f"Levelled to {self.level_height:+.2f} m. Ctrl+Z undoes the stroke.")
            else:
                self.message.config(text="The ground is already level here.")
            self.level_height = None
            self.level_changed = False
            if event is not None:
                self.hover(event)
        if self.erasing_trees and self.stroke is not None:
            if event is not None and self.inside(point := self.cursor_point(event)) and point != self.stroke:
                self.erase_trees(point)
            count = self.erase_count
            self.erase_count = 0
            if count:
                try:
                    self.doc.remove_many(self.tree_map.targets(), checkpoint=True)
                    self.message.config(text=f"Cleared {count:,} trees. Ctrl+Z restores them.")
                except ValueError as exc:
                    self.tree_map.erased.fill(False)
                    self.message.config(text=str(exc))
                self.draw()
            else:
                self.message.config(text="No planted trees under the brush.")
        self.stroke = None
        if self.tree_brush:
            self.tree_brush = None
            self.draw()
            if event is not None:
                self.hover(event)

    def history(self, redo=False):
        changed = self.doc.redo() if redo else self.doc.undo()
        if changed:
            self.terrain = None
            self.join_cache = None
            if self.tool in ("water", "camera", "light", "plaza"):
                self.select(self.tool)
            else:
                self.cancel()

    def confirm_changes(self):
        if not self.doc.dirty:
            return True
        answer = messagebox.askyesnocancel("Unsaved scene", "Save changes to this scene first?", parent=self.root)
        return self.save() if answer else answer is False

    def replace(self, doc, *, preserve_view=False):
        self.doc = doc
        self.update_refresh_button()
        self.terrain = self.tree_map = None
        self.join_cache = None
        self.anchor = self.stroke = self.pan_origin = None
        self.erase_count = 0
        if preserve_view:
            self.view.size = doc.size
            self.view.pan(0, 0)  # Clamp the centre if the world shrank.
        else:
            self.view = View(doc.size, self.canvas.winfo_width(), self.canvas.winfo_height())
        self.select(self.tool)

    def new(self):
        size = simpledialog.askinteger("New scene", "World width in metres (64–4000)", initialvalue=300,
                                       minvalue=64, maxvalue=4000, parent=self.root)
        if size and self.confirm_changes():
            self.replace(SceneDocument(self.game, size))

    def example(self):
        self.open(Path(__file__).with_name("tests") / "valley_scene.xml")

    def read_scene(self, path):
        doc = SceneDocument(self.game)
        doc.load(Path(path))
        list(paths(doc))
        list(doc.trees())
        for junction in doc.root.findall("infrastructure/junction"):
            junction_arms(junction)
        viewer = Path(__file__).resolve().parent
        test_scenes = {"valley_scene.xml", "night_plaza_scene.xml", "citizen_cast_scene.xml", "citizen_dance_scene.xml"}
        if (doc.path == viewer / "examples" / "flowing_water.xml"
                or (doc.path.parent == viewer / "tests" and doc.path.name in test_scenes)):
            doc.example_path, doc.path = doc.path, None
        return doc

    def open(self, path=None):
        path = path or filedialog.askopenfilename(parent=self.root, title="Open scene",
                                                  filetypes=[("Scene XML", "*.xml")])
        if not path or not self.confirm_changes():
            return
        try:
            doc = self.read_scene(path)
            self.replace(doc)
            if doc.example_path and doc.example_path.name == "night_plaza_scene.xml":
                self.select("light")
                self.message.config(text="Night plaza  ·  Click a light to edit it. F5 opens the 3D preview.")
            if doc.example_path and doc.example_path.name == "flowing_water.xml":
                self.select_water_mode(True)
                self.message.config(text="Flowing water  ·  Click a spring to edit it. F5 opens the 3D preview.")
            if getattr(self, "suggestions", None):
                self.message.config(text="Click T+ or X+ to join existing roads and set traffic lights.")
        except (OSError, ValueError) as error:
            messagebox.showerror("Could not open scene", str(error), parent=self.root)

    def update_refresh_button(self):
        ready = self.doc.source_path is not None and self.pending is None
        self.refresh_btn.config(state="normal" if ready else "disabled")

    def refresh_xml(self):
        def finish(result):
            if not result["ok"]:
                messagebox.showerror("Could not refresh scene", result["error"], parent=self.root)

        self.reload_from_disk(finish, interactive=True)

    def reload_from_disk(self, done, *, interactive=False):
        """Reload the current source. Only a click in the editor can confirm discarding edits."""
        previous = self.doc
        path = previous.source_path
        if not path:
            return done({"ok": False, "error": "Open or save a scene XML first."})
        if previous.dirty and not interactive:
            return done({"ok": False, "error": "Unsaved edits. Resolve them in the editor before reloading."})
        if (self.pending or self.root.grab_current() or self.anchor is not None or self.stroke is not None
                or self.plaza_tool.points or self.light_tool.pressed is not None):
            return done({"ok": False, "error": "Finish the edit, dialog or preview in progress, then try again."})
        if previous.dirty and not messagebox.askyesno(
                "Refresh XML", f"Discard unsaved edits and reload {path.name} and its heightmap from disk?\n\n"
                "This clears undo history. Choose No to keep editing.",
                icon="warning", default="no", parent=self.root):
            return

        try:
            updated = self.read_scene(path)
        except (OSError, ValueError) as error:
            self.message.config(text=f"Reload failed: {error}")
            return done({"ok": False, "file": str(path), "error": str(error)})
        centre = self.view.x, self.view.z

        def finish(refreshed, error=None):
            result = {"ok": error is None, "file": str(path), "previewRefreshed": refreshed}
            if error is not None:
                # The user can keep working while the native preview loads.
                if self.doc is updated and not updated.dirty and updated.source_path == path:
                    self.view.x, self.view.z = centre
                    self.replace(previous, preserve_view=True)
                result["error"] = str(error)
            if self.doc is updated or self.doc is previous:
                self.message.config(text=f"Reload failed: {error}" if error else f"Reloaded {path.name} from disk.")
            done(result)

        try:
            self.replace(updated, preserve_view=True)
        except Exception as error:
            return finish(False, error)
        if self.preview.client is None:
            return finish(False)
        self.message.config(text=f"Refreshing the 3D view from {path.name}…")
        self.start_preview(self.preview.reload, path, finished=finish)

    def save(self, save_as=False):
        target = None if save_as else self.doc.path
        if not target:
            target = filedialog.asksaveasfilename(parent=self.root, title="Save scene with its heightmap",
                                                  filetypes=[("Scene XML", "*.xml")], defaultextension=".xml")
        if not target:
            return False
        try:
            self.doc.save(Path(target))
            self.update_refresh_button()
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

    def edit_trains(self):
        if not self.doc.root.findall("infrastructure/railway"):
            messagebox.showinfo("Trains & cargo", "Lay a railway before adding a train.", parent=self.root)
            return
        self.cancel()
        dialog = TrainDialog(self.root, self.doc, button, label)
        self.root.wait_window(dialog.window)
        if dialog.changed:
            self.draw()
            self.message.config(text="Trains updated. Press F5 to preview or Ctrl+Z to undo.")

    def preview_scene(self):
        if self.pending:
            return
        try:
            draft, camera = self.draft()
        except (OSError, ValueError) as error:
            messagebox.showerror("Could not prepare preview", str(error), parent=self.root)
            return
        self.message.config(text="Preparing the 3D view. You can keep editing.")
        self.start_preview(self.preview.show, draft, camera)

    def start_preview(self, action, *args, finished=None):
        self.preview_btn.config(text="Opening…", state="disabled")
        self.pending = self.worker.submit(action, *args)
        self.update_refresh_button()
        self.root.after(120, self.check_preview, finished)

    def check_preview(self, finished=None):
        if not self.pending.done():
            self.root.after(120, self.check_preview, finished)
            return
        task, self.pending = self.pending, None
        self.preview_btn.config(text="Preview in 3D", state="normal")
        self.update_refresh_button()
        if finished is not None:
            error = task.exception()
            return finished(False if error else task.result(), error)
        try:
            task.result()
            self.message.config(text="Press F9 in the 3D view to record MP4 with sound at 30 FPS. F5 refreshes the preview.")
        except Exception as error:
            self.message.config(text="Preview failed. Your scene is still open.")
            messagebox.showerror("NativeViewer preview", str(error), parent=self.root)

    def close(self):
        if self.confirm_changes():
            if self.bridge is not None:
                self.bridge.close()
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
