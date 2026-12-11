using System;
using CXRacers.Audio;
using CXRacers.Race;
using Godot;

namespace CXRacers.Tracks.Hazards;

/// <summary>
/// A crane gantry over the road with a wrecking ball swinging side to side across it. Time your
/// run through the gap, or get batted into the wall.
/// </summary>
public partial class WreckingBall : Hazard
{
    private const float PivotHeight = 15f;
    private const float ChainLength = 12.6f;
    private const float BallRadius = 1.9f;
    private const float Amplitude = 0.95f; // radians
    private const float Period = 4.4f;

    public override string Label => "the wrecking ball";
    public override float Reach => 10f;

    private Node3D _arm;
    private MeshInstance3D _ball;
    private Area3D _danger;
    private double _phase;
    private float _lastAngle;

    protected override void Build(Random rng)
    {
        var yellow = Mat(new Color("fab005"), 0.55f, 0.2f);
        var black = Mat(new Color("212529"), 0.6f);
        var steel = Mat(new Color("495057"), 0.35f, 0.85f);
        float halfSpan = Track.WallOffset + 2.5f;

        // Two lattice towers and a beam across the top, striped like site machinery.
        foreach (float side in new[] { -1f, 1f })
        {
            var tower = new Node3D { Position = new Vector3(side * halfSpan, 0, 0) };
            AddChild(tower);
            float bottom = Track.GroundY - Transform.Origin.Y;
            float h = PivotHeight + 1.2f - bottom;
            foreach (float x in new[] { -0.7f, 0.7f })
            foreach (float z in new[] { -0.7f, 0.7f })
                Box(tower, new Vector3(0.3f, h, 0.3f), new Vector3(x, bottom + h / 2, z), yellow);
            for (float y = bottom + 1.5f; y < PivotHeight; y += 2.2f)
            {
                Box(tower, new Vector3(1.6f, 0.18f, 0.18f), new Vector3(0, y, 0.7f), black, shadows: false);
                Box(tower, new Vector3(1.6f, 0.18f, 0.18f), new Vector3(0, y, -0.7f), black, shadows: false);
                Box(tower, new Vector3(0.18f, 0.18f, 1.6f), new Vector3(0.7f, y + 1.1f, 0), black, shadows: false);
                Box(tower, new Vector3(0.18f, 0.18f, 1.6f), new Vector3(-0.7f, y + 1.1f, 0), black, shadows: false);
            }
        }
        int stripes = 10;
        float seg = halfSpan * 2 / stripes;
        for (int i = 0; i < stripes; i++)
            Box(this, new Vector3(seg, 1.2f, 1.6f), new Vector3(-halfSpan + seg * (i + 0.5f), PivotHeight + 0.6f, 0), i % 2 == 0 ? yellow : black);
        AddChild(new Label3D { Text = "⚠ DEMOLITION ⚠", FontSize = 120, PixelSize = 0.012f, Modulate = new Color("fff3bf"), Position = new Vector3(0, PivotHeight + 2f, 0.85f), Billboard = BaseMaterial3D.BillboardModeEnum.Disabled });
        AddChild(new Label3D { Text = "⚠ DEMOLITION ⚠", FontSize = 120, PixelSize = 0.012f, Modulate = new Color("fff3bf"), Position = new Vector3(0, PivotHeight + 2f, -0.85f), Rotation = new Vector3(0, Mathf.Pi, 0) });

        // The swinging part: a pivot with a chain and the ball at the end.
        _arm = new Node3D { Position = new Vector3(0, PivotHeight, 0) };
        AddChild(_arm);
        for (float d = 0.6f; d < ChainLength - BallRadius + 0.4f; d += 0.55f)
        {
            var link = new MeshInstance3D
            {
                Mesh = new TorusMesh { InnerRadius = 0.12f, OuterRadius = 0.26f, Rings = 8, RingSegments = 6, Material = steel },
                Position = new Vector3(0, -d, 0),
                Rotation = new Vector3(Mathf.Pi / 2, ((int)(d / 0.55f) % 2) * Mathf.Pi / 2, 0),
            };
            _arm.AddChild(link);
        }
        _ball = new MeshInstance3D
        {
            Mesh = new SphereMesh { Radius = BallRadius, Height = BallRadius * 2, RadialSegments = 18, Rings = 10, Material = Mat(new Color("343a40"), 0.3f, 0.9f) },
            Position = new Vector3(0, -ChainLength, 0),
        };
        _arm.AddChild(_ball);
        _danger = MakeArea("Ball", new SphereShape3D { Radius = BallRadius + 0.4f }, Vector3.Zero);
        _ball.AddChild(_danger);

        _phase = rng.NextDouble() * Period;
    }

    protected override void Tick(double delta)
    {
        _phase += delta;
        float angle = Amplitude * Mathf.Sin((float)(_phase / Period * Mathf.Tau));
        _arm.Rotation = new Vector3(0, 0, angle);
        // Whoosh at the bottom of each swing.
        if (Mathf.Sign(angle) != Mathf.Sign(_lastAngle))
            Sfx.PlayAt(this, "whoosh", _ball.GlobalPosition, -2f, 0.8f + (float)Rng.NextDouble() * 0.2f);
        float swingDir = Mathf.Sign(angle - _lastAngle);
        _lastAngle = angle;

        if (_ball.GlobalPosition.Y - GlobalPosition.Y > 4.5f) return; // swung up out of reach
        foreach (var kart in KartsIn(_danger))
        {
            // Bat it sideways in the direction of the swing (a growing angle moves the ball toward +X).
            var shove = GlobalBasis * new Vector3(swingDir * 22f, 0, 0);
            if (Strike(kart, shove, 1.4f)) Sfx.PlayAt(this, "hammer", kart.GlobalPosition, 2f, 0.7f);
        }
    }
}
