using System;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace CXRacers.Streaming;

/// <summary>Parses Kick's Pusher frames and the chatroom lookup response.</summary>
public static class KickParser
{
    public const string ChatMessageEvent = @"App\Events\ChatMessageEvent";

    private static readonly Regex EmoteTag = new(@"\[emote:\d+:([^\]]+)\]", RegexOptions.Compiled);

    /// <summary>Splits a Pusher frame into event name, channel and the (string-encoded) data payload.</summary>
    public static bool TryParseFrame(string json, out string evt, out string channel, out string data)
    {
        evt = channel = data = "";
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return false;
            evt = root.TryGetProperty("event", out var e) ? e.GetString() ?? "" : "";
            channel = root.TryGetProperty("channel", out var c) ? c.GetString() ?? "" : "";
            if (root.TryGetProperty("data", out var d))
                data = d.ValueKind == JsonValueKind.String ? d.GetString() ?? "" : d.GetRawText();
            return evt.Length > 0;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>Parses the data payload of App\Events\ChatMessageEvent.</summary>
    public static ChatMessage ParseChatMessage(string data)
    {
        try
        {
            using var doc = JsonDocument.Parse(data);
            var root = doc.RootElement;
            string content = root.TryGetProperty("content", out var c) ? c.GetString() ?? "" : "";
            if (!root.TryGetProperty("sender", out var sender)) return null;

            string userId = sender.TryGetProperty("id", out var id) ? id.ToString() : "";
            string username = sender.TryGetProperty("username", out var u) ? u.GetString() ?? "" : "";
            string color = "";
            bool mod = false, broadcaster = false, sub = false;

            if (sender.TryGetProperty("identity", out var identity) && identity.ValueKind == JsonValueKind.Object)
            {
                if (identity.TryGetProperty("color", out var col)) color = col.GetString() ?? "";
                if (identity.TryGetProperty("badges", out var badges) && badges.ValueKind == JsonValueKind.Array)
                {
                    foreach (var badge in badges.EnumerateArray())
                    {
                        string type = badge.TryGetProperty("type", out var t) ? t.GetString() ?? "" : "";
                        mod |= type == "moderator";
                        broadcaster |= type == "broadcaster";
                        sub |= type == "subscriber" || type == "og";
                    }
                }
            }

            return new ChatMessage(ChatPlatform.Kick, userId, username, StripEmotes(content), color, mod, broadcaster, sub);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Turns "[emote:37226:KEKW]" into "KEKW".</summary>
    public static string StripEmotes(string content) => EmoteTag.Replace(content ?? "", "$1");

    /// <summary>Reads chatroom.id from https://kick.com/api/v2/channels/{slug}.</summary>
    public static long ParseChatroomId(string channelJson)
    {
        try
        {
            using var doc = JsonDocument.Parse(channelJson);
            if (doc.RootElement.TryGetProperty("chatroom", out var room) &&
                room.TryGetProperty("id", out var id) && id.TryGetInt64(out long value))
                return value;
        }
        catch (JsonException) { }
        return 0;
    }

    /// <summary>Reads {"code":4001,"message":"..."} from a pusher:error payload.</summary>
    public static (int Code, string Message) ParsePusherError(string data)
    {
        try
        {
            using var doc = JsonDocument.Parse(data);
            var root = doc.RootElement;
            int code = root.TryGetProperty("code", out var c) && c.TryGetInt32(out int v) ? v : 0;
            string message = root.TryGetProperty("message", out var m) ? m.GetString() ?? "" : "";
            return (code, message);
        }
        catch (JsonException)
        {
            return (0, data);
        }
    }

    public static string SubscribeFrame(long chatroomId) =>
        JsonSerializer.Serialize(new
        {
            @event = "pusher:subscribe",
            data = new { auth = "", channel = $"chatrooms.{chatroomId}.v2" },
        });

    public static string NormalizeSlug(string channel)
    {
        string slug = (channel ?? "").Trim().TrimEnd('/');
        int slash = slug.LastIndexOf('/');
        if (slash >= 0) slug = slug[(slash + 1)..];
        return slug.ToLowerInvariant();
    }
}
