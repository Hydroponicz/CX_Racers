using System;

namespace CXRacers.Streaming;

/// <summary>
/// YouTube live chat through the CX Racers relay, which reads it with its own API key, so
/// streamers only enter their channel (@handle) or stream link. See server/kick-relay/README.md
/// for the shared quota. Streamers with their own API key can use <see cref="YouTubeChatSource"/> instead.
/// </summary>
public sealed class YouTubeRelaySource : RelayChatSource
{
    private readonly string _target;

    public YouTubeRelaySource(string channelOrLink, params string[] relayUrls) : base(relayUrls) =>
        _target = (channelOrLink ?? "").Trim();

    public override ChatPlatform Platform => ChatPlatform.YouTube;
    protected override string Target => _target;
    protected override string MissingTargetMessage => "Enter your YouTube channel (@handle) or live stream link in Settings.";
    protected override Uri BuildUri(string relayUrl) => KickParser.BuildRelayUri(relayUrl, "/yt/ws", "target", _target);

    protected override void Joined(string videoId) =>
        SetState(ConnectionState.Connected, $"Reading live chat ({(videoId.Length > 0 ? videoId : _target)})");
}
