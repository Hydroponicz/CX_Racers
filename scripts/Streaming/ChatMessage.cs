namespace CXRacers.Streaming;

/// <summary>Where a chat message came from.</summary>
public enum ChatPlatform
{
    Local,
    Twitch,
    Kick,
    YouTube,
}

public enum ConnectionState
{
    Disconnected,
    Connecting,
    Connected,
    Error,
}

/// <summary>A platform-neutral chat message. Everything in-game consumes this type only.</summary>
public sealed record ChatMessage(
    ChatPlatform Platform,
    string UserId,
    string DisplayName,
    string Text,
    string ColorHex = "",
    bool IsModerator = false,
    bool IsBroadcaster = false,
    bool IsSubscriber = false)
{
    /// <summary>Unique per viewer across platforms; used so each viewer gets one vote.</summary>
    public string VoterKey =>
        $"{Platform}:{(string.IsNullOrEmpty(UserId) ? DisplayName.ToLowerInvariant() : UserId)}";
}
