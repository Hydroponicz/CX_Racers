using System;
using System.Collections.Generic;
using System.Linq;
using CXRacers.Audio;
using CXRacers.Core;
using CXRacers.Race.Items;
using CXRacers.Streaming;
using CXRacers.Tracks;
using CXRacers.UI;
using Godot;

namespace CXRacers.Race;

/// <summary>
/// Owns one race: builds the track, spawns karts on the grid, runs the countdown,
/// tracks laps and positions, handles respawns and shows the results.
/// </summary>
public partial class RaceManager : Node3D
{
    private enum Phase { Countdown, Racing, PlayerFinished, Results }

    private static readonly Color[] KartColors =
    [
        new("e03131"), new("1c7ed6"), new("2f9e44"), new("f59f00"), new("ae3ec9"), new("0ca678"),
        new("f76707"), new("d6336c"), new("4263eb"), new("74b816"), new("15aabf"), new("495057"),
    ];

    private static readonly string[] BotNames =
    [
        "Bolt", "Nitro", "Turbo Tess", "Drifty", "Max Revs", "Skid Kid", "Vroomba", "Apex",
        "Clutch", "Piston Pete", "Redline", "Gearbox",
    ];

    /// <summary>Dev options (see Main): the AI drives the player's kart / the player gets an item at GO.</summary>
    public static bool DevAutopilot;
    public static ItemKind DevGiveItem;
    /// <summary>Dev: park a camera beside this hazard (index into the track's hazards), -1 = off.</summary>
    public static int DevHazardCam = -1;

    public event Action<IReadOnlyList<RaceResult>> RaceCompleted;
    public event Action QuitRequested;
    public event Action RestartRequested;

    public TrackBuilder Track { get; private set; }
    public RaceHud Hud { get; private set; }
    /// <summary>The streamer's kart. In auto mode, just the kart in the streamer's grid slot (AI or a viewer).</summary>
    public Kart Player { get; private set; }
    /// <summary>Auto mode: no human driver; races run themselves and a director camera follows the action.</summary>
    public bool AutoMode { get; private set; }
    /// <summary>The kart the camera and HUD follow.</summary>
    public Kart Focus => _director?.Focus ?? Player;
    private RaceDirector _director;
    public IReadOnlyList<Kart> Karts => _karts;
    public bool IsRacing => _phase == Phase.Racing || _phase == Phase.PlayerFinished;
    public Kart Leader => _ordered.FirstOrDefault(k => !k.Finished);

    private TrackDefinition _definition;
    private readonly List<Kart> _karts = new();
    private List<Kart> _ordered = new();
    private ChaseCamera _camera;
    private Phase _phase = Phase.Countdown;
    private double _phaseTime;
    private double _raceTime;
    private int _laps;
    private int _finishCount;
    private List<RaceResult> _results;
    private readonly Dictionary<Kart, float> _aiSkill = new();
    private readonly Dictionary<Kart, float> _speedMods = new();
    private double _gravityTimer, _playerModTimer, _aiModTimer;
    private string _lastCountdown = "";

    public void Setup(TrackDefinition definition) => _definition = definition;

