"""Double-click to start the NativeViewer scene editor with the installed Python."""
import sys
import tkinter as tk
from tkinter import messagebox

sys.dont_write_bytecode = True
try:
    from scene_editor import main
    main()
except Exception as error:
    root = tk.Tk()
    root.withdraw()
    messagebox.showerror("WorldOverhaul Scene Editor", str(error), parent=root)
    root.destroy()
