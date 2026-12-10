using System;
using CXRacers.Core;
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

    public AiController(TrackBuilder track, Random rng)
    {
        _track = track;
        _rng = rng;
        _lane = _laneTarget = (float)(_rng.NextDouble() * 2 - 1) * 0.4f;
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

        return new KartInput { Throttle = throttle, Steer = Mathf.Clamp(steerAngle * 2.4f, -1f, 1f) };
    }

    /// <summary>Signed horizontal angle from the kart's heading to a point; positive = to the right.</summary>
    private static float AngleTo(Kart kart, Vector3 point)
    {
        var local = kart.GlobalBasis.Inverse() * (point - kart.GlobalPosition);
        return Mathf.Atan2(local.X, -local.Z);
    }
}
