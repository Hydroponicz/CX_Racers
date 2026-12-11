using System;
using System.Collections.Generic;
using CXRacers.Core;
using CXRacers.Race.Items;
using CXRacers.Streaming;
using CXRacers.UI;
using CXRacers.Voting;
using Godot;

namespace CXRacers.Race;

/// <summary>Everything drawn over the race: lap/position/speed, standings, chat feed, chaos votes, results, pause.</summary>
public partial class RaceHud : CanvasLayer
{
    public event Action PauseToggled;
    public event Action ResumePressed;
    public event Action RestartPressed;
    public event Action QuitPressed;
    public event Action ContinuePressed;

    private Label _lap, _position, _time, _speed, _countdown, _flash, _drift;
    private VBoxContainer _standings;
    private RichTextLabel _chat;
    private PanelContainer _chatPanel;
    private readonly Queue<string> _chatLines = new();
    private PanelContainer _votePanel;
    private Label _voteTitle, _voteTimer;
    private readonly List<(Label Label, ProgressBar Bar)> _voteRows = new();
    private PanelContainer _pausePanel, _resultsPanel;
    private VBoxContainer _resultsList;
    private Label _resultsCountdown;
    private double _flashTime;
    private PanelContainer _itemPanel;
    private StyleBoxFlat _itemStyle;
    private Label _itemIcon, _itemName;
    private ItemKind _shownItem = (ItemKind)(-1);
    private bool _shownSpinning;
    private int _shownUses;
    private PanelContainer _autoPanel;
    private Label _watching, _autoTicker;
    private double _tickerTime;
    private static readonly string[] Tips =
    [
        "Type !join to drive a kart in the next race",
        "Driving? Type boost for a speed boost",
        "!level shows your level  •  !top shows the leaderboard",
        "Vote 1, 2 or 3 when a chaos vote pops up",
        "Level up to unlock kart colours (!color) and racers (!racer)",
    ];

    public override void _Ready()
    {
        ProcessMode = ProcessModeEnum.Always;
        var root = UiKit.FullRect(new Control { MouseFilter = Control.MouseFilterEnum.Ignore, Theme = UiKit.Theme });
        AddChild(root);

        // Top-left: lap / time.
        var topLeft = new VBoxContainer { Position = new Vector2(40, 30) };
        _lap = UiKit.Label("LAP 1/3", 44, UiKit.Accent);
        _time = UiKit.Label("0:00.00", 30);
        topLeft.AddChild(_lap);
        topLeft.AddChild(_time);
        root.AddChild(topLeft);

        // Under the lap counter: the held item.
        _itemStyle = UiKit.PanelStyle(new Color(0, 0, 0, 0.5f));
        _itemStyle.SetBorderWidthAll(4);
        _itemStyle.BorderColor = new Color(1, 1, 1, 0.6f);
        _itemStyle.SetCornerRadiusAll(18);
        _itemPanel = new PanelContainer { Position = new Vector2(40, 140), CustomMinimumSize = new Vector2(150, 150) };
        _itemPanel.AddThemeStyleboxOverride("panel", _itemStyle);
        var itemBox = new VBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        _itemIcon = UiKit.Label("", 64, Colors.White, HorizontalAlignment.Center);
        _itemIcon.AddThemeConstantOverride("outline_size", 10);
        _itemIcon.AddThemeColorOverride("font_outline_color", new Color(0, 0, 0, 0.8f));
        _itemName = UiKit.Label("", 18, Colors.White, HorizontalAlignment.Center);
        itemBox.AddChild(_itemIcon);
        itemBox.AddChild(_itemName);
        _itemPanel.AddChild(itemBox);
        root.AddChild(_itemPanel);

        // Top-right: position.
        _position = UiKit.Label("1st", 96, Colors.White, HorizontalAlignment.Right);
        UiKit.Place(_position, Control.LayoutPreset.TopRight, new Vector2(-340, 10), new Vector2(300, 0));
        root.AddChild(_position);

        // Right: standings.
        _standings = new VBoxContainer();
        UiKit.Place(_standings, Control.LayoutPreset.TopRight, new Vector2(-340, 140), new Vector2(300, 0));
        root.AddChild(_standings);

        // Bottom-right: speed + drift.
        var bottomRight = new VBoxContainer();
        UiKit.Place(bottomRight, Control.LayoutPreset.BottomRight, new Vector2(-360, -170), new Vector2(320, 0));
        _drift = UiKit.Label("", 30, Colors.White, HorizontalAlignment.Right);
        _speed = UiKit.Label("0 km/h", 56, Colors.White, HorizontalAlignment.Right);
        bottomRight.AddChild(_drift);
        bottomRight.AddChild(_speed);
        root.AddChild(bottomRight);

        // Centre: countdown + flash messages.
        _countdown = UiKit.Label("", 160, UiKit.Accent, HorizontalAlignment.Center);
        UiKit.Place(_countdown, Control.LayoutPreset.Center, new Vector2(-300, -200), new Vector2(600, 0));
        root.AddChild(_countdown);

        _flash = UiKit.Label("", 48, Colors.White, HorizontalAlignment.Center);
        UiKit.Place(_flash, Control.LayoutPreset.CenterTop, new Vector2(-700, 200), new Vector2(1400, 0));
        _flash.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        root.AddChild(_flash);

        // Bottom-left: chat feed.
        _chatPanel = new PanelContainer { Visible = Game.Instance.Settings.ShowChatFeed };
        _chatPanel.AddThemeStyleboxOverride("panel", UiKit.PanelStyle(new Color(0, 0, 0, 0.45f)));
        UiKit.Place(_chatPanel, Control.LayoutPreset.BottomLeft, new Vector2(30, -330), new Vector2(560, 300));
        _chat = new RichTextLabel { BbcodeEnabled = true, ScrollFollowing = true, FitContent = false, MouseFilter = Control.MouseFilterEnum.Ignore };
        _chat.AddThemeFontSizeOverride("normal_font_size", 20);
        _chatPanel.AddChild(_chat);
        root.AddChild(_chatPanel);

        BuildAutoPanel(root);
        BuildVotePanel(root);
        BuildPausePanel(root);
        BuildResultsPanel(root);

        StreamHub.Instance.ChatReceived += OnChat;
        Game.Instance.ViewerJoined += OnViewerJoined;
        Game.Instance.Notice += AddChatLine;
    }

