using System.Numerics;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.OpenGL;
using Avalonia.OpenGL.Controls;
using Avalonia.Platform;
using WorldOverhaul.BuildingEditor.Formats;

namespace WorldOverhaul.BuildingEditor.Viewport;

public sealed partial class BuildingViewport
{
    static readonly Vector4 MinorGridColor = new(0.55f, 0.60f, 0.65f, 1f);
    static readonly Vector4 MajorGridColor = new(0.35f, 0.40f, 0.45f, 1f);
    static readonly Vector4 WireColor = new(0.10f, 0.12f, 0.15f, 1f);

    // The ground plane: a grass tile repeated every GroundTileMetres over a square of
    // 2 * GroundExtent metres around the origin (the far plane cuts it off at the horizon); flat
    // green when no tile is loaded. In the underground view it is drawn after the meshes at
    // SoilAlpha so the model under the building shows through the soil.
    const float GroundExtent = 4000f;
    const float GroundTileMetres = 12f;
    const float SoilAlpha = 0.45f;
    static readonly Vector4 GroundColor = new(0.36f, 0.50f, 0.24f, 1f);

    // The decal program keys its selected / invalid mixes off the quad colour (the tint carries the
    // preview yellow-green), so these must match MarkerModel.Selected / .Invalid exactly.
    static readonly Vector3 SelectedRgb = new(0.86f, 0.94f, 0.28f);
    static readonly Vector3 InvalidRgb = new(1f, 0.16f, 0.10f);

    sealed class UploadedMesh
    {
        public UploadedMesh(int vbo, int ibo, int edgeIbo) { Vbo = vbo; Ibo = ibo; EdgeIbo = edgeIbo; }
        public int Vbo { get; }
        public int Ibo { get; }
        public int EdgeIbo { get; }
    }

    sealed class UploadedMaterial
    {
        public UploadedMaterial(int texture) { Texture = texture; }
        public int Texture { get; }
    }

    GlVersion _glVersion;
    GlProgram? _meshProgram;
    GlProgram? _lineProgram;
    GlProgram? _decalProgram;
    BuildingScene? _uploadedScene;
    List<UploadedMesh> _meshes = [];
    List<UploadedMaterial> _materials = [];
    Dictionary<OverlayTexture, int> _overlayTextures = [];
    int _gridVbo;
    int _gridMinorCount;
    int _gridVertexCount;
    int _groundVbo;
    int _groundTextureHandle;
    RgbaImage? _groundUploaded;

    sealed class AssetGlSurface(BuildingViewport viewport) : OpenGlControlBase
    {
        protected override void OnOpenGlInit(GlInterface gl)
        {
            base.OnOpenGlInit(gl);
            viewport.InitializeAssetGl(gl, GlVersion);
        }

        protected override void OnOpenGlDeinit(GlInterface gl)
        {
            viewport.ReleaseAssetGl();
            base.OnOpenGlDeinit(gl);
        }

        protected override void OnOpenGlLost()
        {
            viewport.AssetGlLost();
            base.OnOpenGlLost();
        }

        protected override void OnOpenGlRender(GlInterface gl, int fb) => viewport.RenderAssetGl(gl, fb);
    }

    void InitializeAssetGl(GlInterface gl, GlVersion version)
    {
        try
        {
            _glVersion = version;
            var bindings = new GlBindings(gl);
            var mesh = GlProgram.Compile(bindings, _glVersion, Shaders.MeshVertex, Shaders.MeshFragment, "mesh", Shaders.MeshAttributes);
            var line = GlProgram.Compile(bindings, _glVersion, Shaders.LineVertex, Shaders.LineFragment, "line", Shaders.LineAttributes);
            var decal = GlProgram.Compile(bindings, _glVersion, Shaders.DecalVertex, Shaders.DecalFragment, "decal", Shaders.DecalAttributes);
            _gl = bindings;
            if (mesh == null || line == null || decal == null)
            {
                _glFailure = "shader compilation failed (see the log)";
                _isGlReady = false;
                PostGlStateChanged();
                return;
            }
            _meshProgram = mesh;
            _lineProgram = line;
            _decalProgram = decal;
            _glDescription = $"{gl.Renderer} | {gl.Version}";
            _glFailure = null;
            _isGlReady = true;
            EditorLog.Write($"GL ready: {_glDescription}");
            PostGlStateChanged();
            RequestNextFrameRendering();
        }
        catch (Exception ex)
        {
            EditorLog.WriteException("GL init failed", ex);
            _glFailure = ex.Message;
            _isGlReady = false;
            PostGlStateChanged();
        }
    }

    void ReleaseAssetGl()
    {
        try
        {
            var bindings = _gl;
            if (bindings != null)
            {
                DeleteSceneHandles(bindings);
                FreeOverlayTextures(bindings);
                DeleteGroundHandles(bindings);
                _meshProgram?.Dispose();
                _lineProgram?.Dispose();
                _decalProgram?.Dispose();
                _meshProgram = null;
                _lineProgram = null;
                _decalProgram = null;
                _gl = null;
            }
            _isGlReady = false;
            _uploadedScene = null;
            _sceneUploaded = false;
            PostGlStateChanged();
        }
        catch (Exception ex)
        {
            EditorLog.WriteException("GL deinit failed", ex);
        }
    }

