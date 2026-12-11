using System;
using Godot;

namespace CXRacers.Core;

/// <summary>User settings, persisted to user://settings.cfg.</summary>
public sealed class GameSettings
{
    private const string Path = "user://settings.cfg";

    // Player / race
    public string PlayerName = "Streamer";
    public int Laps = 3;
    public int AiCount = 7;
    /// <summary>Sound effects volume, 0-100.</summary>
    public int SfxVolume = 70;
    /// <summary>Items, item boxes and ramps on the track.</summary>
    public bool ItemsEnabled = true;
    /// <summary>Roster racer the streamer drives (id from data/racers.json, blank = their own kart).</summary>
    public string PlayerRacer = "";
    /// <summary>Fill the AI karts with roster racers instead of generic bots.</summary>
    public bool RosterOpponents = true;

    // Chat features
    public int MapVoteSeconds = 30;
    public int MapVoteOptions = 3;
    public bool ChaosEnabled = true;
    public int ChaosIntervalSeconds = 45;
    public int ChaosVoteSeconds = 15;
    public bool ViewerJoinEnabled = true;
    public bool ShowChatFeed = true;
    /// <summary>Seconds a viewer driving a kart must wait between "boost"s (0 = once per race).</summary>
    public int ViewerBoostCooldown = 20;

    // Twitch
    public bool TwitchEnabled;
    public string TwitchChannel = "";

    // Kick
    public bool KickEnabled;
    public string KickChannel = "";
    /// <summary>
    /// Optional custom Kick relay (server/kick-relay). Blank = the official CX Racers relays below,
    /// so streamers only need to enter their channel name.
    /// </summary>
    public string KickRelayUrl = "";

    /// <summary>Official relays, tried in order (custom domain first, Railway's own address as fallback).</summary>
    public static readonly string[] DefaultKickRelayUrls =
    {
        "https://kick.hydroponicz.wtf",
        "https://cxracers-production.up.railway.app",
    };

    /// <summary>Secret that proves to the relay this game owns the channel's bot link. Never show it.</summary>
    public string KickBotKey = "";
    /// <summary>Post track votes, chaos votes and results in Kick chat (once the bot is connected).</summary>
    public bool KickBotAnnounce = true;

    public string[] KickRelayUrls =>
        string.IsNullOrWhiteSpace(KickRelayUrl) ? DefaultKickRelayUrls : new[] { KickRelayUrl.Trim() };

    // YouTube
    public bool YouTubeEnabled;
    /// <summary>Channel (@handle) or live stream link. Read through the relay unless an own API key is set.</summary>
    public string YouTubeTarget = "";
    /// <summary>Optional own YouTube Data API key: reads chat directly, using the streamer's own quota.</summary>
    public string YouTubeApiKey = "";
    public string YouTubeVideo = "";
    public string YouTubeChannelId = "";
    public double YouTubeMinPollSeconds = 8;

    public static GameSettings Load()
    {
        var s = new GameSettings();
        var cfg = new ConfigFile();
        if (cfg.Load(Path) != Error.Ok) return s;

        s.PlayerName = (string)cfg.GetValue("race", "player_name", s.PlayerName);
        s.Laps = (int)cfg.GetValue("race", "laps", s.Laps);
        s.AiCount = (int)cfg.GetValue("race", "ai_count", s.AiCount);
        s.SfxVolume = (int)cfg.GetValue("race", "sfx_volume", s.SfxVolume);
        s.ItemsEnabled = (bool)cfg.GetValue("race", "items_enabled", s.ItemsEnabled);
        s.PlayerRacer = (string)cfg.GetValue("race", "player_racer", s.PlayerRacer);
        s.RosterOpponents = (bool)cfg.GetValue("race", "roster_opponents", s.RosterOpponents);

        s.MapVoteSeconds = (int)cfg.GetValue("chat", "map_vote_seconds", s.MapVoteSeconds);
        s.MapVoteOptions = (int)cfg.GetValue("chat", "map_vote_options", s.MapVoteOptions);
        s.ChaosEnabled = (bool)cfg.GetValue("chat", "chaos_enabled", s.ChaosEnabled);
        s.ChaosIntervalSeconds = (int)cfg.GetValue("chat", "chaos_interval_seconds", s.ChaosIntervalSeconds);
        s.ChaosVoteSeconds = (int)cfg.GetValue("chat", "chaos_vote_seconds", s.ChaosVoteSeconds);
        s.ViewerJoinEnabled = (bool)cfg.GetValue("chat", "viewer_join_enabled", s.ViewerJoinEnabled);
        s.ShowChatFeed = (bool)cfg.GetValue("chat", "show_chat_feed", s.ShowChatFeed);
        s.ViewerBoostCooldown = (int)cfg.GetValue("chat", "viewer_boost_cooldown", s.ViewerBoostCooldown);

        s.TwitchEnabled = (bool)cfg.GetValue("twitch", "enabled", s.TwitchEnabled);
        s.TwitchChannel = (string)cfg.GetValue("twitch", "channel", s.TwitchChannel);

        s.KickEnabled = (bool)cfg.GetValue("kick", "enabled", s.KickEnabled);
        s.KickChannel = (string)cfg.GetValue("kick", "channel", s.KickChannel);
        s.KickRelayUrl = (string)cfg.GetValue("kick", "relay_url", s.KickRelayUrl);
        s.KickBotKey = (string)cfg.GetValue("kick", "bot_key", s.KickBotKey);
        s.KickBotAnnounce = (bool)cfg.GetValue("kick", "bot_announce", s.KickBotAnnounce);

        s.YouTubeEnabled = (bool)cfg.GetValue("youtube", "enabled", s.YouTubeEnabled);
        s.YouTubeTarget = (string)cfg.GetValue("youtube", "target", s.YouTubeTarget);
        s.YouTubeApiKey = (string)cfg.GetValue("youtube", "api_key", s.YouTubeApiKey);
        s.YouTubeVideo = (string)cfg.GetValue("youtube", "video", s.YouTubeVideo);
        s.YouTubeChannelId = (string)cfg.GetValue("youtube", "channel_id", s.YouTubeChannelId);
        s.YouTubeMinPollSeconds = (double)cfg.GetValue("youtube", "min_poll_seconds", s.YouTubeMinPollSeconds);

        s.Clamp();
        // Older settings had separate video and channel-ID fields.
        if (s.YouTubeTarget.Length == 0) s.YouTubeTarget = s.YouTubeVideo.Length > 0 ? s.YouTubeVideo : s.YouTubeChannelId;
        if (s.KickBotKey.Length < 32)
        {
            // First run: create this install's secret for the Kick bot link, and keep it.
            s.KickBotKey = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
            s.Save();
        }
        return s;
    }

