using System.Collections.Generic;
using Godot;

namespace CXRacers.Race;

/// <summary>
/// The kart's visual. Uses res://art/karts/kart.tscn if it exists, otherwise builds a
/// placeholder out of primitives. See docs/ART_PIPELINE.md for the node names art can provide.
/// </summary>
public partial class KartModel : Node3D
{
    public const string ArtPath = "res://art/karts/kart.tscn";
    public const string RacerArtFolder = "res://art/racers/";

    private readonly List<Node3D> _wheels = new();
    private readonly List<Node3D> _frontWheels = new();
    private Node3D _flame;
    private readonly List<CpuParticles3D> _sparkEmitters = new();
    private readonly List<CpuParticles3D> _smoke = new();
    private CpuParticles3D _burst;
    private StandardMaterial3D _sparkMaterial;
    private float _wheelSpin;
    private StandardMaterial3D _paint;
    private readonly List<Node3D> _placeholderDriver = new();

    /// <summary>
    /// Builds a kart. With a roster racer: art/racers/&lt;id&gt;_kart.(tscn|glb) replaces the whole kart,
    /// and art/racers/&lt;id&gt;.(tscn|glb) is the driver, scaled to fit the seat. Both are optional.
    /// </summary>
    public static KartModel Create(Color color, string racerId = null, float modelYaw = 180f)
    {
        var model = new KartModel { Name = "Model" };
        var racerKart = racerId == null ? null : LoadArt(RacerArtFolder + racerId + "_kart");
        if (racerKart != null)
        {
            model.AddChild(Fit(racerKart, modelYaw, length: 2.4f, height: null, basePosition: Vector3.Zero));
            model.HookUpArt(racerKart, color);
        }
        else if (LoadArt(ArtPath.Replace(".tscn", "")) is { } art)
        {
            model.AddChild(art);
            model.HookUpArt(art, color);
        }
        else
        {
            model.BuildPlaceholder(color);
        }

        var driver = racerId == null ? null : LoadArt(RacerArtFolder + racerId); // also seated in a custom kart
        if (driver != null)
        {
            foreach (var part in model._placeholderDriver) part.Visible = false;
            model.AddChild(SeatedPose.Apply(driver) is { } hips
                ? FitSeated(driver, modelYaw, hips)
                : Fit(driver, modelYaw, length: null, height: 1.2f, basePosition: new Vector3(0, 0.62f, 0.25f)));
        }
        model.BuildEffects();
        return model;
    }

    private static Node3D LoadArt(string pathWithoutExtension)
    {
        foreach (var ext in new[] { ".tscn", ".glb", ".gltf", ".fbx", ".obj" })
        {
            string path = pathWithoutExtension + ext;
            if (!ResourceLoader.Exists(path)) continue;
            switch (GD.Load(path))
            {
                case PackedScene scene when scene.Instantiate() is Node3D node:
                    return node;
                case Mesh mesh: // Godot imports .obj (with its .mtl and textures) as a plain mesh
                    return new MeshInstance3D { Name = "Art", Mesh = mesh };
            }
        }
        return null;
    }

    /// <summary>
    /// Scales and centres a model whatever size it was exported at (Meshy models come in all
    /// sizes): to <paramref name="height"/> tall or <paramref name="length"/> long, standing on
    /// <paramref name="basePosition"/>.
    /// </summary>
    private static Node3D Fit(Node3D art, float yawDegrees, float? length, float? height, Vector3 basePosition)
    {
        var holder = new Node3D { Name = "Fitted" + art.Name };
        var turned = new Node3D { RotationDegrees = new Vector3(0, yawDegrees, 0) };
        holder.AddChild(turned);
        turned.AddChild(art);

        var box = BoundsOf(art, turned.Transform * art.Transform);
        if (box.Size == Vector3.Zero) return holder;
        float scale = height is { } h ? h / Mathf.Max(box.Size.Y, 0.001f) : length.Value / Mathf.Max(Mathf.Max(box.Size.Z, box.Size.X), 0.001f);
        holder.Scale = Vector3.One * scale;
        var bottomCentre = new Vector3(box.GetCenter().X, box.Position.Y, box.GetCenter().Z);
        holder.Position = basePosition - bottomCentre * scale;
        return holder;
    }

