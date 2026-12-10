using System.Numerics;
using System.Text.Json.Nodes;
using WorldOverhaul.BuildingEditor.Formats;

namespace WorldOverhaul.Injector;

internal sealed partial class AssemblyDraft
{
    readonly Dictionary<(JsonObject Owner, string Key), JunctionPartPosition> junctionPositions = new();
    readonly HashSet<string> positionedModels = new(StringComparer.OrdinalIgnoreCase);

    internal JunctionPartPosition JunctionPlacement(AssemblyPart part)
    {
        var key = (part.ModelOwner!, part.ModelKey!);
        if (!junctionPositions.TryGetValue(key, out var position) || position.BoundModel != part.Model)
            junctionPositions[key] = position = new(this, part);
        return position;
    }

    internal sealed class JunctionPartPosition
    {
        readonly AssemblyDraft draft;
        readonly AssemblyPart part;
        readonly string? originalModel;
        readonly JsonArray? originalVector;
        readonly Vector3 initial;
        readonly byte[]? source;
        bool IsSign => part.ModelKey == "model";
        string VectorKey => IsSign ? "offset" : "light_model_center";
        internal string? BoundModel { get; private set; }
        internal string? DisabledReason { get; }
        internal Vector3 Position { get; private set; }

        internal JunctionPartPosition(AssemblyDraft draft, AssemblyPart part)
        {
            this.draft = draft;
            this.part = part;
            BoundModel = originalModel = part.Model;
            try
            {
                if (IsSign || part.ModelKey == "light_model" && part.ModelOwner!.ContainsKey(VectorKey))
                {
                    if (part.ModelOwner![VectorKey] is not JsonArray { Count: 3 } vector)
                        throw new InvalidDataException("This placement needs an X, Y and Z coordinate.");
                    originalVector = (JsonArray)vector.DeepClone();
                    var value = new Vector3();
                    for (int i = 0; i < 3; i++)
                        value[i] = (float)JunctionSignalsEditor.Number(vector[i], VectorKey);
                    if (IsSign) initial = Position = value;
                }
                if (!draft.Exists(originalModel)) DisabledReason = "Choose a model to edit its position.";
                else if (!IsSign)
                {
                    source = draft.pending.TryGetValue(originalModel!, out var staged) ? staged :
                        draft.OriginalFiles[originalModel!.Replace('/', Path.DirectorySeparatorChar)];
                    var mesh = NmfReader.Read(source, originalModel!);
                    initial = Position = mesh.Origin;
                    if (!mesh.CanTranslateOrigin) DisabledReason = "This model requires editable static geometry.";
                }
                if (!LightModelPlacement.Representable(Position)) DisabledReason = "These model coordinates exceed the input range.";
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or OverflowException)
            {
                DisabledReason = ex.Message;
            }
        }

        internal void SetPosition(Vector3 target)
        {
            if (DisabledReason != null) throw new InvalidDataException(DisabledReason);
            if (!LightModelPlacement.Representable(target)) throw new InvalidDataException("Enter finite model coordinates.");
            if (target == Position) return;
            var delta = target - initial;
            var vector = originalVector?.DeepClone().AsArray();
            if (vector != null)
                for (int i = 0; i < 3; i++)
                {
                    if (target[i] == initial[i]) continue;
                    double value = IsSign ? target[i] : JunctionSignalsEditor.Number(vector[i], VectorKey) + delta[i];
                    if (Math.Abs(value) > float.MaxValue) throw new InvalidDataException("The lamp centre would exceed the model coordinate range.");
                    vector[i] = value;
                }
            if (!IsSign)
            {
                // Each edit starts from the same NMF. This keeps other parts and eras
                // sharing the authored file untouched and makes resetting exact.
                string path = originalModel!;
                if (delta != Vector3.Zero)
                {
                    byte[] moved = NmfReader.TranslateStatic(source!, delta, path);
                    path = AssetName(moved, "") + "/" + Path.GetFileName(path);
                    if (draft.positionedModels.Contains(path)) draft.pending[path] = moved;
                    else
                    {
                        draft.Stage(path, moved);
                        draft.positionedModels.Add(path);
                        draft.replacements.Track([path]);
                    }
                }
                string previous = BoundModel!;
                part.ModelOwner![part.ModelKey!] = BoundModel = path;
                // In-flight previews hold an immutable scratch path. Keep that file
                // available but release its potentially large byte array between edits.
                if (previous != originalModel && !draft.junctionPositions.Values.Any(other =>
                        other.BoundModel == previous || other.originalModel == previous))
                    draft.pending.Remove(previous);
            }
            // When no explicit lens datum exists the runtime uses the moved head's bounds.
            if (vector != null) part.ModelOwner![VectorKey] = vector;
            Position = target;
        }
    }
}
