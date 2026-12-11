using System;
using System.Collections.Generic;
using System.Linq;
using CXRacers.Core;
using CXRacers.Streaming;
using CXRacers.Tracks;
using CXRacers.Voting;
using Godot;

namespace CXRacers.UI;

/// <summary>
/// Chat votes on the next track. Viewers type 1..N (or !vote N). The streamer can press
/// number keys to cast their own vote, click a card to pick it outright, or end the vote early.
/// </summary>
public partial class MapVoteScreen : Control
{
    public event Action<TrackDefinition> TrackChosen;
    public event Action BackPressed;

    private string _excludeId;
    private List<TrackDefinition> _options;
    private VoteSession _vote;
    private readonly List<(PanelContainer Card, Label Votes, ProgressBar Bar)> _cards = new();
    private Label _timer, _roster;
    private RichTextLabel _feed;
    private readonly Queue<string> _feedLines = new();
    private double _afterClose = -1;

    /// <param name="excludeTrackId">The track just raced, left out of the vote when there are enough others.</param>
    public void Setup(string excludeTrackId) => _excludeId = excludeTrackId;

    public override void _Ready()
    {
        var settings = Game.Instance.Settings;
        var rng = Game.Instance.Rng;
        var pool = TrackLibrary.All.Where(t => t.Id != _excludeId).ToList();
        if (pool.Count < 2) pool = TrackLibrary.All.ToList();
        _options = pool.OrderBy(_ => rng.Next()).Take(settings.MapVoteOptions).ToList();
        _vote = new VoteSession(_options.Select(t => t.Name), settings.MapVoteSeconds);

        UiKit.FullRect(this);
        Theme = UiKit.Theme;
        AddChild(UiKit.FullRect(new ColorRect { Color = new Color("14161f") }));

        var margin = UiKit.FullRect(new MarginContainer());
        foreach (var side in new[] { "left", "right", "top", "bottom" }) margin.AddThemeConstantOverride("margin_" + side, 60);
        AddChild(margin);
        var column = new VBoxContainer();
        column.AddThemeConstantOverride("separation", 20);
        margin.AddChild(column);

        column.AddChild(UiKit.Label("NEXT TRACK — CHAT DECIDES", 64, UiKit.Accent, HorizontalAlignment.Center));
        string howTo = StreamHub.Instance.AnyConnected
            ? $"Type 1-{_options.Count} in chat to vote  •  type !join to drive a kart in the next race"
            : "No chat connected: press 1-" + _options.Count + " or click a track (connect chat in Settings)";
        column.AddChild(UiKit.Label(howTo, 26, new Color("ced4da"), HorizontalAlignment.Center));
        if (Game.Instance.AutoMode)
            column.AddChild(UiKit.Label("🤖 AUTO MODE: races run by themselves  •  Back stops auto mode", 24, new Color("69db7c"), HorizontalAlignment.Center));
        _timer = UiKit.Label("", 36, Colors.White, HorizontalAlignment.Center);
        column.AddChild(_timer);

        var cards = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center, SizeFlagsVertical = SizeFlags.ExpandFill };
        cards.AddThemeConstantOverride("separation", 24);
        column.AddChild(cards);
        for (int i = 0; i < _options.Count; i++) cards.AddChild(BuildCard(i));

        var bottom = new HBoxContainer();
        bottom.AddThemeConstantOverride("separation", 24);
        column.AddChild(bottom);

        _feed = new RichTextLabel { BbcodeEnabled = true, ScrollFollowing = true, CustomMinimumSize = new Vector2(700, 170), SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _feed.AddThemeFontSizeOverride("normal_font_size", 20);
        bottom.AddChild(_feed);

        var right = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _roster = UiKit.Label("", 20, new Color("ced4da"));
        _roster.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        right.AddChild(_roster);
        var buttons = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.End };
        buttons.AddThemeConstantOverride("separation", 16);
        buttons.AddChild(UiKit.Button("End vote now", CloseVote, 240));
        buttons.AddChild(UiKit.Button("+15s", () => _vote.Extend(15), 120));
        buttons.AddChild(UiKit.Button("Back", () => BackPressed?.Invoke(), 160));
        right.AddChild(buttons);
        bottom.AddChild(right);

