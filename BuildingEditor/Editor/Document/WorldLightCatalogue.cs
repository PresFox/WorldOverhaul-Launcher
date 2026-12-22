using System.Collections.ObjectModel;
using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.Json;

namespace WorldOverhaul.BuildingEditor.Document;

public enum WorldLightEra { Default, Old, Mid, Late }
public enum WorldLightShape { Point, Spot, Flood }
public enum WorldLightSize { Small, Medium, Large, Tiny, Bulb }
public enum WorldLightMount { Fixed, Pan, PanRotate }
public enum WorldLightSurface { Wall, Horizontal, Ground }

public readonly record struct WorldLightTurnLimit(float Min, float Max, float Default)
{
    public float Hold(float angle)
    {
        if (Max - Min < 360f) return Math.Clamp(angle, Min, Max);
        float turn = (angle - Min) % 360f;
        return Min + (turn < 0f ? turn + 360f : turn);
    }
}

public sealed record WorldLightVariant(
    WorldLightEra Era, string ModelPath, string MaterialPath, string? PreviewPath,
    IReadOnlyList<string> TexturePaths, float? HorizontalAngle, float? VerticalAngle,
    WorldLightTurnLimit? Yaw, WorldLightTurnLimit? Pitch)
{
    internal IReadOnlyList<WorldLightPart> Parts { get; init; } = [];
    internal IReadOnlyList<WorldLightEmitter> Emitters { get; init; } = [];
    internal WorldLightEmitter? Emitter
    {
        get => Emitters.FirstOrDefault();
        init => Emitters = value == null ? [] : [value];
    }
    internal string? MountingNode { get; init; }
    internal Vector3 MountPoint { get; init; }
    internal Vector3 MountNormal { get; init; } = Vector3.UnitY;
}

internal enum WorldLightTurnAxis { Yaw, Pitch }
internal sealed record WorldLightMotion(WorldLightTurnAxis Axis, Vector3 Pivot, WorldLightTurnLimit Limit)
{
    internal Vector3 AxisVector { get; init; } = Axis == WorldLightTurnAxis.Yaw ? Vector3.UnitY : Vector3.UnitX;
}
internal sealed record WorldLightPart(string Node, string? Parent, WorldLightMotion? Motion);
internal sealed record WorldLightEmitter(string Part, Vector3 Offset, Vector3? Direction, Vector3? Up,
    float ApertureWidth, float ApertureHeight, float? HorizontalAngle = null, float? VerticalAngle = null);

public sealed record WorldLightFixture(
    string Id, string Name, WorldLightShape Shape, WorldLightSize Size, WorldLightMount Mount,
    WorldLightSurface Surface, IReadOnlyDictionary<WorldLightEra, WorldLightVariant> Variants)
{
    public WorldLightVariant? GetVariant(WorldLightEra era) =>
        Variants.GetValueOrDefault(era) ?? Variants.GetValueOrDefault(WorldLightEra.Default);
}

