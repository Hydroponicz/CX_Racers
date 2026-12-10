using System;
using System.Linq;
using System.Net.WebSockets;
using System.Threading;
using System.Threading.Tasks;

namespace CXRacers.Streaming;

/// <summary>
/// Reads chat from the CX Racers relay (server/kick-relay) over a WebSocket. The relay holds the
/// platform credentials, so streamers only say which channel to read. Tries each relay address
/// in turn until one answers.
/// </summary>
public abstract class RelayChatSource : ChatSourceBase
{
    private readonly string[] _relayUrls;
    private readonly SemaphoreSlim _sendLock = new(1, 1);
    private int _next; // which relay to try first; moves on when one can't be reached
    private volatile ClientWebSocket _ws;

    protected RelayChatSource(string[] relayUrls) => _relayUrls = relayUrls ?? Array.Empty<string>();

    /// <summary>What to read, as shown in status text (channel name, @handle...). Empty = not configured.</summary>
    protected abstract string Target { get; }
    protected abstract string MissingTargetMessage { get; }
    protected abstract Uri BuildUri(string relayUrl);

    /// <summary>Called once the relay confirms it is reading the chat.</summary>
    protected virtual Task OnJoinedAsync(CancellationToken ct) => Task.CompletedTask;

    /// <summary>Messages other than status/chat/error/ping.</summary>
    protected virtual void OnRelayMessage(KickParser.RelayMessage msg) { }

    protected virtual void OnDisconnected() { }

    protected bool IsOpen => _ws?.State == WebSocketState.Open;

    protected override async Task RunSessionAsync(CancellationToken ct)
    {
        if (string.IsNullOrEmpty(Target)) throw new ChatConfigException(MissingTargetMessage);
        var uris = _relayUrls.Select(BuildUri).Where(u => u != null).ToArray();
        if (uris.Length == 0)
            throw new ChatConfigException("The relay address in Settings isn't valid. Clear it to use the default.");

        using var ws = await ConnectToAnyAsync(uris, ct).ConfigureAwait(false);
        SetState(ConnectionState.Connecting, $"Joining {Target}'s chat...");
        _ws = ws;
        try
        {
            while (ws.State == WebSocketState.Open && !ct.IsCancellationRequested)
            {
                // The relay sends a ping every 30 s; the first reply can take a few seconds (platform API calls).
                string frame = await ReceiveWithTimeoutAsync(ws, TimeSpan.FromSeconds(75), ct).ConfigureAwait(false);
                if (frame == null) return;
                var msg = KickParser.ParseRelayMessage(frame, Platform);
                switch (msg?.Type)
                {
                    case null:
                    case "ping":
                        break;
                    case "status":
                        Joined(msg.Text);
                        await OnJoinedAsync(ct).ConfigureAwait(false);
                        break;
                    case "chat":
                        Emit(msg.Chat);
                        break;
                    case "error":
                        // The relay explains why it refused or stopped (not found, not live, limits...).
                        // Retry later in case it's temporary.
                        throw new InvalidOperationException(msg.Text.Length > 0 ? msg.Text : "The relay refused the connection");
                    default:
                        OnRelayMessage(msg);
                        break;
                }
            }
        }
        finally
        {
            _ws = null;
            OnDisconnected();
        }
    }

    /// <summary>Default status once joined; subclasses can show more.</summary>
    protected virtual void Joined(string what) =>
        SetState(ConnectionState.Connected, $"Reading {(what.Length > 0 ? what : Target)}");

    protected void SendInBackground(string frame)
    {
        var ws = _ws;
        if (ws == null || ws.State != WebSocketState.Open) return;
        _ = Task.Run(async () =>
        {
            try { await SendAsync(ws, frame, CancellationToken.None).ConfigureAwait(false); }
            catch (Exception) { /* the receive loop notices a dead socket and reconnects */ }
        });
    }

    protected Task SendNowAsync(string frame, CancellationToken ct)
    {
        var ws = _ws;
        return ws == null ? Task.CompletedTask : SendAsync(ws, frame, ct);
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
                SetState(ConnectionState.Connecting, $"Connecting to the CX Racers relay ({uris[index].Host})...");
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
            $"Couldn't reach the CX Racers relay ({last?.Message}). Check your internet connection; it retries automatically.", last);
    }
}
