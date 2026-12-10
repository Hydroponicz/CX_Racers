using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using CXRacers.Core;
using Godot;

namespace CXRacers.Streaming;

/// <summary>
/// Autoload that owns all chat connections and delivers their messages on the main thread.
/// Game code subscribes to <see cref="ChatReceived"/> and never touches platform specifics.
/// </summary>
public partial class StreamHub : Node
{
    public static StreamHub Instance { get; private set; }

    private readonly ConcurrentQueue<Action> _mainThread = new();
    private readonly Dictionary<ChatPlatform, IChatSource> _sources = new();
    private readonly Dictionary<ChatPlatform, (ConnectionState State, string Text)> _states = new();

    /// <summary>Raised on the main thread for every chat message from every platform.</summary>
    public event Action<ChatMessage> ChatReceived;

    /// <summary>Raised on the main thread when a platform's connection status changes.</summary>
    public event Action<ChatPlatform, ConnectionState, string> SourceStateChanged;

    public override void _EnterTree()
    {
        Instance = this;
        ProcessMode = ProcessModeEnum.Always; // keep reading chat while the game is paused
    }

    public override void _Process(double delta)
    {
        // Bounded so a chat flood can't stall a frame.
        for (int i = 0; i < 500 && _mainThread.TryDequeue(out var action); i++)
        {
            try { action(); }
            catch (Exception e) { GD.PushError($"StreamHub handler failed: {e}"); }
        }
    }

    public override void _ExitTree()
    {
        foreach (var source in _sources.Values) source.Dispose();
        _sources.Clear();
        if (Instance == this) Instance = null;
    }

    public void ConnectSource(IChatSource source)
    {
        DisconnectSource(source.Platform);
        _sources[source.Platform] = source;
        var platform = source.Platform;
        source.MessageReceived += msg => _mainThread.Enqueue(() => ChatReceived?.Invoke(msg));
        source.StateChanged += (state, text) => _mainThread.Enqueue(() =>
        {
            // Ignore late events from a source that has since been replaced.
            if (!_sources.TryGetValue(platform, out var current) || current != source) return;
            _states[platform] = (state, text);
            SourceStateChanged?.Invoke(platform, state, text);
        });
        source.Start();
    }

    public void DisconnectSource(ChatPlatform platform)
    {
        if (!_sources.Remove(platform, out var source)) return;
        source.Dispose();
        _states[platform] = (ConnectionState.Disconnected, "Disconnected");
        SourceStateChanged?.Invoke(platform, ConnectionState.Disconnected, "Disconnected");
    }

    public (ConnectionState State, string Text) GetState(ChatPlatform platform) =>
        _states.TryGetValue(platform, out var s) ? s : (ConnectionState.Disconnected, "Not connected");

    public bool AnyConnected
    {
        get
        {
            foreach (var s in _states.Values)
                if (s.State == ConnectionState.Connected) return true;
            return false;
        }
    }

    /// <summary>(Re)connects every platform that is enabled in settings.</summary>
    public void ConnectFromSettings(GameSettings s)
    {
        AnnouncementsEnabled = s.KickBotAnnounce;
        if (s.TwitchEnabled) ConnectSource(new TwitchChatSource(s.TwitchChannel));
        else DisconnectSource(ChatPlatform.Twitch);

        if (s.KickEnabled) ConnectSource(new KickChatSource(s.KickChannel, s.KickBotKey, s.KickRelayUrls));
        else DisconnectSource(ChatPlatform.Kick);

        if (s.YouTubeEnabled) ConnectSource(CreateYouTubeSource(s));
        else DisconnectSource(ChatPlatform.YouTube);
    }

    /// <summary>
    /// Through the relay (nothing to set up but the channel), or directly with the streamer's own
    /// API key, which uses their own quota instead of the shared one.
    /// </summary>
    private static IChatSource CreateYouTubeSource(GameSettings s)
    {
        string target = s.YouTubeTarget.Trim();
        if (s.YouTubeApiKey.Trim().Length == 0) return new YouTubeRelaySource(target, s.KickRelayUrls);
        bool isChannelId = target.StartsWith("UC") && target.Length == 24;
        return new YouTubeChatSource(s.YouTubeApiKey, isChannelId ? "" : target, isChannelId ? target : "", s.YouTubeMinPollSeconds);
    }

    /// <summary>Whether <see cref="Announce"/> posts anything (Settings: bot messages).</summary>
    public bool AnnouncementsEnabled { get; set; } = true;

    /// <summary>Posts a message in every chat whose bot is connected (currently Kick).</summary>
    public void Announce(string text)
    {
        if (!AnnouncementsEnabled || string.IsNullOrWhiteSpace(text)) return;
        foreach (var source in _sources.Values)
            if (source is IChatAnnouncer { CanAnnounce: true } announcer) announcer.Announce(text);
    }

    public KickChatSource KickSource => _sources.TryGetValue(ChatPlatform.Kick, out var s) ? s as KickChatSource : null;

    /// <summary>
    /// Injects a fake message for testing without a stream. "name: text" sets the user name,
    /// so you can simulate many viewers voting.
    /// </summary>
    public void InjectLocal(string line)
    {
        if (string.IsNullOrWhiteSpace(line)) return;
        string user = "streamer", text = line.Trim();
        int colon = text.IndexOf(':');
        if (colon > 0 && colon < 24 && !text[..colon].Contains(' '))
        {
            user = text[..colon];
            text = text[(colon + 1)..].Trim();
        }
        ChatReceived?.Invoke(new ChatMessage(ChatPlatform.Local, user.ToLowerInvariant(), user, text, IsBroadcaster: user == "streamer"));
    }

    public static Color PlatformColor(ChatPlatform platform) => platform switch
    {
        ChatPlatform.Twitch => new Color("9146ff"),
        ChatPlatform.Kick => new Color("53fc18"),
        ChatPlatform.YouTube => new Color("ff3b3b"),
        _ => new Color("dddddd"),
    };
}