public sealed record WorldLightSettings(
    float SmallMaximumStrength = 4000f, float MediumMaximumStrength = 8000f, float LargeMaximumStrength = 12000f,
    float OldEraLimiter = 50f, float MidEraLimiter = 25f, float LateEraLimiter = 0f,
    float FarLightMaximumStrength = WorldLightSettings.MaximumFarStrength, float TinyMaximumStrength = 600f)
{
    public const float MaximumAuthoredStrength = 12000f;
    public const float MaximumFarStrength = 300000f;
    public const float MaximumBulbStrength = 50f;

    public float MaximumStrength(WorldLightSize size, WorldLightEra era, bool farLight = false)
    {
        if (size == WorldLightSize.Bulb) return MaximumBulbStrength;
        float maximum = farLight ? FarLightMaximumStrength : size switch
        {
            WorldLightSize.Tiny => TinyMaximumStrength,
            WorldLightSize.Small => SmallMaximumStrength,
            WorldLightSize.Medium => MediumMaximumStrength,
            _ => LargeMaximumStrength,
        };
        float reduction = era switch
        {
            WorldLightEra.Old => OldEraLimiter,
            WorldLightEra.Mid => MidEraLimiter,
            WorldLightEra.Late => LateEraLimiter,
            _ => 0f,
        };
        return maximum * (100f - reduction) / 100f;
    }

    // worldLight saves a percentage at construction, then applies it to the new
    // maximum at each era change. Even a zero placement cap counts as full.
    public float PlacementPercent(float authoredStrength, WorldLightSize size, WorldLightEra placed, bool farLight = false)
    {
        float cap = MaximumStrength(size, placed, farLight);
        return authoredStrength < cap ? Math.Max(0, authoredStrength) / cap * 100f : 100f;
    }

    // Both a toggle and a full world far list retain each lamp's own percentage.
    internal WorldLightLamp WithFarLight(WorldLightLamp lamp, WorldLightSize size, WorldLightEra placed, bool farLight)
    {
        if (size == WorldLightSize.Bulb) farLight = false;
        if (lamp.FarLight == farLight) return lamp;
        float percent = PlacementPercent(lamp.Strength, size, placed, lamp.FarLight);
        return lamp with { FarLight = farLight, Strength = MaximumStrength(size, placed, farLight) * (percent / 100f) };
    }

    public float EffectiveStrength(float authoredStrength, WorldLightSize size, WorldLightEra era, bool farLight = false) =>
        Math.Clamp(authoredStrength, 0f, MaximumStrength(size, era, farLight));

    public float EffectiveStrength(float authoredStrength, WorldLightSize size, WorldLightEra era, WorldLightEra placed,
        bool farLight = false) =>
        placed == era ? EffectiveStrength(authoredStrength, size, era, farLight) :
        PlacementPercent(authoredStrength, size, placed, farLight) / 100f * MaximumStrength(size, era, farLight);
}

/// <summary>Editor metadata read from the selected game's installed WorldLight files.</summary>
public sealed class WorldLightCatalogue
{
    private const int MaximumCatalogueBytes = 16 * 1024 * 1024;
    private static readonly (WorldLightEra Era, string Key)[] EraKeys =
        [(WorldLightEra.Default, "default"), (WorldLightEra.Old, "old"), (WorldLightEra.Mid, "mid"), (WorldLightEra.Late, "late")];
    private static readonly (string Name, float Maximum)[] SettingKeys =
    [
        ("smallMaxStrength", WorldLightSettings.MaximumAuthoredStrength),
        ("midMaxStrength", WorldLightSettings.MaximumAuthoredStrength),
        ("largeMaxStrength", WorldLightSettings.MaximumAuthoredStrength),
        ("oldEraLimiter", 100f), ("midEraLimiter", 100f), ("lateEraLimiter", 100f),
        ("farlightMaxStrength", WorldLightSettings.MaximumFarStrength),
        ("tinyMaxStrength", WorldLightSettings.MaximumAuthoredStrength),
    ];

    private Dictionary<string, WorldLightFixture> _byId = new(StringComparer.OrdinalIgnoreCase);
    private readonly string? _settingsPath;
    private readonly string? _fixtureFolder;
    private (DateTime Written, long Length)? _loaded;
    private string? _reloadWarning;
    private IReadOnlyList<string> _fixtureWarnings = [];

    private WorldLightCatalogue(string? install, string? error = null)
    {
        Error = error;
        if (install == null) return;
        Installed = true;
        _settingsPath = Path.Combine(install, "config", "worldlight", "settings.ini");
        _fixtureFolder = Path.Combine(install, "vfx", "worldlight", "content", "lightfixtures");
        ReloadFixtures();
    }

    public bool Installed { get; }
    public string? Error { get; private set; }
    public WorldLightSettings Settings { get; private set; } = new();
    public IReadOnlyList<WorldLightFixture> Fixtures { get; private set; } = [];
    public IReadOnlyList<string> Warnings { get; private set; } = [];

    internal void ReloadSettings()
    {
        var warnings = new List<string>();
        if (_reloadWarning != null) warnings.Add(_reloadWarning);
        if (_settingsPath != null) Settings = LoadSettings(_settingsPath, warnings);
        warnings.AddRange(_fixtureWarnings);
        Warnings = warnings.AsReadOnly();
    }

    public WorldLightFixture? Find(string id) => _byId.GetValueOrDefault(id);

