using System.Linq;
using System;
using CXRacers.Core;
using CXRacers.Streaming;
using Godot;

namespace CXRacers.UI;

/// <summary>Race options and Twitch / Kick / YouTube connection settings.</summary>
public partial class SettingsMenu : Control
{
    public event Action Closed;

    private GameSettings _s;
    private readonly System.Collections.Generic.List<Action> _apply = new();
    private Label _twitchStatus, _kickStatus, _youtubeStatus;

    public override void _Ready()
    {
        _s = Game.Instance.Settings;
        UiKit.FullRect(this);
        Theme = UiKit.Theme;
        AddChild(UiKit.FullRect(new ColorRect { Color = new Color("14161f") }));

        var margin = UiKit.FullRect(new MarginContainer());
        foreach (var side in new[] { "left", "right", "top", "bottom" }) margin.AddThemeConstantOverride("margin_" + side, 50);
        AddChild(margin);
        var outer = new VBoxContainer();
        outer.AddThemeConstantOverride("separation", 16);
        margin.AddChild(outer);
        outer.AddChild(UiKit.Label("SETTINGS", 56, UiKit.Accent));

        var scroll = new ScrollContainer { SizeFlagsVertical = SizeFlags.ExpandFill, HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        outer.AddChild(scroll);
        var columns = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        columns.AddThemeConstantOverride("separation", 40);
        scroll.AddChild(columns);

        // ---- left column: race + chat features ----
        var left = Column(columns);
        Section(left, "Race");
        var race = Grid(left);
        Text(race, "Your name", () => _s.PlayerName, v => _s.PlayerName = v);
        Number(race, "Laps (fewer on long tracks)", 1, 20, () => _s.Laps, v => _s.Laps = v);
        Number(race, "AI / viewer karts", 0, 11, () => _s.AiCount, v => _s.AiCount = v);
        RacerPicker(race);
        Check(race, "Roster racers as opponents", () => _s.RosterOpponents, v => _s.RosterOpponents = v);
        Check(race, "Items & item boxes", () => _s.ItemsEnabled, v => _s.ItemsEnabled = v);
        Number(race, "Sound volume (%)", 0, 100, () => _s.SfxVolume, v => _s.SfxVolume = v);

        Section(left, "Chat features");
        var chat = Grid(left);
        Number(chat, "Track vote length (s)", 5, 300, () => _s.MapVoteSeconds, v => _s.MapVoteSeconds = v);
        Number(chat, "Tracks per vote", 2, 6, () => _s.MapVoteOptions, v => _s.MapVoteOptions = v);
        Check(chat, "Chaos votes during races", () => _s.ChaosEnabled, v => _s.ChaosEnabled = v);
        Number(chat, "Seconds between chaos votes", 15, 600, () => _s.ChaosIntervalSeconds, v => _s.ChaosIntervalSeconds = v);
        Number(chat, "Chaos vote length (s)", 5, 120, () => _s.ChaosVoteSeconds, v => _s.ChaosVoteSeconds = v);
        Check(chat, "Viewers can !join races", () => _s.ViewerJoinEnabled, v => _s.ViewerJoinEnabled = v);
        Number(chat, "Viewer boost every (s, 0 = once)", 0, 120, () => _s.ViewerBoostCooldown, v => _s.ViewerBoostCooldown = v);
        Check(chat, "Show chat in race HUD", () => _s.ShowChatFeed, v => _s.ShowChatFeed = v);

        Section(left, "Test without a stream");
        left.AddChild(UiKit.Label("Send fake chat. Use \"name: message\" to pretend to be different viewers.", 18, new Color("adb5bd")));
        var testRow = new HBoxContainer();
        var testLine = new LineEdit { PlaceholderText = "alice: 2", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        testLine.TextSubmitted += t => { StreamHub.Instance.InjectLocal(t); testLine.Clear(); };
        testRow.AddChild(testLine);
        testRow.AddChild(UiKit.Button("Send", () => { StreamHub.Instance.InjectLocal(testLine.Text); testLine.Clear(); }, 120));
        left.AddChild(testRow);

        // ---- right column: platforms ----
        var right = Column(columns);
        Section(right, "Twitch");
        var twitch = Grid(right);
        Check(twitch, "Enabled", () => _s.TwitchEnabled, v => _s.TwitchEnabled = v);
        Text(twitch, "Channel", () => _s.TwitchChannel, v => _s.TwitchChannel = v, "yourchannel");
        _twitchStatus = Status(right);

        Section(right, "Kick");
        var kick = Grid(right);
        Check(kick, "Enabled", () => _s.KickEnabled, v => _s.KickEnabled = v);
        Text(kick, "Channel", () => _s.KickChannel, v => _s.KickChannel = v, "yourchannel");
        Text(kick, "Relay (advanced)", () => _s.KickRelayUrl, v => _s.KickRelayUrl = v.Trim(), "leave blank for the default");
        Check(kick, "Bot posts votes & results", () => _s.KickBotAnnounce, v => _s.KickBotAnnounce = v);
        kick.AddChild(UiKit.Label("Chat bot", 22));
        var botButtons = new HBoxContainer();
        botButtons.AddThemeConstantOverride("separation", 12);
        botButtons.AddChild(UiKit.Button("Connect bot", ConnectKickBot, 200));
        botButtons.AddChild(UiKit.Button("Disconnect", () => StreamHub.Instance.KickSource?.UnlinkBot(), 170));
        kick.AddChild(botButtons);
        _kickStatus = Status(right);

        Section(right, "YouTube");
        var yt = Grid(right);
        Check(yt, "Enabled", () => _s.YouTubeEnabled, v => _s.YouTubeEnabled = v);
        Text(yt, "Channel or stream link", () => _s.YouTubeTarget, v => _s.YouTubeTarget = v, "@yourchannel or stream link");
        Text(yt, "Own API key (advanced)", () => _s.YouTubeApiKey, v => _s.YouTubeApiKey = v, "optional: uses your own quota", secret: true);
        Number(yt, "Own key: seconds between polls", 2, 120, () => (int)_s.YouTubeMinPollSeconds, v => _s.YouTubeMinPollSeconds = v);
        _youtubeStatus = Status(right);

        var buttons = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.End };
        buttons.AddThemeConstantOverride("separation", 16);
        buttons.AddChild(UiKit.Button("Save & reconnect", SaveAndConnect, 300));
        buttons.AddChild(UiKit.Button("Back", () => Closed?.Invoke(), 200));
        outer.AddChild(buttons);

        StreamHub.Instance.SourceStateChanged += OnSourceState;
        foreach (var p in new[] { ChatPlatform.Twitch, ChatPlatform.Kick, ChatPlatform.YouTube })
        {
            var (state, text) = StreamHub.Instance.GetState(p);
            OnSourceState(p, state, text);
        }
    }

    public override void _ExitTree()
    {
        if (StreamHub.Instance != null) StreamHub.Instance.SourceStateChanged -= OnSourceState;
    }

    private void SaveAndConnect()
    {
        foreach (var apply in _apply) apply();
        _s.Save();
        Audio.Sfx.SetVolume(_s.SfxVolume);
        StreamHub.Instance.ConnectFromSettings(_s);
    }

    /// <summary>Opens the Kick login in the browser; the relay tells the game when it's done.</summary>
    private void ConnectKickBot()
    {
        SaveAndConnect(); // the channel must be connected to the relay to receive the result
        string url = KickParser.BotLoginUrl(_s.KickRelayUrls[0], _s.KickBotKey);
        if (url == null)
        {
            _kickStatus.Text = "Error: the Kick relay address isn't valid.";
            return;
        }
        if (!_s.KickEnabled) _kickStatus.Text = "Tick Enabled and enter your channel too, so the game can use the bot.";
        OS.ShellOpen(url);
    }

    private void OnSourceState(ChatPlatform platform, ConnectionState state, string text)
    {
        var label = platform switch
        {
            ChatPlatform.Twitch => _twitchStatus,
            ChatPlatform.Kick => _kickStatus,
            ChatPlatform.YouTube => _youtubeStatus,
            _ => null,
        };
        if (label == null) return;
        label.Text = $"{state}: {text}";
        label.AddThemeColorOverride("font_color", state switch
        {
            ConnectionState.Connected => new Color("69db7c"),
            ConnectionState.Error => new Color("ff6b6b"),
            ConnectionState.Connecting => new Color("ffd43b"),
            _ => new Color("adb5bd"),
        });
    }

    // ---- tiny form builder ----

    private static VBoxContainer Column(Control parent)
    {
        var col = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        col.AddThemeConstantOverride("separation", 10);
        parent.AddChild(col);
        return col;
    }

    private static void Section(Control parent, string title)
    {
        parent.AddChild(new Control { CustomMinimumSize = new Vector2(0, 10) });
        parent.AddChild(UiKit.Label(title, 32, UiKit.Accent));
    }

    private static GridContainer Grid(Control parent)
    {
        var grid = new GridContainer { Columns = 2 };
        grid.AddThemeConstantOverride("h_separation", 20);
        parent.AddChild(grid);
        return grid;
    }

    private static Label Status(Control parent)
    {
        var label = UiKit.Label("", 18, new Color("adb5bd"));
        label.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        label.CustomMinimumSize = new Vector2(600, 0);
        parent.AddChild(label);
        return label;
    }

    private void Text(GridContainer grid, string label, Func<string> get, Action<string> set, string placeholder = "", bool secret = false)
    {
        grid.AddChild(UiKit.Label(label, 22));
        var edit = new LineEdit { Text = get(), PlaceholderText = placeholder, Secret = secret, CustomMinimumSize = new Vector2(380, 0) };
        grid.AddChild(edit);
        _apply.Add(() => set(edit.Text.Trim()));
    }

    private void Number(GridContainer grid, string label, int min, int max, Func<int> get, Action<int> set)
    {
        grid.AddChild(UiKit.Label(label, 22));
        var spin = new SpinBox { MinValue = min, MaxValue = max, Step = 1, Value = get(), CustomMinimumSize = new Vector2(160, 0) };
        grid.AddChild(spin);
        _apply.Add(() => set((int)spin.Value));
    }

    private void RacerPicker(GridContainer grid)
    {
        grid.AddChild(UiKit.Label("Your racer", 22));
        var pick = new OptionButton { CustomMinimumSize = new Vector2(380, 0) };
        pick.AddItem("My own kart");
        var racers = Game.Instance.EnabledRacers.ToList();
        foreach (var r in racers) pick.AddItem(r.Name);
        int current = racers.FindIndex(r => r.Id == _s.PlayerRacer);
        pick.Selected = current + 1;
        grid.AddChild(pick);
        _apply.Add(() => _s.PlayerRacer = pick.Selected <= 0 ? "" : racers[pick.Selected - 1].Id);
    }

    private void Check(GridContainer grid, string label, Func<bool> get, Action<bool> set)
    {
        grid.AddChild(UiKit.Label(label, 22));
        var check = new CheckBox { ButtonPressed = get(), SizeFlagsHorizontal = SizeFlags.ShrinkBegin };
        grid.AddChild(check);
        _apply.Add(() => set(check.ButtonPressed));
    }
}
