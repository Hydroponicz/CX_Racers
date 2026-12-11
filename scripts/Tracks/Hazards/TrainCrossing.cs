using System;
using System.Collections.Generic;
using CXRacers.Audio;
using CXRacers.Race;
using Godot;

namespace CXRacers.Tracks.Hazards;

/// <summary>
/// A level crossing. Every so often the lights flash, the bell rings, the gates come down and a
/// little freight train rolls out of a shed and across the road. Anything on the rails gets
/// flattened (well, spun out and knocked back). AI drivers wait at the gates.
/// </summary>
public partial class TrainCrossing : Hazard
{
    /// <summary>How far the rails run each side of the centre line before they go into a shed.</summary>
    public const float RailHalf = 55f;
    public const float ShedLength = 46f;
    /// <summary>Half the train's width: the road gap in the walls and the danger strip.</summary>
    public const float TrainHalfWidth = 1.7f;
    private const float CarLength = 12f, CarGap = 1.2f;
    private const int Cars = 3; // locomotive + two wagons
    private const float TrainSpeed = 26f;
    private const float WarningTime = 3.6f, GateTime = 1.1f;

    private enum Phase { Idle, Warning, Passing, Clearing }

    public override string Label => "the train";
    public override float Reach => 16f;
    public override bool AiShouldStop => _phase is Phase.Warning or Phase.Passing;
    public override float AiStopShort => 9f;

    private Phase _phase = Phase.Idle;
    private double _timer;
    private float _dir = 1f;       // +1: train runs toward +X
    private float _front;          // x of the train's nose
    private double _bellTimer, _flashTimer;
    private bool _flashOn;
    private float _gate;           // 0 = up, 1 = down

    private Node3D _train;
    private Area3D _danger;
    private AudioStreamPlayer3D _rumble;
    private readonly List<Node3D> _arms = new();
    private readonly List<(MeshInstance3D Left, MeshInstance3D Right)> _lamps = new();
    private readonly List<OmniLight3D> _lights = new();
    private StandardMaterial3D _lampOn, _lampOff;

    private float TrainLength => Cars * CarLength + (Cars - 1) * CarGap;
    private float Wall => Track.WallOffset;

    /// <summary>Keep scenery off the rails and away from the sheds and gates.</summary>
    public override bool KeepsClear(Vector3 trackLocal)
    {
        var local = Transform.AffineInverse() * trackLocal;
        if (Mathf.Abs(local.X) < RailHalf + ShedLength + 8f && Mathf.Abs(local.Z) < 11f) return true;
        return base.KeepsClear(trackLocal);
    }

    protected override void Build(Random rng)
    {
        float groundDrop = Mathf.Max(0f, Transform.Origin.Y - Track.GroundY);
        BuildRails(groundDrop);
        BuildSheds(groundDrop);
        BuildGates();
        BuildTrain(rng);

        _timer = 6 + rng.NextDouble() * 14;
        _dir = rng.Next(2) == 0 ? -1f : 1f;
    }

    // ------------------------------------------------------------------ building

    private void BuildRails(float groundDrop)
    {
        float span = RailHalf + ShedLength;
        var steel = Mat(new Color("8c8f96"), 0.35f, 0.8f);
        var wood = Mat(new Color("5c4433"), 0.95f);
        var ballast = Mat(new Color("7a7268"), 1f);

        // Ballast bed on the ground either side of the road (the road itself hides it).
        foreach (float side in new[] { -1f, 1f })
        {
            float from = Wall + 0.8f, to = span;
            float len = to - from;
            var bed = Box(this, new Vector3(len, groundDrop + 0.35f, 5.2f), new Vector3(side * (from + len / 2), -groundDrop / 2 - 0.05f, 0), ballast);
            bed.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
        }

        // Sleepers: one multimesh for the lot.
        var ties = new List<Transform3D>();
        for (float x = -span; x <= span; x += 1.3f)
            ties.Add(new Transform3D(Basis.Identity, new Vector3(x, Mathf.Abs(x) < Wall ? 0.02f : 0.08f, 0)));
        var tieMesh = new BoxMesh { Size = new Vector3(0.45f, 0.14f, 3.2f), Material = wood };
        var mm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = tieMesh, InstanceCount = ties.Count };
        for (int i = 0; i < ties.Count; i++) mm.SetInstanceTransform(i, ties[i]);
        AddChild(new MultiMeshInstance3D { Multimesh = mm, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });

        foreach (float z in new[] { -0.75f, 0.75f })
            Box(this, new Vector3(span * 2, 0.12f, 0.14f), new Vector3(0, 0.1f, z), steel, shadows: false);

        // Yellow-and-black warning stripes painted on the road each side of the rails.
        var paint = Glow(new Color("ffd43b"), 0.25f);
        paint.ShadingMode = BaseMaterial3D.ShadingModeEnum.PerPixel;
        foreach (float z in new[] { -4.2f, 4.2f })
            for (float x = -Track.HalfWidth + 0.6f; x < Track.HalfWidth - 0.5f; x += 1.6f)
                Box(this, new Vector3(0.8f, 0.03f, 0.5f), new Vector3(x + 0.4f, 0.03f, z), paint, shadows: false);
        var label = new Label3D
        {
            Text = "R X R", FontSize = 220, PixelSize = 0.012f, Modulate = new Color("fff3bf"),
            Position = new Vector3(0, 0.05f, 8.5f), Rotation = new Vector3(-Mathf.Pi / 2, 0, 0),
            OutlineSize = 0,
        };
        AddChild(label);
    }

    private void BuildSheds(float groundDrop)
    {
        var walls = Mat(new Color("a34a3a"), 0.85f);
        var roof = Mat(new Color("3d4148"), 0.6f, 0.3f);
        var dark = Mat(new Color("0d0d10"), 1f);
        foreach (float side in new[] { -1f, 1f })
        {
            var shed = new Node3D { Position = new Vector3(side * (RailHalf + ShedLength / 2), 0, 0) };
            AddChild(shed);
            float h = 7f, w = 8f, bottom = -groundDrop;
            float wallH = h - bottom;
            foreach (float z in new[] { -w / 2, w / 2 })
                Box(shed, new Vector3(ShedLength, wallH, 0.6f), new Vector3(0, bottom + wallH / 2, z), walls);
            Box(shed, new Vector3(ShedLength + 1f, 0.6f, w + 1.6f), new Vector3(0, h, 0), roof);
            // Far end closed, inside dark so the parked train can't be seen.
            Box(shed, new Vector3(0.6f, wallH, w), new Vector3(side * ShedLength / 2, bottom + wallH / 2, 0), walls);
            Box(shed, new Vector3(ShedLength - 1f, 0.05f, w - 0.7f), new Vector3(0, h - 0.35f, 0), dark, shadows: false);
            // A lintel over the door with a sign.
            Box(shed, new Vector3(0.8f, 1.6f, w + 0.4f), new Vector3(-side * ShedLength / 2, h - 0.8f, 0), walls);
            var sign = new Label3D
            {
                Text = "CX FREIGHT", FontSize = 96, PixelSize = 0.012f, Modulate = new Color("ffe066"),
                Position = new Vector3(-side * (ShedLength / 2 + 0.45f), h - 0.8f, 0),
                Rotation = new Vector3(0, -side * Mathf.Pi / 2, 0),
            };
            shed.AddChild(sign);
        }
    }

    private void BuildGates()
    {
        _lampOn = Glow(new Color("ff2d2d"), 4f);
        _lampOff = Mat(new Color("4a1414"), 0.4f);
        var post = Mat(new Color("e9ecef"), 0.6f);
        var black = Mat(new Color("212529"), 0.6f);
        var red = Mat(new Color("e03131"), 0.5f);
        var white = Mat(new Color("f8f9fa"), 0.5f);

        // A post with lights and a crossbuck on both sides of the road, on both sides of the rails.
        float armLength = Track.HalfWidth + 0.8f;
        foreach (float z in new[] { 5.5f, -5.5f })
        foreach (float side in new[] { -1f, 1f })
        {
            var root = new Node3D { Position = new Vector3(side * (Wall + 1.4f), 0, z) };
            AddChild(root);
            Cylinder(root, 0.16f, 4.4f, new Vector3(0, 2.2f, 0), post, 8);
            // Crossbuck.
            foreach (float tilt in new[] { 0.6f, -0.6f })
            {
                var plank = Box(root, new Vector3(2.4f, 0.32f, 0.08f), new Vector3(0, 4.0f, 0), white);
                plank.Rotation = new Vector3(0, Mathf.Pi / 2, tilt);
            }
            // Lamp housing facing the traffic (the approach comes from +Z for the near gate).
            float face = z > 0 ? 1f : -1f;
            var housing = Box(root, new Vector3(1.4f, 0.55f, 0.3f), new Vector3(0, 3.0f, 0), black);
            housing.Rotation = new Vector3(0, 0, 0);
            var l = new MeshInstance3D { Mesh = new SphereMesh { Radius = 0.2f, Height = 0.4f }, Position = new Vector3(-0.38f, 3.0f, face * 0.2f), MaterialOverride = _lampOff };
            var r = new MeshInstance3D { Mesh = new SphereMesh { Radius = 0.2f, Height = 0.4f }, Position = new Vector3(0.38f, 3.0f, face * 0.2f), MaterialOverride = _lampOff };
            root.AddChild(l);
            root.AddChild(r);
            _lamps.Add((l, r));
            if (side > 0)
            {
                var light = new OmniLight3D { LightColor = new Color("ff3b3b"), OmniRange = 16f, LightEnergy = 0f, Position = new Vector3(-side * 3f, 3.2f, face * 1f), ShadowEnabled = false };
                root.AddChild(light);
                _lights.Add(light);
            }

            // Gate arm: pivots at the post, swings down across its half of the road.
            var pivot = new Node3D { Position = new Vector3(0, 1.25f, face * -0.35f) };
            root.AddChild(pivot);
            int stripes = 6;
            for (int i = 0; i < stripes; i++)
            {
                float segment = armLength / stripes;
                Box(pivot, new Vector3(segment, 0.22f, 0.12f), new Vector3(-side * (segment * i + segment / 2), 0, 0), i % 2 == 0 ? red : white);
            }
            var tipLamp = new MeshInstance3D { Mesh = new SphereMesh { Radius = 0.12f, Height = 0.24f }, Position = new Vector3(-side * (armLength - 0.4f), 0.2f, 0), MaterialOverride = _lampOff };
            pivot.AddChild(tipLamp);
            _lamps.Add((tipLamp, tipLamp));
            Box(pivot, new Vector3(0.7f, 0.5f, 0.5f), new Vector3(side * 0.5f, 0, 0), black); // counterweight
            _arms.Add(pivot);
        }
        SetGates(0f);
    }

    private void SetGates(float down)
    {
        foreach (var pivot in _arms)
        {
            float side = pivot.GetParent<Node3D>().Position.X > 0 ? 1f : -1f;
            // Up = arm pointing at the sky; down = level across the road.
            pivot.Rotation = new Vector3(0, 0, -side * (1f - down) * Mathf.Pi * 0.47f);
        }
    }

    private void BuildTrain(Random rng)
    {
        _train = new Node3D { Name = "Train", Visible = false };
        AddChild(_train);
        Color[] wagonColors = [new("1971c2"), new("2f9e44"), new("f08c00"), new("9c36b5"), new("c2255c")];
        var under = Mat(new Color("2b2d31"), 0.6f, 0.4f);
        var wheel = Mat(new Color("1a1b1e"), 0.5f, 0.6f);
        for (int c = 0; c < Cars; c++)
        {
            var car = new Node3D { Position = new Vector3(-(c * (CarLength + CarGap) + CarLength / 2), 0, 0) };
            _train.AddChild(car);
            Box(car, new Vector3(CarLength, 0.5f, 3.0f), new Vector3(0, 0.95f, 0), under);
            for (int w = -2; w <= 2; w += 1)
            {
                if (w == 0) continue;
                foreach (float z in new[] { -1.25f, 1.25f })
                {
                    var wh = Cylinder(car, 0.5f, 0.25f, new Vector3(w * CarLength * 0.2f, 0.55f, z), wheel, 10);
                    wh.Rotation = new Vector3(Mathf.Pi / 2, 0, 0);
                }
            }
            if (c == 0)
            {
                // Locomotive: chunky toy-train shape with a cab, a boiler and a big lamp.
                var red = Mat(new Color("e03131"), 0.45f, 0.1f);
                var gold = Mat(new Color("fcc419"), 0.35f, 0.6f);
                Cylinder(car, 1.35f, CarLength * 0.62f, new Vector3(CarLength * 0.12f, 2.45f, 0), red, 16).Rotation = new Vector3(0, 0, Mathf.Pi / 2);
                Box(car, new Vector3(CarLength * 0.34f, 3.4f, 3.0f), new Vector3(-CarLength * 0.31f, 2.9f, 0), red);
                Box(car, new Vector3(CarLength * 0.4f, 0.3f, 3.3f), new Vector3(-CarLength * 0.31f, 4.7f, 0), Mat(new Color("212529"), 0.6f));
                Cylinder(car, 0.45f, 1.6f, new Vector3(CarLength * 0.32f, 4.3f, 0), Mat(new Color("212529"), 0.6f), 10);
                Box(car, new Vector3(0.2f, 0.25f, 3.1f), new Vector3(CarLength * 0.12f, 2.45f, 0), gold);
                foreach (float z in new[] { -1.51f, 1.51f })
                    Box(car, new Vector3(1.6f, 1.1f, 0.05f), new Vector3(-CarLength * 0.31f, 3.5f, z), Glow(new Color("ffe8a3"), 1.2f), shadows: false);
                var lamp = new MeshInstance3D { Mesh = new SphereMesh { Radius = 0.45f, Height = 0.9f }, Position = new Vector3(CarLength * 0.44f, 2.6f, 0), MaterialOverride = Glow(new Color("fff3bf"), 3f) };
                car.AddChild(lamp);
                car.AddChild(new SpotLight3D { Position = new Vector3(CarLength * 0.5f, 2.6f, 0), Rotation = new Vector3(0, -Mathf.Pi / 2, 0), SpotRange = 40f, SpotAngle = 28f, LightEnergy = 3f, LightColor = new Color("fff3bf") });
                // Cow-catcher.
                var catcher = Box(car, new Vector3(1.2f, 0.8f, 3.0f), new Vector3(CarLength * 0.5f + 0.3f, 0.75f, 0), gold);
                catcher.Rotation = new Vector3(0, 0, -0.5f);
                _rumble = Sfx.Loop(car, "train", -2f, 140f);
                _rumble.Autoplay = false;
            }
            else
            {
                var color = wagonColors[rng.Next(wagonColors.Length)];
                Box(car, new Vector3(CarLength - 0.6f, 2.9f, 2.9f), new Vector3(0, 2.7f, 0), Mat(color, 0.55f, 0.15f));
                // Container ribs.
                for (float x = -CarLength / 2 + 1.2f; x < CarLength / 2 - 0.8f; x += 1.4f)
                    Box(car, new Vector3(0.12f, 2.7f, 3.0f), new Vector3(x, 2.7f, 0), Mat(color.Darkened(0.2f), 0.6f), shadows: false);
                var logo = new Label3D { Text = "CX", FontSize = 200, PixelSize = 0.01f, Modulate = Colors.White, Position = new Vector3(0, 2.8f, 1.5f) };
                car.AddChild(logo);
                var logo2 = new Label3D { Text = "CX", FontSize = 200, PixelSize = 0.01f, Modulate = Colors.White, Position = new Vector3(0, 2.8f, -1.5f), Rotation = new Vector3(0, Mathf.Pi, 0) };
                car.AddChild(logo2);
            }
        }

        // The danger strip rides with the train and covers its whole length.
        _danger = MakeArea("TrainDanger", new BoxShape3D { Size = new Vector3(TrainLength, 4f, TrainHalfWidth * 2f + 0.6f) }, new Vector3(-TrainLength / 2, 2f, 0));
        _danger.Monitoring = false;
        _train.AddChild(_danger);
    }

    // ------------------------------------------------------------------ running

    protected override void Tick(double delta)
    {
        float dt = (float)delta;
        _timer -= delta;
        switch (_phase)
        {
            case Phase.Idle:
                _gate = Mathf.MoveToward(_gate, 0f, dt / GateTime);
                if (_timer <= 0) { _phase = Phase.Warning; _timer = WarningTime; _dir = Rng.Next(2) == 0 ? -1f : 1f; }
                break;
            case Phase.Warning:
                _gate = Mathf.MoveToward(_gate, 1f, dt / GateTime);
                if (_timer <= 0) StartTrain();
                break;
            case Phase.Passing:
                _front += TrainSpeed * dt;
                PlaceTrain();
                CheckHits();
                if (_front - TrainLength > RailHalf + 6f) { _phase = Phase.Clearing; _timer = 0.8; }
                break;
            case Phase.Clearing:
                _front += TrainSpeed * dt;
                PlaceTrain();
                if (_timer <= 0)
                {
                    _train.Visible = false;
                    _danger.Monitoring = false;
                    _rumble?.Stop();
                    _phase = Phase.Idle;
                    _timer = 13 + Rng.NextDouble() * 12;
                }
                break;
        }
        SetGates(Smooth(_gate));

        bool warning = _phase is Phase.Warning or Phase.Passing;
        if (warning)
        {
            _flashTimer -= delta;
            if (_flashTimer <= 0) { _flashTimer = 0.45; _flashOn = !_flashOn; ShowLamps(); }
            _bellTimer -= delta;
            if (_bellTimer <= 0) { _bellTimer = 0.55; Sfx.PlayAt(this, "crossing_bell", GlobalPosition + Vector3.Up * 3f, -4f); }
        }
        else if (_flashOn || _lights.Count > 0 && _lights[0].LightEnergy > 0)
        {
            _flashOn = false;
            ShowLamps(off: true);
        }
    }

    private void ShowLamps(bool off = false)
    {
        foreach (var (l, r) in _lamps)
        {
            if (l == r) { l.MaterialOverride = off ? _lampOff : _lampOn; continue; } // gate tip lamps stay lit
            l.MaterialOverride = !off && _flashOn ? _lampOn : _lampOff;
            r.MaterialOverride = !off && !_flashOn ? _lampOn : _lampOff;
        }
        foreach (var light in _lights) light.LightEnergy = off ? 0f : (_flashOn ? 2.2f : 1.2f);
    }

    private void StartTrain()
    {
        _phase = Phase.Passing;
        _front = -(RailHalf + 2f); // nose just inside the shed door
        _train.Visible = true;
        _danger.Monitoring = true;
        PlaceTrain();
        _rumble?.Play();
        Sfx.PlayAt(this, "train_horn", ToGlobal(new Vector3(_dir * _front, 3f, 0)), 2f);
    }

    private void PlaceTrain()
    {
        // The train's own +X is its nose; flip the whole thing for trains running toward -X.
        _train.Position = new Vector3(_dir * _front, 0, 0);
        _train.Rotation = new Vector3(0, _dir > 0 ? 0 : Mathf.Pi, 0);
    }

    private void CheckHits()
    {
        foreach (var kart in KartsIn(_danger))
        {
            // Knock it back to whichever side of the rails it came from, and a little along the train.
            var local = ToLocal(kart.GlobalPosition);
            float away = local.Z >= 0 ? 1f : -1f;
            var shove = GlobalBasis * new Vector3(_dir * 8f, 0, away * 26f);
            Strike(kart, shove, 1.5f);
        }
    }
}