    public static WorldLightCatalogue Load(string gameRoot)
    {
        string install;
        try
        {
            if (string.IsNullOrWhiteSpace(gameRoot)) return new(null);
            install = Path.Combine(Path.GetFullPath(gameRoot), "WorldOverhaul");
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException)
        {
            return new(null, "The selected game path is invalid. " + ex.Message);
        }

        return new(File.Exists(Path.Combine(install, "bin", "wo_worldlight.dll")) ? install : null);
    }

    // A catalogue update can arrive while a building is open. Publish the new list
    // and lookup together, and keep the last working snapshot during a partial write.
    internal bool ReloadFixtures(bool force = false)
    {
        if (_fixtureFolder == null) return false;
        try
        {
            var file = new FileInfo(Path.Combine(_fixtureFolder, "lightfixtures.json"));
            var stamp = (file.LastWriteTimeUtc, file.Length);
            if (!force && _loaded == stamp && _reloadWarning == null) return false;
            var warnings = new List<string>();
            var fixtures = ReadCatalogue(file, warnings);
            if (fixtures.Count == 0) warnings.Add("lightfixtures.json contains no usable models. Only bare bulbs are available.");
            fixtures.Add(BareFixture());
            _byId = fixtures.ToDictionary(fixture => fixture.Id, StringComparer.OrdinalIgnoreCase);
            Fixtures = fixtures.AsReadOnly();
            _fixtureWarnings = warnings.AsReadOnly();
            _loaded = stamp;
            Error = _reloadWarning = null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or JsonException
            or InvalidOperationException)
        {
            string message = "Unable to read lightfixtures.json. " + ex.Message;
            if (_loaded != null) message = "Keeping the previous fixture catalogue. " + message;
            if (!force && message == (Error ?? _reloadWarning)) return false;
            if (_loaded == null) Error = message;
            else _reloadWarning = message;
        }
        ReloadSettings();
        return true;
    }

    // worldLight reserves NONE for an unmodelled point lamp. Its emitter follows the building directly.
    private static WorldLightFixture BareFixture()
    {
        var bulb = new WorldLightVariant(WorldLightEra.Default, "", "", null, [], null, null, null, null)
        {
            Emitters = [new("", Vector3.Zero, null, null, 0, 0)],
        };
        return new("NONE", "Bulb lamp", WorldLightShape.Point, WorldLightSize.Bulb, WorldLightMount.Fixed,
            WorldLightSurface.Horizontal, new ReadOnlyDictionary<WorldLightEra, WorldLightVariant>(
                new Dictionary<WorldLightEra, WorldLightVariant> { [WorldLightEra.Default] = bulb }));
    }

    private static WorldLightSettings LoadSettings(string path, List<string> warnings)
    {
        var defaults = new WorldLightSettings();
        float[] values = [defaults.SmallMaximumStrength, defaults.MediumMaximumStrength, defaults.LargeMaximumStrength,
            defaults.OldEraLimiter, defaults.MidEraLimiter, defaults.LateEraLimiter, defaults.FarLightMaximumStrength,
            defaults.TinyMaximumStrength];
        string text;
        try
        {
            // Decode as UTF-8 only. The native reader skips a UTF-8 BOM and splits only on LF.
            text = Encoding.UTF8.GetString(File.ReadAllBytes(path));
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return defaults;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            warnings.Add("WorldLight settings could not be read. The default settings apply. " + ex.Message);
            return defaults;
        }

        if (text.StartsWith('\uFEFF')) text = text[1..];
        var seen = new bool[SettingKeys.Length];
        int lineNumber = 0;
        foreach (string raw in text.Split('\n'))
        {
            lineNumber++;
            string line = raw.Trim(' ', '\t', '\r');
            if (line.Length == 0 || line[0] == '#') continue;

            int equals = line.IndexOf('=');
            if (equals < 0)
            {
                warnings.Add($"WorldLight settings line {lineNumber} must use key=value.");
                continue;
            }
            string key = line[..equals].Trim(' ', '\t', '\r');
            int index = Array.FindIndex(SettingKeys, setting => setting.Name.Equals(key, StringComparison.OrdinalIgnoreCase));
            if (index < 0 || seen[index])
            {
                warnings.Add(index < 0
                    ? $"WorldLight settings line {lineNumber} has unknown key '{key}'."
                    : $"WorldLight settings line {lineNumber} repeats '{SettingKeys[index].Name}'. The first entry applies.");
                continue;
            }

            seen[index] = true;
            string word = line[(equals + 1)..].Trim(' ', '\t', '\r');
            var (name, maximum) = SettingKeys[index];
            // from_chars accepts a signed exponent, but accepts only a minus sign at the start.
            const NumberStyles style = NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent;
            if (word.Any(c => c is not (>= '0' and <= '9' or '-' or '+' or '.' or 'e' or 'E')) || word.StartsWith('+') ||
                !float.TryParse(word, style, CultureInfo.InvariantCulture, out float value) ||
                !(value >= 0f && value <= maximum) || (value == 0f && HasNonzeroSignificand(word)))
            {
                warnings.Add($"WorldLight settings line {lineNumber} needs a value from 0 to {maximum} for '{name}'. The default applies.");
                continue;
            }
            values[index] = value;
        }
        return new(values[0], values[1], values[2], values[3], values[4], values[5], values[6], values[7]);
    }

