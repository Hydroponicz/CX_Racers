using System;
using System.Linq;
using System.Net.WebSockets;
using System.Threading;
using System.Threading.Tasks;

namespace CXRacers.Streaming;

/// <summary>
/// Reads Kick chat through the CX Racers Kick relay (server/kick-relay).
///
/// Kick's official API only delivers chat as webhooks to a public HTTPS server, which a game
/// on a streamer's PC doesn't have. The relay receives those webhooks for every channel that
/// is playing and forwards each channel's chat to its games over a WebSocket. The streamer
/// only enters their channel name; no Kick login or keys are needed in the game.
/// </summary>
public sealed class KickChatSource : ChatSourceBase
{
    private readonly string _slug;
    private readonly string[] _relayUrls;
    private int _next; // which relay to try first; moves on when one can't be reached

    /// <param name="relayUrls">Relays to try in order; the first one that answers is used.</param>
    public KickChatSource(string channel, params string[] relayUrls)
    {
        _slug = KickParser.NormalizeSlug(channel);
        _relayUrls = relayUrls ?? Array.Empty<string>();
    }

    public override ChatPlatform Platform => ChatPlatform.Kick;

    protected override async Task RunSessionAsync(CancellationToken ct)
    {
        if (string.IsNullOrEmpty(_slug))
            throw new ChatConfigException("Enter your Kick channel name in Settings.");
        var uris = _relayUrls.Select(u => KickParser.BuildRelayUri(u, _slug)).Where(u => u != null).ToArray();
        if (uris.Length == 0)
            throw new ChatConfigException("The Kick relay address in Settings isn't valid. Clear it to use the default.");

        using var ws = await ConnectToAnyAsync(uris, ct).ConfigureAwait(false);
        SetState(ConnectionState.Connecting, $"Subscribing to {_slug}'s chat...");

        while (ws.State == WebSocketState.Open && !ct.IsCancellationRequested)
        {
            // The relay sends a ping every 30 s; the first reply can take a few seconds (Kick API calls).
            string frame = await ReceiveWithTimeoutAsync(ws, TimeSpan.FromSeconds(75), ct).ConfigureAwait(false);
            if (frame == null) return;
            var msg = KickParser.ParseRelayMessage(frame);
            switch (msg?.Type)
            {
                case "status":
                    SetState(ConnectionState.Connected, $"Reading {(msg.Text.Length > 0 ? msg.Text : _slug)}");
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
