"""Map controls for a fixed opening view that can be moved after loading."""
from __future__ import annotations

import math
import tkinter as tk
from tkinter import ttk

from scene_editor_document import MAX_CAMERA_FOV, MIN_CAMERA_FOV


def opening_view(doc):
    camera = doc.start_camera()
    if camera is None:
        return None
    key = camera.find("key")
    if key is None:
        return None
    eye = float(key.get("x")), float(key.get("z"))
    target = float(key.get("lookX")), float(key.get("lookZ"))
    height = float(key.get("y")) - 10 - doc.height_at(*eye)
    aim = float(key.get("lookY")) - 10 - doc.height_at(*target)
    return eye, target, height, aim, float(key.get("fov", 45))


def draw_camera(canvas, view, eye, target, *, selected=False, preview=False):
    """The camera is visible in every tool. Show its full sight line when editing."""
    a, b = view.screen(*eye)
    x, y = view.screen(*target)
    angle = math.atan2(y-b, x-a)
    color = "#ffe18b" if preview else "#b1edff"
    ink = "#103955"
    tag = "cursor" if preview else "camera"
    if selected:
        canvas.create_line(a, b, x, y, width=3, fill=ink, tags=tag)
        canvas.create_line(a, b, x, y, width=2, fill=color, dash=(5, 4), tags=tag)
        canvas.create_oval(x-5, y-5, x+5, y+5, fill=color, outline=ink, width=2, tags=tag)
        canvas.create_oval(x-1, y-1, x+1, y+1, fill=ink, outline=ink, tags=tag)
    def local(forward, side):
        return (a + forward*math.cos(angle) - side*math.sin(angle),
                b + forward*math.sin(angle) + side*math.cos(angle))
    canvas.create_polygon(local(2, 0), local(17, 7), local(17, -7),
                          fill=color, outline=ink, width=2, tags=tag)
    canvas.create_oval(a-8, b-8, a+8, b+8, fill=ink, outline=color, width=2, tags=tag)
    canvas.create_oval(a-3, b-3, a+3, b+3, fill=color, outline="", tags=tag)


class CameraTool:
    def __init__(self, editor, label, button):
        self.editor = editor
        panel = editor.options
        current = opening_view(editor.doc)
        values = current[2:] if current else (12, 2, 55)
        self.fields = []
        label(panel, "Opening view", 10, bold=True).pack(fill="x", pady=(1, 4))
        for value, (caption, low, high, increment) in zip(values, (
                ("Camera height (m)", .1, 1000, .5),
                ("Target height (m)", 0, 1000, .5),
                ("Field of view (°)", MIN_CAMERA_FOV, MAX_CAMERA_FOV, .1))):
            row = tk.Frame(panel, bg=panel["bg"])
            row.pack(fill="x", pady=3)
            label(row, caption).pack(side="left")
            field = ttk.Spinbox(row, from_=low, to=high, increment=increment, width=8, font=("Segoe UI", 10))
            field.set(f"{value:.6g}")
            field.bind("<Return>", self.update)
            field.pack(side="right")
            self.fields.append(field)
        row = tk.Frame(panel, bg=panel["bg"])
        row.pack(fill="x", pady=(8, 4))
        self.apply = button(row, "Apply settings", self.update, "#b1edff")
        self.apply.pack(side="left")
        self.remove = button(row, "Clear start", self.clear)
        self.remove.pack(side="right")
        self.enabled(current is not None)
        label(panel, "Heights are measured above the terrain at each click.", 9,
              wraplength=265).pack(fill="x", pady=4)

    def enabled(self, value):
        for widget in (self.apply, self.remove):
            widget.config(state="normal" if value else "disabled")

    def place(self, eye, target):
        app = self.editor
        try:
            values = [float(field.get().replace(",", ".")) for field in self.fields]
        except ValueError:
            app.message.config(text="Enter numbers for both heights and the field of view.")
            return
        try:
            app.doc.set_camera_start(eye, target, *values)
        except ValueError as exc:
            app.message.config(text=str(exc))
            return
        self.enabled(True)
        app.cancel()
        app.message.config(text="Starting view set. Press F5 to preview.")

    def update(self, event=None):
        existing = opening_view(self.editor.doc)
        if existing:
            self.place(*existing[:2])

    def clear(self):
        self.editor.doc.remove_camera_start()
        self.editor.cancel()
        self.enabled(False)
        self.editor.message.config(text="Starting view cleared.")