    private static bool HasNonzeroSignificand(string word)
    {
        foreach (char character in word)
        {
            if (character is 'e' or 'E') break;
            if (character is >= '1' and <= '9') return true;
        }
        return false;
    }

    private static List<WorldLightFixture> ReadCatalogue(FileInfo file, List<string> warnings)
    {
        string folder = file.DirectoryName!;
        using var stream = file.OpenRead();
        long length = stream.Length;
        if (length > MaximumCatalogueBytes) throw new InvalidDataException("The catalogue exceeds 16 MB.");
        var bytes = new byte[(int)length];
        stream.ReadExactly(bytes);
        ReadOnlyMemory<byte> json = bytes;
        if (bytes.AsSpan().StartsWith("\uFEFF"u8)) json = json[3..];
        using var document = JsonDocument.Parse(json);
        JsonElement root = document.RootElement;
        RejectDuplicateMembers(root);
        if (!Property(root, "schemaVersion", JsonValueKind.Number).TryGetInt32(out int version) || version != 2)
            throw new InvalidDataException("Expected catalogue schemaVersion 2.");

        var fixtures = new List<WorldLightFixture>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int index = 0;
        foreach (JsonElement entry in ArrayProperty(root, "fixtures"))
        {
            string label = $"Fixture {++index}";
            try
            {
                string id = StringProperty(entry, "id");
                if (!IsWord(id)) throw new InvalidDataException("Expected an ID of up to 63 lowercase letters, digits or underscores.");
                label = id;
                if (id == "none") throw new InvalidDataException("NONE is reserved for bare bulbs.");
                if (!seen.Add(id)) throw new InvalidDataException("This ID repeats an earlier entry.");
                fixtures.Add(ReadFixture(entry, id, folder, warnings));
            }
            catch (InvalidDataException ex)
            {
                warnings.Add($"{label}: {ex.Message}");
            }
        }
        return fixtures;
    }