    public override void _ExitTree()
    {
        if (StreamHub.Instance != null) StreamHub.Instance.ChatReceived -= OnChat;
        if (Game.Instance != null) Game.Instance.ViewerJoined -= OnViewerJoined;
        if (Game.Instance != null) Game.Instance.Notice -= AddChatLine;
    }

    public override void _Process(double delta)
    {
        UpdateTicker(delta);
        if (_flashTime > 0)
        {
            _flashTime -= delta;
            if (_flashTime <= 0) _flash.Text = "";
        }
    }

    // The HUD keeps processing while the tree is paused, so it owns the pause key.
    public override void _UnhandledInput(InputEvent e)
    {
        if (!e.IsActionPressed(InputSetup.Pause)) return;
        PauseToggled?.Invoke();
        GetViewport().SetInputAsHandled();
    }

    // ---- driving info ----

    public void SetRaceInfo(Kart player, int lapCount, int racerCount, double raceTime)
    {
        _lap.Text = $"LAP {Mathf.Clamp(player.Lap, 1, lapCount)}/{lapCount}";
        _position.Text = UiKit.Ordinal(player.Place);
        _position.AddThemeColorOverride("font_color", player.Place switch
        {
            1 => new Color("ffd43b"), 2 => new Color("dee2e6"), 3 => new Color("e8a35a"), _ => Colors.White,
        });
        _time.Text = UiKit.FormatTime(player.Finished ? player.FinishTime : raceTime);
        _speed.Text = $"{Mathf.RoundToInt(Mathf.Abs(player.Speed) * 3.6f)} km/h";
        _drift.Text = player.IsBoosting ? "BOOST!" : player.DriftTier switch { 1 => "DRIFT ●", 2 => "DRIFT ●●", 3 => "DRIFT ●●●", _ => "" };
        _drift.AddThemeColorOverride("font_color", player.IsBoosting ? new Color("ff922b") :
            player.DriftTier switch { 1 => new Color("4dabf7"), 2 => new Color("ff922b"), _ => new Color("da77f2") });
    }

