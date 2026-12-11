using Godot;

namespace CXRacers.Tracks;

/// <summary>
/// The warm, cosy look of the built-in tracks: procedural textures (asphalt, grass, sand, wall
/// grit), a painted sky with soft clouds, and the lighting setup. Everything is generated at
/// runtime from noise, so there are no texture files to license.
/// </summary>
public static class TrackLook
{
    // ------------------------------------------------------------------ textures

    private static NoiseTexture2D Noise(int seed, float frequency, FastNoiseLite.NoiseTypeEnum type, Gradient ramp,
        bool normalMap = false, float bump = 6f, int size = 512, int octaves = 4)
    {
        return new NoiseTexture2D
        {
            Width = size,
            Height = size,
            Seamless = true,
            AsNormalMap = normalMap,
            BumpStrength = bump,
            GenerateMipmaps = true,
            ColorRamp = normalMap ? null : ramp,
            Noise = new FastNoiseLite
            {
                Seed = seed,
                NoiseType = type,
                Frequency = frequency,
                FractalOctaves = octaves,
                FractalType = FastNoiseLite.FractalTypeEnum.Fbm,
            },
        };
    }

    private static Gradient Ramp(params (float Offset, Color Color)[] stops)
    {
        var g = new Gradient();
        g.Offsets = System.Array.ConvertAll(stops, s => s.Offset);
        g.Colors = System.Array.ConvertAll(stops, s => s.Color);
        return g;
    }

    /// <summary>Speckled asphalt with a slight bumpy normal map. Tinted by the track's road colour.</summary>
    public static StandardMaterial3D Road(TrackDefinition def)
    {
        var c = def.RoadColor;
        if (LoadSet("road") is { } set)
        {
            var tyreWear = Noise(12, 0.01f, FastNoiseLite.NoiseTypeEnum.SimplexSmooth, Ramp((0f, new Color(0.86f, 0.86f, 0.86f)), (0.55f, Colors.White), (1f, Colors.White)), octaves: 3);
            var road = set.Material(c);
            road.DetailEnabled = true;
            road.DetailAlbedo = tyreWear;
            road.DetailBlendMode = BaseMaterial3D.BlendModeEnum.Mul;
            road.DetailUVLayer = BaseMaterial3D.DetailUV.UV1;
            road.Uv1Scale = new Vector3(3f, 3f, 1f);
            road.NormalScale = 0.6f;
            if (def.Night) road.Roughness = 0.7f; // RoughnessTexture is multiplied by this
            road.CullMode = BaseMaterial3D.CullModeEnum.Disabled;
            return road;
        }
        // Fine aggregate speckle, low contrast; big soft blotches (tyre wear, patches) on top.
        var albedo = Noise(11, 0.35f, FastNoiseLite.NoiseTypeEnum.Value, Ramp(
            (0f, c.Darkened(0.12f)), (0.5f, c), (0.85f, c.Lightened(0.06f)), (1f, c.Lightened(0.2f))), octaves: 2);
        var tyreMarks = Noise(12, 0.01f, FastNoiseLite.NoiseTypeEnum.SimplexSmooth, Ramp((0f, new Color(0.86f, 0.86f, 0.86f)), (0.55f, Colors.White), (1f, Colors.White)), octaves: 3);
        return new StandardMaterial3D
        {
            AlbedoTexture = albedo,
            NormalEnabled = true,
            NormalTexture = Noise(11, 0.35f, FastNoiseLite.NoiseTypeEnum.Value, null, normalMap: true, bump: 2f, octaves: 2),
            NormalScale = 0.25f,
            DetailEnabled = true,
            DetailAlbedo = tyreMarks,
            DetailBlendMode = BaseMaterial3D.BlendModeEnum.Mul,
            DetailUVLayer = BaseMaterial3D.DetailUV.UV1,
            Roughness = def.Night ? 0.55f : 0.82f, // night roads look freshly rained on
            Uv1Scale = new Vector3(3f, 3f, 1f),
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
            TextureFilter = BaseMaterial3D.TextureFilterEnum.LinearWithMipmapsAnisotropic,
        };
    }

