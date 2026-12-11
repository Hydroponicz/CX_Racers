using System;
using System.Collections.Generic;
using CXRacers.Audio;
using CXRacers.Race;
using Godot;

namespace CXRacers.Tracks.Hazards;

/// <summary>
/// A pair of steam vents in the road, one each side, taking turns. A vent hisses and puffs as a
/// warning, then blows a column of steam that throws anything on top of it high into the air
/// (and yes, you can trick off it).
/// </summary>
public partial class Geyser : Hazard
{
    private const float VentRadius = 2.6f;
    private const float WarnTime = 1.3f, BlowTime = 1.7f;

    public override string Label => "a geyser";
    public override float Reach => 14f;

    private sealed class Vent
    {
        public Node3D Root;
        public CpuParticles3D Wisps, Column;
        public MeshInstance3D Glow, Jet;
        public Area3D Danger;
        public double Timer;
        public int State; // 0 idle, 1 warning, 2 blowing
    }

    private readonly List<Vent> _vents = new();
    private StandardMaterial3D _glowOn, _glowOff;

    protected override void Build(Random rng)
    {
        bool lava = Track.Definition.Night;
        var glowColor = lava ? new Color("ff6b1a") : new Color("8ce99a");
        _glowOn = Glow(glowColor, 3f);
        _glowOff = Mat(glowColor.Darkened(0.6f), 0.8f);
        var grate = Mat(new Color("2b2d31"), 0.4f, 0.7f);
        var rim = Mat(new Color("495057"), 0.6f, 0.4f);

        float lateral = Track.HalfWidth * 0.48f;
        for (int i = 0; i < 2; i++)
        {
            float side = i == 0 ? Side : -Side;
            var v = new Vent { Root = new Node3D { Position = new Vector3(side * lateral, 0, i == 0 ? 5f : -5f) } };
            AddChild(v.Root);
            var ring = new MeshInstance3D { Mesh = new CylinderMesh { TopRadius = VentRadius + 0.4f, BottomRadius = VentRadius + 0.6f, Height = 0.16f, RadialSegments = 20, Material = rim }, Position = new Vector3(0, 0.06f, 0) };
            v.Root.AddChild(ring);
            v.Glow = new MeshInstance3D { Mesh = new CylinderMesh { TopRadius = VentRadius, BottomRadius = VentRadius, Height = 0.05f, RadialSegments = 20 }, Position = new Vector3(0, 0.15f, 0), MaterialOverride = _glowOff };
            v.Root.AddChild(v.Glow);
            for (int b = -3; b <= 3; b++)
                Box(v.Root, new Vector3(VentRadius * 2 * Mathf.Sqrt(1 - b * b / 12.5f), 0.08f, 0.22f), new Vector3(0, 0.19f, b * 0.65f), grate, shadows: false);

            v.Wisps = Puffs(new Color(1, 1, 1, 0.55f), 14, 1.2f, 1.6f);
            v.Wisps.InitialVelocityMin = 1.5f;
            v.Wisps.InitialVelocityMax = 3f;
            v.Wisps.EmissionShape = CpuParticles3D.EmissionShapeEnum.Sphere;
            v.Wisps.EmissionSphereRadius = VentRadius * 0.7f;
            v.Root.AddChild(v.Wisps);

            v.Column = Puffs(new Color(1, 1, 1, 0.85f), 90, 1.3f, 3.6f);
            v.Column.InitialVelocityMin = 18f;
            v.Column.InitialVelocityMax = 26f;
            v.Column.Spread = 7f;
            v.Column.Gravity = new Vector3(0, -6f, 0);
            v.Column.EmissionShape = CpuParticles3D.EmissionShapeEnum.Sphere;
            v.Column.EmissionSphereRadius = VentRadius * 0.6f;
            v.Root.AddChild(v.Column);

            var jetMat = new StandardMaterial3D
            {
                AlbedoColor = new Color(1, 1, 1, 0.28f), Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, CullMode = BaseMaterial3D.CullModeEnum.Disabled,
            };
            v.Jet = new MeshInstance3D
            {
                Mesh = new CylinderMesh { TopRadius = VentRadius * 1.3f, BottomRadius = VentRadius * 0.8f, Height = 14f, RadialSegments = 16, Material = jetMat },
                Position = new Vector3(0, 7f, 0), Visible = false, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            };
            v.Root.AddChild(v.Jet);

            v.Danger = MakeArea("Vent", new CylinderShape3D { Radius = VentRadius, Height = 4f }, new Vector3(0, 1.5f, 0));
            v.Root.AddChild(v.Danger);

            // Take turns: the second vent runs half a cycle behind the first.
            v.Timer = 2 + rng.NextDouble() * 2 + i * 3.2;
            _vents.Add(v);
        }
    }

    protected override void Tick(double delta)
    {
        foreach (var v in _vents)
        {
            v.Timer -= delta;
            switch (v.State)
            {
                case 0 when v.Timer <= 0:
                    v.State = 1;
                    v.Timer = WarnTime;
                    v.Wisps.Emitting = true;
                    v.Glow.MaterialOverride = _glowOn;
                    Sfx.PlayAt(this, "geyser", v.Root.GlobalPosition, -10f, 0.7f);
                    break;
                case 1 when v.Timer <= 0:
                    v.State = 2;
                    v.Timer = BlowTime;
                    v.Wisps.Emitting = false;
                    v.Column.Emitting = true;
                    v.Jet.Visible = true;
                    Sfx.PlayAt(this, "geyser", v.Root.GlobalPosition, 0f);
                    break;
                case 1:
                    // Flicker the glow faster as it builds up.
                    float t = (float)(1 - v.Timer / WarnTime);
                    v.Glow.MaterialOverride = Mathf.Sin((float)v.Timer * (10 + t * 30)) > 0 ? _glowOn : _glowOff;
                    break;
                case 2:
                    float life = (float)(v.Timer / BlowTime);
                    v.Jet.Scale = new Vector3(1, Mathf.Clamp(Mathf.Min(1 - life, life) * 6f, 0.1f, 1f), 1);
                    v.Jet.Position = new Vector3(0, 7f * v.Jet.Scale.Y, 0);
                    foreach (var kart in KartsIn(v.Danger)) Blast(kart);
                    if (v.Timer <= 0)
                    {
                        v.State = 0;
                        v.Timer = 4.5 + Rng.NextDouble() * 3;
                        v.Column.Emitting = false;
                        v.Jet.Visible = false;
                        v.Glow.MaterialOverride = _glowOff;
                    }
                    break;
            }
        }
    }

    private readonly Dictionary<Kart, double> _launched = new();

    private void Blast(Kart kart)
    {
        double now = Time.GetTicksMsec() / 1000.0;
        if (_launched.TryGetValue(kart, out var last) && now - last < 1.5) return;
        _launched[kart] = now;
        // Not a crash: a big, trickable launch. Shielded or invincible karts still fly; it's steam.
        kart.Launch(17f, 12f);
        RaiseHit(kart);
    }
}
