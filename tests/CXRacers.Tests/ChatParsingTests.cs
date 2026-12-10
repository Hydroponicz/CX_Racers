using CXRacers.Streaming;
using Xunit;

namespace CXRacers.Tests;

public class TwitchParsingTests
{
    [Fact]
    public void ParsesTaggedPrivmsg()
    {
        const string line = "@badge-info=subscriber/8;badges=moderator/1,subscriber/6;color=#1E90FF;display-name=Speedy\\sGonz;mod=1;user-id=12345 " +
                            ":speedy!speedy@speedy.tmi.twitch.tv PRIVMSG #somechannel :!vote 2";
        var irc = IrcMessage.Parse(line);
        Assert.Equal("PRIVMSG", irc.Command);
        Assert.Equal("#somechannel", irc.Params[0]);
        Assert.Equal("speedy", irc.Nick);

        var msg = TwitchParser.ToChatMessage(irc);
        Assert.Equal(ChatPlatform.Twitch, msg.Platform);
        Assert.Equal("12345", msg.UserId);
        Assert.Equal("Speedy Gonz", msg.DisplayName);
        Assert.Equal("!vote 2", msg.Text);
        Assert.Equal("#1E90FF", msg.ColorHex);
        Assert.True(msg.IsModerator);
        Assert.True(msg.IsSubscriber);
        Assert.False(msg.IsBroadcaster);
        Assert.Equal("Twitch:12345", msg.VoterKey);
    }

    [Fact]
    public void ParsesPing() 
    {
        var irc = IrcMessage.Parse("PING :tmi.twitch.tv");
        Assert.Equal("PING", irc.Command);
        Assert.Equal("tmi.twitch.tv", irc.Trailing);
    }

    [Fact]
    public void UnwrapsActionMessages()
    {
        var irc = IrcMessage.Parse("@display-name=Bob;user-id=9 :bob!bob@bob.tmi.twitch.tv PRIVMSG #c :\u0001ACTION 3\u0001");
        Assert.Equal("3", TwitchParser.ToChatMessage(irc).Text);
    }

    [Fact]
    public void IgnoresNonPrivmsg()
    {
        Assert.Null(TwitchParser.ToChatMessage(IrcMessage.Parse(":tmi.twitch.tv 001 justinfan123 :Welcome, GLHF!")));
        Assert.Null(IrcMessage.Parse(""));
    }
}

public class KickParsingTests
{
    [Fact]
    public void ParsesRelayChat()
    {
        var msg = KickParser.ParseRelayMessage(
            "{\"type\":\"chat\",\"message_id\":\"m1\",\"user_id\":\"777\",\"username\":\"KickFan\",\"color\":\"#FF5733\"," +
            "\"badges\":[\"moderator\",\"subscriber\"],\"content\":\"1 [emote:37226:KEKW]\"}");
        Assert.Equal("chat", msg.Type);
        Assert.Equal(ChatPlatform.Kick, msg.Chat.Platform);
        Assert.Equal("777", msg.Chat.UserId);
        Assert.Equal("KickFan", msg.Chat.DisplayName);
        Assert.Equal("1 KEKW", msg.Chat.Text);
        Assert.Equal("#FF5733", msg.Chat.ColorHex);
        Assert.True(msg.Chat.IsModerator);
        Assert.True(msg.Chat.IsSubscriber);
        Assert.False(msg.Chat.IsBroadcaster);
    }

    [Fact]
    public void ParsesRelayControlMessages()
    {
        Assert.Equal("hydroponicz", KickParser.ParseRelayMessage("{\"type\":\"status\",\"state\":\"connected\",\"broadcaster_user_id\":341723,\"slug\":\"hydroponicz\"}").Text);
        var err = KickParser.ParseRelayMessage("{\"type\":\"error\",\"message\":\"Kick channel 'x' was not found.\"}");
        Assert.Equal("error", err.Type);
        Assert.Contains("not found", err.Text);
        Assert.Equal("ping", KickParser.ParseRelayMessage("{\"type\":\"ping\"}").Type);
        Assert.Null(KickParser.ParseRelayMessage("not json"));
    }