    /// <summary>Soft mottled ground: grass, sand or dirt depending on the colour. World-space so it tiles across the whole map.</summary>
    public static StandardMaterial3D Ground(TrackDefinition def)
    {
        var c = def.GroundColor;
        if (def.GroundTexture.Length > 0 && LoadSet(def.GroundTexture) is { } set)
        {
            // The photo texture tiles every 4 m; a big soft light/dark pattern on top hides the repeat.
            var patches = Noise(21, 0.012f, FastNoiseLite.NoiseTypeEnum.SimplexSmooth, Ramp(
                (0f, new Color(0.78f, 0.78f, 0.78f)), (0.5f, Colors.White), (1f, new Color(1f, 1f, 0.92f))), size: 1024, octaves: 4);
            var ground = set.Material(c);
            ground.Uv1Triplanar = true;
            ground.Uv1WorldTriplanar = true;
            ground.Uv1Scale = new Vector3(0.25f, 0.25f, 0.25f);
            ground.DetailEnabled = true;
            ground.DetailAlbedo = patches;
            ground.DetailBlendMode = BaseMaterial3D.BlendModeEnum.Mul;
            ground.UV2Triplanar = true;
            ground.UV2WorldTriplanar = true;
            ground.UV2Scale = new Vector3(0.012f, 0.012f, 0.012f);
            ground.DetailUVLayer = BaseMaterial3D.DetailUV.UV2;
            return ground;
        }
        var albedo = Noise(21, 0.012f, FastNoiseLite.NoiseTypeEnum.SimplexSmooth, Ramp(
            (0f, c.Darkened(0.18f)), (0.4f, c), (0.7f, c.Lightened(0.08f)), (1f, new Color(c.R * 1.05f, c.G * 1.1f, c.B * 0.85f))), size: 1024, octaves: 5);
        var grain = Noise(22, 0.25f, FastNoiseLite.NoiseTypeEnum.Value, Ramp((0f, new Color(0.85f, 0.85f, 0.85f)), (1f, Colors.White)), octaves: 2);
        return new StandardMaterial3D
        {
            AlbedoTexture = albedo,
            Uv1Triplanar = true,
            Uv1WorldTriplanar = true,
            Uv1Scale = new Vector3(0.012f, 0.012f, 0.012f),
            DetailEnabled = true,
            DetailAlbedo = grain,
            DetailBlendMode = BaseMaterial3D.BlendModeEnum.Mul,
            UV2Triplanar = true,
            UV2WorldTriplanar = true,
            UV2Scale = new Vector3(0.35f, 0.35f, 0.35f),
            DetailUVLayer = BaseMaterial3D.DetailUV.UV2,
            Roughness = 1f,
            TextureFilter = BaseMaterial3D.TextureFilterEnum.LinearWithMipmapsAnisotropic,
        };
    }

    /// <summary>Vertex-coloured surfaces (walls, kerbs, ramps) with a little painted-concrete grit.</summary>
    public static StandardMaterial3D Painted(float roughness = 0.75f)
    {
        var concrete = LoadSet("concrete");
        var grit = concrete?.Albedo ?? Noise(31, 0.15f, FastNoiseLite.NoiseTypeEnum.Perlin, Ramp((0f, new Color(0.8f, 0.8f, 0.8f)), (0.6f, new Color(0.95f, 0.95f, 0.95f)), (1f, Colors.White)), size: 256, octaves: 3);
        return new StandardMaterial3D
        {
            VertexColorUseAsAlbedo = true,
            AlbedoTexture = grit,
            // The concrete photo averages ~65% grey: brighten so painted colours keep their brightness.
            AlbedoColor = concrete != null ? new Color(1.45f, 1.45f, 1.45f) : Colors.White,
            NormalEnabled = concrete != null,
            NormalTexture = concrete?.Normal,
            NormalScale = 0.5f,
            Uv1Triplanar = true,
            Uv1WorldTriplanar = true,
            Uv1Scale = new Vector3(0.25f, 0.25f, 0.25f),
            Roughness = roughness,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
        };
    }

    // ------------------------------------------------------------------ downloaded textures

    /// <summary>A photo texture set from art/textures/&lt;name&gt;/ (albedo, normal, roughness .jpg/.png).</summary>
    public sealed class TextureSet
    {
        public Texture2D Albedo, Normal, Roughness;
        public Color Average = new(0.5f, 0.5f, 0.5f);

