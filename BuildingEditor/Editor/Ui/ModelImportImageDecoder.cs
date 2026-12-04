using WorldOverhaul.BuildingEditor.Formats;

namespace WorldOverhaul.BuildingEditor.Ui;

/// <summary>Shared texture decoding for model imports in both editor hosts.</summary>
public static class ModelImportImageDecoder
{
    public static RgbaImage? DecodeImage(string path)
    {
        try { return PngImage.Decode(File.ReadAllBytes(path), path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            EditorLog.Write($"{path}: could not decode the texture ({ex.Message})");
            return null;
        }
    }

    public static RgbaImage? DecodeBytes(byte[] bytes)
    {
        try { return PngImage.Decode(bytes, "the embedded image"); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            EditorLog.Write($"embedded image: could not decode the texture ({ex.Message})");
            return null;
        }
    }
}