    [Theory]
    [InlineData("https://kick.example.com", "wss://kick.example.com/ws?channel=abc")]
    [InlineData("kick.example.com/", "wss://kick.example.com/ws?channel=abc")]
    [InlineData("http://localhost:8080", "ws://localhost:8080/ws?channel=abc")]
    [InlineData("wss://example.com/relay", "wss://example.com/relay/ws?channel=abc")]
    public void BuildsRelayUri(string input, string expected)
    {
        Assert.Equal(expected, KickParser.BuildRelayUri(input, "abc").AbsoluteUri);
    }

    [Fact]
    public void ParsesBotStatusAndBuildsFrames()
    {
        var on = KickParser.ParseRelayMessage("{\"type\":\"bot\",\"linked\":true,\"name\":\"hydroponicz\"}");
        Assert.True(on.Linked);
        Assert.Equal("hydroponicz", on.Text);
        Assert.False(KickParser.ParseRelayMessage("{\"type\":\"bot\",\"linked\":false}").Linked);
        using (var doc = System.Text.Json.JsonDocument.Parse(KickParser.SayFrame("Vote \"now\" 🏁")))
        {
            Assert.Equal("say", doc.RootElement.GetProperty("type").GetString());
            Assert.Equal("Vote \"now\" 🏁", doc.RootElement.GetProperty("text").GetString());
        }
        Assert.Equal("{\"type\":\"auth\",\"key\":\"abc\"}", KickParser.AuthFrame("abc"));
    }

    [Fact]
    public void BotLoginUrlSendsOnlyAHashOfTheKey()
    {
        string url = KickParser.BotLoginUrl("https://kick.example.com", "secret-key");
        // sha256("secret-key")
        Assert.StartsWith("https://kick.example.com/kick/login?key_hash=", url);
        Assert.DoesNotContain("secret-key", url);
        Assert.Equal(64, url.Split("key_hash=")[1].Length);
        Assert.StartsWith("http://localhost:8080/kick/login?", KickParser.BotLoginUrl("http://localhost:8080", "k"));
        Assert.Null(KickParser.BotLoginUrl("", "k"));
    }

    [Fact]
    public void BuildsYouTubeRelayUriAndParsesYouTubeChat()
    {
        Assert.Equal("wss://kick.example.com/yt/ws?target=%40cool%20streamer",
            KickParser.BuildRelayUri("https://kick.example.com", "/yt/ws", "target", "@cool streamer").AbsoluteUri);
        var msg = KickParser.ParseRelayMessage("{\"type\":\"chat\",\"user_id\":\"UCx\",\"username\":\"Viewer\",\"badges\":[\"broadcaster\"],\"content\":\"!join\"}", ChatPlatform.YouTube);
        Assert.Equal(ChatPlatform.YouTube, msg.Chat.Platform);
        Assert.Equal("YouTube:UCx", msg.Chat.VoterKey);
        Assert.True(msg.Chat.IsBroadcaster);
    }

    [Fact]
    public void RejectsBadRelayUrlsAndNormalizesSlugs()
    {
        Assert.Null(KickParser.BuildRelayUri("", "abc"));
        Assert.Null(KickParser.BuildRelayUri("ftp://x.com", "abc"));
        Assert.Equal("somestreamer", KickParser.NormalizeSlug("https://kick.com/SomeStreamer/"));
    }
}

public class YouTubeParsingTests
{
    [Theory]
    [InlineData("dQw4w9WgXcQ", "dQw4w9WgXcQ")]
    [InlineData("https://www.youtube.com/watch?v=dQw4w9WgXcQ&t=1", "dQw4w9WgXcQ")]
    [InlineData("https://youtu.be/dQw4w9WgXcQ", "dQw4w9WgXcQ")]
    [InlineData("https://www.youtube.com/live/dQw4w9WgXcQ?si=abc", "dQw4w9WgXcQ")]
    [InlineData("not a video", "")]
    public void ExtractsVideoIds(string input, string expected) =>
        Assert.Equal(expected, YouTubeParser.ExtractVideoId(input));

    [Fact]
    public void ReadsLiveChatId() =>
        Assert.Equal("Cg0KC2RRdzR3OVdnWGNR", YouTubeParser.ParseActiveLiveChatId(
            "{\"items\":[{\"id\":\"dQw4w9WgXcQ\",\"liveStreamingDetails\":{\"actualStartTime\":\"2026-01-01T00:00:00Z\",\"activeLiveChatId\":\"Cg0KC2RRdzR3OVdnWGNR\"}}]}"));

