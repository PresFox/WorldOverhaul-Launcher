using System.Numerics;
using WorldOverhaul.BuildingEditor.Sources;

namespace WorldOverhaul.BuildingEditor.Tests;

/// <summary>Thrown when a check cannot run because the file it needs is not on this machine.</summary>
internal sealed class SkipCheckException(string reason) : Exception(reason);

/// <summary>Assertions. A failed assertion is an exception, which the runner reports as a FAIL line.</summary>
internal static class Check
{
    public static void Require(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    public static void Equal<T>(T expected, T actual, string what) =>
        Require(EqualityComparer<T>.Default.Equals(expected, actual), $"{what}: expected {expected}, got {actual}");

    public static void Near(float expected, float actual, float tolerance, string what) =>
        Require(MathF.Abs(expected - actual) <= tolerance, $"{what}: expected {expected} +-{tolerance}, got {actual}");

    public static void Near(Vector3 expected, Vector3 actual, float tolerance, string what)
    {
        Require(MathF.Abs(expected.X - actual.X) <= tolerance && MathF.Abs(expected.Y - actual.Y) <= tolerance && MathF.Abs(expected.Z - actual.Z) <= tolerance,
            $"{what}: expected {expected} +-{tolerance}, got {actual}");
    }

    public static void Near(Vector4 expected, Vector4 actual, float tolerance, string what)
    {
        Require(MathF.Abs(expected.X - actual.X) <= tolerance && MathF.Abs(expected.Y - actual.Y) <= tolerance
            && MathF.Abs(expected.Z - actual.Z) <= tolerance && MathF.Abs(expected.W - actual.W) <= tolerance,
            $"{what}: expected {expected} +-{tolerance}, got {actual}");
    }

    public static void Near(Vector2 expected, Vector2 actual, float tolerance, string what)
    {
        Require(MathF.Abs(expected.X - actual.X) <= tolerance && MathF.Abs(expected.Y - actual.Y) <= tolerance,
            $"{what}: expected {expected} +-{tolerance}, got {actual}");
    }

    /// <summary>Requires the action to reject the input with one of the loader's exception types.</summary>
    public static void Reject(Action action, string what, string? messageContains = null)
    {
        try
        {
            action();
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException)
        {
            if (messageContains != null && !ex.Message.Contains(messageContains, StringComparison.OrdinalIgnoreCase))
                throw new Exception($"{what}: the rejection did not mention \"{messageContains}\": {ex.Message}");
            return;
        }
        throw new Exception("Accepted invalid input: " + what);
    }

    /// <summary>Stops the current check; the runner prints a SKIP line.</summary>
    public static string Skip(string reason) => throw new SkipCheckException(reason);
}

/// <summary>The files each check needs. A missing file skips the check rather than failing it.</summary>
internal static class Fixtures
{
    static string? _gameRoot;

    public static void Initialise(string? gameRoot) => _gameRoot = gameRoot;

    public static string GameRoot => _gameRoot ?? Check.Skip("the game root was not found and no --game-root was passed");
    public static string MediaRoot => Path.Combine(GameRoot, "media_soviet");
    public static string Building => Path.Combine(MediaRoot, "workshop_wip", "9000000042", "two_floor_test");
    /// <summary>
    /// The OBJ + official-NMF sample pairs the phase 7 writer is checked against. They sit beside
    /// these tests in the source tree, not in the published editor, so a machine that only has
    /// <c>WorldOverhaul\buildingEditor.exe</c> finds no folder here and skips the checks that
    /// need it (see <see cref="SamplesDirectory"/>).
    /// </summary>
    public static string SamplesRoot => Path.Combine(GameRoot, "WorldOverhaul", "src_launcher", "BuildingEditor", "Editor", "Tests", "fixtures", "samples");
    public static string Samples => Path.Combine(SamplesRoot, "samples");
    public static string SamplesMaterial => Path.Combine(SamplesRoot, "samples_material");
    public static string Buildings => Path.Combine(MediaRoot, "buildings");

    /// <summary>
    /// The sample folder when it exists, otherwise a skip. A release machine has no
    /// <c>WorldOverhaul\src</c>, and a missing source tree is not a test failure.
    /// </summary>
    public static string SamplesDirectory(string path) => System.IO.Directory.Exists(path)
        ? path
        : Check.Skip($"the sample fixtures are not on this machine (a published editor has no source tree): {path}");

    /// <summary>The path when the file exists, otherwise a skip for this check.</summary>
    public static string File(string path) => System.IO.File.Exists(path) ? path : Check.Skip("the file does not exist: " + path);

    public static string Directory(string path) => System.IO.Directory.Exists(path) ? path : Check.Skip("the folder does not exist: " + path);

    public static string BuildingFile(string name) => File(Path.Combine(Building, name));
}

/// <summary>Reads the OBJ files the samples ship beside their NMF twins.</summary>
internal static class ObjFile
{
    /// <summary>
    /// Total number of face corners: the sum over "f" lines of the vertices named on the line.
    /// The converter emits one NMF vertex per corner and never de-duplicates, so this must equal
    /// the NMF vertex count of the converted file.
    /// </summary>
    public static int FaceCorners(string path)
    {
        int corners = 0;
        foreach (var raw in System.IO.File.ReadLines(path))
        {
            var fields = raw.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (fields.Length < 2 || fields[0] != "f") continue;
            corners += fields.Length - 1;
        }
        return corners;
    }
}
