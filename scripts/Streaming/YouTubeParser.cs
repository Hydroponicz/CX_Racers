using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace CXRacers.Streaming;

/// <summary>Parses YouTube Data API v3 responses used for live chat.</summary>
public static class YouTubeParser
{
    private static readonly Regex VideoIdInUrl = new(
        @"(?:v=|youtu\.be/|/live/|/embed/|/shorts/)([A-Za-z0-9_-]{11})", RegexOptions.Compiled);

    /// <summary>Accepts a bare 11-char video id or any common YouTube URL form.</summary>
    public static string ExtractVideoId(string input)
    {
        input = (input ?? "").Trim();
        if (Regex.IsMatch(input, "^[A-Za-z0-9_-]{11}$")) return input;
        var m = VideoIdInUrl.Match(input);
        return m.Success ? m.Groups[1].Value : "";
    }

    /// <summary>videos.list?part=liveStreamingDetails → activeLiveChatId (or "").</summary>
    public static string ParseActiveLiveChatId(string json)
    {
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("items", out var items)) return "";
        foreach (var item in items.EnumerateArray())
        {
            if (item.TryGetProperty("liveStreamingDetails", out var details) &&
                details.TryGetProperty("activeLiveChatId", out var id))
                return id.GetString() ?? "";
        }
        return "";
    }

    /// <summary>search.list?eventType=live&amp;type=video → first live video id (or "").</summary>
    public static string ParseFirstLiveVideoId(string json)
    {
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("items", out var items)) return "";
        foreach (var item in items.EnumerateArray())
        {
            if (item.TryGetProperty("id", out var id) && id.TryGetProperty("videoId", out var v))
                return v.GetString() ?? "";
        }
        return "";
    }

    public sealed class ChatPage
    {
        public List<ChatMessage> Messages { get; } = new();
        public string NextPageToken { get; set; } = "";
        public int PollingIntervalMillis { get; set; } = 5000;
        public bool ChatEnded { get; set; }
    }

    /// <summary>liveChat/messages response → messages + paging info.</summary>
    public static ChatPage ParseChatPage(string json)
    {
        var page = new ChatPage();
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (root.TryGetProperty("nextPageToken", out var token)) page.NextPageToken = token.GetString() ?? "";
        if (root.TryGetProperty("pollingIntervalMillis", out var poll) && poll.TryGetInt32(out int ms))
            page.PollingIntervalMillis = ms;
        if (root.TryGetProperty("offlineAt", out _)) page.ChatEnded = true;
        if (!root.TryGetProperty("items", out var items)) return page;

        foreach (var item in items.EnumerateArray())
        {
            if (!item.TryGetProperty("snippet", out var snippet)) continue;
            string type = snippet.TryGetProperty("type", out var t) ? t.GetString() ?? "" : "";
            if (type == "chatEndedEvent") { page.ChatEnded = true; continue; }
            if (type != "textMessageEvent" && type != "superChatEvent") continue;

            string text = "";
            if (snippet.TryGetProperty("displayMessage", out var dm)) text = dm.GetString() ?? "";
            else if (snippet.TryGetProperty("textMessageDetails", out var tmd) &&
                     tmd.TryGetProperty("messageText", out var mt)) text = mt.GetString() ?? "";

            string channelId = "", name = "";
            bool mod = false, owner = false, sponsor = false;
            if (item.TryGetProperty("authorDetails", out var author))
            {
                channelId = author.TryGetProperty("channelId", out var c) ? c.GetString() ?? "" : "";
                name = author.TryGetProperty("displayName", out var n) ? n.GetString() ?? "" : "";
                mod = author.TryGetProperty("isChatModerator", out var m) && m.ValueKind == JsonValueKind.True;
                owner = author.TryGetProperty("isChatOwner", out var o) && o.ValueKind == JsonValueKind.True;
                sponsor = author.TryGetProperty("isChatSponsor", out var s) && s.ValueKind == JsonValueKind.True;
            }

            page.Messages.Add(new ChatMessage(ChatPlatform.YouTube, channelId, name, text, "", mod, owner, sponsor));
        }
        return page;
    }

    /// <summary>Pulls error.errors[0].reason from an API error body (e.g. "quotaExceeded", "liveChatEnded").</summary>
    public static string ParseErrorReason(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty("error", out var error))
            {
                if (error.TryGetProperty("errors", out var errors))
                    foreach (var e in errors.EnumerateArray())
                        if (e.TryGetProperty("reason", out var r)) return r.GetString() ?? "";
                if (error.TryGetProperty("message", out var msg)) return msg.GetString() ?? "";
            }
        }
        catch (JsonException) { }
        return "";
    }
}
