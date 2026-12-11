using System;
using System.Collections.Generic;
using System.Linq;
using CXRacers.Audio;
using CXRacers.Core;
using CXRacers.Race;
using CXRacers.Race.Items;
using CXRacers.Roster;
using Godot;

namespace CXRacers.UI;

/// <summary>
/// The streamer picks who they drive: a spinning 3D preview of the kart and driver, stats and
/// signature item. Left/right (or A/D, or the arrows on screen) to browse, Enter to pick.
/// </summary>
public partial class RacerSelect : Control
{
    public event Action Closed;

    private readonly List<RacerDefinition> _choices = new();
    private int _index;
    private Node3D _turntable;
    private Node3D _shown;
    private Label _name, _tagline, _signature, _counter;
    private readonly Dictionary<string, ProgressBar> _stats = new();

    public override void _Ready()
    {
        UiKit.FullRect(this);
        Theme = UiKit.Theme;
        AddChild(UiKit.FullRect(new ColorRect { Color = new Color("14161f") }));

        // "My own kart" first: the default yellow kart with no roster stats.
        _choices.Add(null);
        _choices.AddRange(Game.Instance.EnabledRacers);
        _index = Math.Max(0, _choices.FindIndex(r => r != null && r.Id == Game.Instance.Settings.PlayerRacer));

        var root = UiKit.FullRect(new HBoxContainer());
        root.AddThemeConstantOverride("separation", 0);
        AddChild(root);

        // ---- left: 3D preview ----
        var view = new SubViewportContainer { Stretch = true, SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsStretchRatio = 1.6f };
        root.AddChild(view);
        var viewport = new SubViewport { OwnWorld3D = true, Msaa3D = Viewport.Msaa.Msaa4X, TransparentBg = false };
        view.AddChild(viewport);
        BuildStage(viewport);

        // ---- right: details ----
        var panel = new PanelContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        panel.AddThemeStyleboxOverride("panel", UiKit.PanelStyle(new Color("1b1e2b")));
        root.AddChild(panel);
        var margin = new MarginContainer();
        foreach (var side in new[] { "left", "right", "top", "bottom" }) margin.AddThemeConstantOverride("margin_" + side, 40);
        panel.AddChild(margin);
        var col = new VBoxContainer();
        col.AddThemeConstantOverride("separation", 14);
        margin.AddChild(col);

        col.AddChild(UiKit.Label("CHOOSE YOUR RACER", 40, UiKit.Accent));
        _counter = UiKit.Label("", 20, new Color("868e96"));
        col.AddChild(_counter);
        _name = UiKit.Label("", 54);
        col.AddChild(_name);
        _tagline = UiKit.Label("", 22, new Color("adb5bd"));
        _tagline.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        col.AddChild(_tagline);
        col.AddChild(new Control { CustomMinimumSize = new Vector2(0, 10) });

        foreach (var stat in new[] { "Speed", "Acceleration", "Handling" })
        {
            col.AddChild(UiKit.Label(stat, 22));
            var bar = new ProgressBar { MinValue = 0, MaxValue = 4, ShowPercentage = false, CustomMinimumSize = new Vector2(0, 18) };
            bar.AddThemeStyleboxOverride("fill", UiKit.PanelStyle(UiKit.Accent));
            col.AddChild(bar);
            _stats[stat] = bar;
        }
        _signature = UiKit.Label("", 24);
        col.AddChild(_signature);

        col.AddChild(new Control { SizeFlagsVertical = SizeFlags.ExpandFill });
        var browse = new HBoxContainer();
        browse.AddThemeConstantOverride("separation", 12);
        browse.AddChild(UiKit.Button("◀ Prev", () => Step(-1), 160));
        browse.AddChild(UiKit.Button("Next ▶", () => Step(1), 160));
        col.AddChild(browse);
        var pick = UiKit.Button("Drive this racer", Choose, 332);
        col.AddChild(pick);
        col.AddChild(UiKit.Button("Back", () => Closed?.Invoke(), 332));
        col.AddChild(UiKit.Label("← → to browse • Enter to pick • Esc to go back", 18, new Color("868e96")));

        Show(_index);
        pick.CallDeferred(Control.MethodName.GrabFocus);
    }

