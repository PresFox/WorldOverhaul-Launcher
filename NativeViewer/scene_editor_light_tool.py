"""Place and edit independent scene lights on the overhead map."""
from __future__ import annotations

import math
import tkinter as tk
from tkinter import ttk

from scene_editor_light_dialog import choose_light
from scene_editor_lights import _catalogue, light_positions, place_light


def _colour(values):
    try:
        rgb = tuple(int(c) for c in values.get("color", "255 255 255").split())
        if len(rgb) == 3 and all(0 <= c <= 255 for c in rgb):
            return "#%02x%02x%02x" % rgb
    except ValueError:
        pass
    return "#ffffff"


def _template(values):
    return {k: v for k, v in values.items()
            if k not in {"id", "x", "z", "hostId", "hostStation", "parentFixture", "parentPart"}}


class LightTool:
    def __init__(self, editor, label, button):
        self.ui, self.label, self.button = editor, label, button
        self.attach = tk.BooleanVar(value=False)
        self.row = tk.BooleanVar(value=False)
        self.wired = tk.BooleanVar(value=True)
        self.spacing = tk.StringVar(value="4")
        self.values = dict(fixture="NONE", y="3", strength="20", color="255 208 132", mode="night")
        self.pressed = None
        self.catalogue = None

    def options(self):
        e = self.ui
        self.catalogue = _catalogue(e.game / "WorldOverhaul")
        box = e.options
        self.choose = self.button(box, "", self.configure, "#f7e4b7")
        self.choose.pack(fill="x")
        self.caption = self.label(box, "", 9)
        self.caption.pack(fill="x", pady=3)
        def line():
            frame = tk.Frame(box, bg=box["bg"])
            frame.pack(fill="x", pady=2)
            return frame
        def check(frame, title, var, command=None):
            w = tk.Checkbutton(frame, text=title, variable=var, bg=box["bg"], command=command,
                               fg="#172f32", font=("Segoe UI", 10), activebackground=box["bg"])
            w.pack(side="left")
            return w
        placement = line()
        check(placement, "Attach to object", self.attach, self.switch)
        check(placement, "Row", self.row, self.switch)
        spacing = line()
        self.wire_box = check(spacing, "Cable", self.wired)
        self.step = ttk.Spinbox(spacing, from_=.25, to=500, increment=.5, width=6, textvariable=self.spacing)
        self.step.pack(side="left", padx=(12, 4))
        self.label(spacing, "m apart", 9).pack(side="left")
        time = line()
        self.clock = self.label(time, "", 9, bold=True)
        self.clock.pack(side="left")
        for title, hour, bg, fg in (("Night", "22", "#314660", "white"), ("Day", "12", "#f7e4b7", "#172f32")):
            self.button(time, title, lambda h=hour: self.set_hour(h), bg, fg).pack(side="right", padx=(4, 0))
        self.refresh()

    def set_hour(self, hour):
        doc = self.ui.doc
        if doc.world.get("timeOfDay", "12") != hour:
            doc.checkpoint()
            doc.world.set("timeOfDay", hour)
            doc._edited()
            self.refresh()
            self.ui.draw()
        self.ui.message.config(text="The new scene time is saved with the map. Press F5 to preview.")

    def refresh(self):
        values = self.values
        key = values["fixture"]
        name = self.catalogue.get(key, {}).get("name", key)
        self.choose.config(text="Edit light…    " + (name if len(name) <= 21 else name[:20] + "…"))
        self.caption.config(text=f"●  {values.get('mode', 'night').title()}   ·   {values.get('y', '0')} m   ·   "
                                 f"{values.get('yaw', '0')}°   ·   {_colour(values).upper()}")
        self.clock.config(text="Scene time   " + self.ui.doc.world.get("timeOfDay", "12"))
        for widget in (self.step, self.wire_box):
            widget.config(state="normal" if self.row.get() else "disabled")

    def switch(self):
        self.ui.cancel()
        self.refresh()
        if self.row.get():
            self.ui.message.config(text="Click both ends of a row. One undo removes the whole row.")
        elif self.attach.get():
            self.ui.message.config(text="Place near a tree, building centre, road or track. Height is relative to that object.")

    def configure(self, element=None):
        e = self.ui
        values = choose_light(e.root, e.game, self.values if element is None else element.attrib)
        if values is None:
            return
        if element is not None:
            e.doc.update_light(element, values)
            e.draw()
        self.values = _template(values)
        self.refresh()
        e.message.config(text="Click to place another light with these settings. F5 previews the scene.")

    def rotate(self, steps):
        self.values["yaw"] = f"{(float(self.values.get('yaw', 0)) + steps * 15) % 360:g}"
        self.refresh()

    def cancel(self):
        self.pressed = None

    def marker(self, point, yaw, values, element=None):
        e = self.ui
        c = e.canvas
        u, v = e.view.screen(*point)
        active = e.tool == "light"
        r = 6 if active else 4
        rim = "#182c30" if element is not None else "#fff6af"
        fill = "#697271" if values.get("mode") == "off" else _colour(values)
        items = []
        if active and values["fixture"].upper() != "NONE":
            angle = math.radians(yaw + float(values.get("swivel", 0)))
            items.append(c.create_line(u, v, u+19*math.sin(angle), v-19*math.cos(angle),
                                       arrow="last", width=2, fill=rim))
        items.append(c.create_oval(u-r, v-r, u+r, v+r, outline=rim, width=2, fill=fill))
        if active and values.get("blinkEvery"):
            items.append(c.create_oval(u-9, v-9, u+9, v+9, outline=rim, dash=(3, 2)))
        e.marker(items, element)

    def draw(self):
        e = self.ui
        if e.doc.root.find("lights/light") is None:
            return
        positions = light_positions(e.doc)
        tails = {}
        for lamp, (x, z, _) in positions.items():
            wire = lamp.get("wire", "0")
            if wire == "0":
                continue
            point = e.view.screen(x, z)
            if wire in tails:
                e.canvas.create_line(*tails[wire], *point, fill="#293735", width=2)
            tails[wire] = point
        for lamp, (x, z, yaw) in positions.items():
            self.marker((x, z), yaw, lamp.attrib, lamp)

    def targets(self, event):
        e = self.ui
        seen = set()
        for item in reversed(e.canvas.find_overlapping(event.x-2, event.y-2, event.x+2, event.y+2)):
            element = e.items.get(item)
            if element is not None and element.tag == "light" and element not in seen:
                seen.add(element)
                yield element

    def row_points(self, point):
        a = self.ui.anchor
        try:
            space = float(self.spacing.get())
        except ValueError:
            space = 0
        if not .25 <= space <= 500:
            raise ValueError("Choose a spacing from 0.25 to 500 metres.")
        distance = math.dist(a, point)
        if distance < .25:
            raise ValueError("Move at least 0.25 m from the start of the row.")
        steps = max(1, round(distance / space))
        if steps + 1 > 4096 - len(self.ui.doc.lights()):
            raise ValueError("Too many lights. Increase spacing or shorten the row.")
        return [(a[0]+(point[0]-a[0])*i/steps, a[1]+(point[1]-a[1])*i/steps) for i in range(steps+1)]

    def hover(self, event, point):
        e = self.ui
        if self.pressed is None and not e.anchor:
            target = next(self.targets(event), None)
            if target is not None:
                e.canvas.config(cursor="hand2")
                e.position.config(text=f"{target.get('id')} · {target.get('fixture')} · Click to edit")
                return
        if e.anchor:
            try:
                points = self.row_points(point)
            except ValueError as exc:
                e.position.config(text=str(exc))
                return
            e.canvas.create_line(*e.view.screen(*e.anchor), *e.view.screen(*point), fill="#ffeac8",
                                 width=2, dash=(5, 3), tags="cursor")
            e.position.config(text=f"{len(points)} lights · {math.dist(e.anchor, point)/(len(points)-1):.2f} m apart")
            for p in points[::max(1, len(points)//80)]:
                self.marker(p, float(self.values.get("yaw", 0)), self.values)
        else:
            values = self.pressed[0].attrib if self.pressed else self.values
            self.marker(point, float(values.get("yaw", 0)), values)

    def press(self, event, point):
        e = self.ui
        if not e.anchor:
            target = next(self.targets(event), None)
            if target is not None:
                if event.state & 1:
                    self.values = _template(target.attrib)
                    self.refresh()
                    e.message.config(text="Copied light settings. Click where the copy should go.")
                else:
                    self.pressed = target, event.x, event.y
                return
            if self.row.get():
                e.anchor = point
                e.draw()
                e.message.config(text="Click the other end of the row. Esc cancels.")
                return
        try:
            points = self.row_points(point) if e.anchor else [point]
            values = self.values.copy()
            if e.anchor:
                if not self.wired.get():
                    for key in ("wire", "wireColor", "wireThickness"):
                        values.pop(key, None)
                elif not int(values.get("wire", 0)):
                    used = {int(lamp.get("wire", 0)) for lamp in e.doc.lights()}
                    values["wire"] = str(next(i for i in range(1, len(used)+2) if i not in used))
            e.doc.add_lights([place_light(e.doc, values, p, self.attach.get(), 15/e.view.scale,
                                          tree_map=e.tree_map) for p in points])
            e.anchor = None
            e.draw()
            e.message.config(text=f"Placed {len(points)} light{'s' if len(points)>1 else ''}. F5 previews the scene.")
        except ValueError as exc:
            e.message.config(text=str(exc))

    def release(self, event):
        target, u, v = self.pressed
        self.pressed = None
        e = self.ui
        e.canvas.delete("cursor")
        if event is None:
            return
        try:
            if math.hypot(event.x-u, event.y-v) < 4:
                choices = list(self.targets(event))
                if len(choices) < 2:
                    self.configure(target)
                else:
                    # Several lights can share a pole or sit at different heights.
                    menu = tk.Menu(e.canvas, tearoff=False)
                    for lamp in choices:
                        title = f"{lamp.get('id')}    {lamp.get('fixture')}    {lamp.get('y', '0')} m"
                        menu.add_command(label=title, command=lambda item=lamp: self.configure(item))
                    try:
                        menu.tk_popup(event.x_root, event.y_root)
                    finally:
                        menu.grab_release()
            else:
                point = e.cursor_point(event)
                values = place_light(e.doc, target.attrib, point, self.attach.get(), 15/e.view.scale,
                                     tree_map=e.tree_map)
                e.doc.update_light(target, values)
                e.draw()
                e.message.config(text="Light moved. Ctrl+Z undoes the move.")
        except ValueError as exc:
            e.message.config(text=str(exc))
