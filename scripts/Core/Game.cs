using System;
using System.Collections.Generic;
using System.Linq;
using CXRacers.Progression;
using CXRacers.Streaming;
using CXRacers.UI;
using CXRacers.Voting;
using Godot;

namespace CXRacers.Core;

/// <summary>A viewer who typed !join and will drive one of the AI karts.</summary>
public sealed record ViewerRacer(string Name, ChatPlatform Platform, string VoterKey);

/// <summary>Global game state autoload: settings, input map, the viewer racer roster.</summary>
public partial class Game : Node
{
    public static Game Instance { get; private set; }

    public GameSettings Settings { get; private set; }
    public Random Rng { get; } = new();

    /// <summary>Viewers queued to race. Each race takes from the front and moves them to the back.</summary>
    public List<ViewerRacer> Roster { get; } = new();
    public const int MaxRoster = 64;

    /// <summary>Raised when a viewer joins (for HUD/menu announcements).</summary>
    public event Action<ViewerRacer> ViewerJoined;

    /// <summary>
    /// Auto mode (AFK): races loop by themselves with no human driver, chat drives every kart
    /// that has a viewer, and a director camera follows the action. Not saved between runs.
    /// </summary>
    public bool AutoMode { get; set; }

    /// <summary>Viewer levels and unlocks, saved to user://viewers.json.</summary>
    public ProfileBook Profiles { get; private set; }
    /// <summary>A line for the on-screen chat feeds (BBCode): level-ups, !level replies.</summary>
    public event Action<string> Notice;

    /// <summary>Racers from data/racers.json (or user://racers.json if the streamer made their own).</summary>
    public List<CXRacers.Roster.RacerDefinition> Racers { get; private set; } = new();
    public IEnumerable<CXRacers.Roster.RacerDefinition> EnabledRacers => Racers.Where(r => r.Enabled);

    // Deferred so a reply shows after the chat line that asked for it.
    private void PostNotice(string bbcode) => Callable.From(() => Notice?.Invoke(bbcode)).CallDeferred();

    private const string ProfilesPath = "user://viewers.json";
    private readonly Dictionary<VoteSession, HashSet<string>> _voteXp = new();
    private readonly Dictionary<string, double> _replyCooldown = new();
    private double _lastReply = -100, _lastTop = -100;

    public override void _EnterTree()
    {
        Instance = this;
        ProcessMode = ProcessModeEnum.Always;
        Settings = GameSettings.Load();
        InputSetup.RegisterActions();
        Audio.Sfx.EnsureBus(Settings.SfxVolume);
        LoadProfiles();
        LoadRacers();
    }

    private void LoadRacers()
    {
        foreach (var path in new[] { "user://racers.json", "res://data/racers.json" })
        {
            if (!FileAccess.FileExists(path)) continue;
            Racers = CXRacers.Roster.RacerRoster.Parse(FileAccess.GetFileAsString(path), out var error);
            if (error.Length > 0) GD.PushError($"{path}: {error}");
            if (Racers.Count > 0) return;
        }
    }

    public override void _Ready()
    {
        StreamHub.Instance.ChatReceived += OnChat;
        StreamHub.Instance.ConnectFromSettings(Settings);
    }

    public override void _ExitTree()
    {
        SaveProfiles();
        Audio.Sfx.ClearCache();
        if (StreamHub.Instance != null) StreamHub.Instance.ChatReceived -= OnChat;
        if (Instance == this) Instance = null;
    }

    private void OnChat(ChatMessage msg)
    {
        HandleProgression(msg);
        if (!Settings.ViewerJoinEnabled || !ChatCommands.IsCommand(msg.Text, "join", out _)) return;
        if (Roster.Exists(r => r.VoterKey == msg.VoterKey) || Roster.Count >= MaxRoster) return;
        var racer = new ViewerRacer(Sanitize(msg.DisplayName), msg.Platform, msg.VoterKey);
        Roster.Add(racer);
        ViewerJoined?.Invoke(racer);
    }

    // ------------------------------------------------------------------ progression

    private void LoadProfiles()
    {
        string json = FileAccess.FileExists(ProfilesPath) ? FileAccess.GetFileAsString(ProfilesPath) : "";
        Profiles = ProfileBook.FromJson(json);
        if (json.Length > 0 && Profiles.Count == 0)
        {
            // Couldn't read it: keep the damaged file instead of overwriting it.
            DirAccess.CopyAbsolute(ProjectSettings.GlobalizePath(ProfilesPath), ProjectSettings.GlobalizePath(ProfilesPath + ".bak"));
            GD.PushWarning("viewers.json couldn't be read; saved a copy as viewers.json.bak");
        }
    }

    public void SaveProfiles()
    {
        if (Profiles == null || !Profiles.Dirty) return;
        using var file = FileAccess.Open(ProfilesPath, FileAccess.ModeFlags.Write);
        file?.StoreString(Profiles.ToJson());
    }

    public ViewerProfile ProfileOf(ViewerRacer racer) => racer == null ? null : Profiles.Find(racer.VoterKey);

    private static double Now => Time.GetTicksMsec() / 1000.0;

