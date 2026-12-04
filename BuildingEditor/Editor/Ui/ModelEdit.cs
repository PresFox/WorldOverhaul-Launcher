using WorldOverhaul.BuildingEditor.Formats;

namespace WorldOverhaul.BuildingEditor.Ui;

/// <summary>
/// The loaded model and the one currently shown in Mesh mode. A rotation or scale builds a new
/// <see cref="SceneModel"/> and keeps the loaded one untouched, so "Reset model" can always restore
/// it and Save knows whether the model was transformed. Reference equality is the dirty test: the
/// loaded and current model are the same instance until a transform builds a replacement.
/// </summary>
public sealed class ModelEdit
{
    public ModelEdit(SceneModel loaded)
    {
        ArgumentNullException.ThrowIfNull(loaded);
        Loaded = loaded;
        Current = loaded;
    }

    /// <summary>The model as it was loaded from disk.</summary>
    public SceneModel Loaded { get; private set; }

    /// <summary>The model the viewport currently shows (a transformed copy once edited).</summary>
    public SceneModel Current { get; private set; }

    public bool IsDirty => !ReferenceEquals(Loaded, Current);

    public void SetCurrent(SceneModel current) => Current = current;

    public void Reset() => Current = Loaded;

    /// <summary>Records <paramref name="saved"/> as both the loaded and current model, clearing the
    /// dirty flag after a save wrote the transformed model back to disk.</summary>
    public void MarkSaved(SceneModel saved) { Loaded = saved; Current = saved; }
}