    void AssetGlLost()
    {
        try
        {
            // Every handle is invalid now: forget them and re-upload when the context returns.
            _gl = null;
            _meshProgram = null;
            _lineProgram = null;
            _decalProgram = null;
            _meshes = [];
            _materials = [];
            _overlayTextures = [];
            _gridVbo = 0;
            _gridVertexCount = 0;
            _groundVbo = 0;
            _groundTextureHandle = 0;
            _groundUploaded = null;
            _uploadedScene = null;
            _sceneUploaded = false;
            var scene = _scene;
            if (scene != null) lock (_uploadLock) { _pendingScene = scene; }
            _isGlReady = false;
            PostGlStateChanged();
        }
        catch (Exception ex)
        {
            EditorLog.WriteException("GL context loss handling failed", ex);
        }
    }

    void RenderAssetGl(GlInterface gl, int fb)
    {
        try
        {
            RenderFrame(gl, fb);
        }
        catch (Exception ex)
        {
            EditorLog.WriteException("GL render failed", ex);
        }
    }

    void RenderFrame(GlInterface gl, int fb)
    {
        var bindings = _gl;
        var meshProgram = _meshProgram;
        var lineProgram = _lineProgram;
        var decalProgram = _decalProgram;
        if (bindings == null || meshProgram == null || lineProgram == null || decalProgram == null) return;
        var g = bindings.Gl;

        var (width, height) = PixelSize();
        g.Viewport(0, 0, width, height);

        g.Enable(GlConsts.GL_DEPTH_TEST);
        g.DepthFunc(GlBindings.GL_LEQUAL);
        g.DepthMask(1);
        g.Disable(GlConsts.GL_CULL_FACE);
        g.Disable(GlBindings.GL_BLEND);
        g.Disable(GlConsts.GL_SCISSOR_TEST);
        bindings.PixelStorei(GlBindings.GL_UNPACK_ALIGNMENT, 1);
        g.ActiveTexture(GlConsts.GL_TEXTURE0);

        bool frontPreview;lock(_screenshotLock){frontPreview=_pendingScreenshot!=null&&_frontPreviewScreenshot;}
        if(frontPreview)g.ClearColor(0,0,0,0);else g.ClearColor(0.62f, 0.72f, 0.85f, 1f);
        g.ClearDepth(1f);
        g.Clear(GlConsts.GL_COLOR_BUFFER_BIT | GlConsts.GL_DEPTH_BUFFER_BIT);

        UploadPendingScene(bindings);
        var drawScene = _showUnderground && _undergroundScene != null ? _undergroundScene : _scene;
        if (drawScene != null && _uploadedScene != drawScene) UploadScene(bindings, drawScene);
        bindings.CheckError("scene upload");

        float aspect = Bounds.Height > 0 ? (float)(Bounds.Width / Bounds.Height) : 1f;
        var mvp = (frontPreview&&drawScene!=null?(_topPreviewScreenshot?ViewportCamera.TopPreview(drawScene.ViewBounds,aspect):ViewportCamera.FrontPreview(drawScene.ViewBounds,aspect)):_camera.ViewProjection(aspect)) * Geometry.GlClipCorrection;

        EnsureGround(bindings);
        bool underground = _showUnderground;
        // Above ground the terrain is opaque and goes first, so the grid and the building sit on
        // it; in the underground view it goes after the model, blended, so the soil is see-through.
        if (!frontPreview&&!underground) DrawGround(bindings, meshProgram, mvp, translucent: false);
        if (!frontPreview&&_showGrid && _gridVbo != 0) DrawGrid(bindings, lineProgram, mvp);
        DrawMeshes(bindings, meshProgram, lineProgram, mvp);
        if (!frontPreview&&underground) DrawGround(bindings, meshProgram, mvp, translucent: true);
        if(!frontPreview)DrawOverlay(bindings, lineProgram, decalProgram, mvp);

        // Restore every state the frame touched, then hand the framebuffer back intact.
        g.BindFramebuffer(GlConsts.GL_FRAMEBUFFER, fb);
        g.Disable(GlConsts.GL_DEPTH_TEST);
        g.Disable(GlBindings.GL_BLEND);
        g.Disable(GlConsts.GL_CULL_FACE);
        g.Disable(GlConsts.GL_SCISSOR_TEST);
        g.Disable(GlBindings.GL_POLYGON_OFFSET_FILL);
        g.DepthMask(1);
        bindings.ColorMask(true, true, true, true);
        g.UseProgram(0);
        g.BindBuffer(GlConsts.GL_ARRAY_BUFFER, 0);
        g.BindBuffer(GlConsts.GL_ELEMENT_ARRAY_BUFFER, 0);
        g.BindTexture(GlConsts.GL_TEXTURE_2D, 0);
        bindings.DisableVertexAttribArray(0);
        bindings.DisableVertexAttribArray(1);
        bindings.DisableVertexAttribArray(2);
        bindings.CheckError("frame");

        ServeScreenshot(bindings, fb, width, height);
        PostToUi(() => FrameRendered?.Invoke());
    }

    (int Width, int Height) PixelSize()
    {
        double scaling = VisualRoot?.RenderScaling ?? 1.0;
        return (Math.Max(1, (int)Math.Round(Bounds.Width * scaling)), Math.Max(1, (int)Math.Round(Bounds.Height * scaling)));
    }

