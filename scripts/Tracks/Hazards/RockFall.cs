using System;
using System.Collections.Generic;
using CXRacers.Audio;
using CXRacers.Race;
using Godot;

namespace CXRacers.Tracks.Hazards;

/// <summary>
/// A crumbling cliff beside the road. It rumbles and puffs dust, then a boulder tumbles off,
/// bounces over the wall, rolls across the road and hops out the other side.
/// </summary>
public partial class RockFall : Hazard
{
    private const float Radius = 1.7f;
    private const float Gravity = 22f;

    public override string Label => "a boulder";
    public override float Reach => 18f;

    private sealed class Boulder
    {
        public MeshInstance3D Mesh;
        public Area3D Danger;
        public Vector3 Pos, Vel;
        public double Age;
        public bool OverFarWall;
    }

    private readonly List<Boulder> _boulders = new();
    private double _timer;
    private bool _warned;
    private CpuParticles3D _dust;
    private Mesh _rockMesh;
    private StandardMaterial3D _rockMat;
    private float _groundLocal;
    private const float MesaTop = 3f; // relative to the road

    private float Wall => Track.WallOffset + 0.8f;

    protected override void Build(Random rng)
    {
        _groundLocal = Track.GroundY - Transform.Origin.Y;
        _rockMat = Mat(Track.Definition.SceneryColor.Lerp(new Color("8a7a6a"), 0.5f), 0.95f);
        _rockMesh = new SphereMesh { Radius = Radius, Height = Radius * 2, RadialSegments = 9, Rings = 5, Material = _rockMat };

        // The cliff: a mesa rising from the ground to above the road, topped with big chunky rocks.
        var cliffMat = Mat(Track.Definition.SceneryColor.Darkened(0.1f), 1f);
        float top = MesaTop;
        float mesaHeight = top - _groundLocal;
        var mesa = new MeshInstance3D
        {
            Mesh = new CylinderMesh { TopRadius = 13f, BottomRadius = 17f, Height = mesaHeight, RadialSegments = 9, Rings = 1, Material = cliffMat },
            Position = new Vector3(Side * (Wall + 16f), _groundLocal + mesaHeight / 2f, 0),
            Scale = new Vector3(1f, 1f, 1.5f),
        };
        AddChild(mesa);
        for (int i = 0; i < 9; i++)
        {
            float along = -Reach + 4f + (float)rng.NextDouble() * (Reach * 2 - 8f);
            float out_ = Wall + 9f + (float)rng.NextDouble() * 10f;
            float size = 3.5f + (float)rng.NextDouble() * 4f;
            var rock = new MeshInstance3D
            {
                Mesh = new SphereMesh { Radius = size, Height = size * (1.3f + (float)rng.NextDouble() * 0.8f), RadialSegments = 7, Rings = 4, Material = cliffMat },
                Position = new Vector3(Side * out_, top + size * 0.3f, along),
                Rotation = new Vector3(0, (float)rng.NextDouble() * Mathf.Tau, (float)rng.NextDouble() * 0.4f),
            };
            AddChild(rock);
        }

        // Warning sign on the far side, facing oncoming karts.
        var sign = new Node3D { Position = new Vector3(-Side * (Wall + 1.5f), 0, Reach + 18f) };
        AddChild(sign);
        Cylinder(sign, 0.12f, 3f, new Vector3(0, 1.5f, 0), Mat(new Color("adb5bd"), 0.5f), 8);
        var board = Box(sign, new Vector3(2.4f, 2.4f, 0.1f), new Vector3(0, 3.3f, 0), Mat(new Color("fcc419"), 0.6f));
        board.Rotation = new Vector3(0, 0, Mathf.Pi / 4);
        sign.AddChild(new Label3D { Text = "FALLING\nROCKS", FontSize = 64, PixelSize = 0.01f, Modulate = new Color("212529"), Position = new Vector3(0, 3.3f, 0.07f), OutlineSize = 0 });

        _dust = Puffs(new Color("c9b79c"), 30, 1.4f, 3f);
        _dust.Position = new Vector3(Side * (Wall + 6f), 3f, 0);
        _dust.EmissionShape = CpuParticles3D.EmissionShapeEnum.Box;
        _dust.EmissionBoxExtents = new Vector3(3, 2, Reach * 0.6f);
        _dust.InitialVelocityMin = 1f;
        _dust.InitialVelocityMax = 3f;
        AddChild(_dust);

        _timer = 3 + rng.NextDouble() * 6;
    }

