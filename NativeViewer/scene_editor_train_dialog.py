"""Edit trains on a scene copy. Apply changes the document in one undo step."""

from __future__ import annotations

import copy
from pathlib import Path
import tkinter as tk
from tkinter import filedialog, messagebox, ttk
import xml.etree.ElementTree as ET

from scene_editor_trains import inspect_script, resources, train_scripts


PAPER, INK, QUIET, MINT, NAVY = "#f7f9f6", "#172f32", "#496364", "#9ae4bd", "#162d31"
DEFAULT, EMPTY = "Train default", "Empty"


def _combo(parent, values, current, action, width=14):
    field = ttk.Combobox(parent, values=values, width=width, state="readonly", height=16)
    field.set(current)
    field.bind("<<ComboboxSelected>>", lambda _: action(field.get()))
    field.bind("<MouseWheel>", lambda _: "break")
    return field


def _number(parent, text, high, action, low=0, step=1, width=6):
    # Keep untouched decimal attributes exactly as written, even in imported scenes.
    var = tk.StringVar(parent, value=text)
    field = ttk.Spinbox(parent, textvariable=var, from_=low, to=high, increment=step, width=width)
    field.variable = var
    var.trace_add("write", lambda *_: action(var.get().strip().replace(",", ".")))
    field.bind("<MouseWheel>", lambda _: "break")
    return field


def _percentage(value):
    try:
        return format(float(value) * 100, ".9g")
    except ValueError:
        return value


def _fill(car, text):
    try:
        car.set("fill", format(float(text) / 100, ".9g"))
    except ValueError:
        # Keep invalid input on the draft. The document validates it before applying.
        car.set("fill", text)


def _count(car):
    try:
        value = float(car.get("count", "1"))
        return int(value) if 1 <= value <= 31 and value.is_integer() else 0
    except ValueError:
        return 0


