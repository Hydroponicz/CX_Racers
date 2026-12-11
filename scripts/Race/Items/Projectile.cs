using System.Collections.Generic;
using CXRacers.Audio;
using CXRacers.Tracks;
using Godot;

namespace CXRacers.Race.Items;

/// <summary>
/// Hype Rocket and Ban Hammer. Both follow the track (so they go round corners instead of
/// into walls) toward a target kart. The rocket skims the road and blows up on the first kart
/// it reaches; the hammer flies high, ignores everyone else and slams down on its target.
/// </summary>
public partial class Projectile : Node3D
{
    public enum Type { Rocket, Hammer, Bomb }

    private const float BombRange = 32f;

    private Type _type;
    private TrackBuilder _track;
    private Kart _owner, _target;
    private IReadOnlyList<Kart> _karts;
    private float _offset, _lateral, _height, _travelled, _life;
    private float _speed;
    private Node3D _visual;
    private bool _diving;

    public static Projectile Fire(Type type, Kart owner, Kart target, TrackBuilder track, IReadOnlyList<Kart> karts)
    {
        var p = new Projectile
        {
            Name = type.ToString(),
            _type = type,
            _owner = owner,
            _target = target,
            _track = track,
            _karts = karts,
            _speed = type switch { Type.Rocket => Mathf.Max(52f, owner.Speed + 22f), Type.Bomb => Mathf.Max(30f, owner.Speed + 14f), _ => 75f },
            _height = type == Type.Hammer ? 3f : 0.9f,
            _life = type == Type.Hammer ? 12f : 7f,
            TopLevel = true,
        };
        p._offset = track.GetClosestOffset(owner.GlobalPosition) + 2.5f;
        var local = track.GetFrame(p._offset).AffineInverse() * owner.GlobalPosition;
        p._lateral = local.X;
        p._visual = type switch { Type.Rocket => BuildRocket(), Type.Bomb => BuildBomb(), _ => BuildHammer() };
        p.AddChild(p._visual);
        return p;
    }

    public override void _Ready()
    {
        GlobalTransform = _track.GetFrame(_offset, _lateral, _height);
        string sound = _type switch { Type.Rocket => "rocket", Type.Bomb => "throw", _ => "hammer" };
        Sfx.PlayAt(this, sound, GlobalPosition, _type == Type.Hammer ? -6f : -2f, _type == Type.Hammer ? 1.6f : 1f);
    }

    public override void _PhysicsProcess(double delta)
    {
        float dt = (float)delta;
        _life -= dt;
        if (_target != null && (!IsInstanceValid(_target) || _target.Finished)) _target = null;
        if (_life <= 0 || (_target == null && _travelled > 260f)) { Explode(); return; }

        if (_diving)
        {
            Dive(dt);
            return;
        }

        _offset += _speed * dt;
        _travelled += _speed * dt;

        float targetLateral = 0;
        float gap = float.MaxValue;
        if (_target != null)
        {
            float targetOffset = _track.GetClosestOffset(_target.GlobalPosition);
            gap = Mathf.PosMod(targetOffset - Mathf.PosMod(_offset, _track.Length), _track.Length);
            if (gap > _track.Length * 0.9f) gap = 0; // just passed it
            targetLateral = (_track.GetFrame(targetOffset).AffineInverse() * _target.GlobalPosition).X;
        }
        _lateral = Mathf.MoveToward(_lateral, targetLateral, dt * (gap < 30 ? 30f : 6f));

        if (_type == Type.Bomb)
        {
            // A lob: up and over, landing ~30 m ahead, then boom.
            float t = _travelled / BombRange;
            _height = 0.9f + 7f * t * (1f - t) * 2f;
            _visual.RotateX(-dt * 6f);
            var f = _track.GetFrame(_offset, _lateral, _height);
            GlobalPosition = f.Origin;
            if (t >= 1f) Explode();
            return;
        }
        if (_type == Type.Hammer)
        {
            // Rise up high, cruise, then dive on the target.
            _height = Mathf.MoveToward(_height, 14f, dt * 20f);
            _visual.RotateX(-dt * 14f);
            if (_target != null && gap < 14f) _diving = true;
        }
        else
        {
            _visual.Rotation = new Vector3(0, 0, _visual.Rotation.Z + dt * 8f); // corkscrew
        }

        var frame = _track.GetFrame(_offset, _lateral, _height);
        var next = _track.GetFrame(_offset + 1f, _lateral, _height).Origin;
        GlobalTransform = new Transform3D(Basis.LookingAt((next - frame.Origin).Normalized(), Vector3.Up), frame.Origin);

        if (_type == Type.Rocket)
        {
            foreach (var k in _karts)
            {
                if (k == _owner && _travelled < 15f) continue;
                if (k.GlobalPosition.DistanceTo(GlobalPosition) < 2.2f) { Explode(); return; }
            }
            // Smoke trail.
            if (Engine.GetPhysicsFrames() % 3 == 0) Effects.Burst(GetParent(), GlobalPosition - GlobalBasis.Z * -0.8f, new Color("adb5bd"), 2, 1.5f);
        }
    }

    private void Dive(float dt)
    {
        var to = _target.GlobalPosition + Vector3.Up * 0.5f;
        var dir = to - GlobalPosition;
        float step = 60f * dt;
        _visual.RotateX(-dt * 22f);
        if (dir.Length() <= step + 0.5f) { GlobalPosition = to; Explode(); return; }
        GlobalPosition += dir.Normalized() * step;
    }

