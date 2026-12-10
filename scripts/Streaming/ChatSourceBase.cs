using System;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace CXRacers.Streaming;

/// <summary>
/// Runs a connection loop on a background task with exponential-backoff reconnects.
/// Subclasses implement one connected session in <see cref="RunSessionAsync"/>.
/// </summary>
public abstract class ChatSourceBase : IChatSource
{
    private CancellationTokenSource _cts;
    private Task _loop;

    public abstract ChatPlatform Platform { get; }
    public ConnectionState State { get; private set; } = ConnectionState.Disconnected;
    public string StatusText { get; private set; } = "Not connected";

    public event Action<ChatMessage> MessageReceived;
    public event Action<ConnectionState, string> StateChanged;

    public void Start()
    {
        if (_cts != null) return;
        _cts = new CancellationTokenSource();
        var token = _cts.Token;
        _loop = Task.Run(() => RunLoopAsync(token));
    }

    public void Stop()
    {
        var cts = _cts;
        if (cts == null) return;
        _cts = null;
        cts.Cancel();
        // Don't block the game thread waiting for sockets to close.
        _loop?.ContinueWith(_ => cts.Dispose(), TaskScheduler.Default);
    }

    public void Dispose() => Stop();

    protected abstract Task RunSessionAsync(CancellationToken ct);

    protected void SetState(ConnectionState state, string text)
    {
        State = state;
        StatusText = text;
        StateChanged?.Invoke(state, text);
    }

    protected void Emit(ChatMessage message)
    {
        if (message != null && !string.IsNullOrWhiteSpace(message.Text))
            MessageReceived?.Invoke(message);
    }

    private async Task RunLoopAsync(CancellationToken ct)
    {
        var delay = TimeSpan.FromSeconds(2);
        while (!ct.IsCancellationRequested)
        {
            try
            {
                SetState(ConnectionState.Connecting, "Connecting...");
                await RunSessionAsync(ct).ConfigureAwait(false);
                delay = TimeSpan.FromSeconds(2);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch (ChatConfigException e)
            {
                SetState(ConnectionState.Error, e.Message);
                return; // retrying won't help
            }
            catch (Exception e)
            {
                SetState(ConnectionState.Error, e.Message);
            }

            if (ct.IsCancellationRequested) break;
            SetState(ConnectionState.Connecting, $"Reconnecting in {delay.TotalSeconds:0}s...");
            try { await Task.Delay(delay, ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { break; }
            delay = TimeSpan.FromSeconds(Math.Min(delay.TotalSeconds * 2, 60));
        }
        SetState(ConnectionState.Disconnected, "Disconnected");
    }

    // ---- WebSocket helpers shared by Twitch and Kick ----

    protected static async Task<string> ReceiveTextAsync(ClientWebSocket ws, CancellationToken ct)
    {
        var buffer = new byte[16 * 1024];
        var sb = new StringBuilder();
        while (true)
        {
            var result = await ws.ReceiveAsync(new ArraySegment<byte>(buffer), ct).ConfigureAwait(false);
            if (result.MessageType == WebSocketMessageType.Close) return null;
            sb.Append(Encoding.UTF8.GetString(buffer, 0, result.Count));
            if (result.EndOfMessage) return sb.ToString();
        }
    }

    protected static Task SendTextAsync(ClientWebSocket ws, string text, CancellationToken ct) =>
        ws.SendAsync(new ArraySegment<byte>(Encoding.UTF8.GetBytes(text)), WebSocketMessageType.Text, true, ct);
}
