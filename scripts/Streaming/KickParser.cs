using System;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace CXRacers.Streaming;

/// <summary>Parses messages from the CX Racers Kick relay (server/kick-relay).</summary>
public static class KickParser
{
    private static readonly Regex EmoteTag = new(@"\[emote:\d+:([^\]]+)\]", RegexOptions.Compiled);

    /// <summary>One message from the relay: type is "status", "chat", "error" or "ping".</summary>
    public sealed record RelayMessage(string Type, string Text, ChatMessage Chat);

    public static RelayMessage ParseRelayMessage(string json)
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
                    var chat = new ChatMessage(ChatPlatform.Kick, Str(root, "user_id"), Str(root, "username"),
                        StripEmotes(Str(root, "content")), Str(root, "color"), mod, broadcaster, sub);
                    return new RelayMessage(type, "", chat);
                case "status":
                    return new RelayMessage(type, Str(root, "slug"), null);
                case "error":
                    return new RelayMessage(type, Str(root, "message"), null);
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
    public static Uri BuildRelayUri(string relayUrl, string slug)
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
            Path = parsed.AbsolutePath.TrimEnd('/') + "/ws",
            Query = "channel=" + Uri.EscapeDataString(slug),
        };
        return builder.Uri;
    }
}
