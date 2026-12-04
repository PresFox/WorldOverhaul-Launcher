using System.Numerics;
using Avalonia.OpenGL;

namespace WorldOverhaul.BuildingEditor.Viewport;

/// <summary>
/// The GL entry points Avalonia's <see cref="GlInterface"/> does not expose. Every function is
/// resolved through <c>GetProcAddress</c> at construction and a missing one throws with its name,
/// because on the render thread a null pointer is a guaranteed crash, not a recoverable absence.
/// </summary>
internal sealed unsafe class GlBindings
{
    public const int GL_BLEND = 0x0BE2;                 // glEnable target
    public const int GL_SRC_ALPHA = 0x0302;             // glBlendFunc source factor
    public const int GL_ONE_MINUS_SRC_ALPHA = 0x0303;   // glBlendFunc destination factor
    public const int GL_ONE = 1;
    public const int GL_ZERO = 0;
    public const int GL_LINES = 1;
    public const int GL_LEQUAL = 0x0203;                // depth func; LEQUAL keeps grid over the floor
    public const int GL_BACK = 0x0405;                  // glCullFace face (unused: culling stays off)
    public const int GL_CCW = 0x0901;                   // glFrontFace winding (unused)
    public const int GL_POLYGON_OFFSET_FILL = 0x8037;   // glPolygonOffset push target
    public const int GL_TEXTURE_WRAP_S = 0x2802;
    public const int GL_TEXTURE_WRAP_T = 0x2803;
    public const int GL_REPEAT = 0x2901;
    public const int GL_CLAMP_TO_EDGE = 0x812F;
    public const int GL_LINEAR_MIPMAP_LINEAR = 0x2703;  // mipmapped minification filter
    public const int GL_UNPACK_ALIGNMENT = 0x0CF5;      // glPixelStorei: texture row alignment
    public const int GL_PACK_ALIGNMENT = 0x0D05;        // glPixelStorei: readback row alignment
    public const int GL_DYNAMIC_DRAW = 0x88E8;
    public const int GL_VIEWPORT = 0x0BA2;              // glGetIntegerv name (GlConsts lacks it)
    public const int GL_CURRENT_PROGRAM = 0x8B8D;
    public const int GL_ARRAY_BUFFER_BINDING = 0x8894;
    public const int GL_ELEMENT_ARRAY_BUFFER_BINDING = 0x8895;
    public const int GL_DEPTH_WRITEMASK = 0x0B72;
    public const int GL_DEPTH_FUNC = 0x0B74;
    public const int GL_MAX_TEXTURE_SIZE = 0x0D33;

    readonly delegate* unmanaged<int, int, void> _glUniform1i;
    readonly delegate* unmanaged<int, float, float, void> _glUniform2f;
    readonly delegate* unmanaged<int, float, float, float, void> _glUniform3f;
    readonly delegate* unmanaged<int, float, float, float, float, void> _glUniform4f;
    readonly delegate* unmanaged<int, int, void> _glBlendFunc;
    readonly delegate* unmanaged<int, int, int, int, void> _glBlendFuncSeparate;
    readonly delegate* unmanaged<int, void> _glCullFace;
    readonly delegate* unmanaged<int, void> _glFrontFace;
    readonly delegate* unmanaged<float, float, void> _glPolygonOffset;
    readonly delegate* unmanaged<float, void> _glLineWidth;
    readonly delegate* unmanaged<int, void> _glGenerateMipmap;
    readonly delegate* unmanaged<int, int, void> _glPixelStorei;
    readonly delegate* unmanaged<int, nint, nint, void*, void> _glBufferSubData;
    readonly delegate* unmanaged<int, int, int, int, void> _glScissor;
    readonly delegate* unmanaged<byte, byte, byte, byte, void> _glColorMask;
    readonly delegate* unmanaged<int, int, int, int, int, int, void*, void> _glReadPixels;
    readonly delegate* unmanaged<int, void> _glDisableVertexAttribArray;

    readonly Dictionary<string, long> _lastErrorLog = [];

