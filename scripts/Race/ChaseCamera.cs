using CXRacers.Core;
using Godot;

namespace CXRacers.Race;

/// <summary>Smooth third-person chase camera with speed-based FOV. Hold look_back to look behind.</summary>
public partial class ChaseCamera : Camera3D
{
    public Kart Target;
    public float Distance = 6.5f;
    public float Height = 2.6f;

    private Vector3 _heading = Vector3.Forward;
    private bool _snapped;

    public override void _Ready()
    {
        // We follow the interpolated kart transform in _Process ourselves.
        PhysicsInterpolationMode = PhysicsInterpolationModeEnum.Off;
        Fov = 72;
        Far = 1500;
    }

    public void Snap() => _snapped = false;

    private float _trauma;
    private float _shakeTime;

    /// <summary>Add camera shake (0..1). Shake falls off on its own.</summary>
    public void AddShake(float amount) => _trauma = Mathf.Min(1f, _trauma + amount);

    private float _fovKick;
    /// <summary>A quick widen of the view (mini-turbos) that settles back by itself.</summary>
    public void Punch(float degrees) => _fovKick = Mathf.Max(_fovKick, degrees);

    public override void _Process(double delta)
    {
        if (Target == null || !IsInstanceValid(Target)) return;
        float dt = (float)delta;
        var t = Target.GetGlobalTransformInterpolated();
        var fwd = -t.Basis.Z;
        fwd = new Vector3(fwd.X, 0, fwd.Z);
        if (fwd.LengthSquared() > 0.001f) fwd = fwd.Normalized();

        bool lookBack = Input.IsActionPressed(InputSetup.LookBack);
        var dir = lookBack ? -fwd : fwd;

        if (!_snapped)
        {
            _heading = dir;
            GlobalPosition = t.Origin - dir * Distance + Vector3.Up * Height;
            _snapped = true;
        }

        _heading = lookBack ? dir : _heading.Slerp(dir, 1f - Mathf.Exp(-5f * dt)).Normalized();
        var desired = t.Origin - _heading * Distance + Vector3.Up * Height;
        GlobalPosition = lookBack ? desired : GlobalPosition.Lerp(desired, 1f - Mathf.Exp(-12f * dt));
        LookAt(t.Origin + Vector3.Up * 1.1f + _heading * 4f, Vector3.Up);
        if (_trauma > 0)
        {
            // Smooth noise-ish shake: squared trauma so small bumps stay subtle.
            _shakeTime += dt * 30f;
            float s = _trauma * _trauma;
            RotateObjectLocal(Vector3.Right, Mathf.Sin(_shakeTime * 1.3f) * 0.04f * s);
            RotateObjectLocal(Vector3.Up, Mathf.Sin(_shakeTime * 1.7f + 1f) * 0.04f * s);
            RotateObjectLocal(Vector3.Back, Mathf.Sin(_shakeTime * 2.1f + 2f) * 0.05f * s);
            _trauma = Mathf.Max(0, _trauma - dt * 1.6f);
        }

        float speedRatio = Mathf.Clamp(Mathf.Abs(Target.Speed) / Target.MaxSpeed, 0, 1.5f);
        float targetFov = 70 + speedRatio * 10 + (Target.IsBoosting ? 8 : 0);
        Fov = Mathf.Lerp(Fov, targetFov, 1f - Mathf.Exp(-4f * dt)) + _fovKick * 0.25f;
        _fovKick = Mathf.Max(0, _fovKick - dt * 20f);
    }
}