    /// <summary>The use-item button to show: X with a controller plugged in, E on keyboard.</summary>
    private static string ItemButton => Input.GetConnectedJoypads().Count > 0 ? "X" : "E";

    public void SetItem(Kart player)
    {
        var kind = player.RouletteSpinning ? player.RouletteShowing : player.HeldItem;
        bool spinning = player.RouletteSpinning;
        if (kind == _shownItem && spinning == _shownSpinning && player.ItemUses == _shownUses) return;
        bool landed = _shownSpinning && !spinning;
        _shownItem = kind;
        _shownSpinning = spinning;
        _shownUses = player.ItemUses;

        var info = ItemCatalog.Get(kind);
        _itemIcon.Text = info?.Icon ?? "";
        _itemName.Text = info == null ? "" : spinning ? "..." :
            info.Kind == ItemKind.TripleNitro ? $"Nitro x{player.ItemUses}  [{ItemButton}]" : $"{info.Name}  [{ItemButton}]";
        var color = info == null ? new Color(1, 1, 1, 0.35f) : new Color(info.ColorHex);
        _itemIcon.AddThemeColorOverride("font_color", color.Lightened(0.25f));
        _itemStyle.BorderColor = info == null ? new Color(1, 1, 1, 0.35f) : color.Lightened(0.2f);
        _itemStyle.BgColor = info == null ? new Color(0, 0, 0, 0.35f) : new Color(color.Darkened(0.6f), 0.7f);
        if (landed && info != null)
        {
            // Pop when the roulette lands.
            _itemPanel.PivotOffset = _itemPanel.Size / 2;
            _itemPanel.Scale = Vector2.One * 1.25f;
            CreateTween().TweenProperty(_itemPanel, "scale", Vector2.One, 0.25).SetTrans(Tween.TransitionType.Back).SetEase(Tween.EaseType.Out);
        }
    }

    /// <summary>A mock ad break over the race view for a few seconds.</summary>
    public void ShowAdBreak(string byName)
    {
        var panel = new PanelContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        var style = UiKit.PanelStyle(new Color("fd7e14"));
        style.SetCornerRadiusAll(14);
        panel.AddThemeStyleboxOverride("panel", style);
        UiKit.Place(panel, Control.LayoutPreset.CenterTop, new Vector2(-330, 120), new Vector2(660, 0));
        var box = new VBoxContainer();
        box.AddChild(UiKit.Label("📺  AD BREAK", 46, Colors.White, HorizontalAlignment.Center));
        box.AddChild(UiKit.Label(byName == null ? "Everyone else is watching an ad. Go go go!" : $"Brought to you by {byName}. Racing resumes shortly…", 22, Colors.White, HorizontalAlignment.Center));
        panel.AddChild(box);
        GetChild(0).AddChild(panel);
        var tween = panel.CreateTween();
        tween.TweenInterval(2.6);
        tween.TweenProperty(panel, "modulate:a", 0f, 0.4);
        tween.TweenCallback(Callable.From(panel.QueueFree));
    }

    public void SetStandings(IReadOnlyList<Kart> ordered)
    {
        while (_standings.GetChildCount() < ordered.Count)
            _standings.AddChild(UiKit.Label("", 22));
        for (int i = 0; i < _standings.GetChildCount(); i++)
        {
            var label = (Label)_standings.GetChild(i);
            label.Visible = i < ordered.Count;
            if (i >= ordered.Count) continue;
            var k = ordered[i];
            string tag = k.Viewer != null ? $" [{k.Viewer.Platform}]" : "";
            label.Text = $"{i + 1}. {k.RacerName}{tag}{(k.Finished ? "  ✓" : "")}";
            label.AddThemeColorOverride("font_color", k.IsPlayer ? UiKit.Accent
                : k.Viewer != null ? StreamHub.PlatformColor(k.Viewer.Platform).Lightened(0.3f) : Colors.White);
        }
    }

    public void SetCountdown(string text) => _countdown.Text = text;

    public void Flash(string text, Color color, double seconds = 3)
    {
        _flash.Text = text;
        _flash.AddThemeColorOverride("font_color", color);
        _flashTime = seconds;
    }

    // ---- chat feed ----