    unsafe void UniformMatrix(GlBindings bindings, GlProgram program, string name, Matrix4x4 m)
    {
        int location = program.Uniform(name);
        if (location < 0) return;
        bindings.Gl.UniformMatrix4fv(location, 1, false, &m);
    }

    void UploadPendingScene(GlBindings bindings)
    {
        BuildingScene? pending;
        lock (_uploadLock) { pending = _pendingScene; _pendingScene = null; }
        if (pending == null) return;
        UploadScene(bindings, pending);
    }

    void UploadScene(GlBindings bindings, BuildingScene scene)
    {
        DeleteSceneHandles(bindings);
        _materials = new List<UploadedMaterial>(scene.Materials.Count);
        foreach (var material in scene.Materials)
            _materials.Add(new UploadedMaterial(material.Diffuse != null ? UploadTexture(bindings, material.Diffuse) : 0));
        _meshes = new List<UploadedMesh>(scene.Meshes.Count);
        foreach (var mesh in scene.Meshes)
            _meshes.Add(new UploadedMesh(UploadBuffer(bindings, mesh.Interleaved), UploadIndices(bindings, mesh.Indices), UploadIndices(bindings, mesh.EdgeIndices)));
        var grid = BuildingScene.GridLines(scene.ViewBounds, out int minorCount);
        _gridVbo = grid.Length == 0 ? 0 : UploadBuffer(bindings, grid);
        _gridMinorCount = minorCount;
        _gridVertexCount = grid.Length / 3;
        _uploadedScene = scene;
        _sceneUploaded = true;
        EditorLog.Write($"GL scene uploaded: {scene.Meshes.Count} meshes, {scene.Materials.Count} materials, grid {_gridVertexCount} vertices");
    }

    void DeleteSceneHandles(GlBindings bindings)
    {
        var g = bindings.Gl;
        foreach (var mesh in _meshes)
        {
            g.DeleteBuffer(mesh.Vbo);
            g.DeleteBuffer(mesh.Ibo);
            g.DeleteBuffer(mesh.EdgeIbo);
        }
        foreach (var material in _materials)
            if (material.Texture != 0) g.DeleteTexture(material.Texture);
        if (_gridVbo != 0) g.DeleteBuffer(_gridVbo);
        _meshes = [];
        _materials = [];
        _gridVbo = 0;
        _gridVertexCount = 0;
        _uploadedScene = null;
        _sceneUploaded = false;
    }

    unsafe int UploadBuffer(GlBindings bindings, float[] data)
    {
        var g = bindings.Gl;
        int buffer = g.GenBuffer();
        g.BindBuffer(GlConsts.GL_ARRAY_BUFFER, buffer);
        fixed (float* p = data)
            g.BufferData(GlConsts.GL_ARRAY_BUFFER, (IntPtr)(data.Length * 4), (IntPtr)p, GlConsts.GL_STATIC_DRAW);
        g.BindBuffer(GlConsts.GL_ARRAY_BUFFER, 0);
        return buffer;
    }

    unsafe int UploadIndices(GlBindings bindings, ushort[] data)
    {
        var g = bindings.Gl;
        int buffer = g.GenBuffer();
        g.BindBuffer(GlConsts.GL_ELEMENT_ARRAY_BUFFER, buffer);
        fixed (ushort* p = data)
            g.BufferData(GlConsts.GL_ELEMENT_ARRAY_BUFFER, (IntPtr)(data.Length * 2), (IntPtr)p, GlConsts.GL_STATIC_DRAW);
        g.BindBuffer(GlConsts.GL_ELEMENT_ARRAY_BUFFER, 0);
        return buffer;
    }

    unsafe int UploadTexture(GlBindings bindings, RgbaImage image)
    {
        var g = bindings.Gl;
        int texture = g.GenTexture();
        g.BindTexture(GlConsts.GL_TEXTURE_2D, texture);
        bindings.PixelStorei(GlBindings.GL_UNPACK_ALIGNMENT, 1);
        fixed (byte* p = image.Rgba)
            g.TexImage2D(GlConsts.GL_TEXTURE_2D, 0, GlConsts.GL_RGBA, image.Width, image.Height, 0, GlConsts.GL_RGBA, GlConsts.GL_UNSIGNED_BYTE, (IntPtr)p);
        g.TexParameteri(GlConsts.GL_TEXTURE_2D, GlConsts.GL_TEXTURE_MIN_FILTER, GlBindings.GL_LINEAR_MIPMAP_LINEAR);
        g.TexParameteri(GlConsts.GL_TEXTURE_2D, GlConsts.GL_TEXTURE_MAG_FILTER, GlConsts.GL_LINEAR);
        g.TexParameteri(GlConsts.GL_TEXTURE_2D, GlBindings.GL_TEXTURE_WRAP_S, GlBindings.GL_REPEAT);
        g.TexParameteri(GlConsts.GL_TEXTURE_2D, GlBindings.GL_TEXTURE_WRAP_T, GlBindings.GL_REPEAT);
        bindings.GenerateMipmap(GlConsts.GL_TEXTURE_2D);
        return texture;
    }

