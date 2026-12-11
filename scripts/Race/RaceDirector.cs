using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

namespace CXRacers.Race;

/// <summary>
/// The TV director for auto mode. Every half second it scores each kart by how interesting it
/// is right now (a viewer driving it, fighting for position, just fired an item or got hit,
/// leading) and cuts to the best one, holding each shot long enough to follow. Mixes chase
/// shots with trackside cameras that watch karts fly past.
/// </summary>
public partial class RaceDirector : Node
{
    private const double MinShot = 5, MaxShot = 13;

    public Kart Focus { get; private set; }
    public event Action<Kart> FocusChanged;

    private RaceManager _race;
    private ChaseCamera _chase;
    private Camera3D _trackside;
    private readonly Dictionary<Kart, float> _excitement = new();
    private readonly Random _rng = new();
    private double _shotAge, _think;
    private bool _tracksideShot;
    private float _tracksideOffset;

    public void Setup(RaceManager race, ChaseCamera chase)
    {
        _race = race;
        _chase = chase;
        _trackside = new Camera3D { Name = "TracksideCamera", Fov = 50, Far = 1500 };
        race.AddChild(_trackside);
        _trackside.PhysicsInterpolationMode = PhysicsInterpolationModeEnum.Off;
    }

    /// <summary>Something happened to a kart worth showing (item, hit, trick, viewer boost).</summary>
    public void Notify(Kart kart, float amount)
    {
        if (kart == null) return;
        _excitement[kart] = Mathf.Min(_excitement.GetValueOrDefault(kart) + amount, 10f);
    }

    public void Cut(Kart kart, bool allowTrackside = true)
    {
        if (kart == null) return;
        bool changed = kart != Focus;
        Focus = kart;
        _shotAge = 0;
        _chase.Target = kart;
        _chase.Snap();
        _tracksideShot = allowTrackside && _race.IsRacing && _rng.NextDouble() < 0.3 && PlaceTracksideCamera(kart);
        (_tracksideShot ? _trackside : (Camera3D)_chase).MakeCurrent();
        if (changed) FocusChanged?.Invoke(kart);
    }

    public override void _Process(double delta)
    {
        if (_race?.Karts == null || _race.Karts.Count == 0) return;
        if (Focus == null) Cut(_race.Karts[0], allowTrackside: false);

        float dt = (float)delta;
        foreach (var k in _excitement.Keys.ToList())
            _excitement[k] = Mathf.Max(0, _excitement[k] - dt * 1.2f);

        _shotAge += delta;
        if (_tracksideShot) UpdateTrackside();

        _think -= delta;
        if (_think > 0) return;
        _think = 0.5;

        var best = _race.Karts.OrderByDescending(Score).First();
        float current = Score(Focus);
        bool bored = _shotAge > MaxShot;
        bool better = _shotAge > MinShot && best != Focus && Score(best) > current * 1.35f + 0.5f;
        if (bored || better) Cut(bored && best == Focus ? Runner(best) : best);
    }

    /// <summary>When the best kart is already on screen for too long, show who is chasing it.</summary>
    private Kart Runner(Kart kart) =>
        _race.Karts.Where(k => k != kart && !k.Finished).OrderByDescending(Score).FirstOrDefault() ?? kart;

    private float Score(Kart k)
    {
        if (k == null || !IsInstanceValid(k)) return 0;
        float s = 1f + _excitement.GetValueOrDefault(k);
        if (k.Viewer != null) s += 2.5f;         // chat wants to see themselves
        if (k.Place == 1) s += 2f;
        if (k.Finished) s -= 4f;
        if (k.IsSpinning || k.IsAirborne) s += 1f;
        // A battle: another kart within a few metres.
        foreach (var o in _race.Karts)
            if (o != k && !o.Finished && o.GlobalPosition.DistanceTo(k.GlobalPosition) < 7f) { s += 1.5f; break; }
        // Small bonus for staying on the current kart, so cuts aren't jumpy.
        if (k == Focus) s += 0.5f;
        return s;
    }

    /// <summary>Puts a camera beside the track ahead of the kart, looking back at it.</summary>
    private bool PlaceTracksideCamera(Kart kart)
    {
        var track = _race.Track;
        float offset = track.GetClosestOffset(kart.GlobalPosition) + 35f + (float)_rng.NextDouble() * 20f;
        float side = _rng.NextDouble() < 0.5 ? -1 : 1;
        var frame = track.GetFrame(offset, side * (track.WallOffset + 3f + (float)_rng.NextDouble() * 4f), 2.5f + (float)_rng.NextDouble() * 4f);
        _trackside.GlobalPosition = frame.Origin;
        _tracksideOffset = offset;
        UpdateTrackside();
        return true;
    }

    private void UpdateTrackside()
    {
        if (Focus == null || !IsInstanceValid(Focus)) return;
        var target = Focus.GetGlobalTransformInterpolated().Origin + Vector3.Up * 0.8f;
        if (target.DistanceSquaredTo(_trackside.GlobalPosition) > 0.01f) _trackside.LookAt(target, Vector3.Up);
        float distance = _trackside.GlobalPosition.DistanceTo(target);
        _trackside.Fov = Mathf.Clamp(1400f / Mathf.Max(distance, 1f), 25f, 70f); // zoom in on far karts

        // Once the kart has gone past (or got too far), go back to the chase camera.
        var track = _race.Track;
        float passed = Mathf.PosMod(track.GetClosestOffset(Focus.GlobalPosition) - _tracksideOffset + track.Length / 2, track.Length) - track.Length / 2;
        if (passed > 18f || distance > 90f)
        {
            _tracksideShot = false;
            _chase.Snap();
            _chase.MakeCurrent();
        }
    }
}