    private void OnChat(ChatMessage msg)
    {
        string platformColor = StreamHub.PlatformColor(msg.Platform).ToHtml(false);
        string nameColor = string.IsNullOrEmpty(msg.ColorHex) ? "ffffff" : msg.ColorHex.TrimStart('#');
        AddChatLine($"[color=#{platformColor}]■[/color] [color=#{nameColor}][b]{UiKit.EscapeBbcode(msg.DisplayName)}[/b][/color]: {UiKit.EscapeBbcode(msg.Text)}");
    }

    private void OnViewerJoined(ViewerRacer racer) =>
        AddChatLine($"[color=#ffd43b]★ {UiKit.EscapeBbcode(racer.Name)} joined the next race![/color]");

    public void AddChatLine(string bbcode)
    {
        _chatLines.Enqueue(bbcode);
        while (_chatLines.Count > 12) _chatLines.Dequeue();
        _chat.Text = string.Join("\n", _chatLines);
    }

    // ---- auto mode ----

    private void BuildAutoPanel(Control root)
    {
        _autoPanel = new PanelContainer { Visible = false, MouseFilter = Control.MouseFilterEnum.Ignore };
        _autoPanel.AddThemeStyleboxOverride("panel", UiKit.PanelStyle(new Color(0, 0, 0, 0.55f)));
        UiKit.Place(_autoPanel, Control.LayoutPreset.CenterBottom, new Vector2(-420, -130), new Vector2(840, 0));
        var box = new VBoxContainer();
        _watching = UiKit.Label("", 30, Colors.White, HorizontalAlignment.Center);
        _autoTicker = UiKit.Label("", 22, new Color("ffd43b"), HorizontalAlignment.Center);
        box.AddChild(_watching);
        box.AddChild(_autoTicker);
        _autoPanel.AddChild(box);
        root.AddChild(_autoPanel);
    }

    /// <summary>Auto mode: show who the camera is on and rotate tips for chat.</summary>
    public void SetAutoMode(bool on)
    {
        _autoPanel.Visible = on;
        _tickerTime = 0;
        _autoTicker.Text = "AUTO MODE  •  " + Tips[0];
    }

    public void SetWatching(Kart kart)
    {
        if (kart == null) return;
        string who = kart.RacerName;
        string tag = kart.Viewer != null ? $"  [{kart.Viewer.Platform}]" : "";
        var p = Game.Instance.ProfileOf(kart.Viewer);
        string level = p != null ? $"  Lv {p.Level}" : "";
        _watching.Text = $"📺  {who}{tag}{level}";
        _watching.AddThemeColorOverride("font_color", kart.Viewer != null ? StreamHub.PlatformColor(kart.Viewer.Platform).Lightened(0.3f) : Colors.White);
    }

    private void UpdateTicker(double delta)
    {
        if (!_autoPanel.Visible) return;
        _tickerTime += delta;
        int i = (int)(_tickerTime / 7) % Tips.Length;
        _autoTicker.Text = "AUTO MODE  •  " + Tips[i];
    }

    // ---- chaos vote panel ----

    private void BuildVotePanel(Control root)
    {
        _votePanel = new PanelContainer { Visible = false };
        UiKit.Place(_votePanel, Control.LayoutPreset.CenterTop, new Vector2(-330, 20), new Vector2(660, 0));
        var box = new VBoxContainer();
        _voteTitle = UiKit.Label("CHAT CHAOS VOTE", 30, UiKit.Accent, HorizontalAlignment.Center);
        _voteTimer = UiKit.Label("", 22, new Color("adb5bd"), HorizontalAlignment.Center);
        box.AddChild(_voteTitle);
        box.AddChild(_voteTimer);
        for (int i = 0; i < 4; i++)
        {
            var row = new HBoxContainer();
            var label = UiKit.Label("", 24);
            label.CustomMinimumSize = new Vector2(360, 0);
            var bar = new ProgressBar { MinValue = 0, MaxValue = 1, ShowPercentage = false, CustomMinimumSize = new Vector2(240, 22), SizeFlagsVertical = Control.SizeFlags.ShrinkCenter };
            row.AddChild(label);
            row.AddChild(bar);
            box.AddChild(row);
            _voteRows.Add((label, bar));
        }
        _votePanel.AddChild(box);
        root.AddChild(_votePanel);
    }

