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

        float speedRatio = Mathf.Clamp(Mathf.Abs(Target.Speed) / Target.MaxSpeed, 0, 1.5f);
        float targetFov = 70 + speedRatio * 10 + (Target.IsBoosting ? 8 : 0);
        Fov = Mathf.Lerp(Fov, targetFov, 1f - Mathf.Exp(-4f * dt));
    }
}
