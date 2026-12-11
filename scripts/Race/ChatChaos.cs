using System;
using System.Collections.Generic;
using System.Linq;
using CXRacers.Core;
using CXRacers.Streaming;
using CXRacers.Voting;
using Godot;

namespace CXRacers.Race;

/// <summary>
/// Mid-race chat votes. Every few seconds chat gets 3 random events to vote on;
/// the winner is applied to the race. Add your own by extending <see cref="Events"/>.
/// </summary>
public partial class ChatChaos : Node
{
    private sealed record ChaosEvent(string Name, Action<RaceManager> Apply);

    private static readonly ChaosEvent[] Events =
    [
        new("Turbo Time (everyone boosts)", r => { foreach (var k in r.Karts) k.Boost(2.5f); }),
        new("Oil Spill ahead of the leader", r => r.SpawnOilAheadOfLeader(8)),
        new("Moon Gravity", r => r.SetGravityScale(0.35f, 15)),
        new("Anchor the streamer", r => r.ModifyPlayerSpeed(0.75f, 8)),
        new("Rocket for the streamer", r => r.Player.Boost(3f)),
        new("Spin the leader", r => r.Leader?.Spin(1.4f)),
        new("Slow-mo pack (all but streamer)", r => r.ModifyAiSpeed(0.8f, 8)),
    ];

    private RaceManager _race;
    private GameSettings _settings;
    private VoteSession _vote;
    private List<ChaosEvent> _options;
    private double _untilNextVote;
    private double _resultShowTime;

    public void Setup(RaceManager race)
    {
        _race = race;
        _settings = Game.Instance.Settings;
        _untilNextVote = Math.Max(15, _settings.ChaosIntervalSeconds * 0.5); // first vote comes a bit sooner
    }

    public override void _Ready() => StreamHub.Instance.ChatReceived += OnChat;

    public override void _ExitTree()
    {
        if (StreamHub.Instance != null) StreamHub.Instance.ChatReceived -= OnChat;
    }

    public override void _Process(double delta)
    {
        if (_race == null || !_settings.ChaosEnabled) return;

        if (_vote == null)
        {
            if (!_race.IsRacing) return;
            _untilNextVote -= delta;
            if (_untilNextVote <= 0) StartVote();
            return;
        }

        if (_vote.IsOpen)
        {
            if (_vote.Tick(delta, Game.Instance.Rng)) Resolve();
            _race.Hud.ShowVote(_vote, "CHAT CHAOS VOTE");
            return;
        }

        _resultShowTime -= delta;
        if (_resultShowTime <= 0)
        {
            _vote = null;
            _race.Hud.ShowVote(null, "");
            _untilNextVote = _settings.ChaosIntervalSeconds;
        }
    }

    private void StartVote()
    {
        var rng = Game.Instance.Rng;
        // With nobody at the wheel, events aimed at the streamer make no sense.
        var pool = _race.AutoMode ? Events.Where(e => !e.Name.Contains("streamer")) : Events;
        _options = pool.OrderBy(_ => rng.Next()).Take(3).ToList();
        _vote = new VoteSession(_options.Select(o => o.Name), _settings.ChaosVoteSeconds);
        StreamHub.Instance.Announce(Announcements.ChaosVote(_vote.Options, _settings.ChaosVoteSeconds));
    }

    private void Resolve()
    {
        _resultShowTime = 4;
        if (_vote.TotalVotes == 0 || !_race.IsRacing)
        {
            _race.Hud.Flash("No votes — chaos averted... for now", new Color("adb5bd"));
            if (_race.IsRacing) StreamHub.Instance.Announce(Announcements.ChaosResult(null));
            return;
        }
        var chosen = _options[_vote.WinnerIndex];
        chosen.Apply(_race);
        _race.Hud.Flash($"CHAT CHOSE: {chosen.Name}!", new Color("ff6b6b"), 4);
        StreamHub.Instance.Announce(Announcements.ChaosResult(chosen.Name));
    }

    private void OnChat(ChatMessage msg)
    {
        if (_vote is not { IsOpen: true }) return;
        int choice = ChatCommands.ParseVote(msg.Text, _vote.Options.Count);
        if (choice > 0 && _vote.Submit(msg.VoterKey, choice - 1))
            Game.Instance.AwardVote(_vote, msg, Progression.XpRules.ChaosVote);
    }
}