    public override void _Ready()
    {
        var settings = Game.Instance.Settings;
        var rng = Game.Instance.Rng;
        Track = new TrackBuilder();
        AddChild(Track);
        Track.Build(_definition);
        _laps = LapsFor(Track.Length, settings.Laps);
        foreach (var hazard in Track.Hazards) hazard.KartHit += OnHazardHit;
        foreach (var pad in Track.BoostPads)
            pad.BodyEntered += body =>
            {
                if (body is not Kart k) return;
                if (!k.IsBoosting) Sfx.PlayAt(k, "boost", k.GlobalPosition, k.IsPlayer ? -6f : -18f, 1.15f);
                k.Boost(1.2f);
            };
        foreach (var lip in Track.RampLips)
            lip.BodyEntered += body =>
            {
                // Faster in = bigger air. Even a slow kart gets a little hop so the ramp never feels dead.
                if (body is Kart k && k.Speed > 4f) k.Launch(7.5f + k.Speed * 0.16f);
            };
        foreach (var box in Track.ItemBoxes)
        {
            box.Collected += OnItemBox;
            if (!settings.ItemsEnabled) box.QueueFree();
        }

        AutoMode = Game.Instance.AutoMode;
        int total = settings.AiCount + 1;
        // Viewers who typed !join drive the AI karts (in auto mode, the streamer's seat too); bots fill the rest.
        var viewers = settings.ViewerJoinEnabled ? Game.Instance.TakeRacers(AutoMode ? total : settings.AiCount) : new List<ViewerRacer>();
        var bots = BotNames.OrderBy(_ => rng.Next()).ToList();
        // Roster racers fill the grid (the streamer's own pick excluded); generic bots top it up.
        var racers = settings.RosterOpponents
            ? Game.Instance.EnabledRacers.Where(r => r.Id != settings.PlayerRacer).OrderBy(_ => rng.Next()).ToList()
            : new List<Roster.RacerDefinition>();
        var colors = KartColors.OrderBy(_ => rng.Next()).ToList();

        for (int i = 0; i < total; i++)
        {
            bool isPlayer = i == total - 1 && !AutoMode; // the player starts at the back of the grid
            var color = isPlayer ? new Color("ffd43b") : colors[i % colors.Count];
            var kart = Kart.Create(isPlayer ? settings.PlayerName : bots[i % bots.Count], color, isPlayer);
            if (isPlayer)
            {
                kart.ApplyRacer(Roster.RacerRoster.Find(Game.Instance.EnabledRacers, settings.PlayerRacer), keepName: true);
                kart.Controller = DevAutopilot ? new AiController(Track, new Random(1)) : new PlayerController();
                Player = kart;
            }
            else
            {
                kart.Controller = new AiController(Track, new Random(rng.Next()));
                _aiSkill[kart] = 0.9f + 0.1f * (float)rng.NextDouble();
                if (i == total - 1) Player = kart; // auto mode: the streamer's slot
                if (i < viewers.Count)
                {
                    var profile = Game.Instance.ProfileOf(viewers[i]);
                    if (profile != null && Progression.Levels.Has(profile.Level, Progression.Perk.PickRacer))
                        kart.ApplyRacer(Roster.RacerRoster.Find(Game.Instance.EnabledRacers, profile.Racer), keepName: true);
                    kart.SetViewer(viewers[i]);
                    kart.ApplyProfile(profile);
                }
                else if (i - viewers.Count < racers.Count)
                {
                    kart.ApplyRacer(racers[i - viewers.Count]);
                }
            }
            kart.RespawnRequested += RespawnKart;
            kart.ItemUsed += UseItem;
            kart.Landed += (k, impact) => { if (k == Focus && impact > 8f) _camera.AddShake(Mathf.Clamp(impact / 40f, 0.1f, 0.5f)); };
            kart.MiniTurbo += (k, tier) =>
            {
                if (k != Focus) return;
                _camera.Punch(4f + tier * 3f);
                _camera.AddShake(0.08f * tier);
                if (tier == 3 && k.IsPlayer) Hud.Flash("ULTRA TURBO!", new Color("da77f2"), 0.9);
                _director?.Notify(k, 0.5f * tier);
            };
            kart.TrickLanded += k =>
            {
                _director?.Notify(k, 2f);
                if (k == Focus) Hud.Flash(AutoMode ? $"TRICK! {k.RacerName}" : "TRICK!", new Color("ffd43b"), 0.8);
            };
            AddChild(kart);
            PlaceOnGrid(kart, i);
            _karts.Add(kart);
        }
        _ordered = _karts.ToList();

        _camera = new ChaseCamera { Target = Player, Current = true };
        AddChild(_camera);
        if (AutoMode)
        {
            _director = new RaceDirector { Name = "Director" };
            AddChild(_director);
            _director.Setup(this, _camera);
            _director.Cut(_karts.FirstOrDefault(k => k.Viewer != null) ?? _karts[0], allowTrackside: false); // pole sitter or a viewer
            _director.FocusChanged += k => Hud?.SetWatching(k);
        }

        if (DevHazardCam >= 0 && DevHazardCam < Track.Hazards.Count)
        {
            var h = Track.Hazards[DevHazardCam];
            var cam = new Camera3D { Fov = 60, Current = true };
            AddChild(cam);
            var eye = h.ToGlobal(new Vector3(-h.Side * 24f, 11f, 30f));
            cam.LookAtFromPosition(eye, h.GlobalPosition + Vector3.Up * 2f);
        }

        Hud = new RaceHud();
        AddChild(Hud);
        Hud.PauseToggled += TogglePause;
        Hud.ResumePressed += () => SetPaused(false);
        Hud.RestartPressed += () => { SetPaused(false); RestartRequested?.Invoke(); };
        Hud.QuitPressed += () => { SetPaused(false); QuitRequested?.Invoke(); };
        Hud.ContinuePressed += Continue;
        Hud.Flash(_definition.Name, Colors.White, 3);
        if (AutoMode)
        {
            Hud.SetAutoMode(true);
            Hud.SetWatching(Focus);
        }

        var chaos = new ChatChaos { Name = "ChatChaos" };
        chaos.Setup(this);
        AddChild(chaos);

        StreamHub.Instance.ChatReceived += OnChat;
    }

