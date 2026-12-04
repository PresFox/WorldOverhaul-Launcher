using Avalonia.OpenGL;

namespace WorldOverhaul.BuildingEditor.Viewport;

/// <summary>
/// A compiled and linked program. A compile or link error is logged with the full info log and the
/// source line counts and the compile returns null, so the viewport can show its banner instead of
/// throwing into Avalonia.
/// </summary>
internal sealed class GlProgram : IDisposable
{
    readonly GlInterface _gl;
    readonly Dictionary<string, int> _uniforms = [];
    bool _disposed;

    GlProgram(GlInterface gl, int handle)
    {
        _gl = gl;
        Handle = handle;
    }

    public int Handle { get; private set; }

    public static GlProgram? Compile(GlBindings gl, GlVersion version, string vertexSource, string fragmentSource, string name, string[] attributeNames)
    {
        var glInterface = gl.Gl;
        string vertex = ShaderDialect.Adapt(vertexSource, version, fragmentStage: false);
        string fragment = ShaderDialect.Adapt(fragmentSource, version, fragmentStage: true);

        int vertexShader = glInterface.CreateShader(GlConsts.GL_VERTEX_SHADER);
        string? vertexError = glInterface.CompileShaderAndGetError(vertexShader, vertex);
        if (vertexError != null)
        {
            glInterface.DeleteShader(vertexShader);
            EditorLog.Write($"GL shader {name}: vertex compile failed: {vertexError}\n(vertex source, {LineCount(vertex)} lines)");
            return null;
        }

        int fragmentShader = glInterface.CreateShader(GlConsts.GL_FRAGMENT_SHADER);
        string? fragmentError = glInterface.CompileShaderAndGetError(fragmentShader, fragment);
        if (fragmentError != null)
        {
            glInterface.DeleteShader(vertexShader);
            glInterface.DeleteShader(fragmentShader);
            EditorLog.Write($"GL shader {name}: fragment compile failed: {fragmentError}\n(fragment source, {LineCount(fragment)} lines)");
            return null;
        }

        int program = glInterface.CreateProgram();
        glInterface.AttachShader(program, vertexShader);
        glInterface.AttachShader(program, fragmentShader);
        for (int i = 0; i < attributeNames.Length; i++)
            glInterface.BindAttribLocationString(program, i, attributeNames[i]);
        string? linkError = glInterface.LinkProgramAndGetError(program);
        glInterface.DeleteShader(vertexShader);
        glInterface.DeleteShader(fragmentShader);
        if (linkError != null)
        {
            glInterface.DeleteProgram(program);
            EditorLog.Write($"GL shader {name}: link failed: {linkError}\n(vertex {LineCount(vertex)} lines, fragment {LineCount(fragment)} lines)");
            return null;
        }
        return new GlProgram(glInterface, program);
    }

    static int LineCount(string source)
    {
        int lines = 1;
        foreach (char c in source) if (c == '\n') lines++;
        return lines;
    }

    public void Use() => _gl.UseProgram(Handle);

    /// <summary>The uniform location, cached; -1 when the program has no such uniform.</summary>
    public int Uniform(string name)
    {
        if (_uniforms.TryGetValue(name, out int location)) return location;
        location = _gl.GetUniformLocationString(Handle, name);
        _uniforms[name] = location;
        return location;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (Handle != 0)
        {
            _gl.DeleteProgram(Handle);
            Handle = 0;
        }
    }
}
