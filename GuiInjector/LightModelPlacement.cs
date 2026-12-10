using System.Numerics;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using WorldOverhaul.BuildingEditor.Formats;

namespace WorldOverhaul.Injector;

internal static class LightModelPlacement
{
    internal const string Key = "editor_model_placement";
    internal sealed record ModelInfo(Vector3 Origin, bool Editable);

    static ModelInfo Inspect(RoadContentDraft appearance)
    {
        if (appearance.LightModelInfo is {} cached) return cached;
        if (!string.IsNullOrEmpty(appearance.ModelPath))
        {
            try
            {
                var mesh = NmfReader.Read(appearance.ModelPath);
                return appearance.LightModelInfo = new(mesh.Origin, Representable(mesh.Origin) && mesh.CanTranslateOrigin);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or NotSupportedException or OverflowException)
            {
                // The normal model picker and viewer report the file error.
            }
        }
        return appearance.LightModelInfo = new(Vector3.Zero, false);
    }

    internal static bool Representable(Vector3 position)
    {
        // Decimal UI inputs cannot represent the full range of a float.
        const double max = (double)decimal.MaxValue;
        return Math.Abs((double)position.X) < max && Math.Abs((double)position.Y) < max && Math.Abs((double)position.Z) < max;
    }

    internal static bool CanEdit(RoadContentDraft appearance) => Inspect(appearance).Editable;
    internal static Vector3 Position(RoadContentDraft appearance) => appearance.PendingModelOrigin ?? Inspect(appearance).Origin;

    // Infrastructure's independent road placement adjustment applies equally
    // to the pole and emitters. It is not part of the authored NMF origin.
    internal static float RuntimeHeight(RoadContentDraft appearance) => (float)Coordinate(appearance.Data, "verticalOffset");

    static double Coordinate(JsonObject data, string key)
    {
        double value = data[key]?.Deserialize<double>() ?? 0;
        if (!double.IsFinite(value) || Math.Abs(value) > 1000)
            throw new InvalidDataException("Light coordinates must be between −1000 and 1000 metres.");
        return value;
    }

    static bool UsesPublishedMesh(RoadContentDraft a) => a.AssetSource is {} source
        && string.Equals(a.ModelPath, Configuration.Within(source.Folder, source.Data["model"]!.GetValue<string>()),
            StringComparison.OrdinalIgnoreCase);

    internal static Vector3 MeshShift(RoadContentDraft appearance) =>
        appearance.PendingModelOrigin is {} target ? target - Inspect(appearance).Origin : Vector3.Zero;

    internal static void SetPosition(RoadContentDraft appearance, Vector3 target)
    {
        var info = Inspect(appearance);
        if (!info.Editable) throw new InvalidDataException("Choose a static model with an editable origin.");
        var previous = Position(appearance);
        if (previous == target) return;
        if (!Representable(target)) throw new InvalidDataException("Enter finite model coordinates.");

        var lamps = appearance.Data["lamps"]?.AsArray().OfType<JsonObject>().ToArray() ?? [];
        // Check the whole move before changing any lamp. Adding in double keeps
        // small unedited offset components at their original JSON precision.
        var changes = new List<(JsonObject Lamp, string Key, double Value)>();
        string[] axes = ["offset_x", "offset_y", "offset_z"];
        foreach (var lamp in lamps)
            for (int i = 0; i < axes.Length; ++i)
            {
                double delta = (double)target[i] - previous[i];
                if (delta == 0) continue;
                double result = Coordinate(lamp, axes[i]) + delta;
                if (Math.Abs(result) > 1000)
                    throw new InvalidDataException("This move would put a lamp outside the supported range of −1000 to 1000 metres.");
                changes.Add((lamp, axes[i], result));
            }
        foreach (var change in changes) change.Lamp[change.Key] = change.Value;
        appearance.PendingModelOrigin = target == info.Origin ? null : target;
    }

    internal static void Pack(RoadContentDraft a, JsonObject data, Dictionary<string,byte[]> assets, string modelName)
    {
        bool published = UsesPublishedMesh(a);
        if (!published) data.Remove(Key);
        if (a.PendingModelOrigin is not {} target) return;
        byte[] source = assets[modelName];
        var metadata = published ? a.AssetSource!.Data[Key] as JsonObject : null;
        // The previous editor baked X/Z without moving the NMF pivot and kept Y
        // in verticalOffset. Its published mesh is the visual baseline for the
        // first actual origin edit. Opening/resaving an old entry changes neither.
        if (metadata is not null && !metadata.ContainsKey("x") && !metadata.ContainsKey("z")
            && metadata["source_hash"] is JsonValue original)
        {
            string hash = original.GetValue<string>();
            if (hash.Length != 64 || !hash.All(char.IsAsciiHexDigit)) throw new InvalidDataException("Invalid light model source hash.");
            string key = SourceName(hash).Replace('/', Path.DirectorySeparatorChar);
            var snapshot = a.CopySource != null ? a.CopiedFiles : a.OriginalFiles;
            if (!snapshot.TryGetValue(key, out source!) || !Convert.ToHexString(SHA256.HashData(source)).Equals(hash, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("The original light model is missing or has changed. Choose the model again.");
        }
        Vector3 delta = target - NmfReader.Read(source, a.ModelPath).Origin;
        if (delta == Vector3.Zero)
        {
            data.Remove(Key);
            assets[modelName] = source;
            return;
        }
        assets[modelName] = NmfReader.TranslateStatic(source, delta, a.ModelPath);
        string digest = Convert.ToHexString(SHA256.HashData(source)).ToLowerInvariant();
        assets[SourceName(digest)] = source;
        data[Key] = new JsonObject { ["source_hash"] = digest };
    }

    static string SourceName(string hash) => "_editor/light-models/" + hash.ToLowerInvariant() + ".nmf";
}
