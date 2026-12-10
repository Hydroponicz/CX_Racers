using System;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace CXRacers.Streaming;

/// <summary>Parses messages from the CX Racers relay (server/kick-relay), which serves Kick and YouTube chat.</summary>
public static class KickParser
{
    private static readonly Regex EmoteTag = new(@"\[emote:\d+:([^\]]+)\]", RegexOptions.Compiled);

    /// <summary>
    /// One message from the relay: type is "status", "chat", "error", "bot", "notice" or "ping".
    /// For "bot", Linked says whether this game may post as the bot and Text is the linked account.
    /// </summary>
    public sealed record RelayMessage(string Type, string Text, ChatMessage Chat, bool Linked = false);

    public static RelayMessage ParseRelayMessage(string json) => ParseRelayMessage(json, ChatPlatform.Kick);

    public static RelayMessage ParseRelayMessage(string json, ChatPlatform platform)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;
            string type = Str(root, "type");
            switch (type)
            {
                case "chat":
                    bool mod = false, broadcaster = false, sub = false;
                    if (root.TryGetProperty("badges", out var badges) && badges.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var badge in badges.EnumerateArray())
                        {
                            string b = badge.ValueKind == JsonValueKind.String ? badge.GetString() ?? "" : "";
                            mod |= b == "moderator";
                            broadcaster |= b == "broadcaster";
                            sub |= b == "subscriber" || b == "og";
                        }
                    }
                    var chat = new ChatMessage(platform, Str(root, "user_id"), Str(root, "username"),
                        StripEmotes(Str(root, "content")), Str(root, "color"), mod, broadcaster, sub);
                    return new RelayMessage(type, "", chat);
                case "status":
                    return new RelayMessage(type, Str(root, "slug"), null);
                case "error":
                case "notice":
                    return new RelayMessage(type, Str(root, "message"), null);
                case "bot":
                    bool linked = root.TryGetProperty("linked", out var l) && l.ValueKind == JsonValueKind.True;
                    return new RelayMessage(type, Str(root, "name"), null, linked);
                default:
                    return new RelayMessage(type, "", null);
            }
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string Str(JsonElement obj, string name) =>
        obj.TryGetProperty(name, out var v) ? (v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : v.GetRawText()) : "";

    public static string AuthFrame(string key) => JsonSerializer.Serialize(new { type = "auth", key });
    public static string SayFrame(string text) => JsonSerializer.Serialize(new { type = "say", text });
    public const string UnlinkFrame = "{\"type\":\"unlink\"}";

    /// <summary>The page that starts the bot login: the relay gets only a hash of the game's key.</summary>
    public static string BotLoginUrl(string relayUrl, string botKey)
    {
        var ws = BuildRelayUri(relayUrl, "x");
        if (ws == null || string.IsNullOrEmpty(botKey)) return null;
        string hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(botKey))).ToLowerInvariant();
        var b = new UriBuilder(ws)
        {
            Scheme = ws.Scheme == "wss" ? "https" : "http",
            Port = ws.IsDefaultPort ? -1 : ws.Port,
            Path = ws.AbsolutePath[..^"/ws".Length] + "/kick/login",
            Query = "key_hash=" + hash,
        };
        return b.Uri.AbsoluteUri;
    }

    /// <summary>Turns "[emote:37226:KEKW]" into "KEKW".</summary>
    public static string StripEmotes(string content) => EmoteTag.Replace(content ?? "", "$1");

    /// <summary>Accepts "name", "https://kick.com/Name/" etc.</summary>
    public static string NormalizeSlug(string channel)
    {
        string slug = (channel ?? "").Trim().TrimEnd('/');
        int slash = slug.LastIndexOf('/');
        if (slash >= 0) slug = slug[(slash + 1)..];
        return slug.ToLowerInvariant();
    }

    /// <summary>
    /// Builds the relay's WebSocket address from what the user typed:
    /// "https://kick.example.com" -> "wss://kick.example.com/ws?channel=slug". Returns null if unusable.
    /// </summary>
    public static Uri BuildRelayUri(string relayUrl, string slug) => BuildRelayUri(relayUrl, "/ws", "channel", slug);

    /// <summary>Same, for any relay endpoint: path "/yt/ws", query "target=value".</summary>
    public static Uri BuildRelayUri(string relayUrl, string path, string queryName, string queryValue)
    {
        string url = (relayUrl ?? "").Trim();
        if (url.Length == 0) return null;
        if (!url.Contains("://")) url = "https://" + url;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var parsed)) return null;
        string scheme = parsed.Scheme switch
        {
            "https" or "wss" => "wss",
            "http" or "ws" => "ws",
            _ => null,
        };
        if (scheme == null) return null;
        var builder = new UriBuilder(parsed)
        {
            Scheme = scheme,
            Port = parsed.IsDefaultPort ? -1 : parsed.Port,
            Path = parsed.AbsolutePath.TrimEnd('/') + path,
            Query = queryName + "=" + Uri.EscapeDataString(queryValue),
        };
        return builder.Uri;
    }
}