        /// <summary>A material whose average colour comes out as <paramref name="target"/>, so each track keeps its palette.</summary>
        public StandardMaterial3D Material(Color target) => new()
        {
            AlbedoTexture = Albedo,
            AlbedoColor = new Color(target.R / Mathf.Max(Average.R, 0.02f), target.G / Mathf.Max(Average.G, 0.02f), target.B / Mathf.Max(Average.B, 0.02f)),
            NormalEnabled = Normal != null,
            NormalTexture = Normal,
            RoughnessTexture = Roughness,
            Roughness = 1f,
            TextureFilter = BaseMaterial3D.TextureFilterEnum.LinearWithMipmapsAnisotropic,
        };
    }

    private static readonly System.Collections.Generic.Dictionary<string, TextureSet> _sets = new();

    public static TextureSet LoadSet(string name)
    {
        if (_sets.TryGetValue(name, out var cached)) return cached;
        Texture2D Load(string map)
        {
            foreach (var ext in new[] { ".jpg", ".png", ".webp" })
            {
                string path = $"res://art/textures/{name}/{map}{ext}";
                if (ResourceLoader.Exists(path)) return GD.Load<Texture2D>(path);
            }
            return null;
        }
        TextureSet set = null;
        if (Load("albedo") is { } albedo)
        {
            set = new TextureSet { Albedo = albedo, Normal = Load("normal"), Roughness = Load("roughness") };
            var img = albedo.GetImage();
            if (img != null)
            {
                if (img.IsCompressed()) img.Decompress();
                img.Resize(16, 16, Image.Interpolation.Bilinear);
                float r = 0, g = 0, b = 0;
                for (int y = 0; y < 16; y++)
                    for (int x = 0; x < 16; x++) { var p = img.GetPixel(x, y); r += p.R; g += p.G; b += p.B; }
                set.Average = new Color(r / 256, g / 256, b / 256);
            }
        }
        _sets[name] = set;
        return set;
    }

    // ------------------------------------------------------------------ sky & light

    private const string SkyShader = @"
shader_type sky;
render_mode use_debanding;

uniform vec3 top_color : source_color;
uniform vec3 horizon_color : source_color;
uniform vec3 ground_color : source_color;
uniform vec3 cloud_color : source_color = vec3(1.0);
uniform float cloud_cover = 0.5;
uniform float stars = 0.0;
uniform float sun_size = 0.03;

float hash(vec2 p) { return fract(sin(dot(p, vec2(127.1, 311.7))) * 43758.5453); }
float noise(vec2 p) {
    vec2 i = floor(p); vec2 f = fract(p);
    vec2 u = f * f * (3.0 - 2.0 * f);
    return mix(mix(hash(i), hash(i + vec2(1, 0)), u.x), mix(hash(i + vec2(0, 1)), hash(i + vec2(1, 1)), u.x), u.y);
}
float fbm(vec2 p) {
    float v = 0.0; float a = 0.5;
    for (int i = 0; i < 5; i++) { v += a * noise(p); p *= 2.03; a *= 0.5; }
    return v;
}

void sky() {
    vec3 d = EYEDIR;
    float h = d.y;
    vec3 col = mix(horizon_color, top_color, smoothstep(0.0, 0.55, h));
    col = mix(col, ground_color, smoothstep(0.0, -0.08, h));

    vec3 sun_dir = LIGHT0_ENABLED ? LIGHT0_DIRECTION : vec3(0.0, 1.0, 0.0);
    vec3 sun_col = LIGHT0_ENABLED ? LIGHT0_COLOR : vec3(1.0);
    float sd = max(dot(d, sun_dir), 0.0);
    // Warm haze around the sun, then a soft disc.
    col += sun_col * pow(sd, 8.0) * 0.25 + sun_col * pow(sd, 64.0) * 0.4;
    col = mix(col, sun_col * 2.5, smoothstep(1.0 - sun_size * 0.02, 1.0 - sun_size * 0.012, sd));

    if (h > 0.0) {
        // Clouds on a flat layer: big soft puffs, lit on the sun side.
        vec2 uv = d.xz / (h + 0.12) * 1.4;
        float n = fbm(uv * 1.3 + vec2(3.1, 7.7));
        float c = smoothstep(1.0 - cloud_cover, 1.05 - cloud_cover * 0.55, n);
        float lit = clamp(fbm(uv * 1.3 + sun_dir.xz * 0.15 + vec2(3.1, 7.7)) - n + 0.6, 0.0, 1.0);
        vec3 cc = mix(cloud_color * 0.72, cloud_color * 1.08 + sun_col * 0.12, lit);
        c *= smoothstep(0.0, 0.18, h); // fade into the horizon haze
        col = mix(col, cc, c * 0.92);

        if (stars > 0.0) {
            vec2 sp = floor(d.xz / (h + 0.3) * 260.0);
            float s = step(0.9975, hash(sp)) * (0.5 + 0.5 * hash(sp + 1.7));
            col += vec3(s) * stars * (1.0 - c) * smoothstep(0.05, 0.3, h);
        }
    }
    COLOR = col;
}
";

