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
    private readonly List<MeshInstance3D> _sparks = new();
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

        _sparkMaterial = new StandardMaterial3D
        {
            EmissionEnabled = true,
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            EmissionEnergyMultiplier = 3f,
        };
        foreach (float x in new[] { -0.8f, 0.8f })
        {
            var spark = new MeshInstance3D { Mesh = new SphereMesh { Radius = 0.16f, Height = 0.32f, Material = _sparkMaterial }, Position = new Vector3(x, 0.15f, 0.95f), Visible = false };
            AddChild(spark);
            _sparks.Add(spark);
        }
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
        foreach (var s in _sparks)
        {
            s.Visible = showSparks;
            if (showSparks) s.Scale = Vector3.One * (0.6f + 0.8f * GD.Randf());
        }
        if (showSparks)
        {
            var c = driftTier switch { 1 => new Color("4dabf7"), 2 => new Color("ff922b"), _ => new Color("da77f2") };
            _sparkMaterial.AlbedoColor = c;
            _sparkMaterial.Emission = c;
        }
    }

    private void Box(Vector3 size, Vector3 pos, Material mat) =>
        AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = size, Material = mat }, Position = pos });
}
