using System.Numerics;
using System.Text.Json;
using System.Text.Json.Nodes;
using WorldOverhaul.BuildingEditor.Viewport.NativeViewer;

namespace WorldOverhaul.Injector;

internal sealed record LightLamp(Vector3 Position, float Radius, NativeViewerColor Colour, float Strength)
{
    internal static LightLamp From(JsonObject lamp)
    {
        float Number(string key, float fallback = 0) => (float)(lamp[key]?.Deserialize<double>() ?? fallback);
        float Channel(int n) => (lamp["color"]?[n]?.GetValue<int>() ?? 255) / 255f;
        return new(new(Number("offset_x"), Number("offset_y"), Number("offset_z")), Number("radius"),
            new(Channel(0), Channel(1), Channel(2)), Number("strength", 1));
    }
}
