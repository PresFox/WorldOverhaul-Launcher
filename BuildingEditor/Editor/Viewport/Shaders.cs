namespace WorldOverhaul.BuildingEditor.Viewport;

/// <summary>
/// The viewport's GLSL sources, authored once in ES 1.00 form and adapted per context by
/// <see cref="ShaderDialect"/>. The mesh program draws a textured, two-sided lambert surface with a
/// height cut and a uniform alpha (1 for meshes, under 1 for the see-through ground of the
/// underground view); the line program draws the grid and the wireframe edges, also cut by height.
/// </summary>
internal static class Shaders
{
    public static readonly string[] MeshAttributes = ["aPosition", "aNormal", "aUv"];
    public static readonly string[] LineAttributes = ["aPosition"];
    public static readonly string[] DecalAttributes = ["aPosition", "aUV"];

    public const string MeshVertex = """
        attribute vec3 aPosition;
        attribute vec3 aNormal;
        attribute vec2 aUv;
        uniform mat4 uMvp;
        varying vec3 vNormal;
        varying vec2 vUv;
        varying float vWorldY;
        void main() {
            gl_Position = uMvp * vec4(aPosition, 1.0);
            vNormal = aNormal;
            vUv = aUv;
            vWorldY = aPosition.y;
        }
        """;

    public const string MeshFragment = """
        precision mediump float;
        varying vec3 vNormal;
        varying vec2 vUv;
        varying float vWorldY;
        uniform vec3 uSunDir;
        uniform vec4 uColor;
        uniform float uHasTexture;
        uniform float uCutHeight;
        uniform float uAlpha;
        uniform sampler2D uTexture;
        void main() {
            if (vWorldY > uCutHeight) discard;
            vec3 normal = normalize(vNormal);
            float lambert = abs(dot(normal, uSunDir));
            float light = 0.45 + 0.55 * lambert;
            vec3 base = uHasTexture > 0.5 ? texture2D(uTexture, vUv).rgb : uColor.rgb;
            gl_FragColor = vec4(base * light, uAlpha);
        }
        """;

    public const string LineVertex = """
        attribute vec3 aPosition;
        uniform mat4 uMvp;
        varying float vWorldY;
        void main() {
            gl_Position = uMvp * vec4(aPosition, 1.0);
            vWorldY = aPosition.y;
        }
        """;

    public const string LineFragment = """
        precision mediump float;
        varying float vWorldY;
        uniform vec4 uColor;
        uniform float uCutHeight;
        void main() {
            if (vWorldY > uCutHeight) discard;
            gl_FragColor = uColor;
        }
        """;

    // The decal program draws a textured quad (connection decals and game-marked bays). It matches
    // app.js:104-109: pixels under 8% alpha are discarded, uTint multiplies the artwork rgb and
    // scales alpha (clamped to 1), and the invalid / selected mixes fire before the write.
    public const string DecalVertex = """
        attribute vec3 aPosition;
        attribute vec2 aUV;
        uniform mat4 uMvp;
        varying vec2 vUV;
        void main() {
            gl_Position = uMvp * vec4(aPosition, 1.0);
            vUV = aUV;
        }
        """;

    public const string DecalFragment = """
        precision mediump float;
        varying vec2 vUV;
        uniform sampler2D uTexture;
        uniform vec4 uTint;
        uniform float uSelected;
        uniform float uInvalid;
        void main() {
            vec4 c = texture2D(uTexture, vUV);
            if (c.a < 0.08) discard;
            c = vec4(c.rgb * uTint.rgb, min(1.0, c.a * uTint.a));
            if (uInvalid > 0.5) c.rgb = mix(c.rgb, vec3(1.0, 0.05, 0.025), 0.72);
            if (uSelected > 0.5) c.rgb = mix(c.rgb, vec3(0.86, 0.94, 0.28), 0.42);
            gl_FragColor = c;
        }
        """;
}