    private static WorldLightFixture ReadFixture(JsonElement entry, string id, string folder, List<string> warnings)
    {
        string name = StringProperty(entry, "name");
        var shape = StringProperty(entry, "type") switch
        {
            "point" => WorldLightShape.Point,
            "spot" => WorldLightShape.Spot,
            "rect" => WorldLightShape.Flood,
            _ => throw new InvalidDataException("Unknown fixture type."),
        };
        var size = StringProperty(entry, "sizeCategory") switch
        {
            "tiny" => WorldLightSize.Tiny,
            "small" => WorldLightSize.Small,
            "medium" => WorldLightSize.Medium,
            "large" => WorldLightSize.Large,
            _ => throw new InvalidDataException("Unknown fixture sizeCategory."),
        };
        var mount = StringProperty(entry, "mountType") switch
        {
            "fixed" => WorldLightMount.Fixed,
            "pan" => WorldLightMount.Pan,
            "pan_rotate" => WorldLightMount.PanRotate,
            _ => throw new InvalidDataException("Unknown fixture mountType."),
        };
        string? mountingNode = StringProperty(entry, "mountingNode");
        if (mountingNode == "none") mountingNode = null;
        string directory = ResolvePath(folder, StringProperty(entry, "asset_directory"), "asset_directory");
        JsonElement eras = Property(entry, "era", JsonValueKind.Object);
        var variants = new Dictionary<WorldLightEra, WorldLightVariant>();
        foreach (var (era, key) in EraKeys)
        {
            if (!eras.TryGetProperty(key, out JsonElement variant)) continue;
            try
            {
                variants.Add(era, ReadVariant(variant, era, shape, mount, mountingNode, directory, $"{id}/{key}", warnings));
            }
            catch (InvalidDataException ex)
            {
                warnings.Add($"{id}/{key}: {ex.Message}");
            }
        }
        if (variants.Count == 0) throw new InvalidDataException("This fixture has no usable era models.");
        var surface = mountingNode == null ? WorldLightSurface.Ground :
            Math.Abs(variants.Values.First().MountNormal.Y) < 0.5f ? WorldLightSurface.Wall : WorldLightSurface.Horizontal;
        return new(id, name, shape, size, mount, surface,
            new ReadOnlyDictionary<WorldLightEra, WorldLightVariant>(variants));
    }

    private static WorldLightVariant ReadVariant(JsonElement variant, WorldLightEra era, WorldLightShape shape,
        WorldLightMount mount, string? mountingNode, string directory, string label, List<string> warnings)
    {
        string model = AssetPath(directory, Property(variant, "model"), "model", ".nmf");
        string material = AssetPath(directory, Property(variant, "material"), "material", ".mtl");
        if (!string.Equals(Path.GetDirectoryName(model), Path.GetDirectoryName(material), StringComparison.Ordinal))
            throw new InvalidDataException("Model and material must be in the same folder.");
        string? preview = AssetPath(directory, Property(variant, "preview"), "preview", ".png");
        // Catalogue v2 leaves the texture references to the material.
        foreach (string file in new[] { model, material })
            if (!File.Exists(file)) throw new InvalidDataException($"Missing file '{Path.GetRelativePath(directory, file)}'.");

        JsonElement clearance = Property(variant, "clearance", JsonValueKind.Object);
        Vector3 mountPoint = Vector(clearance, "attachmentPlanePointM");
        Vector3 mountNormal = Direction(clearance, "attachmentPlaneNormal");
        if (Number(clearance, "minOpticalClearanceM") < 0)
            throw new InvalidDataException("Minimum optical clearance cannot be negative.");
        var emitters = new List<WorldLightEmitter>();
        var usedParts = new HashSet<string>(StringComparer.Ordinal);
        foreach (JsonElement row in ArrayProperty(variant, "emitters"))
        {
            var emitter = ReadEmitter(row, shape);
            if (!usedParts.Add(emitter.Part))
                throw new InvalidDataException($"Part '{emitter.Part}' has more than one emitter.");
            emitters.Add(emitter);
        }
        if (emitters.Count == 0) throw new InvalidDataException("A fixture needs at least one emitter.");
        var (parts, yaw, pitch) = ReadParts(variant, emitters, mount, mountingNode);
        if (!File.Exists(preview))
        {
            warnings.Add($"{label}: Missing preview '{Path.GetRelativePath(directory, preview)}'.");
            preview = null;
        }
        return new(era, model, material, preview, [], emitters[0].HorizontalAngle, emitters[0].VerticalAngle, yaw, pitch)
        {
            Parts = parts,
            Emitters = emitters.AsReadOnly(),
            MountingNode = mountingNode,
            MountPoint = mountPoint,
            MountNormal = mountNormal,
        };
    }