    public static Sky MakeSky(TrackDefinition def)
    {
        var mat = new ShaderMaterial { Shader = new Shader { Code = SkyShader } };
        mat.SetShaderParameter("top_color", def.SkyTop);
        mat.SetShaderParameter("horizon_color", def.SkyHorizon);
        mat.SetShaderParameter("ground_color", def.GroundColor.Darkened(0.3f));
        mat.SetShaderParameter("cloud_color", def.Night ? new Color("3a3160") : def.SkyHorizon.Lerp(Colors.White, 0.75f));
        mat.SetShaderParameter("cloud_cover", def.Night ? 0.35f : 0.5f);
        mat.SetShaderParameter("stars", def.Night ? 1.2f : 0f);
        return new Sky { SkyMaterial = mat, ProcessMode = Sky.ProcessModeEnum.Quality, RadianceSize = Sky.RadianceSizeEnum.Size256 };
    }

    public static Godot.Environment MakeEnvironment(TrackDefinition def)
    {
        bool night = def.Night;
        return new Godot.Environment
        {
            BackgroundMode = Godot.Environment.BGMode.Sky,
            Sky = MakeSky(def),
            AmbientLightSource = Godot.Environment.AmbientSource.Sky,
            AmbientLightEnergy = night ? 0.7f : 0.9f,
            ReflectedLightSource = Godot.Environment.ReflectionSource.Sky,
            TonemapMode = Godot.Environment.ToneMapper.Filmic,
            TonemapExposure = night ? 1.1f : 1.0f,
            TonemapWhite = 6f,
            // Soft contact shadows under karts, walls and trees (Forward+ only; ignored elsewhere).
            SsaoEnabled = true,
            SsaoRadius = 1.5f,
            SsaoIntensity = 1.6f,
            SsaoLightAffect = 0.1f,
            SsilEnabled = false,
            GlowEnabled = true,
            GlowIntensity = night ? 1.1f : 0.35f,
            GlowBloom = night ? 0.12f : 0.04f,
            GlowHdrThreshold = night ? 0.9f : 1.1f,
            GlowBlendMode = Godot.Environment.GlowBlendModeEnum.Softlight,
            FogEnabled = true,
            FogLightColor = def.SkyHorizon.Lerp(Colors.White, 0.15f),
            FogDensity = night ? 0.0035f : 0.0011f,
            FogSunScatter = 0.25f,
            FogAerialPerspective = 0.35f,
            FogSkyAffect = 0.2f,
            AdjustmentEnabled = true,
            AdjustmentSaturation = 1.12f,
            AdjustmentContrast = 1.04f,
            AdjustmentBrightness = 1.02f,
        };
    }

    public static void AddLights(Node3D parent, TrackDefinition def)
    {
        bool night = def.Night;
        parent.AddChild(new DirectionalLight3D
        {
            Name = "Sun",
            LightColor = def.SunColor,
            LightEnergy = night ? 0.35f : 1.15f,
            LightAngularDistance = 1.2f, // softer shadow edges
            ShadowEnabled = true,
            ShadowBlur = 1.6f,
            ShadowBias = 0.04f,
            DirectionalShadowMode = DirectionalLight3D.ShadowMode.Parallel4Splits,
            DirectionalShadowMaxDistance = 180f,
            RotationDegrees = new Vector3(def.SunAngleDeg, 35f, 0),
        });
        // A cool bounce light from the opposite side keeps the shadowed sides of karts readable and soft.
        parent.AddChild(new DirectionalLight3D
        {
            Name = "Fill",
            LightColor = def.SkyTop.Lerp(Colors.White, 0.5f),
            LightEnergy = night ? 0.15f : 0.25f,
            ShadowEnabled = false,
            LightSpecular = 0.1f,
            RotationDegrees = new Vector3(-25f, 35f + 180f, 0),
        });
    }
}