    private void BuildStage(SubViewport viewport)
    {
        var env = new Godot.Environment
        {
            BackgroundMode = Godot.Environment.BGMode.Color,
            BackgroundColor = new Color("1f2333"),
            AmbientLightSource = Godot.Environment.AmbientSource.Color,
            AmbientLightColor = new Color("8a93b8"),
            AmbientLightEnergy = 0.6f,
            TonemapMode = Godot.Environment.ToneMapper.Filmic,
            GlowEnabled = true,
        };
        viewport.AddChild(new WorldEnvironment { Environment = env });
        viewport.AddChild(new DirectionalLight3D { RotationDegrees = new Vector3(-45, -35, 0), LightEnergy = 1.4f, ShadowEnabled = true });
        viewport.AddChild(new OmniLight3D { Position = new Vector3(-3, 2, -3), LightColor = new Color("9ec5ff"), LightEnergy = 1.5f, OmniRange = 10 });

        var floor = new MeshInstance3D
        {
            Mesh = new CylinderMesh { TopRadius = 2.4f, BottomRadius = 2.5f, Height = 0.2f,
                Material = new StandardMaterial3D { AlbedoColor = new Color("2b3047"), Metallic = 0.4f, Roughness = 0.35f } },
            Position = new Vector3(0, -0.1f, 0),
        };
        viewport.AddChild(floor);

        _turntable = new Node3D();
        viewport.AddChild(_turntable);
        var cam = new Camera3D { Fov = 40 };
        viewport.AddChild(cam);
        cam.Position = new Vector3(0, 2.1f, 5.2f);
        cam.LookAtFromPosition(cam.Position, new Vector3(0, 0.6f, 0), Vector3.Up);
    }

    private void Step(int dir)
    {
        _index = (_index + dir + _choices.Count) % _choices.Count;
        Show(_index);
        Sfx.Play(this, "click", -8f);
    }

    private void Show(int index)
    {
        var r = _choices[index];
        _shown?.QueueFree();
        var color = r != null && r.Color.Length == 6 ? new Color(r.Color) : new Color("ffd43b");
        _shown = KartModel.Create(color, r?.Id, r?.ModelYaw ?? 180f);
        _turntable.AddChild(_shown);

        _counter.Text = $"{index + 1} / {_choices.Count}";
        _name.Text = r?.Name ?? "My own kart";
        _tagline.Text = r == null ? "The classic yellow kart, driven under your own name." : r.Tagline;
        _stats["Speed"].Value = (r?.Speed ?? 0) + 2;
        _stats["Acceleration"].Value = (r?.Acceleration ?? 0) + 2;
        _stats["Handling"].Value = (r?.Handling ?? 0) + 2;
        var item = r != null && Enum.TryParse<ItemKind>(r.SignatureItem, true, out var k) ? ItemCatalog.Get(k) : null;
        _signature.Text = item != null ? $"Signature item: {item.Icon} {item.Name}" : "Signature item: none";
    }

    private void Choose()
    {
        var s = Game.Instance.Settings;
        s.PlayerRacer = _choices[_index]?.Id ?? "";
        s.Save();
        Sfx.Play(this, "item_get", -6f);
        Closed?.Invoke();
    }

    public override void _Process(double delta)
    {
        if (_turntable != null) _turntable.RotateY((float)delta * 0.6f);
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (e.IsActionPressed("ui_left")) { Step(-1); AcceptEvent(); }
        else if (e.IsActionPressed("ui_right")) { Step(1); AcceptEvent(); }
        else if (e.IsActionPressed("ui_cancel")) { Closed?.Invoke(); AcceptEvent(); }
    }
}
