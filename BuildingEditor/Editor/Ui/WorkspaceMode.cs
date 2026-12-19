namespace WorldOverhaul.BuildingEditor.Ui;

/// <summary>
/// The workspace the mode dock's buttons select: which side panel the mode works in, which
/// Outline category it scrolls to, and (for Mesh) whether the model's nodes are pickable. The
/// buttons map one-to-one to these values; <see cref="EditorWindow.SetMode"/> is what
/// actually switches the workspace. (The palette strip that used to show above the view per mode
/// was removed in UI-R17; the placement tools are armed through <see cref="ToolState"/> only.)
/// </summary>
public enum WorkspaceMode { Mesh, Building, Connections, Assembly, Routing, Construction, Effects, EditIni, Storage, WorldLight, Terrain }