class TrainDialog:
    def __init__(self, root, doc, button, label):
        self.doc, self.button, self.label = doc, button, label
        self.changed = False
        self.trains = copy.deepcopy(doc.trains())
        self.rails = [rail.get("id") for rail in doc.root.findall("infrastructure/railway") if rail.get("id")]
        self.resources = resources(doc.game)
        self.scripts = {item.path.casefold(): item for item in train_scripts(doc.game)}
        self.used = {node.get("id") for node in doc.root.iter() if node.get("id")}
        self.train = self.trains[0] if self.trains else None
        self.window = win = tk.Toplevel(root, bg=PAPER)
        self.show_loads = tk.BooleanVar(win, value=False)
        win.title("Trains & cargo")
        win.transient(root)
        win.geometry("1000x600")
        win.minsize(890, 500)
        win.bind("<Escape>", lambda _: win.destroy())
        bar = tk.Frame(win, bg=NAVY, padx=16, pady=12)
        bar.pack(fill="x")
        label(bar, "Trains & cargo", 14, "white", True).pack(side="left", padx=(0, 20))
        self.chooser = _combo(bar, [], "", self.select, 28)
        self.chooser.pack(side="left")
        button(bar, "+ Add train", self.add_train, "#315854", "white").pack(side="left", padx=8)
        self.remove = button(bar, "Remove train", self.remove_train, "#53413f", "white")
        self.remove.pack(side="right")
        footer = tk.Frame(win, bg="#e4ece8", padx=16, pady=10)
        footer.pack(side="bottom", fill="x")
        self.status = label(footer, "", 10, QUIET)
        self.status.pack(side="left")
        button(footer, "Apply", self.apply, MINT).pack(side="right", padx=(10, 0))
        button(footer, "Cancel", win.destroy, "white").pack(side="right")
        self.panel = tk.Frame(win, bg=PAPER, padx=16, pady=10)
        self.panel.pack(fill="both", expand=True)
        if self.train is None and self.rails:
            self.add_train()
        else:
            self.refresh()
        win.grab_set()

    def select(self, name):
        self.train = next(t for t in self.trains if t.get("id") == name)
        self.refresh()

    def default_script(self, wagon):
        candidates = [s for s in self.scripts.values() if s.wagon == wagon]
        preferred = "russian_vagon_gravel" if wagon else "russian_loco_060da"
        return next((s.path for s in candidates if Path(s.path).parent.name == preferred),
                    candidates[0].path if candidates else "")

    def add_train(self):
        taken = {v.get("from", "").partition(":")[0] for v in self.trains}
        route = next((r for r in self.rails if r not in taken), self.rails[0])
        number = 1
        while f"train_{number}" in self.used:
            number += 1
        key = f"train_{number}"
        self.used.add(key)
        self.train = ET.Element("vehicle", {"id": key, "from": route, "script": self.default_script(False)})
        self.trains.append(self.train)
        self.refresh()

    def remove_train(self):
        self.trains.remove(self.train)
        self.train = self.trains[0] if self.trains else None
        self.refresh()

    def script_info(self, car):
        path = car.get("script", "").replace("\\", "/")
        if path.casefold() in self.scripts:
            return self.scripts[path.casefold()]
        file = Path(path)
        if self.doc.path and not file.is_absolute() and path.split("/")[0].lower() not in ("media_soviet", "worldoverhaul"):
            file = self.doc.path.parent / file
        return inspect_script(self.doc.game, str(file))

    def model(self, parent, car):
        wagon = car.tag == "wagon"
        row = tk.Frame(parent, bg=parent["bg"])
        entries = {item.label: item.path for item in self.scripts.values() if item.wagon == wagon
                   and (not wagon or not self.show_loads.get() or item.slots)}
        info = self.script_info(car)
        current = info.label if info else car.get("script", "") or "Choose a script…"

        def change(path):
            car.set("script", path)
            if wagon:
                updated = self.script_info(car)
                resource = car.get("cargo", self.train.get("cargo"))
                if updated and (not updated.slots or (updated.allowed and resource not in updated.allowed)):
                    car.attrib.pop("cargo", None)
                    car.attrib.pop("fill", None)
                self.draw_rows()
            else:
                self.refresh()

        def browse():
            path = filedialog.askopenfilename(parent=self.window, title="Choose a train script",
                                               filetypes=[("Vehicle script", "*.ini")])
            if not path:
                return
            found = inspect_script(self.doc.game, path)
            if not found or found.wagon != wagon:
                kind = "wagon" if wagon else "locomotive"
                messagebox.showerror("Train script", f"Choose a {kind} script.ini.", parent=self.window)
                return
            change(found.path)

        self.button(row, "…", browse).pack(side="right", padx=(4, 0))
        _combo(row, list(entries), current, lambda name: change(entries[name]), 12).pack(side="left", fill="x", expand=True)
        return row

    def load_widgets(self, parent, car, col, row):
        wagon = car.tag == "wagon"
        info = self.script_info(car) if wagon else None
        enabled = info is None or info.slots
        choices = [DEFAULT, EMPTY] if wagon else [EMPTY]
        choices += [r for r in self.resources if not info or not info.allowed or r in info.allowed]
        inherited = wagon and self.train.get("cargo")
        current = car.get("cargo") or (DEFAULT if wagon and _percentage(car.get("fill", "1")) != "0" else EMPTY)
        fallback = self.train.get("fill", "1") if current == DEFAULT else "1"
        value = _percentage(car.get("fill", fallback))
        skipped = current == DEFAULT and inherited and info and info.allowed and inherited not in info.allowed
        active = enabled and not skipped and current != EMPTY and (current != DEFAULT or inherited)

        def choose(resource):
            car.attrib.pop("cargo", None)
            car.attrib.pop("fill", None)
            if resource == EMPTY and wagon:
                car.set("fill", "0")
            elif resource == EMPTY:
                # Positive percentages without an explicit resource depend on the train's cargo.
                for child in self.train.findall("wagon"):
                    if "cargo" not in child.attrib and _percentage(child.get("fill", "0")) != "0":
                        child.attrib.pop("fill", None)
            elif resource not in (DEFAULT, EMPTY):
                car.set("cargo", resource)
            if wagon:
                self.draw_rows()
            else:
                self.refresh()

        def set_value(text):
            _fill(car, text)
            if not wagon:
                self.draw_rows()

        display = "No visible load" if not enabled else "Default blocked" if skipped else current
        cargo = _combo(parent, choices, display, choose)
        cargo.grid(row=row, column=col, sticky="ew", padx=(0, 8))
        spin = _number(parent, value if active else "0", 100, set_value, step=5)
        spin.grid(row=row, column=col+1, sticky="ew", padx=(0, 8))
        if not active:
            spin.configure(state="disabled")
        if not enabled:
            cargo.configure(state="disabled")

    def refresh(self):
        for widget in self.panel.winfo_children():
            widget.destroy()
        train = self.train
        self.chooser.configure(values=[t.get("id") for t in self.trains])
        self.chooser.set(train.get("id") if train is not None else "")
        self.remove.configure(state="disabled" if train is None else "normal")
        if train is None:
            self.label(self.panel, "Choose + Add train to place a train on a railway.", 11, QUIET).pack(pady=60)
            self.status.config(text="No trains")
            return
        header = tk.Frame(self.panel, bg=PAPER)
        header.pack(fill="x")
        for col, (title, weight) in enumerate([("Locomotive", 5), ("Default cargo", 3), ("Fill %", 1)]):
            header.columnconfigure(col, weight=weight)
            self.label(header, title, 10, INK, True).grid(row=0, column=col, sticky="w")
        self.model(header, train).grid(row=1, column=0, sticky="ew", padx=(0, 12))
        self.load_widgets(header, train, 1, 1)
        route = tk.Frame(self.panel, bg=PAPER)
        route.pack(fill="x", pady=(8, 14))
        routes = {rail: rail for rail in self.rails}
        routes.update({rail+"  ← reverse": rail+":rail_track_0_reverse" for rail in self.rails})
        for i, (key, title) in enumerate([("from", "Start track"), ("to", "End track"),
                                          ("speedKmh", "Speed · km/h"), ("offset", "Rear offset · m")]):
            route.columnconfigure(i, weight=3 if i < 2 else 1)
            self.label(route, title, 10, INK, True).grid(row=0, column=i, sticky="w")
            if i < 2:
                options = routes if not i else {"Start track only": "", **routes}
                raw = train.get(key, "")
                current = next((name for name, value in options.items() if raw == value), raw)
                def choose(name, field=key, choices=options):
                    if choices[name]:
                        train.set(field, choices[name])
                    else:
                        train.attrib.pop(field, None)
                control = _combo(route, list(options), current, choose)
            else:
                control = _number(route, train.get(key, "35" if i == 2 else "0"), 600 if i == 2 else 50000,
                                  lambda text, k=key: train.set(k, text), low=1 if i == 2 else 0)
            control.grid(row=1, column=i, sticky="ew", padx=(0, 8), pady=(3, 0))

        title = tk.Frame(self.panel, bg=PAPER)
        title.pack(fill="x", pady=(4, 6))
        self.label(title, "Wagons", 12, INK, True).pack(side="left")
        self.add = self.button(title, "+ Add wagons", self.add_wagon, "#cceadd")
        self.add.pack(side="right")
        tk.Checkbutton(title, text="List cargo wagons only", variable=self.show_loads, command=self.draw_rows,
                       bg=PAPER, fg=INK, font=("Segoe UI", 10)).pack(side="right", padx=12)
        self.label(title, "Split a group to give one wagon its own load.", 9, QUIET).pack(side="left", padx=12)
        area = tk.Frame(self.panel, bg=PAPER)
        area.pack(fill="both", expand=True)
        self.canvas = tk.Canvas(area, background=PAPER, highlightthickness=0, height=160)
        scroll = ttk.Scrollbar(area, orient="vertical", command=self.canvas.yview)
        scroll.pack(side="right", fill="y")
        self.canvas.configure(yscrollcommand=scroll.set)
        self.canvas.pack(fill="both", expand=True)
        self.rows = tk.Frame(self.canvas, bg=PAPER)
        holder = self.canvas.create_window((0, 0), window=self.rows, anchor="nw")
        self.canvas.bind("<Configure>", lambda e: self.canvas.itemconfigure(holder, width=e.width))
        self.rows.bind("<Configure>", lambda _: self.canvas.configure(scrollregion=self.canvas.bbox("all")))
        self.draw_rows()

    def draw_rows(self):
        for widget in self.rows.winfo_children():
            widget.destroy()
        wagons = self.train.findall("wagon")
        self.count_controls = []
        if not wagons:
            self.label(self.rows, "Using the locomotive’s own formation. Add wagons to replace it.",
                       10, QUIET).grid(row=0, column=0, columnspan=6, pady=20)
        else:
            for i, title in enumerate(("Count", "Wagon model", "Cargo", "Fill %", "Order / split")):
                self.label(self.rows, title, 9, QUIET, True).grid(row=0, column=i, sticky="w")
                self.rows.columnconfigure(i, weight=4 if i == 1 else 2 if i == 2 else 0)
        for i, wagon in enumerate(wagons):
            row = i+1
            def change_count(text, car=wagon):
                car.set("count", text)
                self.total()
            _number(self.rows, wagon.get("count", "1"), 31, change_count, low=1, width=5).grid(
                row=row, column=0, padx=(0, 8), sticky="ew")
            self.model(self.rows, wagon).grid(row=row, column=1, sticky="ew", padx=(0, 8), pady=4)
            self.load_widgets(self.rows, wagon, 2, row)
            actions = tk.Frame(self.rows, bg=PAPER)
            actions.grid(row=row, column=4, sticky="e")
            for title, direction, enabled in (("↑", -1, i > 0), ("↓", 1, i+1 < len(wagons))):
                self.button(actions, title, lambda idx=i, d=direction: self.move(idx, d),
                            state="normal" if enabled else "disabled").pack(side="left", padx=1)
            split = self.button(actions, "Split 1", lambda car=wagon: self.split(car))
            split.pack(side="left", padx=1)
            self.count_controls.append((wagon, split))
            self.button(actions, "Remove", lambda car=wagon: self.drop(car), "#f6e5df", "#893723").pack(side="left", padx=1)
        self.total()

    def total(self):
        total = sum(_count(w) for w, _ in self.count_controls)
        for car, split in self.count_controls:
            split.configure(state="normal" if _count(car) > 1 else "disabled")
        self.add.configure(state="disabled" if total >= 31 else "normal")
        noun = "train" if len(self.trains) == 1 else "trains"
        self.status.config(text=f"{len(self.trains)} {noun}    ·    {total} / 31 custom wagons on this train",
                           fg="#893723" if total > 31 else QUIET)

    def add_wagon(self):
        ET.SubElement(self.train, "wagon", script=self.default_script(True))
        self.draw_rows()
        self.rows.update_idletasks()
        self.canvas.yview_moveto(1)

    def split(self, wagon):
        count = _count(wagon)
        if count < 2:
            return
        single = copy.deepcopy(wagon)
        single.attrib.pop("count", None)
        wagon.set("count", str(count-1))
        self.train.insert(list(self.train).index(wagon)+1, single)
        self.draw_rows()

    def move(self, index, direction):
        wagons = self.train.findall("wagon")
        a, b = (list(self.train).index(wagons[n]) for n in (index, index + direction))
        self.train[a], self.train[b] = self.train[b], self.train[a]
        self.draw_rows()

    def drop(self, car):
        self.train.remove(car)
        self.draw_rows()

    def apply(self):
        try:
            for train in self.trains:
                for car in [train, *train.findall("wagon")]:
                    try:
                        valid = 0 <= float(car.get("fill", "0")) <= 1
                    except ValueError:
                        valid = False
                    if not valid:
                        raise ValueError(f"{train.get('id')} · Enter a fill percentage from 0 to 100.")
            self.changed = self.doc.apply_trains(self.trains)
        except ValueError as error:
            messagebox.showerror("Trains & cargo", str(error), parent=self.window)
            return
        self.window.destroy()
