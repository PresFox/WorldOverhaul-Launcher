"""Choose an installed WorldLight fixture and edit a copy of one scene light."""

from __future__ import annotations

import math
from pathlib import Path
import re
import tkinter as tk
from tkinter import colorchooser, ttk

from PIL import Image, ImageTk

from scene_editor_lights import ERAS, SHAPES, _catalogue


PAPER, INK, QUIET, MINT, NAVY = "#f7f9f6", "#172f32", "#496364", "#9ae4bd", "#162d31"
MODES = ("night", "always", "off")
DEFAULTS = {
    "mode": "night", "group": "", "color": "255 255 255", "glowRadius": "0",
    "yaw": "0", "pitch": "0", "roll": "0", "rotate": "0",
    "blinkEvery": "0", "blinkLitFor": "", "blinkStart": "0", "blinkPhase": "0",
    "wire": "0", "wireColor": "0 0 0", "wireThickness": "0.01",
}


def _settings(mod):
    caps = {"tinymaxstrength": 600, "smallmaxstrength": 4000, "midmaxstrength": 8000,
            "largemaxstrength": 12000, "farlightmaxstrength": 300000,
            "olderalimiter": 50, "mideralimiter": 25, "lateeralimiter": 0}
    try:
        lines = (mod / "config/worldlight/settings.ini").read_text(encoding="utf-8-sig").splitlines()
    except (OSError, UnicodeError):
        return caps
    seen = set()
    for line in lines:
        key, sep, word = line.partition("=")
        key = key.strip().lower()
        if not sep or key not in caps or key in seen:
            continue
        seen.add(key)  # Like fixture_catalogue.cpp, the first occurrence wins.
        high = 100 if key.endswith("limiter") else 300000 if key == "farlightmaxstrength" else 12000
        try:
            value = float(word)
            if 0 <= value <= high and not word.strip().startswith("+") and "_" not in word:
                caps[key] = value
        except ValueError:
            pass
    return caps


def _rgb(text):
    parts = text.replace(",", " ").split()
    if len(parts) != 3 or not all(re.fullmatch("[0-9]{1,3}", p) and int(p) <= 255 for p in parts):
        raise ValueError("Enter three colour values from 0 to 255.")
    return tuple(map(int, parts))


def _label(parent, text, size=10, color=INK, bold=False, **kwargs):
    return tk.Label(parent, text=text, bg=parent["bg"], fg=color, font=("Segoe UI", size, "bold" if bold else "normal"),
                    anchor="w", justify="left", **kwargs)


def _button(parent, text, action, bg="white"):
    return tk.Button(parent, text=text, bg=bg, fg=INK, command=action, activebackground="#bee8d8", bd=0,
                     cursor="hand2", relief="flat", padx=13, pady=6, font=("Segoe UI", 10, "bold"))