    public override void _ExitTree()
    {
        if (StreamHub.Instance != null) StreamHub.Instance.ChatReceived -= OnChat;
    }

    private void PlaceOnGrid(Kart kart, int slot)
    {
        int row = slot / 2;
        float side = slot % 2 == 0 ? -1f : 1f;
        float offset = -(9f + row * 7f + (side > 0 ? 3f : 0f));
        var frame = Track.GetFrame(offset, side * Track.HalfWidth * 0.4f, 0.4f);
        var fwd = -frame.Basis.Z;
        var flat = new Vector3(fwd.X, 0, fwd.Z).Normalized();
        kart.Respawn(new Transform3D(Basis.LookingAt(flat, Vector3.Up), frame.Origin));
        kart.Lap = 0;
        kart.Place = slot + 1;
        kart.LastOffset = Mathf.PosMod(offset, Track.Length);
        kart.Progress = kart.LastOffset; // lap 0 until the kart first crosses the line
    }

    private void TogglePause()
    {
        if (_phase != Phase.Results) SetPaused(!GetTree().Paused);
    }

    private void SetPaused(bool paused)
    {
        GetTree().Paused = paused;
        Hud.ShowPause(paused);
    }

    public override void _Process(double delta)
    {
        Hud.SetRaceInfo(Focus, _laps, _karts.Count, _raceTime);
        Hud.SetItem(Focus);
        Hud.SetStandings(_ordered);
    }

    public override void _PhysicsProcess(double delta)
    {
        _phaseTime += delta;
        switch (_phase)
        {
            case Phase.Countdown:
                UpdateCountdown();
                break;
            case Phase.Racing:
            case Phase.PlayerFinished:
                _raceTime += delta;
                UpdateRace(delta);
                break;
            case Phase.Results:
                double left = 12 - _phaseTime;
                Hud.SetResultsCountdown(left);
                if (left <= 0) Continue();
                break;
        }
    }

    private void GiveStartingItems()
    {
        foreach (var k in _karts.Where(k => k.Viewer != null))
        {
            var p = Game.Instance.ProfileOf(k.Viewer);
            if (p == null) continue;
            if (Progression.Levels.Has(p.Level, Progression.Perk.StartShield)) k.GiveItem(ItemKind.ModShield);
            else if (Progression.Levels.Has(p.Level, Progression.Perk.StartNitro)) k.GiveItem(ItemKind.Nitro);
        }
    }

