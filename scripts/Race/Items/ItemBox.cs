using CXRacers.Audio;
using Godot;

namespace CXRacers.Race.Items;

/// <summary>A floating, spinning "?" box. Drive through it to roll a random item; it comes back after a moment.</summary>
public partial class ItemBox : Area3D
{
    public const float RespawnSeconds = 2.5f;

    /// <summary>Raised when a kart picks the box up. RaceManager rolls the item (it knows the standings).</summary>
    public event System.Action<ItemBox, Kart> Collected;

    private Node3D _visual;
    private double _respawn;
    private float _time;
    private StandardMaterial3D _material;

    public static ItemBox Create(Transform3D at, float phase)
    {
        var box = new ItemBox
        {
            Name = "ItemBox",
            Transform = at,
            CollisionLayer = 0,
            CollisionMask = Kart.KartLayer,
            Monitorable = false,
            _time = phase,
        };
        box.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(2.4f, 2.6f, 2.4f) }, Position = new Vector3(0, 1.3f, 0) });

        box._visual = new Node3D { Position = new Vector3(0, 1.4f, 0) };
        box.AddChild(box._visual);
        box._material = new StandardMaterial3D
        {
            AlbedoColor = new Color(1f, 0.85f, 0.35f, 0.55f),
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            EmissionEnabled = true,
            Emission = new Color("ffb627"),
            EmissionEnergyMultiplier = 1.2f,
            RimEnabled = true,
            Rim = 1f,
            Roughness = 0.15f,
            Metallic = 0.2f,
        };
        box._visual.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(1.5f, 1.5f, 1.5f), Material = box._material } });
        foreach (var rot in new[] { 0f, Mathf.Pi / 2, Mathf.Pi, -Mathf.Pi / 2 })
        {
            var q = new Label3D
            {
                Text = "?",
                FontSize = 120,
                PixelSize = 0.009f,
                OutlineSize = 18,
                OutlineModulate = new Color("7a4a00"),
                Modulate = Colors.White,
                Rotation = new Vector3(0, rot, 0),
                DoubleSided = false,
            };
            q.Position = q.Basis * new Vector3(0, 0, 0.77f);
            box._visual.AddChild(q);
        }
        return box;
    }

    public override void _Ready() => BodyEntered += OnBodyEntered;

    public bool Active => _respawn <= 0;

    public override void _Process(double delta)
    {
        _time += (float)delta;
        _visual.Rotation = new Vector3(0.35f, _time * 1.6f, 0.2f * Mathf.Sin(_time * 1.3f));
        _visual.Position = new Vector3(0, 1.4f + 0.2f * Mathf.Sin(_time * 2.4f), 0);
        // Pulse the colour through warm hues so the boxes read from a distance.
        _material.Emission = Color.FromHsv(0.08f + 0.06f * Mathf.Sin(_time * 1.7f), 0.85f, 1f);

        if (_respawn <= 0) return;
        _respawn -= delta;
        // Grow back in.
        float grow = Mathf.Clamp(1f - (float)_respawn / 0.4f, 0f, 1f);
        _visual.Visible = _respawn < 0.4;
        _visual.Scale = Vector3.One * Mathf.Max(0.01f, grow);
    }

    private void OnBodyEntered(Node3D body)
    {
        if (body is not Kart kart || !Active) return;
        _respawn = RespawnSeconds;
        _visual.Visible = false;
        Sfx.PlayAt(this, "item_box", GlobalPosition + Vector3.Up, kart.IsPlayer ? -2f : -12f);
        Effects.Burst(GetParent(), GlobalPosition + Vector3.Up * 1.4f, new Color("ffd43b"), 10, 6f);
        Collected?.Invoke(this, kart);
    }
}