    /// <summary>Standing height a rigged driver is scaled to, and where its hips go once seated.</summary>
    public const float DriverStandingHeight = 1.6f;
    public static readonly Vector3 SeatHips = new(0, 0.72f, 0.3f);

    /// <summary>A rigged driver posed by <see cref="SeatedPose"/>: scaled by standing height, hips on the seat.</summary>
    private static Node3D FitSeated(Node3D art, float yawDegrees, Vector3 hips)
    {
        var holder = new Node3D { Name = "Fitted" + art.Name };
        var turned = new Node3D { RotationDegrees = new Vector3(0, yawDegrees, 0) };
        holder.AddChild(turned);
        turned.AddChild(art);

        var box = BoundsOf(art, turned.Transform * art.Transform); // rest pose: standing height
        float scale = DriverStandingHeight / Mathf.Max(box.Size.Y, 0.001f);
        holder.Scale = Vector3.One * scale;
        holder.Position = SeatHips - (turned.Transform * art.Transform * hips) * scale;
        return holder;
    }

    private static Aabb BoundsOf(Node node, Transform3D toHolder)
    {
        var result = new Aabb();
        bool any = false;
        void Walk(Node n, Transform3D xf)
        {
            if (n is VisualInstance3D vi)
            {
                var b = xf * vi.GetAabb();
                result = any ? result.Merge(b) : b;
                any = true;
            }
            foreach (var child in n.GetChildren())
                if (child is Node3D c) Walk(c, xf * c.Transform);
                else Walk(child, xf);
        }
        Walk(node, toHolder);
        return result;
    }

    private void HookUpArt(Node3D art, Color color)
    {
        foreach (var node in art.FindChildren("Wheel*", "Node3D", true, false))
        {
            var wheel = (Node3D)node;
            _wheels.Add(wheel);
            if (wheel.Name.ToString().Contains("Front") || wheel.Name.ToString().EndsWith("F")) _frontWheels.Add(wheel);
        }
        // Optional: a MeshInstance3D named "Body" gets tinted with the racer's colour.
        if (art.FindChild("Body", true, false) is MeshInstance3D body)
            body.MaterialOverride = _paint = new StandardMaterial3D { AlbedoColor = color, Metallic = 0.3f, Roughness = 0.4f };
    }

