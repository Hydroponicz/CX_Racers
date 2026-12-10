using System;
using System.Threading;
using System.Threading.Tasks;

namespace CXRacers.Streaming;

/// <summary>
/// Kick chat through the CX Racers relay, plus the game's announcements through the app's Kick
/// bot once the streamer has connected it.
///
/// Kick's official API only delivers chat as webhooks to a public HTTPS server, which a game on a
/// streamer's PC doesn't have. The relay receives those webhooks for every channel that is playing
/// and forwards each channel's chat to its games.
/// </summary>
public sealed class KickChatSource : RelayChatSource, IChatAnnouncer
{
    private readonly string _slug;
    private readonly string _botKey;
    private volatile bool _botLinked;
    private string _channelText = "";
    private string _botText = "";

    /// <param name="botKey">The game's secret for the bot link; empty disables the bot.</param>
    /// <param name="relayUrls">Relays to try in order; the first one that answers is used.</param>
    public KickChatSource(string channel, string botKey, params string[] relayUrls) : base(relayUrls)
    {
        _slug = KickParser.NormalizeSlug(channel);
        _botKey = botKey ?? "";
    }

    public override ChatPlatform Platform => ChatPlatform.Kick;
    protected override string Target => _slug;
    protected override string MissingTargetMessage => "Enter your Kick channel name in Settings.";
    protected override Uri BuildUri(string relayUrl) => KickParser.BuildRelayUri(relayUrl, _slug);

    /// <summary>True while the bot is connected for this channel and the relay accepted this game's key.</summary>
    public bool CanAnnounce => _botLinked && IsOpen;

    public void Announce(string text) => SendInBackground(KickParser.SayFrame(text));

    /// <summary>Disconnects the bot from the channel (the relay forgets and revokes its Kick token).</summary>
    public void UnlinkBot() => SendInBackground(KickParser.UnlinkFrame);

    protected override void Joined(string what)
    {
        _channelText = $"Reading {(what.Length > 0 ? what : _slug)}";
        _botText = "";
        UpdateStatus();
    }

    protected override Task OnJoinedAsync(CancellationToken ct) =>
        _botKey.Length > 0 ? SendNowAsync(KickParser.AuthFrame(_botKey), ct) : Task.CompletedTask;

    protected override void OnRelayMessage(KickParser.RelayMessage msg)
    {
        if (msg.Type != "bot") return;
        _botLinked = msg.Linked;
        _botText = msg.Linked ? $"bot posts as CX Racers ({msg.Text})" : "bot not connected";
        UpdateStatus();
    }

    protected override void OnDisconnected() => _botLinked = false;

    private void UpdateStatus() =>
        SetState(ConnectionState.Connected, _botText.Length > 0 ? $"{_channelText}  •  {_botText}" : _channelText);
}