        StreamHub.Instance.ChatReceived += OnChat;
        Game.Instance.Notice += AddFeed;
        Game.Instance.ViewerJoined += OnViewerJoined;
        RefreshRoster();
        Refresh();
        StreamHub.Instance.Announce(Announcements.TrackVote(_options.Select(t => t.Name).ToList(), settings.MapVoteSeconds, settings.ViewerJoinEnabled));
    }

    public override void _ExitTree()
    {
        if (StreamHub.Instance != null) StreamHub.Instance.ChatReceived -= OnChat;
        if (Game.Instance != null) Game.Instance.Notice -= AddFeed;
        if (Game.Instance != null) Game.Instance.ViewerJoined -= OnViewerJoined;
    }

    private PanelContainer BuildCard(int index)
    {
        var track = _options[index];
        var card = new PanelContainer { CustomMinimumSize = new Vector2(400, 380), MouseDefaultCursorShape = CursorShape.PointingHand };
        card.AddThemeStyleboxOverride("panel", CardStyle(track, false));
        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", 10);
        box.AddChild(UiKit.Label((index + 1).ToString(), 96, UiKit.Accent, HorizontalAlignment.Center));
        box.AddChild(UiKit.Label(track.Name, 34, Colors.White, HorizontalAlignment.Center));
        var desc = UiKit.Label(track.Description, 20, new Color("ced4da"), HorizontalAlignment.Center);
        desc.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        box.AddChild(desc);
        box.AddChild(new Control { SizeFlagsVertical = SizeFlags.ExpandFill });
        var bar = new ProgressBar { MinValue = 0, MaxValue = 1, ShowPercentage = false, CustomMinimumSize = new Vector2(0, 26) };
        box.AddChild(bar);
        var votes = UiKit.Label("0 votes", 24, Colors.White, HorizontalAlignment.Center);
        box.AddChild(votes);
        card.AddChild(box);

        card.GuiInput += e =>
        {
            if (e is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left } && _vote.IsOpen)
            {
                _vote.ForceWinner(index); // streamer pick overrides chat
                AddFeed($"[color=#ffd43b]Streamer picked {UiKit.EscapeBbcode(track.Name)}[/color]");
                OnVoteClosed(streamerPick: true);
            }
        };
        _cards.Add((card, votes, bar));
        return card;
    }

    private static StyleBoxFlat CardStyle(TrackDefinition track, bool winner)
    {
        var style = UiKit.PanelStyle(track.SkyTop.Darkened(0.45f));
        style.BorderColor = winner ? UiKit.Accent : track.WallColor.Darkened(0.2f);
        style.SetBorderWidthAll(winner ? 8 : 3);
        return style;
    }

    public override void _Process(double delta)
    {
        if (_vote.IsOpen)
        {
            if (_vote.Tick(delta, Game.Instance.Rng)) OnVoteClosed();
            Refresh();
            return;
        }
        if (_afterClose >= 0)
        {
            _afterClose -= delta;
            if (_afterClose < 0) TrackChosen?.Invoke(_options[_vote.WinnerIndex]);
        }
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (e is not InputEventKey { Pressed: true, Echo: false } key) return;
        int n = (int)(key.Keycode - Key.Key0);
        if (n < 1 || n > _options.Count) n = (int)(key.Keycode - Key.Kp0);
        if (n >= 1 && n <= _options.Count && _vote.IsOpen)
        {
            StreamHub.Instance.InjectLocal("streamer: " + n);
            GetViewport().SetInputAsHandled();
        }
    }

    private void OnChat(ChatMessage msg)
    {
        if (!_vote.IsOpen) return;
        int choice = ChatCommands.ParseVote(msg.Text, _options.Count);
        if (choice == 0 || !_vote.Submit(msg.VoterKey, choice - 1)) return;
        Game.Instance.AwardVote(_vote, msg, Progression.XpRules.TrackVote);
        string color = StreamHub.PlatformColor(msg.Platform).ToHtml(false);
        AddFeed($"[color=#{color}]■[/color] {UiKit.EscapeBbcode(msg.DisplayName)} voted [b]{choice}[/b]");
    }

    private void OnViewerJoined(ViewerRacer racer)
    {
        AddFeed($"[color=#ffd43b]★ {UiKit.EscapeBbcode(racer.Name)} joined the race queue[/color]");
        RefreshRoster();
    }

    private void CloseVote()
    {
        if (!_vote.IsOpen) return;
        _vote.Close(Game.Instance.Rng);
        OnVoteClosed();
    }

    private void OnVoteClosed(bool streamerPick = false)
    {
        Refresh();
        int w = _vote.WinnerIndex;
        StreamHub.Instance.Announce(Announcements.TrackWinner(_options[w].Name, _vote.GetTally(w), _vote.TotalVotes, streamerPick));
        _cards[w].Card.AddThemeStyleboxOverride("panel", CardStyle(_options[w], true));
        _timer.Text = $"{_options[w].Name} wins!" + (_vote.TotalVotes == 0 ? " (no votes, random pick)" : "");
        _timer.AddThemeColorOverride("font_color", UiKit.Accent);
        _afterClose = 2.5;
    }

    private void Refresh()
    {
        if (_vote.IsOpen) _timer.Text = $"{Mathf.CeilToInt((float)_vote.Remaining)}s left  •  {_vote.TotalVotes} votes";
        for (int i = 0; i < _cards.Count; i++)
        {
            int tally = _vote.GetTally(i);
            _cards[i].Votes.Text = $"{tally} vote{(tally == 1 ? "" : "s")}  ({_vote.GetShare(i) * 100:0}%)";
            _cards[i].Bar.Value = _vote.GetShare(i);
        }
    }

    private void RefreshRoster()
    {
        var roster = Game.Instance.Roster;
        int seats = Game.Instance.Settings.AiCount;
        _roster.Text = roster.Count == 0
            ? "No viewers queued yet. Chat can type !join to drive a kart, then boost during the race."
            : $"Racing next ({Math.Min(seats, roster.Count)}/{seats} seats): " + string.Join(", ", roster.Take(seats).Select(r => r.Name)) +
              (roster.Count > seats ? $"  (+{roster.Count - seats} waiting)" : "");
    }

    private void AddFeed(string line)
    {
        _feedLines.Enqueue(line);
        while (_feedLines.Count > 7) _feedLines.Dequeue();
        _feed.Text = string.Join("\n", _feedLines);
    }
}
