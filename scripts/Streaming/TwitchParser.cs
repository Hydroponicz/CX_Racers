using System;
using System.Collections.Generic;
using System.Text;

namespace CXRacers.Streaming;

/// <summary>One parsed IRC line (with IRCv3 tags), as sent by Twitch chat.</summary>
public sealed class IrcMessage
{
    public Dictionary<string, string> Tags { get; } = new(StringComparer.Ordinal);
    public string Prefix { get; private set; } = "";
    public string Command { get; private set; } = "";
    public List<string> Params { get; } = new();
    public string Trailing { get; private set; } = "";

    public string Nick
    {
        get
        {
            int bang = Prefix.IndexOf('!');
            return bang > 0 ? Prefix[..bang] : Prefix;
        }
    }

    public static IrcMessage Parse(string line)
    {
        if (string.IsNullOrWhiteSpace(line)) return null;
        var msg = new IrcMessage();
        int i = 0;

        if (line[0] == '@')
        {
            int end = line.IndexOf(' ');
            if (end < 0) return null;
            foreach (var pair in line[1..end].Split(';'))
            {
                int eq = pair.IndexOf('=');
                if (eq < 0) msg.Tags[pair] = "";
                else msg.Tags[pair[..eq]] = UnescapeTag(pair[(eq + 1)..]);
            }
            i = end + 1;
        }

        if (i < line.Length && line[i] == ':')
        {
            int end = line.IndexOf(' ', i);
            if (end < 0) return null;
            msg.Prefix = line[(i + 1)..end];
            i = end + 1;
        }

        int trailingAt = line.IndexOf(" :", i, StringComparison.Ordinal);
        string middle = trailingAt >= 0 ? line[i..trailingAt] : line[i..];
        if (trailingAt >= 0) msg.Trailing = line[(trailingAt + 2)..];

        var parts = middle.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return null;
        msg.Command = parts[0];
        for (int p = 1; p < parts.Length; p++) msg.Params.Add(parts[p]);
        return msg;
    }

    private static string UnescapeTag(string value)
    {
        if (value.IndexOf('\\') < 0) return value;
        var sb = new StringBuilder(value.Length);
        for (int i = 0; i < value.Length; i++)
        {
            char c = value[i];
            if (c != '\\' || i == value.Length - 1) { sb.Append(c); continue; }
            char n = value[++i];
            sb.Append(n switch { 's' => ' ', ':' => ';', 'r' => '\r', 'n' => '\n', _ => n });
        }
        return sb.ToString();
    }
}

public static class TwitchParser
{
    /// <summary>Converts a PRIVMSG into a ChatMessage, or null for anything else.</summary>
    public static ChatMessage ToChatMessage(IrcMessage irc)
    {
        if (irc == null || irc.Command != "PRIVMSG") return null;
        irc.Tags.TryGetValue("display-name", out var display);
        irc.Tags.TryGetValue("user-id", out var userId);
        irc.Tags.TryGetValue("color", out var color);
        irc.Tags.TryGetValue("badges", out var badges);
        badges ??= "";

        string text = irc.Trailing;
        // /me actions arrive wrapped as \u0001ACTION ...\u0001
        if (text.StartsWith("\u0001ACTION ", StringComparison.Ordinal))
            text = text[8..].TrimEnd('\u0001');

        return new ChatMessage(
            ChatPlatform.Twitch,
            userId ?? "",
            string.IsNullOrEmpty(display) ? irc.Nick : display,
            text,
            color ?? "",
            IsModerator: badges.Contains("moderator/") || (irc.Tags.TryGetValue("mod", out var mod) && mod == "1"),
            IsBroadcaster: badges.Contains("broadcaster/"),
            IsSubscriber: badges.Contains("subscriber/") || badges.Contains("founder/"));
    }
}