    /// <summary>Uploads the ground quad once and the current <see cref="GroundTexture"/> whenever it
    /// changed (the mesh program's layout: position, normal, uv; the uv repeats every tile).</summary>
    void EnsureGround(GlBindings bindings)
    {
        if (_groundVbo == 0)
        {
            const float e = GroundExtent, t = GroundExtent / GroundTileMetres;
            _groundVbo = UploadBuffer(bindings, new float[]
            {
                -e, 0f, -e, 0f, 1f, 0f, -t, -t,
                 e, 0f, -e, 0f, 1f, 0f,  t, -t,
                 e, 0f,  e, 0f, 1f, 0f,  t,  t,
                -e, 0f, -e, 0f, 1f, 0f, -t, -t,
                 e, 0f,  e, 0f, 1f, 0f,  t,  t,
                -e, 0f,  e, 0f, 1f, 0f, -t,  t,
            });
        }
        var image = _groundImage;
        if (ReferenceEquals(image, _groundUploaded)) return;
        if (_groundTextureHandle != 0) bindings.Gl.DeleteTexture(_groundTextureHandle);
        _groundTextureHandle = image != null ? UploadTexture(bindings, image) : 0;
        _groundUploaded = image;
    }

    void DeleteGroundHandles(GlBindings bindings)
    {
        var g = bindings.Gl;
        if (_groundVbo != 0) g.DeleteBuffer(_groundVbo);
        if (_groundTextureHandle != 0) g.DeleteTexture(_groundTextureHandle);
        _groundVbo = 0;
        _groundTextureHandle = 0;
        _groundUploaded = null;
    }

    /// <summary>
    /// Draws the ground plane with the mesh program. It is pushed back by a polygon offset so a
    /// floor that lies exactly on the ground (the fixture's slab, the grid lines) wins the depth test
    /// instead of flickering. Translucent (the underground view) it blends over what was drawn
    /// before without writing depth, so the underground model shows through the soil.
    /// </summary>
    void DrawGround(GlBindings bindings, GlProgram meshProgram, Matrix4x4 mvp, bool translucent)
    {
        if (_groundVbo == 0) return;
        var g = bindings.Gl;
        var sun = Vector3.Normalize(new Vector3(0.4f, 0.8f, 0.3f));

        meshProgram.Use();
        UniformMatrix(bindings, meshProgram, "uMvp", mvp);
        bindings.Uniform3f(meshProgram.Uniform("uSunDir"), sun.X, sun.Y, sun.Z);
        bindings.Uniform1i(meshProgram.Uniform("uTexture"), 0);
        g.Uniform1f(meshProgram.Uniform("uCutHeight"), float.PositiveInfinity);
        bindings.Uniform4f(meshProgram.Uniform("uColor"), GroundColor);
        g.Uniform1f(meshProgram.Uniform("uHasTexture"), _groundTextureHandle != 0 ? 1f : 0f);
        g.Uniform1f(meshProgram.Uniform("uAlpha"), translucent ? SoilAlpha : 1f);
        g.ActiveTexture(GlConsts.GL_TEXTURE0);
        g.BindTexture(GlConsts.GL_TEXTURE_2D, _groundTextureHandle);

        g.Enable(GlBindings.GL_POLYGON_OFFSET_FILL);
        bindings.PolygonOffset(2f, 4f);
        if (translucent)
        {
            g.Enable(GlBindings.GL_BLEND);
            bindings.BlendFunc(GlBindings.GL_SRC_ALPHA, GlBindings.GL_ONE_MINUS_SRC_ALPHA);
            g.DepthMask(0);
        }

        g.BindBuffer(GlConsts.GL_ARRAY_BUFFER, _groundVbo);
        g.VertexAttribPointer(0, 3, GlConsts.GL_FLOAT, 0, 32, IntPtr.Zero);
        g.VertexAttribPointer(1, 3, GlConsts.GL_FLOAT, 0, 32, (IntPtr)12);
        g.VertexAttribPointer(2, 2, GlConsts.GL_FLOAT, 0, 32, (IntPtr)24);
        g.EnableVertexAttribArray(0);
        g.EnableVertexAttribArray(1);
        g.EnableVertexAttribArray(2);
        g.DrawArrays(GlConsts.GL_TRIANGLES, 0, 6);

        if (translucent)
        {
            g.DepthMask(1);
            g.Disable(GlBindings.GL_BLEND);
        }
        g.Disable(GlBindings.GL_POLYGON_OFFSET_FILL);
        g.BindTexture(GlConsts.GL_TEXTURE_2D, 0);
    }

    void DrawGrid(GlBindings bindings, GlProgram lineProgram, Matrix4x4 mvp)
    {
        var g = bindings.Gl;
        lineProgram.Use();
        UniformMatrix(bindings, lineProgram, "uMvp", mvp);
        g.Uniform1f(lineProgram.Uniform("uCutHeight"), float.PositiveInfinity);
        g.BindBuffer(GlConsts.GL_ARRAY_BUFFER, _gridVbo);
        g.VertexAttribPointer(0, 3, GlConsts.GL_FLOAT, 0, 12, IntPtr.Zero);
        g.EnableVertexAttribArray(0);
        bindings.Uniform4f(lineProgram.Uniform("uColor"), MinorGridColor);
        g.DrawArrays(GlBindings.GL_LINES, 0, (IntPtr)_gridMinorCount);
        bindings.Uniform4f(lineProgram.Uniform("uColor"), MajorGridColor);
        g.DrawArrays(GlBindings.GL_LINES, _gridMinorCount, (IntPtr)(_gridVertexCount - _gridMinorCount));
    }