    protected override void Tick(double delta)
    {
        float dt = (float)delta;
        _timer -= delta;
        if (!_warned && _timer < 1.6)
        {
            _warned = true;
            _dust.Emitting = true;
            Sfx.PlayAt(this, "rumble", ToGlobal(new Vector3(Side * (Wall + 6f), 2f, 0)), 2f);
        }
        if (_timer <= 0)
        {
            _dust.Emitting = false;
            _warned = false;
            int count = Rng.NextDouble() < 0.35 ? 2 : 1;
            for (int i = 0; i < count; i++) Spawn(i * 0.5f);
            _timer = 5.5 + Rng.NextDouble() * 6;
        }

        for (int i = _boulders.Count - 1; i >= 0; i--)
        {
            var b = _boulders[i];
            b.Age += delta;
            if (b.Age < 0) { b.Mesh.Visible = false; continue; }
            b.Mesh.Visible = true;
            Step(b, dt);
            b.Mesh.Position = b.Pos;
            // Roll: spin about the axis perpendicular to the direction of travel.
            var axis = new Vector3(0, 1, 0).Cross(new Vector3(b.Vel.X, 0, b.Vel.Z)).Normalized();
            if (axis != Vector3.Zero)
                b.Mesh.Rotate(axis, new Vector2(b.Vel.X, b.Vel.Z).Length() * dt / Radius);
            b.Danger.Position = b.Pos;

            foreach (var kart in KartsIn(b.Danger))
                Strike(kart, GlobalBasis * new Vector3(b.Vel.X * 0.9f, 0, 0) + GlobalBasis.Z * 4f);

            if (b.Age > 4.5)
            {
                float fade = Mathf.Clamp(1f - (float)(b.Age - 4.5) / 0.5f, 0f, 1f);
                b.Mesh.Scale = Vector3.One * fade;
                if (fade <= 0)
                {
                    b.Mesh.QueueFree();
                    b.Danger.QueueFree();
                    _boulders.RemoveAt(i);
                }
            }
        }
    }

    private void Spawn(float delay)
    {
        var b = new Boulder
        {
            Pos = new Vector3(Side * (Wall + 8f), 8f, -Reach * 0.5f + (float)Rng.NextDouble() * Reach),
            Vel = new Vector3(-Side * (12f + (float)Rng.NextDouble() * 4f), 4f, ((float)Rng.NextDouble() - 0.5f) * 3f),
            Age = -delay,
        };
        b.Mesh = new MeshInstance3D { Mesh = _rockMesh, Position = b.Pos, Visible = false };
        b.Mesh.Scale = new Vector3(1f, 0.85f + (float)Rng.NextDouble() * 0.25f, 1f);
        AddChild(b.Mesh);
        b.Danger = MakeArea("Boulder", new SphereShape3D { Radius = Radius + 0.5f }, Vector3.Zero);
        AddChild(b.Danger);
        _boulders.Add(b);
        Sfx.PlayAt(this, "land", ToGlobal(b.Pos), 0f, 0.6f);
    }

    private void Step(Boulder b, float dt)
    {
        b.Vel.Y -= Gravity * dt;
        var next = b.Pos + b.Vel * dt;
        bool onRoad = Mathf.Abs(next.X) < Wall;
        bool onMesa = !onRoad && Mathf.Sign(next.X) == Side && Mathf.Abs(next.X) < Wall + 28f;
        float floor = (onRoad ? 0f : onMesa ? MesaTop : _groundLocal) + Radius;

        // Reaching the far wall low down: bounce up and over it.
        if (onRoad && !b.OverFarWall && Mathf.Sign(next.X) == -Side && Mathf.Abs(next.X) > Wall - Radius - 0.3f && next.Y < 1.1f + Radius)
        {
            b.OverFarWall = true;
            b.Vel.Y = 9f;
            Sfx.PlayAt(this, "land", ToGlobal(next), -2f, 0.7f);
        }
        if (next.Y < floor && b.Vel.Y < 0)
        {
            next.Y = floor;
            if (b.Vel.Y < -4f) Sfx.PlayAt(this, "land", ToGlobal(next), -4f, 0.55f);
            b.Vel.Y = -b.Vel.Y * 0.42f;
            if (b.Vel.Y < 1.5f) b.Vel.Y = 0;
        }
        b.Pos = next;
    }
}
