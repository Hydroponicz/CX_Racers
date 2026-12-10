using System;
using System.Linq;
using System.Net.WebSockets;
using System.Threading;
using System.Threading.Tasks;

namespace CXRacers.Streaming;

/// <summary>
/// Reads Kick chat through the CX Racers Kick relay (server/kick-relay), and posts the game's
/// announcements through the app's Kick bot once the streamer has connected it.
///
/// Kick's official API only delivers chat as webhooks to a public HTTPS server, which a game
/// on a streamer's PC doesn't have. The relay receives those webhooks for every channel that
/// is playing and forwards each channel's chat to its games over a WebSocket. The streamer
/// only enters their channel name; no Kick login or keys are needed to read chat.
/// </summary>
public sealed class KickChatSource : ChatSourceBase, IChatAnnouncer
{
    private readonly string _slug;
    private readonly string[] _relayUrls;
    private readonly string _botKey;
    private readonly SemaphoreSlim _sendLock = new(1, 1);
    private int _next; // which relay to try first; moves on when one can't be reached
    private volatile ClientWebSocket _ws;
    private volatile bool _botLinked;
    private string _channelText = "";
    private string _botText = "";

    /// <param name="botKey">The game's secret for the bot link; empty disables the bot.</param>
    /// <param name="relayUrls">Relays to try in order; the first one that answers is used.</param>
    public KickChatSource(string channel, string botKey, params string[] relayUrls)
    {
        _slug = KickParser.NormalizeSlug(channel);
        _botKey = botKey ?? "";
        _relayUrls = relayUrls ?? Array.Empty<string>();
    }

    public override ChatPlatform Platform => ChatPlatform.Kick;

    /// <summary>True while the bot is connected for this channel and the relay accepted this game's key.</summary>
    public bool CanAnnounce => _botLinked && _ws?.State == WebSocketState.Open;

    public void Announce(string text) => SendInBackground(KickParser.SayFrame(text));

    /// <summary>Disconnects the bot from the channel (the relay forgets and revokes its Kick token).</summary>
    public void UnlinkBot() => SendInBackground(KickParser.UnlinkFrame);

    protected override async Task RunSessionAsync(CancellationToken ct)
    {
        if (string.IsNullOrEmpty(_slug))
            throw new ChatConfigException("Enter your Kick channel name in Settings.");
        var uris = _relayUrls.Select(u => KickParser.BuildRelayUri(u, _slug)).Where(u => u != null).ToArray();
        if (uris.Length == 0)
            throw new ChatConfigException("The Kick relay address in Settings isn't valid. Clear it to use the default.");

        using var ws = await ConnectToAnyAsync(uris, ct).ConfigureAwait(false);
        SetState(ConnectionState.Connecting, $"Subscribing to {_slug}'s chat...");
        _ws = ws;
        _botLinked = false;
        _botText = "";
        try
        {
            while (ws.State == WebSocketState.Open && !ct.IsCancellationRequested)
            {
                // The relay sends a ping every 30 s; the first reply can take a few seconds (Kick API calls).
                string frame = await ReceiveWithTimeoutAsync(ws, TimeSpan.FromSeconds(75), ct).ConfigureAwait(false);
                if (frame == null) return;
                var msg = KickParser.ParseRelayMessage(frame);
                switch (msg?.Type)
                {
                    case "status":
                        _channelText = $"Reading {(msg.Text.Length > 0 ? msg.Text : _slug)}";
                        UpdateStatus();
                        if (_botKey.Length > 0) await SendAsync(ws, KickParser.AuthFrame(_botKey), ct).ConfigureAwait(false);
                        break;
                    case "bot":
                        _botLinked = msg.Linked;
                        _botText = msg.Linked ? $"bot posts as CX Racers ({msg.Text})" : "bot not connected";
                        UpdateStatus();
                        break;
                    case "chat":
                        Emit(msg.Chat);
                        break;
                    case "error":
                        // The relay explains why it refused (unknown channel, limits...). Retry later in case it's temporary.
                        throw new InvalidOperationException(msg.Text.Length > 0 ? msg.Text : "The Kick relay refused the connection");
                }
            }
        }
        finally
        {
            _ws = null;
            _botLinked = false;
        }
    }

    private void UpdateStatus() =>
        SetState(ConnectionState.Connected, _botText.Length > 0 ? $"{_channelText}  •  {_botText}" : _channelText);

    private void SendInBackground(string frame)
    {
        var ws = _ws;
        if (ws == null || ws.State != WebSocketState.Open) return;
        _ = Task.Run(async () =>
        {
            try { await SendAsync(ws, frame, CancellationToken.None).ConfigureAwait(false); }
            catch (Exception) { /* the receive loop notices a dead socket and reconnects */ }
        });
    }

    /// <summary>ClientWebSocket allows only one send at a time.</summary>
    private async Task SendAsync(ClientWebSocket ws, string frame, CancellationToken ct)
    {
        await _sendLock.WaitAsync(ct).ConfigureAwait(false);
        try { await SendTextAsync(ws, frame, ct).ConfigureAwait(false); }
        finally { _sendLock.Release(); }
    }

    /// <summary>Tries each relay once, starting with the last one that worked.</summary>
    private async Task<ClientWebSocket> ConnectToAnyAsync(Uri[] uris, CancellationToken ct)
    {
        Exception last = null;
        for (int attempt = 0; attempt < uris.Length; attempt++)
        {
            int index = (_next + attempt) % uris.Length;
            var ws = new ClientWebSocket();
            try
            {
                SetState(ConnectionState.Connecting, $"Connecting to Kick relay ({uris[index].Host})...");
                await ConnectWithTimeoutAsync(ws, uris[index], ct, seconds: 10).ConfigureAwait(false);
                _next = index;
                return ws;
            }
            catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                ws.Dispose();
                last = e;
            }
        }
        throw new InvalidOperationException(
            $"Couldn't reach the Kick relay ({last?.Message}). Check your internet connection; it retries automatically.", last);
    }
}