class _LightDialog:
    def __init__(self, parent, game, values):
        self.original = values.copy()
        self.result = None
        mod = Path(game) / "WorldOverhaul"
        self.fixtures, self.settings = _catalogue(mod), _settings(mod)
        self.key = values.get("fixture", "NONE").lower()
        if self.key == "none":
            self.key = "NONE"
        self.window = win = tk.Toplevel(parent, bg=PAPER)
        win.withdraw()
        win.title("WorldLight")
        win.transient(parent)
        win.bind("<Escape>", lambda _: win.destroy())
        bar = tk.Frame(win, bg=NAVY, padx=16, pady=10)
        bar.pack(fill="x")
        _label(bar, "WorldLight", 14, "white", True).pack(side="left")
        _label(bar, values.get("id", "Scene light"), 10, MINT).pack(side="left", padx=16)
        self.era = ttk.Combobox(bar, state="readonly", values=ERAS, width=11)
        self.era.set(values.get("era", "default"))
        self.era.pack(side="right")
        self.era.bind("<MouseWheel>", lambda _: "break")
        self.era.bind("<<ComboboxSelected>>", lambda _: self.refresh())
        _label(bar, "Era", 10, "white", True).pack(side="right", padx=8)
        foot = tk.Frame(win, bg="#e4ece8", padx=14, pady=9)
        foot.pack(side="bottom", fill="x")
        _button(foot, "Apply", self.apply, MINT).pack(side="right", padx=(8, 0))
        _button(foot, "Cancel", win.destroy).pack(side="right")
        _button(foot, "Reset defaults", lambda: self.refresh(reset=True)).pack(side="left")
        self.message = _label(foot, "", 9, "#933621", wraplength=415)
        self.message.pack(side="left", padx=10)

        left = tk.Frame(win, bg=PAPER, padx=14, pady=12)
        left.pack(side="left", fill="both")
        _label(left, "Find a fixture", 10, INK, True).pack(fill="x")
        self.search = tk.StringVar(win)
        search = ttk.Entry(left, textvariable=self.search)
        search.pack(fill="x", pady=(3, 6))
        self.search.trace_add("write", self.filter)
        self.preview = tk.Canvas(left, width=244, height=158, highlightthickness=0, bg="white")
        self.preview.pack(side="bottom", fill="x", pady=(8, 0))
        self.preview.bind("<Configure>", self.centre_picture)
        scroll = ttk.Scrollbar(left, orient="vertical")
        scroll.pack(side="right", fill="y")
        self.list = tk.Listbox(left, height=8, width=33, bd=0, font=("Segoe UI", 10), fg=INK,
                               selectbackground="#285d54", selectforeground="white", exportselection=False,
                               highlightthickness=0, activestyle="none", yscrollcommand=scroll.set)
        self.list.pack(fill="both", expand=True)
        scroll.configure(command=self.list.yview)
        self.list.bind("<<ListboxSelect>>", self.select)
        self.filter()
        body = tk.Frame(win, bg=PAPER, pady=12, padx=4)
        body.pack(fill="both", expand=True, padx=(0, 12))
        self.name = _label(body, "", 12, INK, True)
        self.name.pack(fill="x")
        self.details = _label(body, "", 9, QUIET)
        self.details.pack(fill="x", pady=(0, 8))
        self.tabs = ttk.Notebook(body)
        self.tabs.pack(fill="both", expand=True)
        self.vars, self.controls, self.labels, self.pages, self.colours = {}, {}, {}, {}, {}
        self.far = tk.BooleanVar(win)
        self.no_shadows = tk.BooleanVar(win)
        self.blink_source = "blinkPhase" if "blinkPhase" in values else "blinkStart"
        self.syncing = False
        self.build_fields()
        self.refresh(initial=True)
        win.update_idletasks()
        width = min(max(win.winfo_reqwidth(), 815), win.winfo_screenwidth() - 24)
        height = min(max(win.winfo_reqheight(), 538), win.winfo_screenheight() - 96)
        x = parent.winfo_rootx() + (parent.winfo_width() - width) // 2
        y = parent.winfo_rooty() + (parent.winfo_height() - height) // 2
        x = max(0, min(x, win.winfo_screenwidth() - width - 18))
        y = max(0, min(y, win.winfo_screenheight() - height - 90))
        win.geometry(f"{width}x{height}+{x}+{y}")
        win.minsize(width, height)
        win.deiconify()
        win.grab_set()
        search.focus_set()

    def filter(self, *_):
        term = self.search.get().strip().casefold()
        self.list.delete(0, "end")
        self.visible = []
        for key, entry in self.fixtures.items():
            if term in f"{key} {entry['name']} {SHAPES[entry['type']]}".casefold():
                self.visible.append(key)
                self.list.insert("end", entry["name"])
        if self.key in self.visible:
            row = self.visible.index(self.key)
            self.list.selection_set(row)
            self.list.see(row)

    def select(self, _):
        selection = self.list.curselection()
        if selection and self.visible[selection[0]] != self.key:
            self.key = self.visible[selection[0]]
            self.refresh(changed=True)

    def page(self, title, columns=3):
        frame = tk.Frame(self.tabs, bg=PAPER, padx=10, pady=8)
        self.tabs.add(frame, text=f"  {title}  ")
        for i in range(columns):
            frame.columnconfigure(i, weight=1, uniform="field")
        return frame

    def field(self, page, row, col, key, title, step=1, span=1):
        box = tk.Frame(page, bg=PAPER)
        box.grid(row=row, column=col, columnspan=span, sticky="ew", padx=5, pady=4)
        _label(box, title, 9, INK, True).pack(fill="x")
        self.pages[key], self.labels[key] = page, title
        var = self.vars[key] = tk.StringVar(self.window)
        if key == "mode":
            field = ttk.Combobox(box, values=MODES, textvariable=var, state="readonly", width=9)
        elif key in ("group", "color", "wireColor"):
            field = ttk.Entry(box, textvariable=var, width=10)
            if key != "group":
                swatch = _button(box, "Pick…", lambda: self.pick(key))
                swatch.configure(pady=1, padx=6)
                swatch.pack(side="right", padx=(6, 0))
                self.colours[key] = swatch
                var.trace_add("write", lambda *_: self.swatch(key))
        else:
            field = ttk.Spinbox(box, textvariable=var, width=10, increment=step)
        field.pack(fill="x", expand=True)
        field.bind("<MouseWheel>", lambda _: "break")
        self.controls[key] = field

    def build_fields(self):
        light = self.page("Light")
        self.field(light, 0, 0, "mode", "Mode")
        self.field(light, 0, 1, "group", "Group (optional)", span=2)
        self.field(light, 1, 0, "strength", "Strength")
        self.field(light, 1, 1, "color", "Light colour · RGB", span=2)
        self.readout = _label(light, "", 10, "#22594e", True)
        self.readout.grid(row=2, column=0, columnspan=3, sticky="ew", padx=5, pady=6)
        self.vars["strength"].trace_add("write", self.reach)
        self.field(light, 3, 0, "glowRadius", "Glow radius · m", .01)
        for col, (text, var) in enumerate((("No shadows", self.no_shadows), ("Far light", self.far)), 1):
            check = tk.Checkbutton(light, text=text, variable=var, bg=PAPER, fg=INK, activebackground=PAPER,
                                   font=("Segoe UI", 10), command=self.limit if col == 2 else None)
            check.grid(row=3, column=col, sticky="sw", padx=4, pady=4)
            self.controls[text] = check
        self.note = _label(light, "", 9, QUIET, wraplength=420)
        self.note.grid(row=4, column=0, columnspan=3, sticky="w", padx=5, pady=6)

        aim = self.page("Placement & aim")
        self.field(aim, 0, 0, "y", "Height · m", .1)
        mounted = any(self.original.get(key) for key in ("hostId", "parentFixture"))
        text = "Relative to the mount" if mounted else "Above the terrain"
        _label(aim, text, 9, QUIET).grid(row=0, column=1, columnspan=2, sticky="sw", padx=5, pady=5)
        for col, key in enumerate(("yaw", "pitch", "roll")):
            self.field(aim, 1, col, key, f"{key.title()} · °")
        self.field(aim, 2, 0, "swivel", "Swivel · °")
        self.field(aim, 2, 1, "tilt", "Tilt · °")
        self.field(aim, 2, 2, "rotate", "Rotation · RPM", .5)
        self.field(aim, 3, 0, "coneAngle", "Cone · °")
        self.field(aim, 3, 1, "horizontalAngle", "Beam width · °")
        self.field(aim, 3, 2, "verticalAngle", "Beam height · °")
        self.limits = _label(aim, "", 9, QUIET, wraplength=425)
        self.limits.grid(row=4, column=0, columnspan=3, sticky="w", padx=5, pady=5)

        effects = self.page("Blink & wire", columns=4)
        self.field(effects, 0, 0, "blinkEvery", "Blink speed · s", .25)
        self.field(effects, 0, 1, "blinkLitFor", "Lit for · s", .05)
        self.field(effects, 0, 2, "blinkStart", "Start · s", .25)
        self.field(effects, 0, 3, "blinkPhase", "Phase · %")
        _label(effects, "Speed is seconds per cycle. Zero keeps the light steady. "
               "Start delays the flash. Phase advances it.", 9, QUIET, wraplength=425).grid(
                   row=1, column=0, columnspan=4, sticky="w", padx=5, pady=(0, 6))
        for col, phase in enumerate((0, 50)):
            text = "Pair A · 0%" if phase == 0 else "Pair B · 50%"
            preset = _button(effects, text, lambda p=phase: self.alternate(p), "#d3eee2")
            preset.configure(padx=3, pady=4)
            preset.grid(row=2, column=col, sticky="ew", padx=5)
        _label(effects, "A and B alternate at the same speed. Blank Lit for means half a cycle.",
               9, QUIET, wraplength=215).grid(row=2, column=2, columnspan=2, sticky="w", padx=5)
        self.field(effects, 3, 0, "wire", "Wire number")
        self.field(effects, 3, 1, "wireThickness", "Thickness · m", .001)
        self.field(effects, 3, 2, "wireColor", "Wire colour · RGB", span=2)
        _label(effects, "Use the same wire number to connect lights in placement order. "
               "Zero leaves this light disconnected.", 9, QUIET, wraplength=425).grid(
                   row=4, column=0, columnspan=4, sticky="w", padx=5, pady=3)
        for key in ("wire", "blinkEvery"):
            self.vars[key].trace_add("write", self.effects)
        for key in ("blinkEvery", "blinkStart", "blinkPhase"):
            self.vars[key].trace_add("write", lambda *_, source=key: self.sync_blink(source))

    def swatch(self, key):
        try:
            rgb = _rgb(self.vars[key].get())
        except ValueError:
            return
        colour = "#%02x%02x%02x" % rgb
        self.colours[key].configure(bg=colour, fg=INK if sum(a*b for a, b in zip(rgb, (.3, .6, .1))) > 146 else "white")
        if key == "color" and self.key == "NONE":
            self.preview.itemconfigure("bulb", fill=colour)

    def pick(self, key):
        rgb, _ = colorchooser.askcolor(self.colours[key]["bg"], parent=self.window, title=self.labels[key])
        if rgb is not None:
            self.vars[key].set(" ".join(str(round(c)) for c in rgb))

    def show_picture(self, path):
        canvas = self.preview
        canvas.delete("all")
        canvas.configure(bg=NAVY if self.key == "NONE" else "white")
        self.picture_centre = cx = max(244, canvas.winfo_width()) / 2
        if self.key == "NONE":
            for radius, colour in ((50, "#213f42"), (33, "#345053"), (21, "#718687"), (13, "#ffffff")):
                canvas.create_oval(cx-radius, 69-radius, cx+radius, 69+radius, fill=colour, outline="",
                                   tags="bulb" if radius == 13 else "halo")
            self.swatch("color")
            canvas.create_text(cx, 137, text="Bare bulb  ·  No model", fill="white", font=("Segoe UI", 10))
            return
        if path:
            try:
                with Image.open(path) as source:
                    if source.width * source.height <= 16_777_216:
                        source.thumbnail((244, 154), Image.Resampling.LANCZOS)
                        self.picture = ImageTk.PhotoImage(source, master=self.window)
                        canvas.create_image(cx, 79, image=self.picture)
                        return
            except (OSError, ValueError, Image.DecompressionBombError):
                pass
        canvas.create_text(cx, 79, text="Preview unavailable", fill=QUIET, font=("Segoe UI", 10))

    def centre_picture(self, event):
        self.preview.move("all", event.width / 2 - self.picture_centre, 0)
        self.picture_centre = event.width / 2

    def alternate(self, phase):
        try:
            every = float(self.vars["blinkEvery"].get().replace(",", "."))
        except ValueError:
            every = 0
        if not .05 <= every <= 3600:
            self.vars["blinkEvery"].set("1")
        self.vars["blinkLitFor"].set("")
        self.vars["blinkPhase"].set(str(phase))

    def sync_blink(self, source):
        # Preserve whichever unit was last edited when the speed changes.
        if self.syncing:
            return
        if source != "blinkEvery":
            self.blink_source = source
        phase = self.blink_source == "blinkPhase"
        target = self.vars["blinkStart" if phase else "blinkPhase"]
        self.syncing = True
        try:
            every = float(self.vars["blinkEvery"].get().replace(",", "."))
            value = float(self.vars[self.blink_source].get().replace(",", "."))
            # Core adds phase to the clock. A quarter-cycle delay is a 75% advance.
            if every > 0 and 0 <= value < (100 if phase else every):
                other = every * (1 - value / 100) if phase else 100 * (1 - value / every)
                target.set(f"{other:.12g}" if value else "0")
            else:
                target.set("")
        except ValueError:
            target.set("")
        finally:
            self.syncing = False

    def effects(self, *_):
        for key, fields in (("blinkEvery", ("blinkLitFor", "blinkStart", "blinkPhase")),
                            ("wire", ("wireThickness", "wireColor"))):
            try:
                active = float(self.vars[key].get().replace(",", ".")) > 0
            except ValueError:
                active = False
            for name in fields:
                self.controls[name].configure(state="normal" if active else "disabled")
            if key == "wire":
                self.colours["wireColor"].configure(state="normal" if active else "disabled")

    def reach(self, *_):
        try:
            strength = float(self.vars["strength"].get().replace(",", "."))
        except ValueError:
            strength = 0
        reach = math.sqrt(max(0, min(self.cap, strength) / .3 - 1))
        limited = "   ·   Limited by settings" if strength > self.cap else ""
        self.readout.configure(text=f"Maximum {self.cap:g}   ·   Reach {reach:.1f} m{limited}")

    def limit(self):
        if self.entry["sizeCategory"] == "bulb":
            self.cap = 50
        else:
            size = self.entry["sizeCategory"]
            scale = "farlight" if self.far.get() else "mid" if size == "medium" else size
            reduction = self.settings.get(self.era.get() + "eralimiter", 0)
            self.cap = self.settings[scale + "maxstrength"] * (100 - reduction) / 100
        self.controls["strength"].configure(from_=0, to=self.cap)
        self.reach()

    def refresh(self, *, initial=False, changed=False, reset=False):
        bulb = self.key == "NONE"
        self.entry = entry = self.fixtures.get(self.key, self.fixtures["NONE"])
        variants = entry["era"]
        variant = variants.get(self.era.get(), variants.get("default"))
        self.available = self.key in self.fixtures and variant is not None
        self.message.configure(text="" if self.available else "Fixture unavailable. Select another model or era.")
        variant = variant or {}
        self.name.configure(text=entry["name"] if self.key in self.fixtures else self.key)
        lenses = variant.get("emitters", [])
        heads = f"   ·   {len(lenses)} heads" if len(lenses) > 1 else ""
        self.details.configure(text=f"{self.key}   ·   {SHAPES[entry['type']]}{heads}")
        if initial or reset or bulb:
            self.far.set(initial and not bulb and self.original.get("farLight") in ("true", "1"))
            self.no_shadows.set(initial and not bulb and self.original.get("noShadows") in ("true", "1"))
        for title in ("No shadows", "Far light"):
            self.controls[title].configure(state="disabled" if bulb else "normal")
        self.note.configure(text="Bare bulbs shine in every direction without shadows. Glow radius lights the surface around the bulb."
                            if bulb else "Far lights can reach 1 km. Only terrain blocks a light with No shadows enabled.")
        self.limit()
        defaults = dict(DEFAULTS, strength=f"{min(self.cap, 20 if bulb else 1000):g}", y="3" if bulb else "0")
        bounds = {"y": (-500, 500), "yaw": (-360, 360), "pitch": (-360, 360), "roll": (-360, 360),
                  "blinkEvery": (0, 3600), "blinkLitFor": (0, 3600), "blinkStart": (0, 3600), "blinkPhase": (0, 99.999999),
                  "wire": (0, 4294967295), "wireThickness": (.002, .1)}
        if bulb:
            bounds["glowRadius"] = (0, .5)
        if entry["mountType"] == "pan_rotate":
            bounds["rotate"] = (-120, 120)
        limits = []
        for part in variant.get("parts", []):
            motion = part.get("motion")
            if not motion:
                continue
            key = "swivel" if motion["axis"] == "yaw" else "tilt"
            if key in bounds:
                continue
            low, high = motion["minAngle"], motion["maxAngle"]
            bounds[key] = (-360, 360) if high - low >= 360 else (low, high)
            defaults[key] = str(motion["defaultAngle"])
            limits.append(f"{key.title()} {low:g}° to {high:g}°")
        for key, prop in (("coneAngle", "maxConeAngle"), ("horizontalAngle", "maxHorizontalAngle"),
                          ("verticalAngle", "maxVerticalAngle")):
            if lenses and prop in lenses[0]:
                high = lenses[0][prop]
                bounds[key] = (0, high)
                defaults[key] = str(high)
                limits.append(f"{self.labels[key].split(' ·')[0]} up to {high:g}°")
        note = "   ·   ".join(limits) or "This light has no adjustable beam or moving head."
        if "rotate" in bounds:
            note += "\nRPM from above  ·  + clockwise  ·  − counterclockwise  ·  0 still"
        self.limits.configure(text=note)
        previous = getattr(self, "defaults", {})
        self.bounds, self.defaults = bounds, defaults
        self.syncing = True
        if reset:
            self.blink_source = "blinkStart"
        for key, var in self.vars.items():
            field = self.controls[key]
            if key in bounds:
                field.configure(from_=bounds[key][0], to=bounds[key][1], state="normal")
            elif isinstance(field, ttk.Spinbox) and key != "strength":
                field.configure(state="disabled")
                var.set("")
                continue
            if initial:
                var.set(self.original.get(key, "0" if key == "y" and "id" in self.original else defaults[key]))
                if key == "blinkPhase":
                    try:
                        var.set(f"{100 * float(var.get()):.15g}")
                    except ValueError:
                        var.set("")
                if key == "wireThickness" and re.fullmatch(r"0(?:\.0+)?", var.get()):
                    var.set(defaults[key])
            elif reset or (changed and key in ("strength", "rotate", "glowRadius", "swivel", "tilt")):
                var.set(defaults[key])
            elif changed and key == "y" and "id" not in self.original and var.get() == previous.get("y"):
                var.set(defaults[key])
            elif key.endswith("Angle") and (changed or not var.get() or var.get() == previous.get(key)):
                var.set(defaults[key])
            elif key in ("swivel", "tilt") and not var.get():
                var.set(defaults[key])
        self.syncing = False
        self.sync_blink(self.blink_source)
        self.effects()
        self.show_picture(variant.get("picture"))

    def fail(self, key, message):
        self.tabs.select(self.pages[key])
        self.controls[key].focus_set()
        raise ValueError(message)

    def number(self, key, low, high):
        text = self.vars[key].get().strip().replace(",", ".")
        try:
            value = float(text)
        except ValueError:
            value = math.nan
        if not low <= value <= high or "_" in text or (key.endswith("Angle") and value == 0):
            first = "above 0" if key.endswith("Angle") else f"from {low:g}"
            self.fail(key, f"{self.labels[key]} must be {first} to {high:g}.")
        return value

    def attributes(self):
        if not self.available or self.era.get() not in ERAS:
            raise ValueError("Select an installed fixture and era.")
        # Clear only the editable attributes. The map owns id, x/z and all host links.
        result = {k: v for k, v in self.original.items() if k not in self.vars and k not in ("farLight", "noShadows")}
        mode = self.vars["mode"].get()
        if mode not in MODES:
            self.fail("mode", "Choose night, always or off.")
        result.update(fixture=self.key, era=self.era.get(), mode=mode)
        group = self.vars["group"].get().strip()
        if group:
            if not re.fullmatch("[a-zA-Z0-9_]{1,63}", group):
                self.fail("group", "Group names allow 1–63 letters, digits or underscores.")
            result["group"] = group
        if self.key != "NONE":
            result.update(noShadows=str(self.no_shadows.get()).lower(), farLight=str(self.far.get()).lower())
        # The viewer clamps output by era and settings. Preserve an imported strength
        # above that effective limit if it fits the underlying scene format.
        high = 50 if self.key == "NONE" else 300000 if self.far.get() else 12000
        strength = self.number("strength", 0, high)
        result["strength"] = str(int(strength) if strength.is_integer() else strength)
        for key, (low, high) in self.bounds.items():
            if not key.startswith(("blink", "wire")):
                value = self.number(key, low, high)
                if key == "y" or value:
                    result[key] = str(int(value) if value.is_integer() else value)
        every = self.number("blinkEvery", 0, 3600)
        if every:
            if every < .05:
                self.fail("blinkEvery", "Use 0 for steady light or at least 0.05 seconds per cycle.")
            duration = self.number("blinkLitFor", 0, every) if self.vars["blinkLitFor"].get().strip() else every / 2
            if not duration:
                self.fail("blinkLitFor", "Lit for must be greater than zero.")
            result["blinkEvery"] = str(every)
            if self.vars["blinkLitFor"].get().strip():
                result["blinkLitFor"] = str(duration)
            if self.blink_source == "blinkPhase":
                phase = self.number("blinkPhase", 0, 100)
                if phase >= 100:
                    self.fail("blinkPhase", "Phase must be less than 100%.")
                # The native parser stores a float. Keep a value just under 100%
                # below one cycle even after it is rounded to single precision.
                result["blinkPhase"] = str(min(phase / 100, 1 - 2**-24))
            else:
                start = self.number("blinkStart", 0, every)
                if start >= every:
                    self.fail("blinkStart", "Start must be earlier than the end of the cycle.")
                result["blinkStart"] = str(start)
        wire = self.vars["wire"].get().strip()
        if not re.fullmatch("[0-9]{1,10}", wire) or int(wire) > 4294967295:
            self.fail("wire", "Enter a whole wire number from 0 to 4294967295.")
        if int(wire):
            result.update(wire=str(int(wire)), wireThickness=str(self.number("wireThickness", .002, .1)))
        for key in (("color", "wireColor") if int(wire) else ("color",)):
            try:
                result[key] = " ".join(map(str, _rgb(self.vars[key].get())))
            except ValueError as error:
                self.fail(key, str(error))
        return result

    def apply(self):
        try:
            self.result = self.attributes()
        except ValueError as error:
            self.message.configure(text=str(error))
            return
        self.window.destroy()


def choose_light(parent, game: Path, values: dict[str, str]) -> dict[str, str] | None:
    """Return edited XML attributes or None on cancel. Never mutate the caller's draft."""
    dialog = _LightDialog(parent, game, values)
    parent.wait_window(dialog.window)
    return dialog.result
