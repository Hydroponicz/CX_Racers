using System;
using CXRacers.Core;
using CXRacers.Streaming;
using Godot;

namespace CXRacers.Race;

/// <summary>
/// Arcade kart physics on a CharacterBody3D: speed is a single scalar along the kart's
/// heading, steering yaws the body, and the model is tilted to the ground for looks.
/// Hold drift while turning to charge a mini-turbo (blue → orange → purple), release to boost.
/// </summary>
public partial class Kart : CharacterBody3D
{
    public const uint KartLayer = 2;

    // ---- tuning ----
    public float MaxSpeed = 30f;           // m/s (~108 km/h)
    public float Acceleration = 15f;
    public float BrakeDeceleration = 35f;
    public float MaxReverse = 9f;
    public float Drag = 5f;
    public float TurnRate = 2.3f;          // rad/s at full lock
    public float Gravity = 30f;
    public float BoostMultiplier = 1.4f;

    // ---- identity ----
    public string RacerName = "Racer";
    public Color BodyColor = Colors.Red;
    public bool IsPlayer;
    public ViewerRacer Viewer;             // set if a chat viewer is driving this kart
    public IKartController Controller;
    public bool ControlsEnabled;

    // ---- modifiers (AI skill, rubber-banding, chat chaos) ----
    public float SpeedMultiplier = 1f;
    public float GravityScale = 1f;

    // ---- race state (owned by RaceManager) ----
    public int Lap;
    public float LastOffset;
    public float Progress;
    public bool Finished;
    public double FinishTime;
    public int Place;
    public double StuckTime;
    /// <summary>Race time at which this kart's viewer can boost again (see RaceManager.OnChat).</summary>
    public double ViewerBoostReadyAt;
    public bool UsedViewerBoost;

    public event Action<Kart> RespawnRequested;

    public float Speed => _speed;
    public float TopSpeed => MaxSpeed * SpeedMultiplier;
    public bool IsBoosting => _boostTimer > 0;
    public bool IsDrifting => _drifting;
    public bool IsSpinning => _spinTimer > 0;
    public int DriftTier => !_drifting ? 0 : _driftCharge > 2.6f ? 3 : _driftCharge > 1.5f ? 2 : _driftCharge > 0.7f ? 1 : 0;

    private float _speed;
    private float _verticalSpeed;
    private bool _wasGrounded;
    private float _pendingHop;
    private Vector3 _bump;
    private float _boostTimer;
    private float _spinTimer;
    private float _spinAngle;
    private bool _drifting;
    private float _driftDir;
    private float _driftCharge;
    private float _steerVisual;
    private KartModel _model;
    private Label3D _nameTag;

    public static Kart Create(string name, Color color, bool isPlayer)
    {
        var kart = new Kart { RacerName = name, BodyColor = color, IsPlayer = isPlayer, Name = isPlayer ? "PlayerKart" : "Kart_" + name };
        kart.CollisionLayer = KartLayer;
        kart.CollisionMask = 1 | KartLayer;
        kart.FloorMaxAngle = Mathf.DegToRad(50);
        kart.FloorSnapLength = 0.6f;
        kart.FloorConstantSpeed = true;

        kart.AddChild(new CollisionShape3D
        {
            Shape = new CapsuleShape3D { Radius = 0.5f, Height = 2.1f },
            Position = new Vector3(0, 0.55f, 0),
            RotationDegrees = new Vector3(90, 0, 0),
        });

        kart._model = KartModel.Create(color);
        kart.AddChild(kart._model);

        kart._nameTag = new Label3D
        {
            Text = name,
            Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
            NoDepthTest = true,
            FixedSize = true,
            PixelSize = 0.0012f,
            FontSize = 28,
            OutlineSize = 8,
            Modulate = color.Lightened(0.35f),
            Position = new Vector3(0, 2.0f, 0),
            Visible = !isPlayer,
        };
        kart.AddChild(kart._nameTag);
        return kart;
    }

