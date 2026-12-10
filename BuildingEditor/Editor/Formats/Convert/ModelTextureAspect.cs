using System.Numerics;

namespace WorldOverhaul.BuildingEditor.Formats.Convert;

/// <summary>Checks an authored model texture before any resizing or DDS conversion.</summary>
public static class ModelTextureAspect
{
    public static void Validate(int width, int height)
    {
        int shorter = Math.Min(width, height), longer = Math.Max(width, height);
        if (shorter <= 0 || longer % shorter != 0 || !BitOperations.IsPow2(longer / shorter))
            throw new InvalidDataException($"The image is {width} × {height}. Use a square or a power-of-two aspect ratio such as 1:2, 1:4, 1:8 or 1:16, in either orientation.");
        if (longer / shorter > DdsImage.MaxDimension)
            throw new InvalidDataException($"The {width} × {height} image cannot fit the game's {DdsImage.MaxDimension}-pixel texture limit at its original aspect ratio.");
    }
}