    public GlBindings(GlInterface gl)
    {
        Gl = gl;
        _glUniform1i = (delegate* unmanaged<int, int, void>)Ptr("glUniform1i");
        _glUniform2f = (delegate* unmanaged<int, float, float, void>)Ptr("glUniform2f");
        _glUniform3f = (delegate* unmanaged<int, float, float, float, void>)Ptr("glUniform3f");
        _glUniform4f = (delegate* unmanaged<int, float, float, float, float, void>)Ptr("glUniform4f");
        _glBlendFunc = (delegate* unmanaged<int, int, void>)Ptr("glBlendFunc");
        _glBlendFuncSeparate = (delegate* unmanaged<int, int, int, int, void>)Ptr("glBlendFuncSeparate");
        _glCullFace = (delegate* unmanaged<int, void>)Ptr("glCullFace");
        _glFrontFace = (delegate* unmanaged<int, void>)Ptr("glFrontFace");
        _glPolygonOffset = (delegate* unmanaged<float, float, void>)Ptr("glPolygonOffset");
        _glLineWidth = (delegate* unmanaged<float, void>)Ptr("glLineWidth");
        _glGenerateMipmap = (delegate* unmanaged<int, void>)Ptr("glGenerateMipmap");
        _glPixelStorei = (delegate* unmanaged<int, int, void>)Ptr("glPixelStorei");
        _glBufferSubData = (delegate* unmanaged<int, nint, nint, void*, void>)Ptr("glBufferSubData");
        _glScissor = (delegate* unmanaged<int, int, int, int, void>)Ptr("glScissor");
        _glColorMask = (delegate* unmanaged<byte, byte, byte, byte, void>)Ptr("glColorMask");
        _glReadPixels = (delegate* unmanaged<int, int, int, int, int, int, void*, void>)Ptr("glReadPixels");
        _glDisableVertexAttribArray = (delegate* unmanaged<int, void>)Ptr("glDisableVertexAttribArray");
    }

    public GlInterface Gl { get; }

    nint Ptr(string name)
    {
        var p = Gl.GetProcAddress(name);
        if (p == 0) throw new InvalidOperationException($"The OpenGL context does not expose {name}.");
        return p;
    }

    public void Uniform1i(int location, int v) => _glUniform1i(location, v);
    public void Uniform2f(int location, float x, float y) => _glUniform2f(location, x, y);
    public void Uniform3f(int location, float x, float y, float z) => _glUniform3f(location, x, y, z);
    public void Uniform4f(int location, Vector4 v) => _glUniform4f(location, v.X, v.Y, v.Z, v.W);
    public void BlendFunc(int src, int dst) => _glBlendFunc(src, dst);
    public void BlendFuncSeparate(int srcRgb, int dstRgb, int srcA, int dstA) => _glBlendFuncSeparate(srcRgb, dstRgb, srcA, dstA);
    public void CullFace(int mode) => _glCullFace(mode);
    public void FrontFace(int mode) => _glFrontFace(mode);
    public void PolygonOffset(float factor, float units) => _glPolygonOffset(factor, units);
    public void LineWidth(float width) => _glLineWidth(width);
    public void GenerateMipmap(int target) => _glGenerateMipmap(target);
    public void PixelStorei(int name, int value) => _glPixelStorei(name, value);
    public void BufferSubData(int target, nint offset, nint size, void* data) => _glBufferSubData(target, offset, size, data);
    public void Scissor(int x, int y, int w, int h) => _glScissor(x, y, w, h);
    public void ColorMask(bool r, bool g, bool b, bool a) => _glColorMask(r ? (byte)1 : (byte)0, g ? (byte)1 : (byte)0, b ? (byte)1 : (byte)0, a ? (byte)1 : (byte)0);
    public void ReadPixels(int x, int y, int w, int h, int format, int type, void* pixels) => _glReadPixels(x, y, w, h, format, type, pixels);
    public void DisableVertexAttribArray(int index) => _glDisableVertexAttribArray(index);

    public int GetInteger(int name)
    {
        Gl.GetIntegerv(name, out int value);
        return value;
    }

    /// <summary>Reports a non-zero error once per stage per second; never throws.</summary>
    public void CheckError(string stage)
    {
        int error = Gl.GetError();
        if (error == GlConsts.GL_NO_ERROR) return;
        long now = Environment.TickCount64;
        if (_lastErrorLog.TryGetValue(stage, out long last) && now - last < 1000) return;
        _lastErrorLog[stage] = now;
        EditorLog.Write($"GL error 0x{error:X} after {stage}");
    }
}