    private void UpdateCountdown()
    {
        var settings = Game.Instance.Settings;
        const double length = 3.5;
        double left = length - _phaseTime;
        string text = left > 3 ? "" : left > 2 ? "3" : left > 1 ? "2" : left > 0 ? "1" : "GO!";
        if (text != _lastCountdown && text != "") Sfx.Play(this, text == "GO!" ? "go" : "count", -4f);
        _lastCountdown = text;
        Hud.SetCountdown(text);
        if (left > 0) return;
        foreach (var k in _karts) k.ControlsEnabled = true;
        SetPhase(Phase.Racing);
        if (DevGiveItem != ItemKind.None) Player.TryGiveItemRoll(DevGiveItem);
        if (settings.ItemsEnabled) GiveStartingItems();
        var drivers = _karts.Where(k => k.Viewer != null).Select(k => k.RacerName).ToList();
        if (drivers.Count > 0)
            StreamHub.Instance.Announce(Announcements.RaceStart(drivers, Game.Instance.Settings.ViewerBoostCooldown));
        GetTree().CreateTimer(1.0).Timeout += () => { if (IsInstanceValid(Hud)) Hud.SetCountdown(""); };
    }

    private void UpdateRace(double delta)
    {
        float length = Track.Length;
        foreach (var k in _karts)
        {
            float offset = Track.GetClosestOffset(k.GlobalPosition);
            float d = offset - k.LastOffset;
            if (d < -length / 2) k.Lap++;
            else if (d > length / 2) k.Lap--;
            k.LastOffset = offset;
            k.Progress = k.Lap * length + offset;

            if (!k.Finished && k.Lap > _laps) FinishKart(k);

            // Fell off or got stuck: put it back on the racing line.
            var frame = Track.GetFrame(offset);
            if (k.GlobalPosition.Y < frame.Origin.Y - 8f) RespawnKart(k);
            if (!k.IsPlayer && k.ControlsEnabled)
            {
                k.StuckTime = Mathf.Abs(k.Speed) < 2f ? k.StuckTime + delta : 0;
                if (k.StuckTime > 2.5) RespawnKart(k);
            }
        }

        _ordered = _karts
            .OrderByDescending(k => k.Finished)
            .ThenBy(k => k.Finished ? k.FinishTime : 0)
            .ThenByDescending(k => k.Progress)
            .ToList();
        for (int i = 0; i < _ordered.Count; i++) _ordered[i].Place = i + 1;

        UpdateModifiers(delta);

        if (_phase == Phase.PlayerFinished && (_finishCount == _karts.Count || _phaseTime > 20))
            ShowResults();
    }

    private void UpdateModifiers(double delta)
    {
        // Light rubber-banding keeps the pack near the streamer, which makes better TV.
        foreach (var k in _karts)
        {
            if (k.IsPlayer) { k.SpeedMultiplier = _playerModTimer > 0 ? _speedMods.GetValueOrDefault(k, 1f) : 1f; continue; }
            // Auto mode: keep the pack together around the leader instead, for close racing.
            float anchor = AutoMode ? (_ordered.FirstOrDefault()?.Progress ?? k.Progress) - 20f : Player.Progress;
            float gap = (anchor - k.Progress) / 150f;
            float band = _phase == Phase.Racing ? Mathf.Clamp(gap * 0.1f, AutoMode ? -0.04f : -0.08f, 0.1f) : 0f;
            float chaos = _aiModTimer > 0 ? _speedMods.GetValueOrDefault(k, 1f) : 1f;
            k.SpeedMultiplier = _aiSkill[k] * (1f + band) * chaos;
        }
        _playerModTimer = Math.Max(0, _playerModTimer - delta);
        _aiModTimer = Math.Max(0, _aiModTimer - delta);
        if (_gravityTimer > 0)
        {
            // Moon gravity: everyone bunny-hops every couple of seconds.
            if ((int)(_gravityTimer / 2.0) != (int)((_gravityTimer - delta) / 2.0))
                foreach (var k in _karts) k.Hop(6f);
            _gravityTimer -= delta;
            if (_gravityTimer <= 0) foreach (var k in _karts) k.GravityScale = 1f;
        }
    }

