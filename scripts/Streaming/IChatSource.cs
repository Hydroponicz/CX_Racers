using System;

namespace CXRacers.Streaming;

/// <summary>A live chat connection. Events are raised on a background thread.</summary>
public interface IChatSource : IDisposable
{
    ChatPlatform Platform { get; }
    ConnectionState State { get; }
    string StatusText { get; }

    event Action<ChatMessage> MessageReceived;
    event Action<ConnectionState, string> StateChanged;

    void Start();
    void Stop();
}

/// <summary>A configuration problem that retrying will not fix (bad channel, missing key, chat ended...).</summary>
public sealed class ChatConfigException : Exception
{
    public ChatConfigException(string message) : base(message) { }
}