    public void Save()
    {
        Clamp();
        var cfg = new ConfigFile();
        cfg.SetValue("race", "player_name", PlayerName);
        cfg.SetValue("race", "laps", Laps);
        cfg.SetValue("race", "ai_count", AiCount);
        cfg.SetValue("race", "sfx_volume", SfxVolume);
        cfg.SetValue("race", "items_enabled", ItemsEnabled);
        cfg.SetValue("race", "player_racer", PlayerRacer);
        cfg.SetValue("race", "roster_opponents", RosterOpponents);

        cfg.SetValue("chat", "map_vote_seconds", MapVoteSeconds);
        cfg.SetValue("chat", "map_vote_options", MapVoteOptions);
        cfg.SetValue("chat", "chaos_enabled", ChaosEnabled);
        cfg.SetValue("chat", "chaos_interval_seconds", ChaosIntervalSeconds);
        cfg.SetValue("chat", "chaos_vote_seconds", ChaosVoteSeconds);
        cfg.SetValue("chat", "viewer_join_enabled", ViewerJoinEnabled);
        cfg.SetValue("chat", "show_chat_feed", ShowChatFeed);
        cfg.SetValue("chat", "viewer_boost_cooldown", ViewerBoostCooldown);

        cfg.SetValue("twitch", "enabled", TwitchEnabled);
        cfg.SetValue("twitch", "channel", TwitchChannel);

        cfg.SetValue("kick", "enabled", KickEnabled);
        cfg.SetValue("kick", "channel", KickChannel);
        cfg.SetValue("kick", "relay_url", KickRelayUrl);
        cfg.SetValue("kick", "bot_key", KickBotKey);
        cfg.SetValue("kick", "bot_announce", KickBotAnnounce);

        // Stored in plain text in the user data folder; see docs/STREAMING.md.
        cfg.SetValue("youtube", "enabled", YouTubeEnabled);
        cfg.SetValue("youtube", "target", YouTubeTarget);
        cfg.SetValue("youtube", "api_key", YouTubeApiKey);
        cfg.SetValue("youtube", "video", YouTubeVideo);
        cfg.SetValue("youtube", "channel_id", YouTubeChannelId);
        cfg.SetValue("youtube", "min_poll_seconds", YouTubeMinPollSeconds);

        var err = cfg.Save(Path);
        if (err != Error.Ok) GD.PushError($"Couldn't save settings: {err}");
    }

    private void Clamp()
    {
        Laps = Mathf.Clamp(Laps, 1, 20);
        AiCount = Mathf.Clamp(AiCount, 0, 11);
        SfxVolume = Mathf.Clamp(SfxVolume, 0, 100);
        MapVoteSeconds = Mathf.Clamp(MapVoteSeconds, 5, 300);
        MapVoteOptions = Mathf.Clamp(MapVoteOptions, 2, 6);
        ChaosIntervalSeconds = Mathf.Clamp(ChaosIntervalSeconds, 15, 600);
        ChaosVoteSeconds = Mathf.Clamp(ChaosVoteSeconds, 5, 120);
        ViewerBoostCooldown = Mathf.Clamp(ViewerBoostCooldown, 0, 120);
        YouTubeMinPollSeconds = Mathf.Clamp(YouTubeMinPollSeconds, 2, 120);
        if (string.IsNullOrWhiteSpace(PlayerName)) PlayerName = "Streamer";
    }
}
