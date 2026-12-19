using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using WorldOverhaul.BuildingEditor.Document;
using WorldOverhaul.BuildingEditor.Viewport;
using WorldOverhaul.BuildingEditor.Viewport.NativeViewer;

namespace WorldOverhaul.BuildingEditor.Sources;

/// <summary>Local preview settings. Only the site's coordinates and size belong on disk.</summary>
internal sealed record BuildingEditorState(NativeViewerTerrainPreset Terrain,
    float OriginX, float OriginY, float OriginZ, float Size, WorldLightEra Era, NativeViewerSeason Season, float Hour)
{
    sealed record SavedSite(
        [property: JsonRequired] float X,
        [property: JsonRequired] float Y,
        [property: JsonRequired] float Z,
        [property: JsonRequired] float Size);

    sealed record SavedState(
        [property: JsonRequired] int Version,
        [property: JsonRequired] NativeViewerTerrainPreset Map,
        [property: JsonRequired] SavedSite BuildingSite,
        [property: JsonRequired] WorldLightEra Era,
        [property: JsonRequired] NativeViewerSeason Season,
        [property: JsonRequired] string Time);

    static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.KebabCaseLower, allowIntegerValues: false) },
    };

    internal BuildingSite Site => new(new(OriginX, OriginY, OriginZ), Size);

    internal static BuildingEditorState Create(NativeViewerTerrainPreset terrain, BuildingSite site) =>
        new(terrain, site.Origin.X, site.Origin.Y, site.Origin.Z, site.Size,
            WorldLightEra.Default, NativeViewerSeason.Spring, 12);

    bool Valid =>
        Terrain is NativeViewerTerrainPreset.BuildingPlain or NativeViewerTerrainPreset.BuildingCoast
            or NativeViewerTerrainPreset.BuildingMountains or NativeViewerTerrainPreset.BuildingBorder &&
        Math.Abs(OriginX) <= BuildingSite.MapWidth / 2 && Math.Abs(OriginZ) <= BuildingSite.MapWidth / 2 &&
        OriginY is >= 0 and <= 256 && Size is >= 20 and <= 1000 && Hour is >= 0 and <= 24 &&
        Enum.IsDefined(Era) && Enum.IsDefined(Season);

    // An editor draft keeps its folder name on promotion to userbuildings. Workshop and WIP
    // objects need the item folder as well. A translated display name is never an identity.
    internal static string? FileFor(string gameRoot, BuildingLocation source)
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
            return PathGuard.Within(gameRoot, Path.Combine("WorldOverhaul", "state", "building_editor",
                $"{source.Source}_{id}.json"));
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
                saved.Era, saved.Season, hour);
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
            var saved = new SavedState(1, Terrain, new SavedSite(OriginX, OriginY, OriginZ, Size), Era, Season, time);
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
