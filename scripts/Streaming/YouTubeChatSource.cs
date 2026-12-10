using System;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace CXRacers.Streaming;

/// <summary>
/// Polls YouTube live chat with the YouTube Data API v3 and an API key.
/// Each poll costs quota, so the poll interval never drops below <c>minPollSeconds</c>.
/// </summary>
public sealed class YouTubeChatSource : ChatSourceBase
{
    private const string Api = "https://www.googleapis.com/youtube/v3/";
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15) };

    private readonly string _apiKey;
    private readonly string _video;
    private readonly string _channelId;
    private readonly double _minPollSeconds;

    public YouTubeChatSource(string apiKey, string videoIdOrUrl, string channelId, double minPollSeconds)
    {
        _apiKey = (apiKey ?? "").Trim();
        _video = (videoIdOrUrl ?? "").Trim();
        _channelId = (channelId ?? "").Trim();
        _minPollSeconds = Math.Max(2, minPollSeconds);
    }

    public override ChatPlatform Platform => ChatPlatform.YouTube;

    protected override async Task RunSessionAsync(CancellationToken ct)
    {
        if (_apiKey.Length == 0)
            throw new ChatConfigException("Enter a YouTube Data API key in Settings.");

        string videoId = YouTubeParser.ExtractVideoId(_video);
        if (videoId.Length == 0 && _channelId.Length > 0)
        {
            SetState(ConnectionState.Connecting, "Finding live stream on channel...");
            videoId = YouTubeParser.ParseFirstLiveVideoId(await GetAsync(
                $"search?part=id&channelId={Uri.EscapeDataString(_channelId)}&eventType=live&type=video", ct));
            if (videoId.Length == 0)
                throw new ChatConfigException("That YouTube channel isn't live right now.");
        }
        if (videoId.Length == 0)
            throw new ChatConfigException("With your own API key, enter your live stream link or channel ID (UC...). To use an @handle, clear the API key.");

        string liveChatId = YouTubeParser.ParseActiveLiveChatId(
            await GetAsync($"videos?part=liveStreamingDetails&id={videoId}", ct));
        if (liveChatId.Length == 0)
            throw new ChatConfigException("That video isn't live or has chat disabled.");

        SetState(ConnectionState.Connected, $"Reading live chat ({videoId})");

        string pageToken = "";
        bool first = true;
        while (!ct.IsCancellationRequested)
        {
            string url = $"liveChat/messages?liveChatId={Uri.EscapeDataString(liveChatId)}&part=snippet,authorDetails&maxResults=200";
            if (pageToken.Length > 0) url += "&pageToken=" + Uri.EscapeDataString(pageToken);

            var page = YouTubeParser.ParseChatPage(await GetAsync(url, ct));
            if (page.ChatEnded) throw new ChatConfigException("The YouTube live chat has ended.");

            // The first page is history from before we connected; don't let old messages vote.
            if (!first) foreach (var msg in page.Messages) Emit(msg);
            first = false;

            pageToken = page.NextPageToken;
            double wait = Math.Max(_minPollSeconds, page.PollingIntervalMillis / 1000.0);
            await Task.Delay(TimeSpan.FromSeconds(wait), ct).ConfigureAwait(false);
        }
    }

    private async Task<string> GetAsync(string pathAndQuery, CancellationToken ct)
    {
        string url = Api + pathAndQuery + "&key=" + Uri.EscapeDataString(_apiKey);
        using var response = await Http.GetAsync(url, ct).ConfigureAwait(false);
        string body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        if (response.IsSuccessStatusCode) return body;

        string reason = YouTubeParser.ParseErrorReason(body);
        throw reason switch
        {
            "quotaExceeded" => new ChatConfigException("YouTube API quota used up for today. Raise the poll interval in Settings."),
            "liveChatEnded" or "liveChatNotFound" => new ChatConfigException("The YouTube live chat has ended or wasn't found."),
            "keyInvalid" => new ChatConfigException("The YouTube API key is invalid."),
            "badRequest" when body.Contains("API key", StringComparison.OrdinalIgnoreCase)
                => new ChatConfigException("The YouTube API key is invalid."),
            "forbidden" or "liveChatDisabled" => new ChatConfigException("Live chat is disabled for that stream."),
            _ => new HttpRequestException($"YouTube API {(int)response.StatusCode}: {reason}"),
        };
    }
}