    void DrawMeshes(GlBindings bindings, GlProgram meshProgram, GlProgram lineProgram, Matrix4x4 mvp)
    {
        if (_uploadedScene == null || _meshes.Count == 0) return;
        var g = bindings.Gl;
        var sun = Vector3.Normalize(new Vector3(0.4f, 0.8f, 0.3f));
        float cut = _cutHeight;

        if (!_wireframe)
        {
            meshProgram.Use();
            UniformMatrix(bindings, meshProgram, "uMvp", mvp);
            bindings.Uniform3f(meshProgram.Uniform("uSunDir"), sun.X, sun.Y, sun.Z);
            bindings.Uniform1i(meshProgram.Uniform("uTexture"), 0);
            g.Uniform1f(meshProgram.Uniform("uCutHeight"), cut);
            g.Uniform1f(meshProgram.Uniform("uAlpha"), 1f);

            for (int i = 0; i < _meshes.Count; i++)
            {
                var handles = _meshes[i];
                var meshData = _uploadedScene.Meshes[i];
                g.BindBuffer(GlConsts.GL_ARRAY_BUFFER, handles.Vbo);
                g.VertexAttribPointer(0, 3, GlConsts.GL_FLOAT, 0, 32, IntPtr.Zero);
                g.VertexAttribPointer(1, 3, GlConsts.GL_FLOAT, 0, 32, (IntPtr)12);
                g.VertexAttribPointer(2, 2, GlConsts.GL_FLOAT, 0, 32, (IntPtr)24);
                g.EnableVertexAttribArray(0);
                g.EnableVertexAttribArray(1);
                g.EnableVertexAttribArray(2);
                g.BindBuffer(GlConsts.GL_ELEMENT_ARRAY_BUFFER, handles.Ibo);
                var ranges = meshData.Mesh.Ranges;
                if (ranges.Length == 0) ranges = [new(0, meshData.Indices.Length, meshData.MaterialIndex)];
                foreach (var range in ranges)
                {
                    var material = _materials[range.MaterialIndex];
                    var sceneMaterial = _uploadedScene.Materials[range.MaterialIndex];
                    bindings.Uniform4f(meshProgram.Uniform("uColor"), sceneMaterial.Color);
                    g.Uniform1f(meshProgram.Uniform("uHasTexture"), material.Texture != 0 ? 1f : 0f);
                    g.ActiveTexture(GlConsts.GL_TEXTURE0);
                    g.BindTexture(GlConsts.GL_TEXTURE_2D, material.Texture);
                    g.DrawElements(GlConsts.GL_TRIANGLES, range.IndexCount, GlConsts.GL_UNSIGNED_SHORT,
                        (IntPtr)(range.FirstIndex * sizeof(ushort)));
                }
            }
            return;
        }

        // Wireframe: the building is its edge lines only, nothing filled, so the far side and the
        // ground show through it (until 2026-09-23 the solids were drawn under the edges, which
        // never looked like a wireframe).
        lineProgram.Use();
        UniformMatrix(bindings, lineProgram, "uMvp", mvp);
        bindings.Uniform4f(lineProgram.Uniform("uColor"), WireColor);
        g.Uniform1f(lineProgram.Uniform("uCutHeight"), cut);
        for (int i = 0; i < _meshes.Count; i++)
        {
            var handles = _meshes[i];
            var meshData = _uploadedScene.Meshes[i];
            if (meshData.EdgeIndices.Length == 0) continue;
            g.BindBuffer(GlConsts.GL_ARRAY_BUFFER, handles.Vbo);
            g.VertexAttribPointer(0, 3, GlConsts.GL_FLOAT, 0, 32, IntPtr.Zero);
            g.EnableVertexAttribArray(0);
            g.BindBuffer(GlConsts.GL_ELEMENT_ARRAY_BUFFER, handles.EdgeIbo);
            g.DrawElements(GlBindings.GL_LINES, meshData.EdgeIndices.Length, GlConsts.GL_UNSIGNED_SHORT, IntPtr.Zero);
        }
    }