    private void FinishKart(Kart k)
    {
        k.Finished = true;
        k.FinishTime = _raceTime;
        _finishCount++;
        if (AutoMode)
        {
            // No streamer to wait for: the winner starts the clock for everyone else.
            if (_finishCount == 1)
            {
                Hud.Flash($"🏁 {k.RacerName} WINS!", new Color("ffd43b"), 4);
                Sfx.Play(this, "finish", -3f);
                _director?.Cut(k, allowTrackside: false);
                SetPhase(Phase.PlayerFinished);
            }
            return;
        }
        if (!k.IsPlayer) return;

        Hud.Flash($"FINISHED {UiKit.Ordinal(_finishCount)}!", new Color("ffd43b"), 5);
        Sfx.Play(this, "finish", -3f);
        k.Controller = new AiController(Track, new Random()); // autopilot while the others finish
        SetPhase(Phase.PlayerFinished);
    }

    private void ShowResults()
    {
        _results = _ordered.Select((k, i) => new RaceResult(
            i + 1, k.RacerName, k.IsPlayer, k.Finished ? k.FinishTime : null, k.Viewer?.Platform)
            { Note = AwardRaceXp(k, i + 1) }).ToList();
        if (DevAutopilot)
            foreach (var r in _results) GD.Print($"[result] {r.Place}. {r.Name} {(r.Time.HasValue ? r.Time.Value.ToString("0.0") : "DNF")}");
        Game.Instance.SaveProfiles();
        foreach (var k in _karts) k.ControlsEnabled = false;
        Hud.ShowResults(_results);
        SetPhase(Phase.Results);
        StreamHub.Instance.Announce(Announcements.RaceResults(
            _results.Select(r => (r.Place, r.Name, r.IsPlayer, r.Time)).ToList()));
    }

    /// <summary>XP for a viewer's kart; returns the note for the results table.</summary>
    private string AwardRaceXp(Kart k, int place)
    {
        if (k.Viewer == null) return "";
        var book = Game.Instance.Profiles;
        int before = book.Find(k.Viewer.VoterKey)?.Xp ?? 0;
        var up = book.OnRaceResult(k.Viewer.VoterKey, k.Viewer.Name, k.Viewer.Platform.ToString(), place, _karts.Count, k.Finished, DateTime.UtcNow);
        var p = book.Find(k.Viewer.VoterKey);
        Game.Instance.Celebrate(up);
        return $"+{p.Xp - before} XP" + (up != null ? $"  ⬆ Lv {up.To}" : $"  Lv {p.Level}");
    }

    private void Continue()
    {
        if (_phase != Phase.Results) return;
        _phase = Phase.Countdown; // guard against double-continue
        RaceCompleted?.Invoke(_results);
    }

    private void SetPhase(Phase phase)
    {
        _phase = phase;
        _phaseTime = 0;
    }

    public void RespawnKart(Kart k)
    {
        if (!IsRacing && _phase != Phase.Countdown) return;
        float offset = Track.GetClosestOffset(k.GlobalPosition);
        var frame = Track.GetFrame(offset, 0, 0.6f);
        var fwd = -frame.Basis.Z;
        k.Respawn(new Transform3D(Basis.LookingAt(new Vector3(fwd.X, 0, fwd.Z).Normalized(), Vector3.Up), frame.Origin));
        if (k == Focus) _camera.Snap();
    }

    // ---- chat: viewers driving a kart type "boost" for a speed boost, with a cooldown ----

    private void OnChat(ChatMessage msg)
    {
        if (!IsRacing || !ChatCommands.IsBoost(msg.Text)) return;
        var kart = _karts.FirstOrDefault(k => k.Viewer != null && k.Viewer.VoterKey == msg.VoterKey);
        if (kart == null || kart.Finished || _raceTime < kart.ViewerBoostReadyAt) return; // still cooling down: ignore quietly
        int cooldown = Game.Instance.Settings.ViewerBoostCooldown;
        var profile = Game.Instance.ProfileOf(kart.Viewer);
        if (profile != null && Progression.Levels.Has(profile.Level, Progression.Perk.FasterBoost)) cooldown = (int)Math.Ceiling(cooldown * 0.75);
        if (cooldown == 0 && kart.UsedViewerBoost) return; // 0 = once per race
        kart.UsedViewerBoost = true;
        kart.ViewerBoostReadyAt = _raceTime + cooldown;
        kart.Boost(1.5f);
        _director?.Notify(kart, 3f);
        Hud.AddChatLine($"[color=#ff922b]🔥 {UiKit.EscapeBbcode(kart.Viewer.Name)} boosted![/color]");
    }