    private static (IReadOnlyList<WorldLightPart> Parts, WorldLightTurnLimit? Yaw, WorldLightTurnLimit? Pitch) ReadParts(
        JsonElement variant, IReadOnlyList<WorldLightEmitter> emitters, WorldLightMount mount, string? mountingNode)
    {
        var nodes = new Dictionary<string, WorldLightPart>(StringComparer.Ordinal);
        var parts = new List<WorldLightPart>();
        foreach (JsonElement part in ArrayProperty(variant, "parts"))
        {
            string node = StringProperty(part, "node");
            if (!IsWord(node) || nodes.ContainsKey(node) || nodes.Count >= 64)
                throw new InvalidDataException("Expected 1 to 64 uniquely named parts.");
            JsonElement parentValue = Property(part, "parent");
            string? parent = parentValue.ValueKind == JsonValueKind.Null ? null : StringValue(parentValue, "parent");
            if (parent == null ? nodes.Count != 0 : !nodes.ContainsKey(parent))
                throw new InvalidDataException($"Invalid parent of part '{node}'. Parents must come before their children.");
            WorldLightMotion? motionData = null;
            if (part.TryGetProperty("motion", out var motion) && motion.ValueKind != JsonValueKind.Null)
            {
                var axis = StringProperty(motion, "axis") switch
                {
                    "yaw" => WorldLightTurnAxis.Yaw,
                    "pitch" => WorldLightTurnAxis.Pitch,
                    _ => throw new InvalidDataException("Unknown motion axis."),
                };
                float min = Number(motion, "minAngle");
                float max = Number(motion, "maxAngle");
                float rest = Number(motion, "defaultAngle");
                if (!(min < max && min <= rest && rest <= max))
                    throw new InvalidDataException($"Invalid turn limits on part '{node}'.");
                motionData = new(axis, Vector(motion, "pivotM"), new(min, max, rest));
                if (motion.TryGetProperty("axisVector", out _))
                    motionData = motionData with { AxisVector = Direction(motion, "axisVector") };
            }
            var data = new WorldLightPart(node, parent, motionData);
            nodes.Add(node, data);
            parts.Add(data);
        }

        IEnumerable<WorldLightPart> Chain(string node)
        {
            if (!nodes.TryGetValue(node, out var current)) throw new InvalidDataException($"Unknown part '{node}'.");
            while (current != null)
            {
                yield return current;
                current = current.Parent == null ? null : nodes[current.Parent];
            }
        }
        if (mountingNode != null && Chain(mountingNode).Any(part => part.Motion != null))
            throw new InvalidDataException($"Mounting node '{mountingNode}' cannot turn.");
        WorldLightTurnAxis[] expected = mount switch
        {
            WorldLightMount.Pan => [WorldLightTurnAxis.Pitch],
            WorldLightMount.PanRotate => [WorldLightTurnAxis.Pitch, WorldLightTurnAxis.Yaw],
            _ => [],
        };
        var carrying = new HashSet<string>(StringComparer.Ordinal);
        WorldLightTurnLimit? pitch = null, yaw = null;
        foreach (var emitter in emitters)
        {
            var turns = new List<WorldLightMotion>();
            foreach (var part in Chain(emitter.Part))
            {
                carrying.Add(part.Node);
                if (part.Motion != null) turns.Add(part.Motion);
            }
            if (!turns.Select(turn => turn.Axis).SequenceEqual(expected))
                throw new InvalidDataException($"Moving parts for '{emitter.Part}' do not match the mount type.");
            if (turns.Count == 0) continue;
            if (emitter.Direction is { } beam)
            {
                float level = new Vector2(beam.X, beam.Z).Length();
                if (level >= .001f && Vector3.Cross(turns[0].AxisVector, beam).Y >= -.9f * level)
                    throw new InvalidDataException($"Positive tilt must point '{emitter.Part}' down.");
            }
            pitch ??= turns[0].Limit;
            if (turns.Count == 2) yaw ??= turns[1].Limit;
        }
        if (parts.Any(part => part.Motion != null && !carrying.Contains(part.Node)))
            throw new InvalidDataException("A moving part does not carry an emitter.");
        return (parts.AsReadOnly(), yaw, pitch);
    }