    private void Explode()
    {
        if (IsQueuedForDeletion()) return;
        var at = GlobalPosition;
        if (_type == Type.Hammer && _target != null) _target.Hit(this, 1.6f); // the hammer's victim can't dodge
        float radius = _type switch { Type.Hammer => 4.5f, Type.Bomb => 5.5f, _ => 3.6f };
        Effects.Explode(GetParent(), at - Vector3.Up * 0.8f, radius, _type == Type.Bomb ? null : _owner, _karts);
        QueueFree();
    }

    private static Node3D BuildRocket()
    {
        var root = new Node3D();
        var body = new StandardMaterial3D { AlbedoColor = new Color("f03e3e"), Metallic = 0.4f, Roughness = 0.3f };
        var white = new StandardMaterial3D { AlbedoColor = new Color("f8f9fa"), Roughness = 0.4f };
        var flame = new StandardMaterial3D { AlbedoColor = new Color("ffa94d"), EmissionEnabled = true, Emission = new Color("ff7b00"), EmissionEnergyMultiplier = 4f, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded };
        root.AddChild(new MeshInstance3D { Mesh = new CylinderMesh { TopRadius = 0.25f, BottomRadius = 0.25f, Height = 1.2f, Material = body }, RotationDegrees = new Vector3(90, 0, 0) });
        root.AddChild(new MeshInstance3D { Mesh = new CylinderMesh { TopRadius = 0f, BottomRadius = 0.25f, Height = 0.5f, Material = white }, RotationDegrees = new Vector3(-90, 0, 0), Position = new Vector3(0, 0, -0.85f) });
        foreach (float a in new[] { 0f, 90f, 180f, 270f })
        {
            var fin = new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(0.04f, 0.35f, 0.35f), Material = white }, Position = new Vector3(0, 0, 0.45f) };
            fin.RotationDegrees = new Vector3(0, 0, a);
            fin.Position = fin.Basis * new Vector3(0, 0.3f, 0) + new Vector3(0, 0, 0.45f);
            root.AddChild(fin);
        }
        root.AddChild(new MeshInstance3D { Mesh = new CylinderMesh { TopRadius = 0.18f, BottomRadius = 0f, Height = 0.7f, Material = flame }, RotationDegrees = new Vector3(90, 0, 0), Position = new Vector3(0, 0, 0.95f) });
        root.AddChild(new OmniLight3D { LightColor = new Color("ff922b"), LightEnergy = 2f, OmniRange = 5f, Position = new Vector3(0, 0, 1f) });
        return root;
    }

    private static Node3D BuildBomb()
    {
        var root = new Node3D();
        var shell = new StandardMaterial3D { AlbedoColor = new Color("7048e8"), Metallic = 0.3f, Roughness = 0.3f, RimEnabled = true, Rim = 0.5f };
        root.AddChild(new MeshInstance3D { Mesh = new SphereMesh { Radius = 0.6f, Height = 1.2f, Material = shell } });
        root.AddChild(new MeshInstance3D
        {
            Mesh = new CylinderMesh { TopRadius = 0.06f, BottomRadius = 0.06f, Height = 0.4f, Material = new StandardMaterial3D { AlbedoColor = new Color("495057") } },
            Position = new Vector3(0, 0.7f, 0),
        });
        root.AddChild(new OmniLight3D { LightColor = new Color("ffd43b"), LightEnergy = 2f, OmniRange = 3f, Position = new Vector3(0, 0.95f, 0) });
        root.AddChild(new Label3D { Text = "SUB", FontSize = 72, PixelSize = 0.008f, Billboard = BaseMaterial3D.BillboardModeEnum.Enabled, OutlineSize = 12, Position = new Vector3(0, 0, 0) });
        return root;
    }

    private static Node3D BuildHammer()
    {
        var root = new Node3D { Scale = Vector3.One * 1.6f };
        var head = new StandardMaterial3D { AlbedoColor = new Color("be4bdb"), Metallic = 0.6f, Roughness = 0.25f, EmissionEnabled = true, Emission = new Color("862e9c"), EmissionEnergyMultiplier = 0.6f };
        var handle = new StandardMaterial3D { AlbedoColor = new Color("8d5524"), Roughness = 0.8f };
        root.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(1.6f, 0.8f, 0.8f), Material = head }, Position = new Vector3(0, 0.8f, 0) });
        root.AddChild(new MeshInstance3D { Mesh = new CylinderMesh { TopRadius = 0.12f, BottomRadius = 0.12f, Height = 1.8f, Material = handle }, Position = new Vector3(0, -0.1f, 0) });
        root.AddChild(new Label3D { Text = "BAN", FontSize = 64, PixelSize = 0.008f, Position = new Vector3(0, 0.8f, 0.41f), OutlineSize = 10 });
        root.AddChild(new Label3D { Text = "BAN", FontSize = 64, PixelSize = 0.008f, Position = new Vector3(0, 0.8f, -0.41f), Rotation = new Vector3(0, Mathf.Pi, 0), OutlineSize = 10 });
        root.AddChild(new OmniLight3D { LightColor = new Color("da77f2"), LightEnergy = 2f, OmniRange = 8f });
        return root;
    }
}
