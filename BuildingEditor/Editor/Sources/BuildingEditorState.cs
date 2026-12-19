using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using WorldOverhaul.BuildingEditor.Document;
using WorldOverhaul.BuildingEditor.Viewport;
using WorldOverhaul.BuildingEditor.Viewport.NativeViewer;

namespace WorldOverhaul.BuildingEditor.Sources;

/// <summary>Local preview settings and the metadata needed to list a marked building without opening its INI.</summary>
internal sealed record BuildingEditorState(NativeViewerTerrainPreset Terrain,
    float OriginX, float OriginY, float OriginZ, float Size, WorldLightEra Era, NativeViewerSeason Season, float Hour,
    float Yaw = 0, float HeightOffset = 0)
{
    // Keep the untranslated name ID so changing languages still works on a cache hit.
    sealed record Listing(string InternalName, int? NameId, string? LiteralName, string[] Types,
        string Classification, bool Openable);
    bool WorldOverhaulOnly { get; init; }
    Listing? Browser { get; init; }

    internal BuildingEditorState WithListing(BuildingLocation source) => this with
    {
        WorldOverhaulOnly = source.IsWorldOverhaul,
        Browser = new(source.InternalName, source.NameId, source.LiteralName,
            source.BuildingTypes, source.Classification, source.Openable),
    };

    internal static BuildingLocation? MarkedBuilding(string gameRoot, BuildingLocation source)
    {
        var state = Read(FileFor(gameRoot, source, existingOnly: true));
        if (state?.WorldOverhaulOnly != true) return null;
        var marked = source with { IsWorldOverhaul = true };
        if (state.Browser is not { InternalName: not null, Types: not null, Classification: not null } row)
            return marked;
        return marked with
        {
            InternalName = row.InternalName, LiteralName = row.LiteralName, NameId = row.NameId,
            BuildingTypes = row.Types, Classification = row.Classification,
            Openable = source.Openable || row.Openable, Disabled = row.Openable ? null : source.Disabled,
        };
    }

    sealed record SavedSite(
        [property: JsonRequired] float X,
        [property: JsonRequired] float Y,
        [property: JsonRequired] float Z,
        [property: JsonRequired] float Size, float Yaw = 0, float HeightOffset = 0);

    sealed record SavedState(
        [property: JsonRequired] int Version,
        [property: JsonRequired] NativeViewerTerrainPreset Map,
        [property: JsonRequired] SavedSite BuildingSite,
        [property: JsonRequired] WorldLightEra Era,
        [property: JsonRequired] NativeViewerSeason Season,
        [property: JsonRequired] string Time,
        [property: JsonPropertyName("worldOverhaul_only")] string? WorldOverhaulOnly = null,
        Listing? Browser = null);

    static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.KebabCaseLower, allowIntegerValues: false) },
    };

    internal BuildingSite Site => new(new(OriginX, OriginY, OriginZ), Size, Yaw, HeightOffset);

    internal static BuildingEditorState Create(NativeViewerTerrainPreset terrain, BuildingSite site) =>
        new(terrain, site.Origin.X, site.Origin.Y, site.Origin.Z, site.Size,
            WorldLightEra.Default, NativeViewerSeason.Spring, 12, site.Yaw, site.HeightOffset);

    bool Valid =>
        Terrain is NativeViewerTerrainPreset.BuildingPlain or NativeViewerTerrainPreset.BuildingCoast
            or NativeViewerTerrainPreset.BuildingMountains or NativeViewerTerrainPreset.BuildingBorder &&
        Math.Abs(OriginX) <= BuildingSite.MapWidth / 2 && Math.Abs(OriginZ) <= BuildingSite.MapWidth / 2 &&
        HeightOffset is >= -100 and <= 100 && Yaw is >= 0 and < 360 &&
        OriginY is >= -100 and <= 356 && Size is >= 20 and <= BuildingSite.MaximumSize && Hour is >= 0 and <= 24 &&
        Enum.IsDefined(Era) && Enum.IsDefined(Season);

    // An editor draft keeps its folder name on promotion to userbuildings. Workshop and WIP
    // objects need the item folder as well. A translated display name is never an identity.
    internal static string? FileFor(string gameRoot, BuildingLocation source, bool existingOnly = false)
    {
        if (source.IsNew) return null;
        try
        {
            string identity = source.Source switch
            {
                BuildingSource.Editor => Path.GetFileName(Path.TrimEndingDirectorySeparator(source.Folder)),
                BuildingSource.Native => Path.GetFileName(source.IniPath),
                BuildingSource.Workshop => Path.GetRelativePath(source.WorkshopRoot ?? source.MediaRoot, source.IniPath),
                _ => Path.GetRelativePath(source.MediaRoot, source.IniPath),
            };
            identity = identity.Replace('\\', '/');
            if (OperatingSystem.IsWindows()) identity = identity.ToUpperInvariant();
            string id = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity)));
            string relative = Path.Combine("WorldOverhaul", "state", "building_editor", $"{source.Source}_{id}.json");
            if (existingOnly && !File.Exists(Path.Combine(gameRoot, relative))) return null;
            return PathGuard.Within(gameRoot, relative);
        }
        catch (Exception ex) when (Unavailable(ex))
        {
            EditorLog.WriteException("Locating building editor settings", ex);
            return null;
        }
    }

    internal static BuildingEditorState? Read(string? path)
    {
        if (path == null) return null;
        try
        {
            if (!File.Exists(path)) return null;
            using var input = File.OpenRead(path);
            if (input.Length > 16384) return null;
            var saved = JsonSerializer.Deserialize<SavedState>(input, Json);
            if (saved is not { Version: 1, BuildingSite: { } site }) return null;
            float hour;
            if (saved.Time == "24:00") hour = 24;
            else if (TimeOnly.TryParseExact(saved.Time, "HH:mm", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var clock)) hour = clock.Hour + clock.Minute / 60f;
            else return null;
            var state = new BuildingEditorState(saved.Map, site.X, site.Y, site.Z, site.Size,
                saved.Era, saved.Season, hour, site.Yaw, site.HeightOffset)
            {
                WorldOverhaulOnly = string.Equals(saved.WorldOverhaulOnly?.Trim(), "yes", StringComparison.OrdinalIgnoreCase),
                Browser = saved.Browser,
            };
            return state.Valid ? state : null;
        }
        catch (Exception ex) when (Unavailable(ex))
        {
            EditorLog.WriteException("Reading building editor settings", ex);
            return null;
        }
    }

    internal bool Save(string path)
    {
        if (!Valid) return false;
        try
        {
            int minutes = (int)Math.Round(Hour * 60);
            string time = FormattableString.Invariant($"{minutes / 60:00}:{minutes % 60:00}");
            var saved = new SavedState(1, Terrain, new SavedSite(OriginX, OriginY, OriginZ, Size, Yaw, HeightOffset), Era, Season, time,
                WorldOverhaulOnly ? "yes" : "no", Browser);
            AtomicFile.Save(path, JsonSerializer.SerializeToUtf8Bytes(saved, Json), null);
            return true;
        }
        catch (Exception ex) when (Unavailable(ex))
        {
            EditorLog.WriteException("Saving building editor settings", ex);
            return false;
        }
    }

    static bool Unavailable(Exception ex) => ex is IOException or UnauthorizedAccessException or
        InvalidDataException or ArgumentException or NotSupportedException or JsonException or System.Security.SecurityException;
}
