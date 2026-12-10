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

    private readonly List<Node3D> _wheels = new();
    private readonly List<Node3D> _frontWheels = new();
    private Node3D _flame;
    private readonly List<MeshInstance3D> _sparks = new();
    private StandardMaterial3D _sparkMaterial;
    private float _wheelSpin;

    public static KartModel Create(Color color)
    {
        var model = new KartModel { Name = "Model" };
        if (ResourceLoader.Exists(ArtPath) && GD.Load<PackedScene>(ArtPath)?.Instantiate() is Node3D art)
        {
            model.AddChild(art);
            model.HookUpArt(art, color);
        }
        else
        {
            model.BuildPlaceholder(color);
        }
        model.BuildEffects();
        return model;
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
            body.MaterialOverride = new StandardMaterial3D { AlbedoColor = color, Metallic = 0.3f, Roughness = 0.4f };
    }

    private void BuildPlaceholder(Color color)
    {
        var paint = new StandardMaterial3D { AlbedoColor = color, Metallic = 0.3f, Roughness = 0.35f };
        var dark = new StandardMaterial3D { AlbedoColor = new Color("1e1e24"), Roughness = 0.8f };
        var skin = new StandardMaterial3D { AlbedoColor = new Color("f1c27d") };
        var helmet = new StandardMaterial3D { AlbedoColor = color.Lightened(0.4f), Metallic = 0.5f, Roughness = 0.2f };

        Box(new Vector3(1.3f, 0.35f, 2.1f), new Vector3(0, 0.45f, 0), paint);           // chassis
        Box(new Vector3(0.9f, 0.25f, 0.7f), new Vector3(0, 0.55f, -1.1f), paint);       // nose
        Box(new Vector3(1.5f, 0.1f, 0.35f), new Vector3(0, 0.95f, 1.05f), dark);         // spoiler
        Box(new Vector3(0.1f, 0.35f, 0.1f), new Vector3(-0.5f, 0.75f, 1.05f), dark);
        Box(new Vector3(0.1f, 0.35f, 0.1f), new Vector3(0.5f, 0.75f, 1.05f), dark);
        Box(new Vector3(0.7f, 0.4f, 0.6f), new Vector3(0, 0.8f, 0.35f), dark);           // seat
        AddChild(new MeshInstance3D { Mesh = new SphereMesh { Radius = 0.3f, Height = 0.6f, Material = helmet }, Position = new Vector3(0, 1.25f, 0.25f) });
        AddChild(new MeshInstance3D { Mesh = new CapsuleMesh { Radius = 0.25f, Height = 0.7f, Material = skin }, Position = new Vector3(0, 0.95f, 0.25f) });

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