    // ---- items ----

    /// <summary>
    /// The lap setting is tuned for ~1 km tracks; the long ones run fewer laps so a race takes
    /// about the same time everywhere (a 2.5 km track at 3 laps becomes 2).
    /// </summary>
    public static int LapsFor(float trackLength, int setting)
    {
        if (trackLength <= 1500f) return setting;
        return Mathf.Max(1, Mathf.RoundToInt(setting * 1500f / trackLength));
    }

    private void OnHazardHit(Kart kart, Tracks.Hazards.Hazard hazard)
    {
        if (DevAutopilot) GD.Print($"[hazard] {kart.RacerName} hit by {hazard.Label} at {_raceTime:0.0}s");
        _director?.Notify(kart, 3f);
        if (kart == Focus) _camera.AddShake(hazard is Tracks.Hazards.Geyser ? 0.2f : 0.6f);
        string what = hazard switch
        {
            Tracks.Hazards.TrainCrossing => "got flattened by the train 🚂",
            Tracks.Hazards.RockFall => "got bonked by a boulder 🪨",
            Tracks.Hazards.Geyser => "got launched by a geyser 💨",
            Tracks.Hazards.WreckingBall => "got smashed by the wrecking ball 💥",
            _ => $"got caught by {hazard.Label}",
        };
        if (kart.IsPlayer)
            Hud.Flash(hazard is Tracks.Hazards.Geyser ? "WHOOSH!" : $"{hazard.Label.ToUpperInvariant()}!", new Color("ff922b"), 1.2);
        else if (kart == Focus && AutoMode)
            Hud.Flash($"{kart.RacerName} {what}", new Color("ff922b"), 1.6);
        if (kart.Viewer != null || kart.IsPlayer)
            Hud.AddChatLine($"[color=#ffa94d]{UiKit.EscapeBbcode(kart.RacerName)} {what}[/color]");
    }

    private void OnItemBox(ItemBox box, Kart kart)
    {
        if (!IsRacing || kart.Finished) return;
        kart.TryGiveItemRoll(ItemCatalog.Roll(kart.Place, _karts.Count, Game.Instance.Rng, kart.Signature));
    }

