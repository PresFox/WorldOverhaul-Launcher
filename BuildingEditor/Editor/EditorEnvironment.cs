using WorldOverhaul.BuildingEditor.Sources;

namespace WorldOverhaul.BuildingEditor;

/// <summary>
/// The launcher's hand-over to the editor. <see cref="GameRoot"/> is the selected game installation.
/// <see cref="WorkshopItems"/> is the launcher's live or cached Steam inventory mapped to
/// <see cref="WorkshopInventoryItem"/> (Id, State, Folder); a null delegate means the editor reads
/// the cache file itself (or, when that is absent, scans the workshop content folder), and a
/// delegate that returns null falls back the same way. <see cref="Log"/> becomes
/// <see cref="EditorLog.Sink"/>. <see cref="WorkshopCachePath"/> overrides the default cache path.
/// </summary>
public sealed record EditorEnvironment(
    string GameRoot,
    Func<IReadOnlyList<WorkshopInventoryItem>?>? WorkshopItems = null,
    Action<string>? Log = null,
    string? WorkshopCachePath = null);
