using System;
using CXRacers.Audio;
using CXRacers.Core;
using CXRacers.Race.Items;
using CXRacers.Streaming;
using Godot;

namespace CXRacers.Race;

/// <summary>
/// Arcade kart physics on a CharacterBody3D: speed is a single scalar along the kart's
/// heading, steering yaws the body, and the model is tilted to the ground for looks.
/// Hold drift while turning to charge a mini-turbo (blue → orange → purple), release to boost.
/// Tapping drift hops; ramps launch the kart, and pressing drift in the air does a trick
/// that pays out a boost on landing.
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
    public float HopSpeed = 4.5f;

    // ---- identity ----
    public string RacerName = "Racer";
    public Color BodyColor = Colors.Red;
    public bool IsPlayer;
    public ViewerRacer Viewer;             // set if a chat viewer is driving this kart
    public IKartController Controller;
    /// <summary>The roster racer driving (null for generic karts).</summary>
    public Roster.RacerDefinition Racer { get; private set; }
    /// <summary>Item that turns up more often for this kart's racer.</summary>
    public ItemKind Signature { get; private set; }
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

    // ---- items ----
    public ItemKind HeldItem { get; private set; }
    public int ItemUses { get; private set; }
    /// <summary>While the roulette spins, the item it is showing right now (for the HUD).</summary>
    public ItemKind RouletteShowing { get; private set; }
    public bool RouletteSpinning => _rouletteTimer > 0;

    public event Action<Kart> RespawnRequested;
    /// <summary>Raised when the driver presses "use item" with an item ready. RaceManager carries it out.</summary>
    public event Action<Kart, ItemKind> ItemUsed;
    /// <summary>Raised on landing, with how hard (vertical speed, m/s). Used for camera shake.</summary>
    public event Action<Kart, float> Landed;
    /// <summary>Raised when the kart lands a trick.</summary>
    public event Action<Kart> TrickLanded;
    /// <summary>A drift reached a new spark colour (1 blue, 2 orange, 3 purple).</summary>
    public event Action<Kart, int> DriftTierReached;
    /// <summary>A drift was released with sparks: the mini-turbo fired (tier 1-3).</summary>
    public event Action<Kart, int> MiniTurbo;

    public float Speed => _speed;
    public float TopSpeed => MaxSpeed * SpeedMultiplier * (_lagTimer > 0 ? _lagFactor : 1f);
    public bool IsBoosting => _boostTimer > 0;
    public bool IsDrifting => _drifting;
    /// <summary>+1 drifting right, -1 left (only meaningful while drifting).</summary>
    public float DriftDirection => _driftDir;
    public bool IsSpinning => _spinTimer > 0;
    public int DriftTier => !_drifting ? 0 : _driftCharge > 2.6f ? 3 : _driftCharge > 1.5f ? 2 : _driftCharge > 0.7f ? 1 : 0;
    public bool IsShielded => _shieldTimer > 0;
    public bool IsInvincible => _starTimer > 0;
    public bool IsLagged => _lagTimer > 0;
    public bool IsAirborne => !_wasGrounded;
    public float AirTime => _airTime;

    private float _speed;
    private float _verticalSpeed;
    private bool _wasGrounded;
    private float _pendingHop;
    private Vector3 _bump;
    private float _boostTimer;
    private int _lastDriftTier;
    private float _driftAngle; // visual slide angle, eased
    private float _spinTimer;
    private float _spinAngle;
    private bool _drifting;
    private float _driftDir;
    private float _driftCharge;
    private float _steerVisual;
    private KartModel _model;
    private Label3D _nameTag;

    private bool _prevDrift, _prevUseItem;
    private float _airTime;
    private bool _launched;          // left the ground off a ramp or jump pad: tricks allowed
    private bool _trickDone;
    private float _trickTimer;
    private float _trickAngle;
    private float _trickAxisSign = 1;
    private Vector3 _squash = Vector3.One;
    private Vector3 _squashVelocity;
    private Quaternion _modelRotation = Quaternion.Identity;

    private float _rouletteTimer, _rouletteTick;
    private ItemKind _rouletteResult;
    private float _shieldTimer, _starTimer, _lagTimer;
    private float _lagFactor = 0.55f;
    private MeshInstance3D _bubble;
    private StandardMaterial3D _bubbleMaterial;
    private AudioStreamPlayer3D _engine, _squeal;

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

        kart._bubbleMaterial = new StandardMaterial3D
        {
            AlbedoColor = new Color(0.3f, 0.65f, 1f, 0.22f),
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            EmissionEnabled = true,
            Emission = new Color("4dabf7"),
            EmissionEnergyMultiplier = 0.8f,
            RimEnabled = true,
            Rim = 1f,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
        };
        kart._bubble = new MeshInstance3D
        {
            Mesh = new SphereMesh { Radius = 1.55f, Height = 2.6f, Material = kart._bubbleMaterial },
            Position = new Vector3(0, 0.7f, 0),
            Visible = false,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        kart.AddChild(kart._bubble);

        // The player's engine is up front in the mix; the pack is a background buzz.
        kart._engine = Sfx.Loop(kart, "engine", isPlayer ? -8f : -16f, isPlayer ? 80f : 45f);
        kart._squeal = Sfx.Loop(kart, "drift", -60f, 50f);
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

    /// <summary>
    /// Makes this kart a roster racer: their colour, stats, signature item and model.
    /// <paramref name="keepName"/> keeps a viewer's name on the tag.
    /// </summary>
    public void ApplyRacer(Roster.RacerDefinition racer, bool keepName = false)
    {
        if (racer == null) return;
        Racer = racer;
        if (!keepName) RacerName = racer.Name;
        if (racer.Color.Length == 6) BodyColor = new Color(racer.Color);
        MaxSpeed *= racer.SpeedFactor;
        Acceleration *= racer.AccelerationFactor;
        TurnRate *= racer.HandlingFactor;
        Signature = System.Enum.TryParse<ItemKind>(racer.SignatureItem, true, out var sig) ? sig : ItemKind.None;

        _model.QueueFree();
        RemoveChild(_model);
        _model = KartModel.Create(BodyColor, racer.Id, racer.ModelYaw);
        AddChild(_model);
        if (_nameTag != null && !keepName)
        {
            _nameTag.Text = racer.Name;
            _nameTag.Modulate = BodyColor.Lightened(0.35f);
        }
    }

    /// <summary>Applies a viewer's unlocks: kart colour, level badge, gold name tag.</summary>
    public void ApplyProfile(Progression.ViewerProfile profile)
    {
        if (profile == null) return;
        int level = profile.Level;
        if (Progression.Levels.Has(level, Progression.Perk.KartColor) && profile.KartColor.Length == 6)
        {
            BodyColor = new Color(profile.KartColor);
            _model.SetPaint(BodyColor);
        }
        if (_nameTag == null) return;
        if (Progression.Levels.Has(level, Progression.Perk.LevelBadge)) _nameTag.Text = $"Lv{level} {RacerName}";
        if (Progression.Levels.Has(level, Progression.Perk.GoldTag))
        {
            _nameTag.Modulate = new Color("ffd43b");
            _nameTag.OutlineModulate = new Color("7a4a00");
        }
    }

    /// <summary>Puts an item straight in the slot (level perks), no roulette.</summary>
    public void GiveItem(ItemKind item)
    {
        HeldItem = item;
        ItemUses = ItemCatalog.Get(item)?.Uses ?? 1;
        RouletteShowing = item;
        _rouletteTimer = 0;
    }

    public override void _PhysicsProcess(double delta)
    {
        float dt = (float)delta;
        var input = ControlsEnabled && Controller != null && !IsSpinning ? Controller.GetInput(this, delta) : default;
        if (input.Respawn) RespawnRequested?.Invoke(this);

        _boostTimer = Mathf.Max(0, _boostTimer - dt);
        _shieldTimer = Mathf.Max(0, _shieldTimer - dt);
        _starTimer = Mathf.Max(0, _starTimer - dt);
        _lagTimer = Mathf.Max(0, _lagTimer - dt);
        UpdateRoulette(dt);

        bool grounded = IsOnFloor();
        var floorNormal = grounded ? GetFloorNormal() : Vector3.Up;
        bool driftPressed = input.Drift && !_prevDrift;
        _prevDrift = input.Drift;
        bool usePressed = input.UseItem && !_prevUseItem;
        _prevUseItem = input.UseItem;
        if (usePressed) TryUseItem();

        // Tap drift on the ground for a little hop (drifts start when you land still holding it);
        // tap it in the air after a ramp for a trick.
        if (driftPressed && grounded && !_drifting && !IsSpinning && _pendingHop <= 0) _pendingHop = HopSpeed;
        else if (driftPressed && !grounded && _launched && !_trickDone && !IsSpinning) StartTrick();

        if (_pendingHop > 0 && (grounded || _pendingLaunch))
        {
            // Leave the ground: an upward velocity also stops floor snapping pulling us back.
            _verticalSpeed = _pendingHop;
            if (grounded && _pendingHop < 6f) Sfx.PlayAt(this, "jump", GlobalPosition, IsPlayer ? -10f : -20f, 1.2f);
            grounded = _wasGrounded = false;
            floorNormal = Vector3.Up;
            _airTime = 0;
            _launched = _pendingTrickable;
            _trickDone = false;
        }
        _pendingHop = 0;
        _pendingLaunch = _pendingTrickable = false;

        UpdateSpeed(input, grounded, dt);
        UpdateDrift(input, grounded, dt);

        // Steering.
        float steer = input.Steer;
        // In a drift the turn is locked one way: steering in tightens it, steering out widens it.
        if (_drifting) steer = _driftDir * Mathf.Lerp(0.3f, 1.35f, DriftInward(input.Steer));
        float grip = Mathf.Clamp(Mathf.Abs(_speed) / 8f, 0f, 1f) * (grounded ? 1f : 0.6f);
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
            if (_drifting)
            {
                // The back steps out: a little sideways slide away from the turn, less when steering in hard.
                var right = new Vector3(GlobalBasis.X.X, 0, GlobalBasis.X.Z).Normalized();
                velocity += right * -_driftDir * _speed * Mathf.Lerp(0.16f, 0.06f, DriftInward(input.Steer));
            }
            _verticalSpeed = 0;
        }
        else
        {
            if (_wasGrounded) { _verticalSpeed = Mathf.Max(Velocity.Y, 0); _airTime = 0; }
            _verticalSpeed -= Gravity * GravityScale * AirGravityFactor() * dt;
            velocity = forward * _speed + Vector3.Up * _verticalSpeed;
            _airTime += dt;
        }
        if (grounded && !_wasGrounded) OnLanded();
        _wasGrounded = grounded;

        _bump = _bump.Lerp(Vector3.Zero, 1f - Mathf.Exp(-6f * dt));
        Velocity = velocity + _bump;
        float fallSpeed = -Velocity.Y;
        MoveAndSlide();
        _lastFallSpeed = fallSpeed;
        HandleCollisions(forward);

        AnimateModel(floorNormal, input.Steer, dt);
        UpdateAudio(grounded);
    }

    private float _lastFallSpeed;
    private bool _pendingLaunch, _pendingTrickable;

    /// <summary>Floaty at the top of a jump, snappy on the way down: jumps read better on stream.</summary>
    private float AirGravityFactor()
    {
        if (!_launched) return 1.15f;
        if (Mathf.Abs(_verticalSpeed) < 3.5f) return 0.55f; // hang time at the apex
        return _verticalSpeed > 0 ? 0.9f : 1.25f;
    }

    private void OnLanded()
    {
        float impact = _lastFallSpeed;
        // Squash on impact, then spring back (see AnimateModel).
        float squash = Mathf.Clamp(impact / 30f, 0.05f, 0.35f);
        _squash = new Vector3(1 + squash * 0.6f, 1 - squash, 1 + squash * 0.6f);
        if (impact > 6f) Sfx.PlayAt(this, "land", GlobalPosition, IsPlayer ? -4f : -14f, Mathf.Clamp(1.3f - impact / 40f, 0.8f, 1.3f));

        if (_trickDone)
        {
            if (_trickTimer > 0)
            {
                // Landed mid-trick: wobble instead of a boost.
                _trickTimer = 0;
                _speed *= 0.8f;
            }
            else
            {
                Boost(1.1f);
                TrickLanded?.Invoke(this);
                Sfx.PlayAt(this, "trick", GlobalPosition, IsPlayer ? -4f : -16f);
            }
        }
        _launched = false;
        _trickDone = false;
        _trickAngle = 0;
        Landed?.Invoke(this, impact);
    }

    private void StartTrick()
    {
        _trickDone = true;
        _trickTimer = 0.42f;
        _trickAxisSign = GD.Randf() < 0.5f ? -1 : 1;
        Sfx.PlayAt(this, "jump", GlobalPosition, IsPlayer ? -8f : -18f, 1.6f);
    }

    private void UpdateAudio(bool grounded)
    {
        if (_engine != null)
        {
            float ratio = Mathf.Clamp(Mathf.Abs(_speed) / MaxSpeed, 0, 1.6f);
            // Rev up in the air (wheels spin free) and while boosting.
            float rev = ratio + (grounded ? 0 : 0.15f) + (IsBoosting ? 0.2f : 0);
            _engine.PitchScale = Mathf.Lerp(_engine.PitchScale, 0.75f + rev * 1.35f, 0.15f);
        }
        if (_squeal != null)
        {
            float target = _drifting && grounded ? (IsPlayer ? -14f : -22f) : -60f;
            _squeal.VolumeDb = Mathf.Lerp(_squeal.VolumeDb, target, 0.2f);
            _squeal.PitchScale = 0.9f + DriftTier * 0.08f;
        }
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

    /// <summary>0 = steering out of the drift, 0.5 = straight, 1 = steering hard into it.</summary>
    private float DriftInward(float steer) => (steer * _driftDir + 1f) / 2f;

    private void UpdateDrift(KartInput input, bool grounded, float dt)
    {
        if (!_drifting)
        {
            _lastDriftTier = 0;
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
            _lastDriftTier = 0;
            if (tier > 0) FireMiniTurbo(tier);
            return;
        }
        if (!grounded) return; // sparks only charge with tyres on the road
        // Steering into the drift charges faster; steering out still charges, slowly.
        _driftCharge += dt * (0.55f + 0.9f * DriftInward(input.Steer));

        int now = DriftTier;
        if (now > _lastDriftTier)
        {
            _lastDriftTier = now;
            _model.SparkBurst(now);
            Sfx.PlayAt(this, "drift_spark", GlobalPosition, IsPlayer ? -6f : -18f, 0.9f + now * 0.18f);
            Rumble(0.25f + now * 0.15f, 0.1f * now, 0.12f);
            DriftTierReached?.Invoke(this, now);
        }
    }

    /// <summary>Releasing a charged drift: a speed kick on top of a boost, longer for hotter sparks.</summary>
    private void FireMiniTurbo(int tier)
    {
        Boost(tier switch { 1 => 0.6f, 2 => 1.0f, _ => 1.6f });
        _speed = Mathf.Max(_speed, TopSpeed * (1.06f + 0.06f * tier));
        _model.SparkBurst(tier);
        Sfx.PlayAt(this, "mini_turbo", GlobalPosition, IsPlayer ? -4f : -16f, 0.9f + tier * 0.1f);
        Rumble(0.3f + tier * 0.15f, 0.25f + tier * 0.2f, 0.15f + tier * 0.08f);
        MiniTurbo?.Invoke(this, tier);
    }

    /// <summary>Controller rumble for the player's kart (does nothing without a pad).</summary>
    public void Rumble(float weak, float strong, float seconds)
    {
        if (!IsPlayer || Controller is not PlayerController) return;
        foreach (int pad in Input.GetConnectedJoypads())
            Input.StartJoyVibration(pad, Mathf.Clamp(weak, 0, 1), Mathf.Clamp(strong, 0, 1), seconds);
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
                if (IsInvincible && !other.IsInvincible)
                {
                    other._bump -= push * 2.5f;
                    other.Hit(this);
                    continue;
                }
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
        // Swing the body out: wider when steering into the drift, like the back end is really sliding.
        float targetAngle = _drifting ? -_driftDir * Mathf.Lerp(0.28f, 0.62f, DriftInward(steer)) : 0f;
        _driftAngle = Mathf.Lerp(_driftAngle, targetAngle, 1f - Mathf.Exp(-(_drifting ? 9f : 6f) * dt));
        float driftYaw = _driftAngle;
        float lean = -_steerVisual * Mathf.Clamp(_speed / MaxSpeed, 0, 1) * 0.08f;
        // Nose up on the way up, nose down on the way down.
        float pitch = _wasGrounded ? 0f : Mathf.Clamp(_verticalSpeed * 0.025f, -0.3f, 0.25f);

        var target = new Basis(new Quaternion(Vector3.Up, localUp))
                     * new Basis(Vector3.Up, driftYaw + _spinAngle)
                     * new Basis(Vector3.Back, lean)
                     * new Basis(Vector3.Right, pitch);
        _modelRotation = _modelRotation.Slerp(target.GetRotationQuaternion(), 1f - Mathf.Exp(-12f * dt)).Normalized();

        // Tricks: a full barrel roll, added after smoothing so it isn't cut short.
        if (_trickTimer > 0)
        {
            _trickTimer = Mathf.Max(0, _trickTimer - dt);
            _trickAngle = Mathf.Tau * (1f - _trickTimer / 0.42f) * _trickAxisSign;
        }
        else _trickAngle = 0;

        // Squash and stretch: a damped spring back to normal after a landing; a little stretch in the air.
        var restScale = _wasGrounded ? Vector3.One : new Vector3(0.95f, 1.08f, 0.95f);
        _squashVelocity += (restScale - _squash) * 220f * dt;
        _squashVelocity *= Mathf.Exp(-14f * dt);
        _squash += _squashVelocity * dt;

        // Lag spike: the kart stutters like a dropped frame.
        var jitter = IsLagged && _lagFactor < 0.6f && GD.Randf() < 0.3f
            ? new Vector3(GD.Randf() - 0.5f, 0, GD.Randf() - 0.5f) * 0.35f
            : Vector3.Zero;

        _model.Basis = new Basis(_modelRotation) * new Basis(Vector3.Back, _trickAngle) * Basis.FromScale(_squash);
        _model.Position = jitter;
        _model.Animate(_speed, _steerVisual, DriftTier, _drifting, IsBoosting, dt);

        _bubble.Visible = IsShielded || IsInvincible;
        if (_bubble.Visible)
        {
            var c = IsInvincible ? Color.FromHsv(Time.GetTicksMsec() / 600f % 1f, 0.6f, 1f) : new Color("4dabf7");
            _bubbleMaterial.Emission = c;
            _bubbleMaterial.AlbedoColor = new Color(c, 0.2f);
            bool ending = (IsInvincible ? _starTimer : _shieldTimer) < 1.5f;
            if (ending) _bubble.Visible = (Time.GetTicksMsec() / 90) % 2 == 0;
        }
    }

    // ---- actions used by pads, hazards and chat ----

    public void Boost(float seconds) => _boostTimer = Mathf.Max(_boostTimer, seconds);

    public void Hop(float upwardSpeed) => _pendingHop = upwardSpeed;

    /// <summary>Launch off a ramp or jump pad: works mid-air too, and allows a trick.</summary>
    public void Launch(float upwardSpeed, float minForwardSpeed = 0f)
    {
        if (_pendingLaunch || (!_wasGrounded && _verticalSpeed > upwardSpeed * 0.5f)) return; // already flying off this one
        _pendingHop = upwardSpeed;
        _pendingLaunch = _pendingTrickable = true;
        if (_speed < minForwardSpeed) _speed = minForwardSpeed;
    }

    public void Spin(float seconds = 1.1f)
    {
        if (IsSpinning || IsBoosting || IsInvincible) return;
        if (ConsumeShield()) return;
        _spinTimer = seconds;
        _drifting = false;
    }

    /// <summary>
    /// Hit by a rocket, hammer or a Donation Train: tumble into the air and lose most of your speed.
    /// Returns false if a shield or invincibility soaked it up.
    /// </summary>
    public bool Hit(Node source, float seconds = 1.3f)
    {
        if (IsInvincible || _spinTimer > 0.3f) return false;
        if (ConsumeShield()) return false;
        _boostTimer = 0;
        _drifting = false;
        _spinTimer = seconds;
        _speed *= 0.35f;
        _pendingHop = 7f;
        _pendingLaunch = true;
        _pendingTrickable = false; // no tricks out of a hit
        Sfx.PlayAt(this, "spin", GlobalPosition, IsPlayer ? -6f : -14f);
        return true;
    }

    private bool ConsumeShield()
    {
        if (!IsShielded) return false;
        _shieldTimer = 0;
        Sfx.PlayAt(this, "shield_break", GlobalPosition, IsPlayer ? -4f : -12f);
        return true;
    }

    public void GiveShield(float seconds) => _shieldTimer = seconds;

    /// <summary>A sideways or backward knock from the world (a train, a wrecking ball); fades out quickly.</summary>
    public void Shove(Vector3 velocity)
    {
        _bump += new Vector3(velocity.X, 0, velocity.Z);
        if (velocity.Dot(GlobalBasis.Z) > 0) _speed = Mathf.Min(_speed, 0f); // knocked backwards: stop driving into it
    }

    public void StartDonationTrain(float seconds)
    {
        _starTimer = seconds;
        Boost(seconds);
        _spinTimer = 0;
    }

    /// <summary>Slowed down for a while (Lag Spike, Ad Break). <paramref name="factor"/> scales top speed.</summary>
    public void LagOut(float seconds, float factor = 0.55f)
    {
        if (IsInvincible || ConsumeShield()) return;
        _lagTimer = seconds;
        _lagFactor = factor;
        _speed *= Mathf.Lerp(1f, 0.7f, (1f - factor) / 0.45f);
        _drifting = false;
    }

    // ---- items ----

    /// <summary>Drove through an item box: spin the roulette unless already holding something.</summary>
    public bool TryGiveItemRoll(ItemKind result)
    {
        if (HeldItem != ItemKind.None || RouletteSpinning) return false;
        _rouletteResult = result;
        _rouletteTimer = IsPlayer ? 1.4f : 1.0f;
        _rouletteTick = 0;
        return true;
    }

    private void UpdateRoulette(float dt)
    {
        if (_rouletteTimer <= 0) return;
        _rouletteTimer -= dt;
        _rouletteTick -= dt;
        if (_rouletteTick <= 0)
        {
            var all = ItemCatalog.All;
            RouletteShowing = all[(int)(GD.Randi() % (uint)all.Count)].Kind;
            _rouletteTick = 0.07f + 0.1f * Mathf.Clamp(1f - _rouletteTimer, 0, 1);
            if (IsPlayer) Sfx.Play(this, "roulette", -14f, 0.9f + GD.Randf() * 0.3f);
        }
        if (_rouletteTimer > 0) return;
        HeldItem = _rouletteResult;
        ItemUses = ItemCatalog.Get(HeldItem)?.Uses ?? 1;
        RouletteShowing = HeldItem;
        if (IsPlayer) Sfx.Play(this, "item_get", -6f);
    }

    private void TryUseItem()
    {
        if (HeldItem == ItemKind.None || RouletteSpinning || IsSpinning) return;
        var used = HeldItem;
        if (--ItemUses <= 0) { HeldItem = ItemKind.None; ItemUses = 0; }
        ItemUsed?.Invoke(this, used);
    }

    public void ClearItem()
    {
        HeldItem = ItemKind.None;
        ItemUses = 0;
        _rouletteTimer = 0;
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
        _lagTimer = 0;
        _launched = _trickDone = false;
        _trickTimer = 0;
        StuckTime = 0;
        ResetPhysicsInterpolation();
    }

    public void SetNameTagVisible(bool visible)
    {
        if (_nameTag != null) _nameTag.Visible = visible;
    }
}