    private void UseItem(Kart kart, ItemKind item)
    {
        if (!IsRacing) return;
        _director?.Notify(kart, 2.5f);
        float vol = kart.IsPlayer || kart == Focus ? -2f : -10f;
        switch (item)
        {
            case ItemKind.Nitro:
            case ItemKind.TripleNitro:
                kart.Boost(1.4f);
                Sfx.PlayAt(kart, "boost", kart.GlobalPosition, vol);
                break;

            case ItemKind.OilDrop:
            {
                var behind = kart.GlobalTransform.Translated(kart.GlobalBasis.Z * 3.2f);
                var floor = Track.GetFrame(Track.GetClosestOffset(behind.Origin));
                var at = new Transform3D(floor.Basis, new Vector3(behind.Origin.X, behind.Origin.Y - 0.3f, behind.Origin.Z));
                AddChild(OilSlick.Create(at, 30, kart));
                Sfx.PlayAt(kart, "oil", kart.GlobalPosition, vol, 1.3f);
                break;
            }

            case ItemKind.HypeRocket:
            {
                // Aim at the kart one place ahead; the leader fires straight down the track.
                var target = _ordered.FirstOrDefault(k => k.Place == kart.Place - 1 && !k.Finished);
                AddChild(Projectile.Fire(Projectile.Type.Rocket, kart, target, Track, _karts));
                break;
            }

            case ItemKind.ModShield:
                kart.GiveShield(10f);
                Sfx.PlayAt(kart, "shield", kart.GlobalPosition, vol);
                break;

            case ItemKind.BanHammer:
            {
                var target = _ordered.FirstOrDefault(k => !k.Finished && k != kart);
                if (target == null || target.Place > kart.Place) { kart.Boost(1.4f); break; } // nobody ahead: free nitro
                AddChild(Projectile.Fire(Projectile.Type.Hammer, kart, target, Track, _karts));
                Hud.Flash($"BAN HAMMER → {target.RacerName}!", new Color("da77f2"), 2);
                break;
            }

            case ItemKind.LagSpike:
            {
                var victims = _karts.Where(k => k.Place < kart.Place && !k.Finished).ToList();
                foreach (var v in victims) v.LagOut(2.6f);
                Sfx.Play(this, "lag", -2f);
                if (victims.Contains(Player)) Hud.Flash($"LAG SPIKE from {kart.RacerName}!", new Color("fab005"), 2);
                else if (kart.IsPlayer) Hud.Flash("LAG SPIKE!", new Color("fab005"), 1.5);
                break;
            }

            case ItemKind.AdBreak:
            {
                foreach (var v in _karts.Where(k => k != kart && !k.Finished)) v.LagOut(3f, 0.75f);
                Sfx.Play(this, "ad_break", -4f);
                Hud.ShowAdBreak(kart.IsPlayer ? null : kart.RacerName);
                break;
            }

            case ItemKind.SubBomb:
                AddChild(Projectile.Fire(Projectile.Type.Bomb, kart, null, Track, _karts));
                break;

            case ItemKind.EmoteSpam:
            {
                string[] emotes = ["GG", "LOL", "W", "EZ", "OMG"];
                var behind = kart.GlobalTransform.Translated(kart.GlobalBasis.Z * 3.2f);
                var floor = Track.GetFrame(Track.GetClosestOffset(behind.Origin));
                var at = new Transform3D(floor.Basis, new Vector3(behind.Origin.X, behind.Origin.Y - 0.3f, behind.Origin.Z));
                AddChild(OilSlick.Create(at, 25, kart, emotes[Game.Instance.Rng.Next(emotes.Length)], new Color("12b886")));
                Sfx.PlayAt(kart, "emote", kart.GlobalPosition, vol);
                break;
            }

            case ItemKind.DonationTrain:
                kart.StartDonationTrain(4.5f);
                Sfx.PlayAt(kart, "donation", kart.GlobalPosition, vol);
                if (kart.IsPlayer) Hud.Flash("DONATION TRAIN!", new Color("40c057"), 1.5);
                break;
        }
        if (kart.Viewer != null)
            Hud.AddChatLine($"[color=#{ItemCatalog.Get(item).ColorHex}]{UiKit.EscapeBbcode(kart.RacerName)} used {ItemCatalog.Get(item).Name}[/color]");
    }

    /// <summary>Shake the camera when something blows up near the player.</summary>
    public void OnExplosion(Vector3 at)
    {
        foreach (var k in _karts) if (k.GlobalPosition.DistanceTo(at) < 6f) _director?.Notify(k, 4f);
        float d = Focus.GlobalPosition.DistanceTo(at);
        if (d < 40f) _camera.AddShake(Mathf.Clamp(1f - d / 40f, 0f, 1f) * 0.7f);
    }

    // ---- chaos hooks ----

    public void SpawnOilAheadOfLeader(int count)
    {
        var leader = Leader ?? Player;
        float start = Track.GetClosestOffset(leader.GlobalPosition) + 60f;
        var rng = Game.Instance.Rng;
        for (int i = 0; i < count; i++)
        {
            float lateral = ((float)rng.NextDouble() * 2 - 1) * Track.HalfWidth * 0.75f;
            AddChild(OilSlick.Create(Track.GetFrame(start + i * 25f, lateral, 0.02f)));
        }
    }

    public void SetGravityScale(float scale, double seconds)
    {
        foreach (var k in _karts) k.GravityScale = scale;
        _gravityTimer = seconds;
    }

    public void ModifyPlayerSpeed(float multiplier, double seconds)
    {
        _speedMods[Player] = multiplier;
        _playerModTimer = seconds;
    }

    public void ModifyAiSpeed(float multiplier, double seconds)
    {
        foreach (var k in _karts.Where(k => !k.IsPlayer)) _speedMods[k] = multiplier;
        _aiModTimer = seconds;
    }
}
