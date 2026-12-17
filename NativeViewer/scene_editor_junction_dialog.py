"""Compact settings dialog for a scene road junction."""

from __future__ import annotations

import copy
import tkinter as tk
from tkinter import messagebox

from scene_editor_junction_map import draw_junction
from scene_editor_map import View

INK = "#172f32"
QUIET = "#496364"
PAPER = "#f7f9f6"
MINT = "#9ae4bd"
FONT = "Segoe UI"


def _label(parent, text, size=10, color=INK, bold=False, **options):
    return tk.Label(parent, text=text, font=(FONT, size, "bold" if bold else "normal"),
                    fg=color, bg=parent["bg"], anchor="w", justify="left", **options)


def open_junction_dialog(editor, element, pending=None):
    """Open a modal junction-light editor for one junction XML element."""
    root = editor.root
    junction_type = element.get("type")
    asset = next((a for a in editor.assets["road"] if a.value == element.get("definition")), None)
    road_name = asset.label if asset else "Road junction"
    enabled_now = element.get("trafficLights") == "true"
    phase_now = element.get("green", "main")
    width = asset.width if asset and asset.width else 9.2
    view = View(float(element.get("length", 100)), 328, 184,
                x=float(element.get("x", 0)), z=float(element.get("z", 0)))

    window = tk.Toplevel(root, bg=PAPER)
    window.title("Junction settings")
    window.transient(root)
    window.resizable(False, False)
    panel = tk.Frame(window, bg=PAPER, padx=18, pady=14)
    panel.pack(fill="both", expand=True)
    _label(panel, f"{junction_type}-junction", 13, INK, True).pack(fill="x")
    _label(panel, road_name, 9, QUIET).pack(fill="x", pady=(2, 8))

    preview_row = tk.Frame(panel, bg="#203638", height=184, width=328)
    preview_row.pack(fill="x", pady=(0, 10))
    preview_row.pack_propagate(False)
    preview = tk.Canvas(preview_row, bg="#203638", highlightthickness=0, width=328, height=184)
    preview.pack(fill="both", expand=True)

    enabled = tk.BooleanVar(window, value=enabled_now)
    green = tk.StringVar(window, value=phase_now)
    check = tk.Checkbutton(panel, text="Traffic lights", variable=enabled, bg=PAPER, fg=INK,
                           activebackground=PAPER, selectcolor="#dfe9e3", font=(FONT, 10, "bold"))
    check.pack(anchor="w")

    options = tk.Frame(panel, bg=PAPER)
    options.pack(fill="x", pady=(3, 0))
    radios = []
    for value, text in (("main", "Main road green"), ("side", "Side road green"), ("none", "All red")):
        radio = tk.Radiobutton(options, text=text, value=value, variable=green, bg=PAPER,
                               fg=INK, activebackground=PAPER, selectcolor="#dfe9e3",
                               font=(FONT, 10), anchor="w", padx=3)
        radio.pack(anchor="w", fill="x")
        radios.append(radio)
    _label(panel,
           "The lights stay in this phase during playback.",
           9, QUIET, wraplength=320).pack(fill="x", pady=(5, 0))

    def refresh_preview(*_):
        candidate = copy.deepcopy(element)
        candidate.set("trafficLights", "true" if enabled.get() else "false")
        candidate.set("green", green.get() if enabled.get() else "none")
        preview.delete("all")
        view.width = max(328, preview.winfo_width())
        draw_junction(preview, view, candidate, width)
        state = "normal" if enabled.get() else "disabled"
        for radio in radios:
            radio.configure(state=state)

    enabled.trace_add("write", refresh_preview)
    green.trace_add("write", refresh_preview)
    preview.bind("<Configure>", refresh_preview)
    refresh_preview()

    buttons = tk.Frame(panel, bg=PAPER)
    buttons.pack(fill="x", pady=(12, 0))

    def close():
        try:
            window.grab_release()
        except tk.TclError:
            pass
        window.destroy()

    def apply():
        try:
            if pending is None:
                editor.doc.set_junction_lights(element, enabled.get(), green.get())
            else:
                editor.doc.make_junction(pending.centre, editor.widths, enabled.get(), green.get())
        except (OSError, ValueError) as error:
            messagebox.showerror("Could not update junction", str(error), parent=window)
            return
        editor.draw()
        phase = {"main": "Main road green", "side": "Side road green", "none": "All red"}[green.get()]
        editor.message.config(text=(phase if enabled.get() else "Traffic lights off") + "  ·  F5 to preview")
        close()

    tk.Button(buttons, text="Cancel", command=close, bg="#e4ece8", fg=INK, bd=0,
              padx=12, pady=7, cursor="hand2", font=(FONT, 10, "bold")).pack(side="right", padx=(6, 0))
    tk.Button(buttons, text="Apply" if pending is None else "Create junction", command=apply, bg=MINT, fg=INK, bd=0,
              padx=14, pady=7, cursor="hand2", font=(FONT, 10, "bold")).pack(side="right")
    window.bind("<Escape>", lambda _: close())
    window.bind("<Return>", lambda _: apply())
    window.protocol("WM_DELETE_WINDOW", close)
    window.update_idletasks()
    x = root.winfo_rootx() + max(0, (root.winfo_width() - window.winfo_width()) // 2)
    y = root.winfo_rooty() + max(0, (root.winfo_height() - window.winfo_height()) // 2)
    window.geometry(f"+{x}+{y}")
    window.grab_set()
    window.focus_set()
    return window
