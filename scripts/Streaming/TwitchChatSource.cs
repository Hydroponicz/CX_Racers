using System;
using System.Net.WebSockets;
using System.Threading;
using System.Threading.Tasks;

namespace CXRacers.Streaming;

/// <summary>
/// Reads Twitch chat anonymously over IRC-on-WebSocket. No OAuth token is needed to
/// read chat, which is all the game needs for voting.
/// </summary>
public sealed class TwitchChatSource : ChatSourceBase
{
    private const string Endpoint = "wss://irc-ws.chat.twitch.tv:443";
    private readonly string _channel;

    public TwitchChatSource(string channel)
    {
        _channel = (channel ?? "").Trim().TrimStart('#').ToLowerInvariant();
        // Accept a pasted URL like https://twitch.tv/somechannel
        int slash = _channel.LastIndexOf('/');
        if (slash >= 0) _channel = _channel[(slash + 1)..];
    }

    public override ChatPlatform Platform => ChatPlatform.Twitch;

    protected override async Task RunSessionAsync(CancellationToken ct)
    {
        if (string.IsNullOrEmpty(_channel))
            throw new ChatConfigException("Enter a Twitch channel name in Settings.");

        using var ws = new ClientWebSocket();
        await ConnectWithTimeoutAsync(ws, new Uri(Endpoint), ct).ConfigureAwait(false);

        await SendTextAsync(ws, "CAP REQ :twitch.tv/tags twitch.tv/commands", ct).ConfigureAwait(false);
        await SendTextAsync(ws, "PASS SCHMOOPIIE", ct).ConfigureAwait(false);
        await SendTextAsync(ws, $"NICK justinfan{Random.Shared.Next(10000, 99999)}", ct).ConfigureAwait(false);
        await SendTextAsync(ws, $"JOIN #{_channel}", ct).ConfigureAwait(false);

        while (ws.State == WebSocketState.Open && !ct.IsCancellationRequested)
        {
            // Twitch sends PING about every 5 minutes.
            string frame = await ReceiveWithTimeoutAsync(ws, TimeSpan.FromMinutes(7), ct).ConfigureAwait(false);
            if (frame == null) return; // server closed; base class reconnects

            foreach (var line in frame.Split("\r\n", StringSplitOptions.RemoveEmptyEntries))
            {
                var irc = IrcMessage.Parse(line);
                if (irc == null) continue;
                switch (irc.Command)
                {
                    case "PING":
                        await SendTextAsync(ws, "PONG :" + irc.Trailing, ct).ConfigureAwait(false);
                        break;
                    case "ROOMSTATE":
                        SetState(ConnectionState.Connected, $"Reading #{_channel}");
                        break;
                    case "RECONNECT":
                        return;
                    case "NOTICE" when irc.Trailing.Contains("does not exist", StringComparison.OrdinalIgnoreCase):
                        throw new ChatConfigException($"Twitch channel '{_channel}' does not exist.");
                    case "PRIVMSG":
                        Emit(TwitchParser.ToChatMessage(irc));
                        break;
                }
            }
        }
    }
}
