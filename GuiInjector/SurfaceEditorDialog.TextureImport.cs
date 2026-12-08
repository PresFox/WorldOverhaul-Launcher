using Avalonia.Platform.Storage;
using SurfaceField = WorldOverhaul.Injector.SurfaceLibrary.Field;

namespace WorldOverhaul.Injector;

internal sealed partial class SurfaceEditorDialog
{
    readonly CatalogueAppearanceTable textureTable;
    readonly List<DirectoryInfo> importedTextureFolders = [];
    bool importingTexture, closed;
    string? lastTextureDirectory;

    async Task BrowseTexture(SurfaceField field)
    {
        if (closed || working || importingTexture) return;
        try
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Choose a " + field.ToString().ToLowerInvariant() + " texture",
                SuggestedStartLocation = await SuggestedTextureFolder(),
                FileTypeFilter = [new FilePickerFileType("Surface textures (PNG, JPEG, DDS)")
                {
                    Patterns = ["*.png", "*.jpg", "*.jpeg", "*.dds"]
                }]
            });
            if (files.Count == 0 || closed) return;
            if (files[0].TryGetLocalPath() is not { Length: >0 } path)
            {
                notifications.Error("The chosen file could not be read from disk.");
                return;
            }
            var kind = field switch
            {
                SurfaceField.Diffuse => SurfaceTextureKind.Diffuse,
                SurfaceField.Specular => SurfaceTextureKind.Specular,
                SurfaceField.Bump => SurfaceTextureKind.Normal,
                _ => throw new ArgumentOutOfRangeException(nameof(field))
            };
            await ImportTextureAsync(kind, path);
        }
        catch (Exception ex) { if (!closed) notifications.Error("The texture could not be selected: " + ex.Message); }
    }

    internal async Task ImportTextureAsync(SurfaceTextureKind kind, string sourcePath)
    {
        if (closed || working || importingTexture) return;
        var (field, target) = kind switch
        {
            SurfaceTextureKind.Diffuse => (SurfaceField.Diffuse, diffuse),
            SurfaceTextureKind.Specular => (SurfaceField.Specular, specular),
            SurfaceTextureKind.Normal => (SurfaceField.Bump, bump),
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };
        importingTexture = true;
        textureTable.IsEnabled = save.IsEnabled = false;
        DirectoryInfo? pending = null;
        try
        {
            pending = Directory.CreateTempSubdirectory("wo-surface-map-");
            string staging = pending.FullName;
            var result = await Task.Run(() =>
            {
                var prepared = SurfaceTextureImport.Prepare(sourcePath, kind, staging);
                if (library.ValidateTextureSelection(draft, field, prepared.Path) is {} problem)
                    throw new InvalidDataException(problem);
                return prepared;
            });
            if (closed) return;

            // The native viewer may still be reading the preceding draft selection.
            // Keep each accepted file until both the viewer and the editor close.
            importedTextureFolders.Add(pending);
            pending = null;
            target.Text = result.Path;
            lastTextureDirectory = Path.GetDirectoryName(Path.GetFullPath(sourcePath));
            RefreshValidation();
            RefreshMaterialPreview();
            if (result.LowResolution) notifications.Warning(result.Message);
            else notifications.Success(result.Message);
        }
        catch (Exception ex) { if (!closed) notifications.Error("The texture could not be imported: " + ex.Message); }
        finally
        {
            if (pending != null) ReleaseTextureFolder(pending);
            importingTexture = false;
            if (closed) ReleaseImportedTextures();
            else
            {
                textureTable.IsEnabled = true;
                save.IsEnabled = issues.Length == 0;
            }
        }
    }

    async Task<IStorageFolder?> SuggestedTextureFolder()
    {
        var directory = lastTextureDirectory ?? Path.GetDirectoryName(draft.DiffusePath);
        if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory)) return null;
        return await StorageProvider.TryGetFolderFromPathAsync(directory);
    }

    void ReleaseImportedTextures()
    {
        foreach (var folder in importedTextureFolders) ReleaseTextureFolder(folder);
        importedTextureFolders.Clear();
    }

    static void ReleaseTextureFolder(DirectoryInfo folder)
    {
        try { folder.Delete(recursive: true); }
        catch (DirectoryNotFoundException) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            SessionLog.Current?.WriteException("Could not remove temporary surface texture", ex);
        }
    }
}