    void DrawOverlay(GlBindings bindings, GlProgram lineProgram, GlProgram decalProgram, Matrix4x4 mvp)
    {
        var overlay = DisplayedOverlay;
        if (overlay == null) return;
        var g = bindings.Gl;

        // Everything blends over the scene; filled geometry is pushed toward the viewer so it never
        // z-fights the mesh it decorates (app.js drawDecals / drawMarkers use offset -1,-1).
        g.Enable(GlBindings.GL_BLEND);
        bindings.BlendFunc(GlBindings.GL_SRC_ALPHA, GlBindings.GL_ONE_MINUS_SRC_ALPHA);
        g.Enable(GlBindings.GL_POLYGON_OFFSET_FILL);
        bindings.PolygonOffset(-1f, -1f);

        if (overlay.Ground.Count > 0)
        {
            BindLine(bindings, lineProgram, mvp);
            foreach (var quad in overlay.Ground)
                DrawFlatQuad(bindings, lineProgram, quad.Corners, quad.Color, false);
        }

        if (overlay.Quads.Count > 0)
        {
            foreach (var quad in overlay.Quads)
            {
                if (quad.Texture != null)
                    DrawTexturedQuad(bindings, lineProgram, decalProgram, mvp, quad);
                else
                {
                    BindLine(bindings, lineProgram, mvp);
                    DrawFlatQuad(bindings, lineProgram, quad.Corners, quad.Color, quad.Outline);
                }
            }
        }

        if (overlay.Tris.Count > 0)
        {
            BindLine(bindings, lineProgram, mvp);
            foreach (var tri in overlay.Tris)
                DrawFlatTri(bindings, lineProgram, tri);
        }

        if (overlay.Lines.Count > 0)
        {
            BindLine(bindings, lineProgram, mvp);
            bindings.LineWidth(2f);
            foreach (var line in overlay.Lines)
                DrawFlatLine(bindings, lineProgram, line.A, line.B, line.Color);
            bindings.LineWidth(1f);
        }

        if (overlay.Handles.Count > 0)
        {
            // Handles always read through the terrain (app.js drawHandles disables the depth test).
            g.Disable(GlConsts.GL_DEPTH_TEST);
            BindLine(bindings, lineProgram, mvp);
            foreach (var handle in overlay.Handles)
                DrawHandle(bindings, lineProgram, handle);
            g.Enable(GlConsts.GL_DEPTH_TEST);
        }

        if (overlay.Gizmo.Count > 0)
        {
            // The transform gizmo is drawn last, blended and with the depth test off, so it always
            // reads through the building and the terrain like Blender's (UI-R19). Its strokes are
            // already triangle ribbons — ANGLE / D3D11 ignores a line width above 1 — and a ring is a
            // few hundred of them, so runs of one colour go up in a single buffer instead of one each.
            g.Disable(GlConsts.GL_DEPTH_TEST);
            BindLine(bindings, lineProgram, mvp);
            var gizmoVerts = new List<float>(overlay.Gizmo.Count * 9);
            var gizmoColor = overlay.Gizmo[0].Color;
            foreach (var tri in overlay.Gizmo)
            {
                if (tri.Color != gizmoColor && gizmoVerts.Count > 0)
                {
                    DrawTriangles(bindings, lineProgram, gizmoColor, gizmoVerts.ToArray());
                    gizmoVerts.Clear();
                }
                gizmoColor = tri.Color;
                gizmoVerts.AddRange(new[]
                {
                    tri.A.X, tri.A.Y, tri.A.Z,
                    tri.B.X, tri.B.Y, tri.B.Z,
                    tri.C.X, tri.C.Y, tri.C.Z,
                });
            }
            if (gizmoVerts.Count > 0) DrawTriangles(bindings, lineProgram, gizmoColor, gizmoVerts.ToArray());
            g.Enable(GlConsts.GL_DEPTH_TEST);
        }

        g.Disable(GlBindings.GL_POLYGON_OFFSET_FILL);
        g.Disable(GlBindings.GL_BLEND);
    }

    void BindLine(GlBindings bindings, GlProgram lineProgram, Matrix4x4 mvp)
    {
        lineProgram.Use();
        UniformMatrix(bindings, lineProgram, "uMvp", mvp);
        bindings.Gl.Uniform1f(lineProgram.Uniform("uCutHeight"), float.PositiveInfinity);
    }

    void DrawFlatQuad(GlBindings bindings, GlProgram lineProgram, Vector3[] corners, Vector4 color, bool outline)
    {
        var verts = new float[]
        {
            corners[0].X, corners[0].Y, corners[0].Z,
            corners[1].X, corners[1].Y, corners[1].Z,
            corners[2].X, corners[2].Y, corners[2].Z,
            corners[0].X, corners[0].Y, corners[0].Z,
            corners[2].X, corners[2].Y, corners[2].Z,
            corners[3].X, corners[3].Y, corners[3].Z,
        };
        DrawTriangles(bindings, lineProgram, color, verts);
        if (outline)
            DrawOutline(bindings, lineProgram, corners, new Vector4(color.X, color.Y, color.Z, Math.Min(1f, color.W + 0.45f)));
    }

    void DrawFlatTri(GlBindings bindings, GlProgram lineProgram, OverlayTriangle tri)
    {
        var verts = new float[] { tri.A.X, tri.A.Y, tri.A.Z, tri.B.X, tri.B.Y, tri.B.Z, tri.C.X, tri.C.Y, tri.C.Z };
        DrawTriangles(bindings, lineProgram, tri.Color, verts);
    }

