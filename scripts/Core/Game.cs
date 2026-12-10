using System;
using System.Collections.Generic;
using CXRacers.Streaming;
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

    public override void _EnterTree()
    {
        Instance = this;
        ProcessMode = ProcessModeEnum.Always;
        Settings = GameSettings.Load();
        InputSetup.RegisterActions();
        Audio.Sfx.EnsureBus(Settings.SfxVolume);
    }

    public override void _Ready()
    {
        StreamHub.Instance.ChatReceived += OnChat;
        StreamHub.Instance.ConnectFromSettings(Settings);
    }

    public override void _ExitTree()
    {
        if (StreamHub.Instance != null) StreamHub.Instance.ChatReceived -= OnChat;
        if (Instance == this) Instance = null;
    }

    private void OnChat(ChatMessage msg)
    {
        if (!Settings.ViewerJoinEnabled || !ChatCommands.IsCommand(msg.Text, "join", out _)) return;
        if (Roster.Exists(r => r.VoterKey == msg.VoterKey) || Roster.Count >= MaxRoster) return;
        var racer = new ViewerRacer(Sanitize(msg.DisplayName), msg.Platform, msg.VoterKey);
        Roster.Add(racer);
        ViewerJoined?.Invoke(racer);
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

    private static string Sanitize(string name)
    {
        name = (name ?? "viewer").Trim();
        if (name.Length > 18) name = name[..18];
        return name.Length == 0 ? "viewer" : name;
    }
}