    public void SetViewer(ViewerRacer viewer)
    {
        Viewer = viewer;
        if (viewer == null) return;
        RacerName = viewer.Name; // standings, results and the chat bot all use RacerName
        if (_nameTag == null) return;
        _nameTag.Text = viewer.Name;
        _nameTag.Modulate = StreamHub.PlatformColor(viewer.Platform).Lightened(0.2f);
    }

    public override void _PhysicsProcess(double delta)
    {
        float dt = (float)delta;
        var input = ControlsEnabled && Controller != null && !IsSpinning ? Controller.GetInput(this, delta) : default;
        if (input.Respawn) RespawnRequested?.Invoke(this);

        _boostTimer = Mathf.Max(0, _boostTimer - dt);
        bool grounded = IsOnFloor();
        var floorNormal = grounded ? GetFloorNormal() : Vector3.Up;
        if (_pendingHop > 0 && grounded)
        {
            // Leave the ground: an upward velocity also stops floor snapping pulling us back.
            _verticalSpeed = _pendingHop;
            grounded = _wasGrounded = false;
            floorNormal = Vector3.Up;
        }
        _pendingHop = 0;

        UpdateSpeed(input, grounded, dt);
        UpdateDrift(input, grounded, dt);

        // Steering.
        float steer = input.Steer;
        if (_drifting) steer = _driftDir * Mathf.Lerp(0.35f, 1.25f, (input.Steer * _driftDir + 1f) / 2f);
        float grip = Mathf.Clamp(Mathf.Abs(_speed) / 8f, 0f, 1f) * (grounded ? 1f : 0.35f);
        float direction = _speed < -0.1f ? -1f : 1f;
        if (IsSpinning)
        {
            _spinTimer -= dt;
            _spinAngle += dt * 14f;
            _speed = Mathf.MoveToward(_speed, 0, 25f * dt);
        }
        else
        {
            _spinAngle = 0;
            RotateY(-steer * TurnRate * grip * direction * dt);
        }

        // Movement along the ground.
        var forward = -GlobalBasis.Z;
        forward = new Vector3(forward.X, 0, forward.Z).Normalized();
        Vector3 velocity;
        if (grounded)
        {
            velocity = forward.Slide(floorNormal).Normalized() * _speed - floorNormal * 1.5f;
            _verticalSpeed = 0;
        }
        else
        {
            if (_wasGrounded) _verticalSpeed = Mathf.Max(Velocity.Y, 0);
            _verticalSpeed -= Gravity * GravityScale * dt;
            velocity = forward * _speed + Vector3.Up * _verticalSpeed;
        }
        _wasGrounded = grounded;

        _bump = _bump.Lerp(Vector3.Zero, 1f - Mathf.Exp(-6f * dt));
        Velocity = velocity + _bump;
        MoveAndSlide();
        HandleCollisions(forward);

        AnimateModel(floorNormal, input.Steer, dt);
    }

    private void UpdateSpeed(KartInput input, bool grounded, float dt)
    {
        float top = TopSpeed * (IsBoosting ? BoostMultiplier : 1f) * (_drifting ? 0.96f : 1f);
        if (IsBoosting)
        {
            _speed = Mathf.MoveToward(_speed, top, Acceleration * 3f * dt);
            return;
        }
        if (!grounded) return; // keep momentum in the air

        if (input.Throttle > 0.05f)
        {
            float rate = _speed < top ? Acceleration * input.Throttle : Drag * 2f;
            // Accelerate harder from low speed so getting going feels punchy.
            if (_speed < top * 0.5f) rate *= 1.4f;
            _speed = Mathf.MoveToward(_speed, top, rate * dt);
        }
        else if (input.Throttle < -0.05f)
        {
            _speed = _speed > 0.5f
                ? Mathf.MoveToward(_speed, 0, BrakeDeceleration * -input.Throttle * dt)
                : Mathf.MoveToward(_speed, -MaxReverse, Acceleration * 0.6f * -input.Throttle * dt);
        }
        else
        {
            _speed = Mathf.MoveToward(_speed, 0, Drag * dt);
        }
    }