    private void BuildPlaceholder(Color color)
    {
        var paint = _paint = new StandardMaterial3D { AlbedoColor = color, Metallic = 0.3f, Roughness = 0.35f, RimEnabled = true, Rim = 0.3f, RimTint = 0.5f };
        var dark = new StandardMaterial3D { AlbedoColor = new Color("1e1e24"), Roughness = 0.8f };
        var skin = new StandardMaterial3D { AlbedoColor = new Color("f1c27d") };
        var helmet = new StandardMaterial3D { AlbedoColor = color.Lightened(0.4f), Metallic = 0.5f, Roughness = 0.2f };

        Box(new Vector3(1.3f, 0.35f, 2.1f), new Vector3(0, 0.45f, 0), paint);           // chassis
        Box(new Vector3(0.9f, 0.25f, 0.7f), new Vector3(0, 0.55f, -1.1f), paint);       // nose
        Box(new Vector3(1.5f, 0.1f, 0.35f), new Vector3(0, 0.95f, 1.05f), dark);         // spoiler
        Box(new Vector3(0.1f, 0.35f, 0.1f), new Vector3(-0.5f, 0.75f, 1.05f), dark);
        Box(new Vector3(0.1f, 0.35f, 0.1f), new Vector3(0.5f, 0.75f, 1.05f), dark);
        Box(new Vector3(0.7f, 0.4f, 0.6f), new Vector3(0, 0.8f, 0.35f), dark);           // seat
        var head = new MeshInstance3D { Mesh = new SphereMesh { Radius = 0.3f, Height = 0.6f, Material = helmet }, Position = new Vector3(0, 1.25f, 0.25f) };
        var body = new MeshInstance3D { Mesh = new CapsuleMesh { Radius = 0.25f, Height = 0.7f, Material = skin }, Position = new Vector3(0, 0.95f, 0.25f) };
        AddChild(head);
        AddChild(body);
        _placeholderDriver.Add(head);
        _placeholderDriver.Add(body);

        var tyre = new CylinderMesh { TopRadius = 0.34f, BottomRadius = 0.34f, Height = 0.32f, Material = dark, RadialSegments = 14 };
        foreach (var (x, z) in new[] { (-0.78f, -0.75f), (0.78f, -0.75f), (-0.8f, 0.75f), (0.8f, 0.75f) })
        {
            var pivot = new Node3D { Position = new Vector3(x, 0.34f, z) };
            var spinner = new Node3D();
            spinner.AddChild(new MeshInstance3D { Mesh = tyre, RotationDegrees = new Vector3(0, 0, 90) });
            pivot.AddChild(spinner);
            AddChild(pivot);
            _wheels.Add(spinner);
            if (z < 0) _frontWheels.Add(pivot);
        }
    }