    public void ShowVote(VoteSession vote, string title)
    {
        _votePanel.Visible = vote != null && !_resultsPanel.Visible;
        if (vote == null) return;
        _voteTitle.Text = title;
        _voteTimer.Text = vote.IsOpen
            ? $"Type 1-{vote.Options.Count} in chat  •  {Mathf.CeilToInt((float)vote.Remaining)}s  •  {vote.TotalVotes} votes"
            : "Vote closed";
        for (int i = 0; i < _voteRows.Count; i++)
        {
            var (label, bar) = _voteRows[i];
            bool used = i < vote.Options.Count;
            label.GetParent<Control>().Visible = used;
            if (!used) continue;
            label.Text = $"{i + 1}. {vote.Options[i]}  ({vote.GetTally(i)})";
            label.AddThemeColorOverride("font_color", !vote.IsOpen && vote.WinnerIndex == i ? UiKit.Accent : Colors.White);
            bar.Value = vote.GetShare(i);
        }
    }

    // ---- pause ----

    private void BuildPausePanel(Control root)
    {
        _pausePanel = new PanelContainer { Visible = false };
        UiKit.Place(_pausePanel, Control.LayoutPreset.Center, new Vector2(-220, -200), new Vector2(440, 0));
        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", 14);
        box.AddChild(UiKit.Label("PAUSED", 48, UiKit.Accent, HorizontalAlignment.Center));
        box.AddChild(UiKit.Button("Resume", () => ResumePressed?.Invoke()));
        box.AddChild(UiKit.Button("Restart race", () => RestartPressed?.Invoke()));
        box.AddChild(UiKit.Button("Quit to menu", () => QuitPressed?.Invoke()));
        _pausePanel.AddChild(box);
        root.AddChild(_pausePanel);
    }

    public void ShowPause(bool show)
    {
        _pausePanel.Visible = show;
        if (show) _pausePanel.GetChild(0).GetChild<Button>(1).GrabFocus();
    }

    // ---- results ----

    private void BuildResultsPanel(Control root)
    {
        _resultsPanel = new PanelContainer { Visible = false };
        UiKit.Place(_resultsPanel, Control.LayoutPreset.Center, new Vector2(-380, -380), new Vector2(760, 0));
        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", 8);
        box.AddChild(UiKit.Label("RESULTS", 56, UiKit.Accent, HorizontalAlignment.Center));
        _resultsList = new VBoxContainer();
        box.AddChild(_resultsList);
        _resultsCountdown = UiKit.Label("", 22, new Color("adb5bd"), HorizontalAlignment.Center);
        box.AddChild(_resultsCountdown);
        box.AddChild(UiKit.Button("Continue to track vote", () => ContinuePressed?.Invoke()));
        _resultsPanel.AddChild(box);
        root.AddChild(_resultsPanel);
    }

    public void ShowResults(IReadOnlyList<RaceResult> results)
    {
        foreach (var child in _resultsList.GetChildren()) child.QueueFree();
        foreach (var r in results)
        {
            string time = r.Time is { } t ? UiKit.FormatTime(t) : "DNF";
            string tag = r.Platform is { } p ? $"  [{p}]" : "";
            var color = r.IsPlayer ? UiKit.Accent : r.Platform is { } pl ? StreamHub.PlatformColor(pl).Lightened(0.3f) : Colors.White;
            var row = new HBoxContainer();
            var main = UiKit.Label($"{UiKit.Ordinal(r.Place),-5} {r.Name}{tag}   {time}", 28, color);
            main.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            row.AddChild(main);
            if (r.Note.Length > 0) row.AddChild(UiKit.Label(r.Note, 22, r.Note.Contains('⬆') ? new Color("69db7c") : new Color("a5d8ff"), HorizontalAlignment.Right));
            _resultsList.AddChild(row);
        }
        _resultsPanel.Visible = true;
        _votePanel.Visible = false;
        _resultsPanel.GetChild(0).GetChild<Button>(3).GrabFocus();
    }

    public void SetResultsCountdown(double seconds) =>
        _resultsCountdown.Text = $"Track vote starts in {Mathf.CeilToInt((float)seconds)}s";
}