    /// <summary>Chat XP, and the !level / !top / !color commands.</summary>
    private void HandleProgression(ChatMessage msg)
    {
        string platform = msg.Platform.ToString();
        string name = Sanitize(msg.DisplayName);
        Celebrate(Profiles.OnChat(msg.VoterKey, name, platform, DateTime.UtcNow));

        if (ChatCommands.IsCommand(msg.Text, "level", out _) || ChatCommands.IsCommand(msg.Text, "lvl", out _) ||
            ChatCommands.IsCommand(msg.Text, "rank", out _) || ChatCommands.IsCommand(msg.Text, "xp", out _))
        {
            var p = Profiles.GetOrCreate(msg.VoterKey, name, platform);
            Reply(msg.VoterKey, ProfileBook.Describe(p));
        }
        else if (ChatCommands.IsCommand(msg.Text, "top", out _) && Now - _lastTop > 60)
        {
            _lastTop = Now;
            var top = Profiles.Top(5);
            if (top.Count > 0)
                Reply(null, "Top racers: " + string.Join(" • ", top.Select((p, i) => $"{i + 1}. {p.Name} Lv {p.Level}")));
        }
        else if (ChatCommands.IsCommand(msg.Text, "racer", out var racerArg) || ChatCommands.IsCommand(msg.Text, "racers", out racerArg))
        {
            var p = Profiles.GetOrCreate(msg.VoterKey, name, platform);
            var match = CXRacers.Roster.RacerRoster.Find(EnabledRacers, racerArg);
            if (racerArg.Length == 0 || match == null)
                Reply(msg.VoterKey, "Racers: " + string.Join(", ", EnabledRacers.Select(r => r.Name)) +
                    (Levels.Has(p.Level, Perk.PickRacer) ? " • type !racer <name>" : $" • pick one with !racer at Lv 8 (you're Lv {p.Level})"));
            else if (!Levels.Has(p.Level, Perk.PickRacer))
                Reply(msg.VoterKey, $"{p.Name}: picking a racer unlocks at Lv 8 (you're Lv {p.Level}).");
            else
            {
                p.Racer = match.Id;
                PostNotice($"[color=#{match.Color}]■[/color] {UiKit.EscapeBbcode(p.Name)} will race as {UiKit.EscapeBbcode(match.Name)}");
            }
        }
        else if (ChatCommands.IsCommand(msg.Text, "color", out var colorArg) || ChatCommands.IsCommand(msg.Text, "colour", out colorArg))
        {
            var p = Profiles.GetOrCreate(msg.VoterKey, name, platform);
            if (!Levels.Has(p.Level, Perk.KartColor))
                Reply(msg.VoterKey, $"{p.Name}: kart colours unlock at Lv 2 (you're Lv {p.Level}). Chat, vote and !join races to level up!");
            else if (KartColors.Parse(colorArg) is { } hex)
            {
                p.KartColor = hex;
                PostNotice($"[color=#{hex}]■[/color] {UiKit.EscapeBbcode(p.Name)} repainted their kart");
            }
            else
                Reply(msg.VoterKey, $"{p.Name}: try !color " + string.Join(", ", KartColors.Named.Keys.Take(10)) + " … or a hex code like #ff8800");
        }
    }

    /// <summary>XP for taking part in a vote, once per viewer per vote.</summary>
    public void AwardVote(VoteSession vote, ChatMessage msg, int xp)
    {
        if (!_voteXp.TryGetValue(vote, out var voters))
        {
            if (_voteXp.Count > 8) _voteXp.Clear();
            _voteXp[vote] = voters = new HashSet<string>();
        }
        if (!voters.Add(msg.VoterKey)) return;
        Celebrate(Profiles.OnVote(msg.VoterKey, Sanitize(msg.DisplayName), msg.Platform.ToString(), xp, DateTime.UtcNow));
    }

    /// <summary>Shows a level-up on screen and in chat.</summary>
    public void Celebrate(LevelUp up)
    {
        if (up == null) return;
        string unlocked = up.Unlocked.Count > 0 ? " Unlocked: " + string.Join("; ", up.Unlocked) + "!" : "";
        PostNotice($"[color=#69db7c][b]⬆ {UiKit.EscapeBbcode(up.Profile.Name)} reached Lv {up.To}![/b]{UiKit.EscapeBbcode(unlocked)}[/color]");
        StreamHub.Instance.Announce($"⬆ {up.Profile.Name} reached Lv {up.To} ({Levels.Title(up.To)})!{unlocked}");
        if (GetTree().CurrentScene != null) Audio.Sfx.Play(this, "level_up", -6f);
    }

    /// <summary>Answers a viewer in the on-screen feed and (if the bot is connected) in chat, without flooding either.</summary>
    private void Reply(string voterKey, string text)
    {
        if (voterKey != null && _replyCooldown.TryGetValue(voterKey, out var t) && Now - t < 30) return;
        if (voterKey != null) _replyCooldown[voterKey] = Now;
        PostNotice($"[color=#a5d8ff]{UiKit.EscapeBbcode(text)}[/color]");
        if (Now - _lastReply < 4) return; // the bot can only post so fast; the screen still shows it
        _lastReply = Now;
        StreamHub.Instance.Announce(text);
    }

    /// <summary>Takes up to <paramref name="count"/> viewers for the next race, rotating the queue.</summary>
    public List<ViewerRacer> TakeRacers(int count)
    {
        int n = Math.Min(count, Roster.Count);
        var picked = Roster.GetRange(0, n);
        Roster.RemoveRange(0, n);
        Roster.AddRange(picked);
        return picked;
    }

    public static string Sanitize(string name)
    {
        name = (name ?? "viewer").Trim();
        if (name.Length > 18) name = name[..18];
        return name.Length == 0 ? "viewer" : name;
    }
}