    private void UpdateDrift(KartInput input, bool grounded, float dt)
    {
        if (!_drifting)
        {
            if (input.Drift && grounded && Mathf.Abs(input.Steer) > 0.3f && _speed > 10f)
            {
                _drifting = true;
                _driftDir = Mathf.Sign(input.Steer);
                _driftCharge = 0;
            }
            return;
        }

        if (!input.Drift || _speed < 6f || IsSpinning)
        {
            int tier = DriftTier;
            _drifting = false;
            if (tier > 0) Boost(tier switch { 1 => 0.5f, 2 => 0.9f, _ => 1.4f });
            return;
        }
        // Steering into the drift charges faster.
        _driftCharge += dt * (0.7f + 0.6f * Mathf.Max(0, input.Steer * _driftDir));
    }

    private void HandleCollisions(Vector3 forward)
    {
        for (int i = 0; i < GetSlideCollisionCount(); i++)
        {
            var col = GetSlideCollision(i);
            var normal = col.GetNormal();
            if (col.GetCollider() is Kart other)
            {
                var push = new Vector3(normal.X, 0, normal.Z).Normalized() * 5f;
                _bump += push;
                other._bump -= push;
                continue;
            }
            if (Mathf.Abs(normal.Y) < 0.5f)
            {
                // Hitting a wall: keep only the speed that still goes forward, with a little scrub.
                var horizontal = new Vector3(Velocity.X, 0, Velocity.Z);
                float along = horizontal.Dot(forward);
                if (_speed > 0) _speed = Mathf.Clamp(along * 0.97f, 0, _speed);
                else _speed = Mathf.Clamp(along, _speed, 0);
                if (_drifting && Mathf.Abs(normal.Dot(forward)) > 0.6f) _drifting = false;
            }
        }
    }

    private void AnimateModel(Vector3 floorNormal, float steer, float dt)
    {
        _steerVisual = Mathf.Lerp(_steerVisual, steer, 1f - Mathf.Exp(-10f * dt));
        var localUp = (GlobalBasis.Inverse() * floorNormal).Normalized();
        float driftYaw = _drifting ? -_driftDir * 0.4f : 0f;
        float lean = -_steerVisual * Mathf.Clamp(_speed / MaxSpeed, 0, 1) * 0.08f;

        var target = new Basis(new Quaternion(Vector3.Up, localUp))
                     * new Basis(Vector3.Up, driftYaw + _spinAngle)
                     * new Basis(Vector3.Back, lean);
        var current = _model.Basis.GetRotationQuaternion();
        _model.Basis = new Basis(current.Slerp(target.GetRotationQuaternion(), 1f - Mathf.Exp(-12f * dt)));
        _model.Animate(_speed, _steerVisual, DriftTier, _drifting, IsBoosting, dt);
    }

    // ---- actions used by pads, hazards and chat ----

    public void Boost(float seconds) => _boostTimer = Mathf.Max(_boostTimer, seconds);

    public void Hop(float upwardSpeed) => _pendingHop = upwardSpeed;

    public void Spin(float seconds = 1.1f)
    {
        if (IsSpinning || IsBoosting) return;
        _spinTimer = seconds;
        _drifting = false;
    }

    public void Respawn(Transform3D at)
    {
        GlobalTransform = at;
        Velocity = Vector3.Zero;
        _speed = 0;
        _verticalSpeed = 0;
        _bump = Vector3.Zero;
        _drifting = false;
        _spinTimer = 0;
        StuckTime = 0;
        ResetPhysicsInterpolation();
    }

    public void SetNameTagVisible(bool visible)
    {
        if (_nameTag != null) _nameTag.Visible = visible;
    }
}
