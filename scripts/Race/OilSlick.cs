using Godot;

namespace CXRacers.Race;

/// <summary>A puddle that spins out any kart driving through it. Spawned by chat chaos.</summary>
public partial class OilSlick : Area3D
{
    private double _life = 40;
    private Kart _dropper;
    private double _grace;
    private Sprite3D _emote;
    private double _age;

    /// <param name="dropper">A kart that dropped it is safe from its own slick for a moment.</param>
    public static OilSlick Create(Transform3D at, double life = 40, Kart dropper = null, string emote = null, Color? tint = null)
    {
        var slick = new OilSlick { Name = "OilSlick", Transform = at, CollisionLayer = 0, CollisionMask = Kart.KartLayer, Monitorable = false, _life = life, _dropper = dropper, _grace = 1.5 };
        slick.AddChild(new CollisionShape3D { Shape = new CylinderShape3D { Radius = 1.7f, Height = 1.5f }, Position = new Vector3(0, 0.75f, 0) });
        slick.AddChild(new MeshInstance3D
        {
            Mesh = new CylinderMesh
            {
                TopRadius = 1.8f, BottomRadius = 1.8f, Height = 0.04f, RadialSegments = 20,
                Material = new StandardMaterial3D { AlbedoColor = tint ?? new Color("0b0b10"), Metallic = 0.6f, Roughness = 0.05f },
            },
            Position = new Vector3(0, 0.04f, 0),
        });
        if (emote != null && Emotes.Random() is { } picture)
        {
            // An emote image floating over the puddle, about 1.8 m tall whatever its pixel size.
            slick._emote = new Sprite3D
            {
                Texture = picture, PixelSize = 1.8f / Mathf.Max(picture.GetHeight(), 1),
                Billboard = BaseMaterial3D.BillboardModeEnum.Enabled, Shaded = false,
                TextureFilter = BaseMaterial3D.TextureFilterEnum.Linear,
                Position = new Vector3(0, 1.4f, 0),
            };
            slick.AddChild(slick._emote);
        }
        else if (emote != null)
        {
            slick.AddChild(new Label3D
            {
                Text = emote, FontSize = 220, PixelSize = 0.01f, OutlineSize = 24,
                Modulate = Colors.White, OutlineModulate = new Color(0, 0, 0, 0.8f),
                Billboard = BaseMaterial3D.BillboardModeEnum.Enabled, Position = new Vector3(0, 1.2f, 0),
            });
        }
        return slick;
    }

    public override void _Ready() => BodyEntered += OnBodyEntered;

    public override void _PhysicsProcess(double delta)
    {
        _life -= delta;
        _age += delta;
        if (_emote != null) // gentle bob so it reads as a live emote
            _emote.Position = new Vector3(0, 1.4f + 0.15f * Mathf.Sin((float)_age * 3f), 0);
        _grace -= delta;
        if (_life <= 0) QueueFree();
    }

    private void OnBodyEntered(Node3D body)
    {
        if (body is not Kart kart || (kart == _dropper && _grace > 0)) return;
        if (!kart.IsSpinning && !kart.IsInvincible)
            Audio.Sfx.PlayAt(this, "oil", GlobalPosition, kart.IsPlayer ? -2f : -12f);
        kart.Spin();
    }
}