    void DrawTexturedQuad(GlBindings bindings, GlProgram lineProgram, GlProgram decalProgram, Matrix4x4 mvp, OverlayQuad quad)
    {
        int texture = TextureHandle(bindings, quad.Texture!);
        if (texture == 0) return;
        var g = bindings.Gl;
        decalProgram.Use();
        UniformMatrix(bindings, decalProgram, "uMvp", mvp);
        bindings.Uniform1i(decalProgram.Uniform("uTexture"), 0);
        g.ActiveTexture(GlConsts.GL_TEXTURE0);
        g.BindTexture(GlConsts.GL_TEXTURE_2D, texture);
        var tint = quad.Tint ?? quad.Color;
        bindings.Uniform4f(decalProgram.Uniform("uTint"), tint);
        g.Uniform1f(decalProgram.Uniform("uSelected"), RgbEquals(quad.Color, SelectedRgb) ? 1f : 0f);
        g.Uniform1f(decalProgram.Uniform("uInvalid"), RgbEquals(quad.Color, InvalidRgb) ? 1f : 0f);

        // Connection artwork faces right in its source PNG, so its right edge maps to the
        // front/near edge and U runs near->far (the decal points outward); RAIL_ALLOWPASS_INPUT
        // flips this. Bay quads pass explicit Uvs (U across the bay, V stop->turn).
        var uv = quad.Uvs ?? (quad.UvRotated
            ? new Vector2[] { new(1f, 1f), new(1f, 0f), new(0f, 0f), new(0f, 1f) }
            : new Vector2[] { new(0f, 0f), new(0f, 1f), new(1f, 1f), new(1f, 0f) });
        var verts = TexturedQuadVerts(quad.Corners, uv);
        int vbo = UploadDynamic(bindings, verts);
        g.BindBuffer(GlConsts.GL_ARRAY_BUFFER, vbo);
        g.VertexAttribPointer(0, 3, GlConsts.GL_FLOAT, 0, 20, IntPtr.Zero);
        g.VertexAttribPointer(1, 2, GlConsts.GL_FLOAT, 0, 20, (IntPtr)12);
        g.EnableVertexAttribArray(0);
        g.EnableVertexAttribArray(1);
        g.DrawArrays(GlConsts.GL_TRIANGLES, 0, 6);
        g.DeleteBuffer(vbo);
        bindings.DisableVertexAttribArray(1);

        if (quad.Outline)
        {
            BindLine(bindings, lineProgram, mvp);
            DrawOutline(bindings, lineProgram, quad.Corners, new Vector4(quad.Color.X, quad.Color.Y, quad.Color.Z, Math.Min(1f, quad.Color.W + 0.45f)));
        }
    }

    void DrawOutline(GlBindings bindings, GlProgram lineProgram, Vector3[] corners, Vector4 color)
    {
        var verts = new float[8 * 3];
        for (int i = 0; i < 4; i++)
        {
            var a = corners[i];
            var b = corners[(i + 1) % 4];
            int o = i * 6;
            verts[o] = a.X; verts[o + 1] = a.Y; verts[o + 2] = a.Z;
            verts[o + 3] = b.X; verts[o + 4] = b.Y; verts[o + 5] = b.Z;
        }
        DrawLines(bindings, lineProgram, color, verts);
    }

    void DrawFlatLine(GlBindings bindings, GlProgram lineProgram, Vector3 a, Vector3 b, Vector4 color)
        => DrawLines(bindings, lineProgram, color, new float[] { a.X, a.Y, a.Z, b.X, b.Y, b.Z });

    void DrawLines(GlBindings bindings, GlProgram lineProgram, Vector4 color, float[] verts)
    {
        var g = bindings.Gl;
        bindings.Uniform4f(lineProgram.Uniform("uColor"), color);
        int vbo = UploadDynamic(bindings, verts);
        g.BindBuffer(GlConsts.GL_ARRAY_BUFFER, vbo);
        g.VertexAttribPointer(0, 3, GlConsts.GL_FLOAT, 0, 12, IntPtr.Zero);
        g.EnableVertexAttribArray(0);
        g.DrawArrays(GlBindings.GL_LINES, 0, verts.Length / 3);
        g.DeleteBuffer(vbo);
    }

    void DrawTriangles(GlBindings bindings, GlProgram lineProgram, Vector4 color, float[] verts)
    {
        var g = bindings.Gl;
        bindings.Uniform4f(lineProgram.Uniform("uColor"), color);
        int vbo = UploadDynamic(bindings, verts);
        g.BindBuffer(GlConsts.GL_ARRAY_BUFFER, vbo);
        g.VertexAttribPointer(0, 3, GlConsts.GL_FLOAT, 0, 12, IntPtr.Zero);
        g.EnableVertexAttribArray(0);
        g.DrawArrays(GlConsts.GL_TRIANGLES, 0, verts.Length / 3);
        g.DeleteBuffer(vbo);
    }

