using System;
using System.Collections.Generic;
using CXRacers.Race;
using Godot;

namespace CXRacers.Tracks.Hazards;

public enum HazardKind { TrainCrossing, RockFall, Geyser, WreckingBall }

/// <summary>One hazard on a track: what it is and where (a fraction of the lap).</summary>
public readonly record struct HazardSpec(HazardKind Kind, float At, float Side = 1f);

/// <summary>
/// Something on the track that moves on its own clock and gets in the karts' way. Each hazard
/// sits at a lap offset, telegraphs before it does anything (lights, rumbles, puffs of steam),
/// and checks every physics frame for karts inside its danger zone.
/// </summary>
public abstract partial class Hazard : Node3D
{
    /// <summary>Raised when a hazard knocks a kart about, so the race can shake cameras and tell chat.</summary>
    public event Action<Kart, Hazard> KartHit;

    protected TrackBuilder Track { get; private set; }

    /// <summary>Lap offset in metres.</summary>
    public float Offset { get; private set; }

    /// <summary>+1 or -1: which side of the road the hazard comes from (or sits on).</summary>
    public float Side { get; private set; } = 1f;

    /// <summary>Short name for chat and the HUD ("the train").</summary>
    public abstract string Label { get; }

    /// <summary>How far before and after <see cref="Offset"/> the hazard reaches (metres along the track).</summary>
    public virtual float Reach => 12f;

    /// <summary>True while AI drivers should stop short of it (a train is due or passing).</summary>
    public virtual bool AiShouldStop => false;

    /// <summary>Where the AI should come to a stop, in metres before <see cref="Offset"/>.</summary>
    public virtual float AiStopShort => 10f;

    /// <summary>True if a tree, rock or building at this track-space point would be in the hazard's way.</summary>
    public virtual bool KeepsClear(Vector3 trackLocal)
    {
        var local = Transform.AffineInverse() * trackLocal;
        return Mathf.Abs(local.Z) < Reach + 6f && Mathf.Abs(local.X) < Track.WallOffset + 26f;
    }

    protected readonly Random Rng = new();
    private readonly Dictionary<Kart, double> _cooldown = new();

    public static Hazard Create(HazardSpec spec, TrackBuilder track, float offset, int seed)
    {
        Hazard h = spec.Kind switch
        {
            HazardKind.TrainCrossing => new TrainCrossing(),
            HazardKind.RockFall => new RockFall(),
            HazardKind.Geyser => new Geyser(),
            HazardKind.WreckingBall => new WreckingBall(),
            _ => throw new ArgumentOutOfRangeException(nameof(spec)),
        };
        h.Track = track;
        h.Offset = offset;
        h.Side = spec.Side >= 0 ? 1f : -1f;
        h.Name = $"{spec.Kind}{seed}";
        h.Transform = track.GetFrame(offset);
        h.Build(new Random(seed * 7919 + 13));
        return h;
    }

    /// <summary>Make the meshes and areas, in the hazard's own frame (-Z along the track, +X to the right).</summary>
    protected abstract void Build(Random rng);

    public override void _PhysicsProcess(double delta)
    {
        if (_cooldown.Count > 0)
        {
            foreach (var k in new List<Kart>(_cooldown.Keys))
                if ((_cooldown[k] -= delta) <= 0) _cooldown.Remove(k);
        }
        Tick(delta);
    }

    protected abstract void Tick(double delta);

    /// <summary>Hit a kart unless it was hit by this hazard a moment ago. Returns true if it landed.</summary>
    protected bool Strike(Kart kart, Vector3 shove, float seconds = 1.3f)
    {
        if (_cooldown.ContainsKey(kart)) return false;
        _cooldown[kart] = seconds + 0.6;
        bool landed = kart.Hit(this, seconds);
        kart.Shove(shove);
        if (landed) KartHit?.Invoke(kart, this);
        return landed;
    }

    /// <summary>Tell the race a kart was caught (for hazards that don't use <see cref="Strike"/>).</summary>
    protected void RaiseHit(Kart kart) => KartHit?.Invoke(kart, this);

    /// <summary>Karts overlapping an area right now.</summary>
    protected static IEnumerable<Kart> KartsIn(Area3D area)
    {
        if (area == null || !area.Monitoring) yield break;
        foreach (var body in area.GetOverlappingBodies())
            if (body is Kart k) yield return k;
    }

    protected static Area3D MakeArea(string name, Shape3D shape, Vector3 position)
    {
        var area = new Area3D { Name = name, CollisionLayer = 0, CollisionMask = Kart.KartLayer, Monitorable = false };
        area.AddChild(new CollisionShape3D { Shape = shape, Position = position });
        return area;
    }

    protected static StandardMaterial3D Mat(Color c, float rough = 0.7f, float metal = 0f) =>
        new() { AlbedoColor = c, Roughness = rough, Metallic = metal };

    protected static StandardMaterial3D Glow(Color c, float energy = 2f) => new()
    {
        AlbedoColor = c, EmissionEnabled = true, Emission = c, EmissionEnergyMultiplier = energy,
        ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
    };

    protected MeshInstance3D Box(Node3D parent, Vector3 size, Vector3 pos, Material mat, bool shadows = true)
    {
        var m = new MeshInstance3D
        {
            Mesh = new BoxMesh { Size = size, Material = mat }, Position = pos,
            CastShadow = shadows ? GeometryInstance3D.ShadowCastingSetting.On : GeometryInstance3D.ShadowCastingSetting.Off,
        };
        parent.AddChild(m);
        return m;
    }

    protected MeshInstance3D Cylinder(Node3D parent, float radius, float height, Vector3 pos, Material mat, int segments = 12)
    {
        var m = new MeshInstance3D
        {
            Mesh = new CylinderMesh { TopRadius = radius, BottomRadius = radius, Height = height, RadialSegments = segments, Material = mat },
            Position = pos,
        };
        parent.AddChild(m);
        return m;
    }

    /// <summary>A soft white puff particle system (steam, dust), emitting upward from its origin.</summary>
    protected static CpuParticles3D Puffs(Color color, int amount, float lifetime, float size)
    {
        var tex = new GradientTexture2D
        {
            Width = 64, Height = 64, Fill = GradientTexture2D.FillEnum.Radial,
            FillFrom = new Vector2(0.5f, 0.5f), FillTo = new Vector2(1f, 0.5f),
            Gradient = new Gradient { Colors = [new Color(1, 1, 1, 1), new Color(1, 1, 1, 0)], Offsets = [0f, 1f] },
        };
        var mat = new StandardMaterial3D
        {
            AlbedoTexture = tex, Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, VertexColorUseAsAlbedo = true,
            BillboardMode = BaseMaterial3D.BillboardModeEnum.Particles,
        };
        var mesh = new QuadMesh { Size = new Vector2(size, size), Material = mat };
        return new CpuParticles3D
        {
            Mesh = mesh, Amount = amount, Lifetime = lifetime, Emitting = false,
            Direction = Vector3.Up, Spread = 12f, InitialVelocityMin = 6f, InitialVelocityMax = 10f,
            Gravity = new Vector3(0, -2f, 0), ScaleAmountMin = 0.6f, ScaleAmountMax = 1.6f,
            Color = color, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            ColorRamp = new Gradient { Colors = [color, new Color(color, 0)], Offsets = [0.3f, 1f] },
        };
    }

    protected static float Smooth(float t) => t * t * (3 - 2 * t);
}
