using System;
using CXRacers.Core;
using CXRacers.Race.Items;
using CXRacers.Tracks;
using Godot;

namespace CXRacers.Race;

/// <summary>Keyboard / gamepad driving.</summary>
public sealed class PlayerController : IKartController
{
    public KartInput GetInput(Kart kart, double delta) => new()
    {
        Throttle = Input.GetActionStrength(InputSetup.Accelerate) - Input.GetActionStrength(InputSetup.Brake),
        Steer = Input.GetAxis(InputSetup.SteerLeft, InputSetup.SteerRight),
        Drift = Input.IsActionPressed(InputSetup.Drift),
        Respawn = Input.IsActionJustPressed(InputSetup.Respawn),
        UseItem = Input.IsActionPressed(InputSetup.UseItem),
    };
}

/// <summary>
/// Follows the racing line with a speed-dependent look-ahead, wanders between lanes so the
/// pack spreads out, and lifts off before sharp corners.
/// </summary>
public sealed class AiController : IKartController
{
    private readonly TrackBuilder _track;
    private readonly Random _rng;
    private float _lane, _laneTarget;
    private double _laneTimer;
    private double _itemHold = -1;
    private bool _usePulse;
    private bool _drifting;
    private double _driftGrace;
    private readonly float _driftSkill; // how keen this driver is to drift corners

    public AiController(TrackBuilder track, Random rng)
    {
        _track = track;
        _rng = rng;
        _lane = _laneTarget = (float)(_rng.NextDouble() * 2 - 1) * 0.4f;
        _driftSkill = 0.45f + (float)_rng.NextDouble() * 0.5f;
    }

    public KartInput GetInput(Kart kart, double delta)
    {
        float offset = _track.GetClosestOffset(kart.GlobalPosition);
        float speed = Mathf.Abs(kart.Speed);

        _laneTimer -= delta;
        if (_laneTimer <= 0)
        {
            _laneTarget = (float)(_rng.NextDouble() * 2 - 1) * 0.55f;
            _laneTimer = 2 + _rng.NextDouble() * 4;
        }
        _lane = Mathf.MoveToward(_lane, _laneTarget, (float)delta * 0.25f);

        var near = _track.GetFrame(offset + 7f + speed * 0.45f, _lane * _track.HalfWidth).Origin;
        float steerAngle = AngleTo(kart, near);

        var far = _track.GetFrame(offset + 20f + speed * 0.9f).Origin;
        float cornerAngle = Mathf.Abs(AngleTo(kart, far));

        float throttle = 1f;
        if (cornerAngle > 0.5f && speed > kart.TopSpeed * 0.78f) throttle = 0f;
        if (cornerAngle > 0.95f && speed > kart.TopSpeed * 0.55f) throttle = -0.6f;

        float steer = Mathf.Clamp(steerAngle * 2.4f, -1f, 1f);

        // Drift the bigger corners: start into a bend at speed, let go when it straightens out
        // or the line needs steering the other way (that fires the mini-turbo, like a person would).
        if (!_drifting)
        {
            if (!kart.IsAirborne && cornerAngle > 0.38f && speed > 17f && Mathf.Abs(steer) > 0.45f
                && _rng.NextDouble() < _driftSkill * delta * 4)
                _drifting = true;
        }
        else if (cornerAngle < 0.15f || kart.IsSpinning || speed < 9f
                 || (kart.IsDrifting && steer * kart.DriftDirection < -0.5f)
                 || (!kart.IsDrifting && kart.DriftTier == 0 && !kart.IsAirborne && _driftGrace <= 0))
        {
            _drifting = false;
        }
        _driftGrace = _drifting ? _driftGrace - delta : 0.4;
        if (_drifting) throttle = Mathf.Max(throttle, 0.6f); // keep the power on through the slide

        // Wait at a level crossing when the lights are flashing (stop short of the gates).
        foreach (var hazard in _track.Hazards)
        {
            if (!hazard.AiShouldStop) continue;
            float toStop = Mathf.PosMod(hazard.Offset - hazard.AiStopShort - offset, _track.Length);
            if (toStop > 90f) continue; // behind us, or far away
            float stopping = 3f + speed * speed / 60f; // brakes manage ~35 m/s², leave some slack
            if (toStop < stopping) { throttle = speed > 1f ? -1f : 0f; _drifting = false; }
            else if (toStop < stopping + 25f) throttle = Mathf.Min(throttle, 0.35f); // roll up to the gates
        }

        return new KartInput
        {
            Throttle = throttle,
            Steer = steer,
            UseItem = DecideItem(kart, delta, cornerAngle),
            // Trick off ramps now and then, so the pack looks alive.
            Drift = _drifting || (kart.IsAirborne && kart.AirTime > 0.15f && _rng.NextDouble() < 0.05),
        };
    }

    /// <summary>
    /// Holds an item for a moment like a person would, then uses it when it makes sense:
    /// nitro on straights, shields straight away, everything else after a short think.
    /// Returns a one-frame press so the kart sees a fresh button press.
    /// </summary>
    private bool DecideItem(Kart kart, double delta, float cornerAngle)
    {
        if (_usePulse) { _usePulse = false; return false; }
        if (kart.HeldItem == ItemKind.None || kart.RouletteSpinning) { _itemHold = -1; return false; }
        if (_itemHold < 0)
            _itemHold = kart.HeldItem == ItemKind.ModShield ? 0.3 : 0.8 + _rng.NextDouble() * 3.5;
        _itemHold -= delta;
        if (_itemHold > 0) return false;
        bool nitro = kart.HeldItem is ItemKind.Nitro or ItemKind.TripleNitro or ItemKind.DonationTrain;
        if (nitro && cornerAngle > 0.45f) return false; // wait for a straight
        _usePulse = true;
        _itemHold = kart.HeldItem == ItemKind.TripleNitro ? 0.6 + _rng.NextDouble() : -1;
        return true;
    }

    /// <summary>Signed horizontal angle from the kart's heading to a point; positive = to the right.</summary>
    private static float AngleTo(Kart kart, Vector3 point)
    {
        var local = kart.GlobalBasis.Inverse() * (point - kart.GlobalPosition);
        return Mathf.Atan2(local.X, -local.Z);
    }
}