    void DrawHandle(GlBindings bindings, GlProgram lineProgram, OverlayHandle handle)
    {
        switch (handle.Shape)
        {
            case HandleShape.TurnPoint:
            {
                float s = handle.Size * 1.3f;
                DrawDiamond(bindings, lineProgram, handle.Point, s, handle.Color);
                var ring = new float[16 * 6];
                float r = s * 1.9f;
                for (int i = 0; i < 16; i++)
                {
                    float a0 = i / 16f * MathF.PI * 2f;
                    float a1 = (i + 1) / 16f * MathF.PI * 2f;
                    int o = i * 6;
                    ring[o] = handle.Point.X + MathF.Cos(a0) * r;
                    ring[o + 1] = handle.Point.Y;
                    ring[o + 2] = handle.Point.Z + MathF.Sin(a0) * r;
                    ring[o + 3] = handle.Point.X + MathF.Cos(a1) * r;
                    ring[o + 4] = handle.Point.Y;
                    ring[o + 5] = handle.Point.Z + MathF.Sin(a1) * r;
                }
                bindings.LineWidth(2f);
                DrawLines(bindings, lineProgram, handle.Color, ring);
                bindings.LineWidth(1f);
                return;
            }
            case HandleShape.Diamond:
                DrawDiamond(bindings, lineProgram, handle.Point, handle.Size, handle.Color);
                return;
            default: // Square
            {
                float s = handle.Size;
                var quad = new Vector3[]
                {
                    new(handle.Point.X - s, handle.Point.Y, handle.Point.Z - s),
                    new(handle.Point.X + s, handle.Point.Y, handle.Point.Z - s),
                    new(handle.Point.X + s, handle.Point.Y, handle.Point.Z + s),
                    new(handle.Point.X - s, handle.Point.Y, handle.Point.Z + s),
                };
                DrawFlatQuad(bindings, lineProgram, quad, handle.Color, false);
                return;
            }
        }
    }

    void DrawDiamond(GlBindings bindings, GlProgram lineProgram, Vector3 point, float s, Vector4 color)
    {
        var verts = new float[]
        {
            point.X - s, point.Y, point.Z,
            point.X, point.Y, point.Z - s,
            point.X + s, point.Y, point.Z,
            point.X - s, point.Y, point.Z,
            point.X + s, point.Y, point.Z,
            point.X, point.Y, point.Z + s,
        };
        DrawTriangles(bindings, lineProgram, color, verts);
    }

    float[] TexturedQuadVerts(Vector3[] corners, Vector2[] uv)
    {
        int[] idx = [0, 1, 2, 0, 2, 3];
        var verts = new float[30];
        for (int i = 0; i < 6; i++)
        {
            var c = corners[idx[i]];
            var t = uv[idx[i]];
            int o = i * 5;
            verts[o] = c.X; verts[o + 1] = c.Y; verts[o + 2] = c.Z;
            verts[o + 3] = t.X; verts[o + 4] = t.Y;
        }
        return verts;
    }

    unsafe int UploadDynamic(GlBindings bindings, float[] data)
    {
        var g = bindings.Gl;
        int buffer = g.GenBuffer();
        g.BindBuffer(GlConsts.GL_ARRAY_BUFFER, buffer);
        fixed (float* p = data)
            g.BufferData(GlConsts.GL_ARRAY_BUFFER, (IntPtr)(data.Length * 4), (IntPtr)p, GlBindings.GL_DYNAMIC_DRAW);
        return buffer;
    }

    int TextureHandle(GlBindings bindings, OverlayTexture texture)
    {
        if (_overlayTextures.TryGetValue(texture, out int existing)) return existing;
        int handle = UploadTexture(bindings, texture.Image);
        _overlayTextures[texture] = handle;
        return handle;
    }

    void FreeOverlayTextures(GlBindings bindings)
    {
        var g = bindings.Gl;
        foreach (var handle in _overlayTextures.Values)
            g.DeleteTexture(handle);
        _overlayTextures = [];
    }

    static bool RgbEquals(Vector4 color, Vector3 rgb) =>
        MathF.Abs(color.X - rgb.X) < 0.01f && MathF.Abs(color.Y - rgb.Y) < 0.01f && MathF.Abs(color.Z - rgb.Z) < 0.01f;

    void ServeScreenshot(GlBindings bindings, int fb, int width, int height)
    {
        Action<WriteableBitmap?>? callback;
        lock (_screenshotLock) { callback = _pendingScreenshot; }
        if (callback == null || !_sceneUploaded) return;
        WriteableBitmap? bitmap = null;
        try
        {
            bitmap = ReadBack(bindings, fb, width, height, _frontPreviewScreenshot);
        }
        catch (Exception ex)
        {
            EditorLog.WriteException("GL screenshot readback", ex);
        }
        lock (_screenshotLock) { if (ReferenceEquals(_pendingScreenshot, callback)) _pendingScreenshot = null; }
        PostToUi(() => callback(bitmap));
    }

    unsafe WriteableBitmap ReadBack(GlBindings bindings, int fb, int width, int height, bool transparent=false)
    {
        var g = bindings.Gl;
        g.BindFramebuffer(GlConsts.GL_FRAMEBUFFER, fb);
        bindings.PixelStorei(GlBindings.GL_PACK_ALIGNMENT, 1);
        int rowBytes = width * 4;
        var rgba = new byte[rowBytes * height];
        fixed (byte* p = rgba)
            bindings.ReadPixels(0, 0, width, height, GlConsts.GL_RGBA, GlConsts.GL_UNSIGNED_BYTE, p);

        var bitmap = new WriteableBitmap(new PixelSize(width, height), new Avalonia.Vector(96, 96), PixelFormats.Rgba8888, transparent?AlphaFormat.Unpremul:AlphaFormat.Opaque);
        using (var locked = bitmap.Lock())
        {
            for (int y = 0; y < height; y++)
            {
                int source = (height - 1 - y) * rowBytes;   // GL rows are bottom-up; flip them.
                byte* destination = (byte*)locked.Address + y * locked.RowBytes;
                for (int x = 0; x < rowBytes; x++) destination[x] = rgba[source + x];
            }
        }
        return bitmap;
    }
}
