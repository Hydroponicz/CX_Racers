using Godot;

namespace CXRacers.Race;

/// <summary>A puddle that spins out any kart driving through it. Spawned by chat chaos.</summary>
public partial class OilSlick : Area3D
{
    private double _life = 40;

    public static OilSlick Create(Transform3D at)
    {
        var slick = new OilSlick { Name = "OilSlick", Transform = at, CollisionLayer = 0, CollisionMask = Kart.KartLayer, Monitorable = false };
        slick.AddChild(new CollisionShape3D { Shape = new CylinderShape3D { Radius = 1.7f, Height = 1.5f }, Position = new Vector3(0, 0.75f, 0) });
        slick.AddChild(new MeshInstance3D
        {
            Mesh = new CylinderMesh
            {
                TopRadius = 1.8f, BottomRadius = 1.8f, Height = 0.04f, RadialSegments = 20,
                Material = new StandardMaterial3D { AlbedoColor = new Color("0b0b10"), Metallic = 0.6f, Roughness = 0.05f },
            },
            Position = new Vector3(0, 0.04f, 0),
        });
        return slick;
    }

    public override void _Ready() => BodyEntered += OnBodyEntered;

    public override void _PhysicsProcess(double delta)
    {
        _life -= delta;
        if (_life <= 0) QueueFree();
    }

    private void OnBodyEntered(Node3D body)
    {
        if (body is Kart kart) kart.Spin();
    }
}