    private void BuildEffects()
    {
        var flameMat = new StandardMaterial3D
        {
            AlbedoColor = new Color(1f, 0.55f, 0.1f, 0.85f),
            EmissionEnabled = true,
            Emission = new Color("ff7a00"),
            EmissionEnergyMultiplier = 4f,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
        };
        _flame = new MeshInstance3D
        {
            Mesh = new CylinderMesh { TopRadius = 0.0f, BottomRadius = 0.22f, Height = 0.9f, Material = flameMat },
            Position = new Vector3(0, 0.5f, 1.55f),
            RotationDegrees = new Vector3(-90, 0, 0),
            Visible = false,
        };
        AddChild(_flame);

        // Soft round puff: a radial white-to-clear gradient.
        var puffGradient = new Gradient();
        puffGradient.SetColor(0, Colors.White);
        puffGradient.SetColor(1, new Color(1, 1, 1, 0));
        var puff = new GradientTexture2D
        {
            Gradient = puffGradient, Width = 64, Height = 64, Fill = GradientTexture2D.FillEnum.Radial,
            FillFrom = new Vector2(0.5f, 0.5f), FillTo = new Vector2(1f, 0.5f),
        };
        _sparkMaterial = new StandardMaterial3D
        {
            AlbedoTexture = puff,
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            BlendMode = BaseMaterial3D.BlendModeEnum.Add, // glowing streaks
            VertexColorUseAsAlbedo = true,
            BillboardMode = BaseMaterial3D.BillboardModeEnum.Particles,
        };
        var sparkMesh = new QuadMesh { Size = new Vector2(0.14f, 0.34f), Material = _sparkMaterial };
        var smokeMat = new StandardMaterial3D
        {
            AlbedoTexture = puff,
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            VertexColorUseAsAlbedo = true,
            BillboardMode = BaseMaterial3D.BillboardModeEnum.Particles,
        };
        var smokeFade = new Gradient();
        smokeFade.SetColor(0, new Color(0.85f, 0.85f, 0.85f, 0.35f));
        smokeFade.SetColor(1, new Color(0.9f, 0.9f, 0.9f, 0f));
        var sparkFade = new Gradient();
        sparkFade.SetColor(0, Colors.White);
        sparkFade.SetColor(1, new Color(1, 1, 1, 0));

        foreach (float x in new[] { -0.75f, 0.75f })
        {
            // Sparks spraying back from each rear wheel; colour set per tier.
            var sparks = new CpuParticles3D
            {
                Emitting = false, Amount = 50, Lifetime = 0.3f, LocalCoords = false,
                Mesh = sparkMesh, Position = new Vector3(x, 0.12f, 1.0f),
                Direction = new Vector3(0, 0.5f, 1), Spread = 22f,
                InitialVelocityMin = 2f, InitialVelocityMax = 5f, Gravity = new Vector3(0, -12f, 0),
                ScaleAmountMin = 0.6f, ScaleAmountMax = 1.3f, ColorRamp = sparkFade,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            };
            AddChild(sparks);
            _sparkEmitters.Add(sparks);

            // Tyre smoke whenever the kart is sliding.
            var smoke = new CpuParticles3D
            {
                Emitting = false, Amount = 18, Lifetime = 0.9f, LocalCoords = false,
                Mesh = new QuadMesh { Size = new Vector2(0.6f, 0.6f), Material = smokeMat },
                Position = new Vector3(x, 0.2f, 1.0f), Direction = new Vector3(0, 1, 0.5f), Spread = 40f,
                InitialVelocityMin = 0.4f, InitialVelocityMax = 1.2f, Gravity = new Vector3(0, 0.6f, 0),
                ScaleAmountMin = 0.6f, ScaleAmountMax = 1.6f, ColorRamp = smokeFade,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            };
            AddChild(smoke);
            _smoke.Add(smoke);
        }

        // One-shot burst when a new spark colour is reached or a mini-turbo fires.
        _burst = new CpuParticles3D
        {
            Emitting = false, OneShot = true, Explosiveness = 1f, Amount = 36, Lifetime = 0.45f, LocalCoords = false,
            Mesh = sparkMesh, Position = new Vector3(0, 0.3f, 1.0f), Direction = new Vector3(0, 0.5f, 1), Spread = 80f,
            InitialVelocityMin = 5f, InitialVelocityMax = 11f, Gravity = new Vector3(0, -10f, 0),
            ScaleAmountMin = 1f, ScaleAmountMax = 2f, ColorRamp = sparkFade,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        AddChild(_burst);
    }

    private static Color TierColor(int tier) => tier switch { 1 => new Color("4dabf7"), 2 => new Color("ff922b"), _ => new Color("da77f2") };

    /// <summary>A burst of sparks in the tier's colour (new tier reached, or mini-turbo fired).</summary>
    public void SparkBurst(int tier)
    {
        if (_burst == null) return;
        _burst.Color = TierColor(tier);
        _burst.Restart();
    }

    /// <summary>Repaints the kart body (viewers pick colours with !color).</summary>
    public void SetPaint(Color color)
    {
        if (_paint != null) _paint.AlbedoColor = color;
    }

    /// <summary>Called every frame by the kart to animate wheels and effects.</summary>
    public void Animate(float speed, float steer, int driftTier, bool drifting, bool boosting, float delta)
    {
        _wheelSpin += speed * delta / 0.34f;
        foreach (var w in _wheels) w.Rotation = new Vector3(-_wheelSpin, w.Rotation.Y, w.Rotation.Z);
        foreach (var w in _frontWheels) w.Rotation = new Vector3(w.Rotation.X, -steer * 0.4f, w.Rotation.Z);

        _flame.Visible = boosting;
        if (boosting) _flame.Scale = new Vector3(1, 1, 1) * (0.85f + 0.3f * GD.Randf());

        bool showSparks = drifting && driftTier > 0;
        var c = TierColor(driftTier);
        foreach (var e in _sparkEmitters)
        {
            e.Emitting = showSparks;
            if (showSparks)
            {
                e.Color = c;
                e.InitialVelocityMax = 3.5f + driftTier * 1.5f; // hotter sparks fly further
            }
        }
        foreach (var smoke in _smoke) smoke.Emitting = drifting;
    }

    private void Box(Vector3 size, Vector3 pos, Material mat) =>
        AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = size, Material = mat }, Position = pos });
}