    [Fact]
    public void ParsesChatPage()
    {
        const string json = """
        {
          "nextPageToken": "TOKEN2",
          "pollingIntervalMillis": 3000,
          "items": [
            { "snippet": { "type": "textMessageEvent", "displayMessage": "3" },
              "authorDetails": { "channelId": "UC1", "displayName": "YtViewer", "isChatModerator": false, "isChatOwner": false, "isChatSponsor": true } },
            { "snippet": { "type": "newSponsorEvent", "displayMessage": "joined" },
              "authorDetails": { "channelId": "UC2", "displayName": "Other" } }
          ]
        }
        """;
        var page = YouTubeParser.ParseChatPage(json);
        Assert.Equal("TOKEN2", page.NextPageToken);
        Assert.Equal(3000, page.PollingIntervalMillis);
        Assert.False(page.ChatEnded);
        var msg = Assert.Single(page.Messages);
        Assert.Equal("YouTube:UC1", msg.VoterKey);
        Assert.Equal("3", msg.Text);
        Assert.True(msg.IsSubscriber);
    }

    [Fact]
    public void ReadsErrorReasons()
    {
        Assert.Equal("quotaExceeded", YouTubeParser.ParseErrorReason(
            "{\"error\":{\"code\":403,\"message\":\"quota\",\"errors\":[{\"reason\":\"quotaExceeded\"}]}}"));
        Assert.True(YouTubeParser.ParseChatPage("{\"items\":[],\"offlineAt\":\"2026-01-01T00:00:00Z\"}").ChatEnded);
    }
}

public class BoostCommandTests
{
    [Theory]
    [InlineData("boost", true)]
    [InlineData("!boost", true)]
    [InlineData("BOOST!!", true)]
    [InlineData("  Boost pls ", true)]
    [InlineData("boosted lol", false)]
    [InlineData("no boost", false)]
    [InlineData("", false)]
    public void RecognisesBoost(string text, bool expected) => Assert.Equal(expected, ChatCommands.IsBoost(text));
}

public class AnnouncementTests
{
    [Fact]
    public void RaceStartNamesTheDrivers() =>
        Assert.Equal("🏎️ GO! Driving for chat: a, b. Drivers, type boost for a speed boost (every 20s)!",
            Announcements.RaceStart(new[] { "a", "b" }, 20));

    [Fact]
    public void BuildsVoteAndResultTexts()
    {
        Assert.Equal("🏁 Vote for the next track! Type the number: 1) Pine Hills  2) Crater Loop (30s) • Type !join to drive in the next race",
            Announcements.TrackVote(new[] { "Pine Hills", "Crater Loop" }, 30, true));
        Assert.Equal("🏁 Crater Loop wins with 3 of 5 votes!", Announcements.TrackWinner("Crater Loop", 3, 5, false));
        Assert.Equal("🏁 No votes, so it's a random pick: X!", Announcements.TrackWinner("X", 0, 0, false));
        Assert.Equal("🏁 The streamer picked X!", Announcements.TrackWinner("X", 0, 4, true));
        Assert.Equal("💥 Chat chose: Moon Gravity!", Announcements.ChaosResult("Moon Gravity"));
    }

    [Fact]
    public void RaceResultsShowTopThreeAndStreamer()
    {
        var text = Announcements.RaceResults(new[]
        {
            (1, "viewerA", false, (double?)95.5), (2, "CPU 1", false, 97.0), (3, "CPU 2", false, 99.25),
            (4, "CPU 3", false, 100.0), (5, "Streamer", true, (double?)null),
        });
        Assert.Equal("🏆 Race results: 1. viewerA (1:35.50)  2. CPU 1 (1:37.00)  3. CPU 2 (1:39.25)  ... 5. Streamer (DNF)", text);
        Assert.True(text.Length < 500);
    }

    [Fact]
    public void ChatVotesIgnoreTheBotsOwnAnnouncements()
    {
        Assert.Equal(0, ChatCommands.ParseVote(Announcements.TrackVote(new[] { "A", "B" }, 30, true), 2));
        Assert.Equal(0, ChatCommands.ParseVote(Announcements.ChaosVote(new[] { "A", "B", "C" }, 15), 3));
    }
}
