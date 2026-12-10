using System;
using System.Net.Http;
using System.Net.WebSockets;
using System.Threading;
using System.Threading.Tasks;

namespace CXRacers.Streaming;

/// <summary>
/// Reads Kick chat through the Pusher WebSocket that kick.com's own web player uses.
///
/// Kick's official public API only delivers chat via webhooks (it needs a public HTTPS
/// server), which a game running on a streamer's PC doesn't have. The Pusher feed is
/// unofficial, so the app key and cluster are configurable in Settings in case Kick
/// changes them. See docs/STREAMING.md.
/// </summary>
public sealed class KickChatSource : ChatSourceBase
{
    private static readonly HttpClient Http = CreateHttp();

    private readonly string _slug;
    private readonly string _pusherKey;
    private readonly string _pusherCluster;
    private long _chatroomId;

    public KickChatSource(string channel, long chatroomId, string pusherKey, string pusherCluster)
    {
        _slug = KickParser.NormalizeSlug(channel);
        _chatroomId = chatroomId;
        _pusherKey = string.IsNullOrWhiteSpace(pusherKey) ? "32cbd69e4b950bf97679" : pusherKey.Trim();
        _pusherCluster = string.IsNullOrWhiteSpace(pusherCluster) ? "us2" : pusherCluster.Trim();
    }

    public override ChatPlatform Platform => ChatPlatform.Kick;

    /// <summary>The resolved chatroom id (useful to save back into settings).</summary>
    public long ChatroomId => _chatroomId;

    protected override async Task RunSessionAsync(CancellationToken ct)
    {
        if (_chatroomId <= 0)
        {
            if (string.IsNullOrEmpty(_slug))
                throw new ChatConfigException("Enter a Kick channel name (or chatroom ID) in Settings.");
            SetState(ConnectionState.Connecting, $"Looking up chatroom for '{_slug}'...");
            _chatroomId = await LookupChatroomIdAsync(_slug, ct).ConfigureAwait(false);
        }

        using var ws = new ClientWebSocket();
        var uri = new Uri($"wss://ws-{_pusherCluster}.pusher.com/app/{_pusherKey}?protocol=7&client=js&version=8.4.0&flash=false");
        SetState(ConnectionState.Connecting, $"Connecting to Kick chat server (ws-{_pusherCluster}.pusher.com)...");
        await ConnectWithTimeoutAsync(ws, uri, ct).ConfigureAwait(false);

        bool subscribed = false;
        while (ws.State == WebSocketState.Open && !ct.IsCancellationRequested)
        {
            // Pusher pings at least every 2 minutes; before subscribing, answers come within seconds.
            string frame = await ReceiveWithTimeoutAsync(ws, TimeSpan.FromSeconds(subscribed ? 180 : 15), ct).ConfigureAwait(false);
            if (frame == null) return;
            if (!KickParser.TryParseFrame(frame, out var evt, out _, out var data)) continue;

            switch (evt)
            {
                case "pusher:connection_established":
                    SetState(ConnectionState.Connecting, $"Joining chatroom {_chatroomId}...");
                    await SendTextAsync(ws, KickParser.SubscribeFrame(_chatroomId), ct).ConfigureAwait(false);
                    break;
                case "pusher_internal:subscription_succeeded":
                    subscribed = true;
                    SetState(ConnectionState.Connected, $"Reading {(_slug.Length > 0 ? _slug : "chatroom " + _chatroomId)}");
                    break;
                case "pusher:ping":
                    await SendTextAsync(ws, "{\"event\":\"pusher:pong\",\"data\":{}}", ct).ConfigureAwait(false);
                    break;
                case "pusher:error":
                    var (code, message) = KickParser.ParsePusherError(data);
                    // 4000-4099: the connection is refused for good (e.g. 4001 = key not in this cluster).
                    if (code is >= 4000 and < 4100)
                        throw new ChatConfigException(
                            $"Kick's chat server rejected the Pusher key/cluster ({code}: {message}). " +
                            "Kick has probably changed them; see docs/STREAMING.md for how to find the current values.");
                    throw new InvalidOperationException($"Kick chat server error {code}: {message}");
                case KickParser.ChatMessageEvent:
                    Emit(KickParser.ParseChatMessage(data));
                    break;
            }
        }
    }

    private static async Task<long> LookupChatroomIdAsync(string slug, CancellationToken ct)
    {
        try
        {
            using var response = await Http.GetAsync($"https://kick.com/api/v2/channels/{Uri.EscapeDataString(slug)}", ct)
                .ConfigureAwait(false);
            if ((int)response.StatusCode == 404)
                throw new ChatConfigException($"Kick channel '{slug}' was not found.");
            if (response.IsSuccessStatusCode)
            {
                long id = KickParser.ParseChatroomId(await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
                if (id > 0) return id;
            }
        }
        catch (HttpRequestException) { }

        throw new ChatConfigException(
            "Couldn't look up the Kick chatroom ID automatically (kick.com may be blocking the request). " +
            "Open https://kick.com/api/v2/channels/" + slug + " in a browser, copy chatroom.id and paste it into Settings.");
    }

    private static HttpClient CreateHttp()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) CXRacers/0.1");
        http.DefaultRequestHeaders.Accept.ParseAdd("application/json");
        return http;
    }
}
