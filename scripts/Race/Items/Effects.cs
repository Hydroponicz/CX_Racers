using CXRacers.Audio;
using Godot;

namespace CXRacers.Race.Items;

/// <summary>Short-lived visual effects built from primitives: bursts of bits, explosions.</summary>
public static class Effects
{
    /// <summary>A puff of little glowing cubes flying outwards.</summary>
    public static void Burst(Node parent, Vector3 at, Color color, int count, float speed)
    {
        if (parent == null || !parent.IsInsideTree()) return;
        var particles = new CpuParticles3D
        {
            Emitting = true,
            OneShot = true,
            Explosiveness = 1f,
            Amount = count,
            Lifetime = 0.7f,
            Direction = Vector3.Up,
            Spread = 180f,
            InitialVelocityMin = speed * 0.5f,
            InitialVelocityMax = speed,
            Gravity = new Vector3(0, -14f, 0),
            ScaleAmountMin = 0.15f,
            ScaleAmountMax = 0.3f,
            Mesh = new BoxMesh
            {
                Size = Vector3.One,
                Material = new StandardMaterial3D
                {
                    AlbedoColor = color,
                    EmissionEnabled = true,
                    Emission = color,
                    EmissionEnergyMultiplier = 2f,
                    ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                },
            },
        };
        parent.AddChild(particles);
        particles.GlobalPosition = at;
        particles.GetTree().CreateTimer(1.5).Timeout += particles.QueueFree;
    }

    /// <summary>
    /// A cartoon explosion: flash of light, an expanding fireball, smoke and debris, a boom.
    /// Hits every kart within <paramref name="radius"/> except <paramref name="spare"/>.
    /// </summary>
    public static void Explode(Node parent, Vector3 at, float radius, Kart spare, System.Collections.Generic.IEnumerable<Kart> karts)
    {
        if (parent == null || !parent.IsInsideTree()) return;
        Sfx.PlayAt(parent, "explosion", at, 2f);
        (parent as RaceManager ?? parent.GetParentOrNull<RaceManager>())?.OnExplosion(at);

        var root = new Node3D { Name = "Explosion" };
        parent.AddChild(root);
        root.GlobalPosition = at;

        var light = new OmniLight3D { LightColor = new Color("ffb347"), LightEnergy = 8f, OmniRange = radius * 4f, Position = Vector3.Up };
        root.AddChild(light);

        var fireMat = new StandardMaterial3D
        {
            AlbedoColor = new Color(1f, 0.75f, 0.3f, 0.95f),
            EmissionEnabled = true,
            Emission = new Color("ff7b00"),
            EmissionEnergyMultiplier = 3f,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
        };
        var fireball = new MeshInstance3D { Mesh = new SphereMesh { Radius = 1f, Height = 2f, Material = fireMat }, Position = Vector3.Up, Scale = Vector3.One * 0.3f };
        root.AddChild(fireball);

        var ringMat = new StandardMaterial3D
        {
            AlbedoColor = new Color(1f, 0.95f, 0.8f, 0.8f),
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
        };
        var ring = new MeshInstance3D { Mesh = new TorusMesh { InnerRadius = 0.85f, OuterRadius = 1f, Material = ringMat }, Position = Vector3.Up * 0.3f, Scale = Vector3.One * 0.5f };
        root.AddChild(ring);

        Burst(root, at + Vector3.Up, new Color("ffd43b"), 18, 14f);
        Burst(root, at + Vector3.Up, new Color("ff6b00"), 14, 10f);
        var fade = new Gradient();
        fade.SetColor(0, new Color(0.55f, 0.5f, 0.47f, 0.55f));
        fade.SetColor(1, new Color(0.75f, 0.72f, 0.7f, 0f));
        var grow = new Curve();
        grow.AddPoint(new Vector2(0, 0.4f));
        grow.AddPoint(new Vector2(1, 1.3f));
        var smoke = new CpuParticles3D
        {
            Emitting = true, OneShot = true, Explosiveness = 0.85f, Amount = 12, Lifetime = 1.2f,
            Direction = Vector3.Up, Spread = 70f, InitialVelocityMin = 2f, InitialVelocityMax = 5f,
            Gravity = new Vector3(0, 2.5f, 0), ScaleAmountMin = 0.5f, ScaleAmountMax = 0.9f,
            ScaleAmountCurve = grow, ColorRamp = fade,
            Position = Vector3.Up,
            Mesh = new SphereMesh
            {
                Radius = 0.6f, Height = 1.2f, RadialSegments = 8, Rings = 4,
                Material = new StandardMaterial3D
                {
                    VertexColorUseAsAlbedo = true,
                    Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                    ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                },
            },
        };
        root.AddChild(smoke);

        var tween = root.CreateTween().SetParallel();
        tween.TweenProperty(fireball, "scale", Vector3.One * radius * 0.9f, 0.18).SetEase(Tween.EaseType.Out).SetTrans(Tween.TransitionType.Expo);
        tween.TweenProperty(fireMat, "albedo_color:a", 0f, 0.45).SetDelay(0.12);
        tween.TweenProperty(ring, "scale", Vector3.One * radius * 1.8f, 0.35).SetEase(Tween.EaseType.Out);
        tween.TweenProperty(ringMat, "albedo_color:a", 0f, 0.35);
        tween.TweenProperty(light, "light_energy", 0f, 0.5);
        root.GetTree().CreateTimer(2.0).Timeout += root.QueueFree;

        foreach (var k in karts)
            if (k != spare && k.GlobalPosition.DistanceTo(at) < radius) k.Hit(root);
    }
}