    private static WorldLightEmitter ReadEmitter(JsonElement emitter, WorldLightShape shape)
    {
        JsonElement aperture = Property(emitter, "aperture", JsonValueKind.Object);
        float width = Number(aperture, "widthM");
        float height = Number(aperture, "heightM");
        if (width is <= 0f or > 10f || height is <= 0f or > 10f)
            throw new InvalidDataException("Aperture width and height must be greater than 0 and at most 10 metres.");

        Vector3? direction = shape == WorldLightShape.Point ? null : Direction(emitter, "direction");
        Vector3? up = shape == WorldLightShape.Flood ? Direction(emitter, "up") : null;
        if (direction is { } facing && up is { } vertical && Vector3.Cross(facing, vertical).Length() < 0.001f)
            throw new InvalidDataException("Emitter direction and up must not be parallel.");
        float? horizontal = shape switch
        {
            WorldLightShape.Spot => BeamAngle(emitter, "maxConeAngle"),
            WorldLightShape.Flood => BeamAngle(emitter, "maxHorizontalAngle"),
            _ => null,
        };
        float? verticalAngle = shape == WorldLightShape.Flood ? BeamAngle(emitter, "maxVerticalAngle") : null;
        return new(StringProperty(emitter, "part"), Vector(emitter, "offsetM"), direction, up, width, height,
            horizontal, verticalAngle);
    }

    private static bool IsWord(string value) => value.Length is > 0 and <= 63 &&
        value.All(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '_');

    private static string ResolvePath(string directory, string path, string property)
    {
        foreach (string part in path.Split('/'))
            if (part is "" or "." or ".." ||
                part.Any(c => c is not (>= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9' or '_' or '-' or '.')))
                throw new InvalidDataException($"'{property}' must be a relative catalogue path.");
        return Path.Combine(directory, path.Replace('/', Path.DirectorySeparatorChar));
    }

    private static string AssetPath(string directory, JsonElement value, string property, string extension)
    {
        string path = StringValue(value, property);
        if (path.Length <= extension.Length || !path.EndsWith(extension, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"'{property}' must name a {extension} file.");
        return ResolvePath(directory, path, property);
    }

    private static void RejectDuplicateMembers(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (JsonProperty property in element.EnumerateObject())
            {
                if (!names.Add(property.Name)) throw new InvalidDataException($"Duplicate JSON member '{property.Name}'.");
                RejectDuplicateMembers(property.Value);
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement child in element.EnumerateArray()) RejectDuplicateMembers(child);
        }
    }

    private static JsonElement Property(JsonElement element, string name, JsonValueKind? kind = null)
    {
        if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(name, out JsonElement value))
            throw new InvalidDataException($"Missing '{name}'.");
        if (kind.HasValue && value.ValueKind != kind) throw new InvalidDataException($"Invalid '{name}'.");
        return value;
    }

    private static JsonElement.ArrayEnumerator ArrayProperty(JsonElement element, string name) =>
        Property(element, name, JsonValueKind.Array).EnumerateArray();

    private static string StringProperty(JsonElement element, string name) => StringValue(Property(element, name), name);

    private static string StringValue(JsonElement value, string name) =>
        value.ValueKind == JsonValueKind.String && value.GetString() is { Length: > 0 } text
            ? text : throw new InvalidDataException($"'{name}' must be text.");

    private static float Number(JsonElement element, string name) => NumberValue(Property(element, name), name);

    private static float NumberValue(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Number && element.TryGetSingle(out float value) && float.IsFinite(value)
            ? value : throw new InvalidDataException($"'{name}' must be a finite number.");

    private static Vector3 Vector(JsonElement element, string name)
    {
        JsonElement value = Property(element, name, JsonValueKind.Array);
        if (value.GetArrayLength() != 3) throw new InvalidDataException($"'{name}' must contain three numbers.");
        return new(NumberValue(value[0], name), NumberValue(value[1], name), NumberValue(value[2], name));
    }

    private static Vector3 Direction(JsonElement element, string name)
    {
        var value = Vector(element, name);
        double x = value.X, y = value.Y, z = value.Z;
        double length = Math.Sqrt(x * x + y * y + z * z);
        if (length == 0) throw new InvalidDataException($"'{name}' must be a nonzero direction.");
        return new((float)(x / length), (float)(y / length), (float)(z / length));
    }

    private static float BeamAngle(JsonElement emitter, string name)
    {
        float angle = Number(emitter, name);
        return angle is > 0f and < 180f ? angle : throw new InvalidDataException($"'{name}' must be between 0 and 180 degrees.");
    }
}
