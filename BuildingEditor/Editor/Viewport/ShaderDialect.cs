using System.Text;
using Avalonia.OpenGL;

namespace WorldOverhaul.BuildingEditor.Viewport;

/// <summary>
/// Adapts the viewport's single GLSL ES 1.00 source to the context's dialect. ES contexts get a
/// <c>#version 100</c> header and keep the ES tokens as written; desktop contexts get
/// <c>#version 150</c> and a mechanical rewrite to the equivalent 150 syntax. The shaders are
/// authored once, in ES 1.00 form.
/// </summary>
internal static class ShaderDialect
{
    public static string Adapt(string source, GlVersion version, bool fragmentStage)
    {
        bool es = version.Type == GlProfileType.OpenGLES;
        if (es) return "#version 100\n" + source;

        var body = new StringBuilder();
        foreach (var raw in source.Replace("\r\n", "\n").Split('\n'))
        {
            var line = raw.Trim();
            if (line.StartsWith("precision ", StringComparison.Ordinal)) continue;   // Not valid in 150.
            body.Append(raw).Append('\n');
        }
        string text = body.ToString()
            .Replace("attribute", "in")
            .Replace("varying", fragmentStage ? "in" : "out")
            .Replace("texture2D(", "texture(");
        if (fragmentStage) text = text.Replace("gl_FragColor", "fragColor");
        string header = fragmentStage ? "#version 150\nout vec4 fragColor;\n" : "#version 150\n";
        return header + text;
    }
}
