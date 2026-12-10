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
    private const string Frame =
        "{\"event\":\"App\\\\Events\\\\ChatMessageEvent\",\"data\":\"{\\\"id\\\":\\\"abc\\\",\\\"chatroom_id\\\":42,\\\"content\\\":\\\"1 [emote:37226:KEKW]\\\",\\\"type\\\":\\\"message\\\"," +
        "\\\"sender\\\":{\\\"id\\\":777,\\\"username\\\":\\\"KickFan\\\",\\\"slug\\\":\\\"kickfan\\\",\\\"identity\\\":{\\\"color\\\":\\\"#FF5733\\\",\\\"badges\\\":[{\\\"type\\\":\\\"moderator\\\",\\\"text\\\":\\\"Moderator\\\"}]}}}\",\"channel\":\"chatrooms.42.v2\"}";

    [Fact]
    public void ParsesPusherChatFrame()
    {
        Assert.True(KickParser.TryParseFrame(Frame, out var evt, out var channel, out var data));
        Assert.Equal(KickParser.ChatMessageEvent, evt);
        Assert.Equal("chatrooms.42.v2", channel);

        var msg = KickParser.ParseChatMessage(data);
        Assert.Equal(ChatPlatform.Kick, msg.Platform);
        Assert.Equal("777", msg.UserId);
        Assert.Equal("KickFan", msg.DisplayName);
        Assert.Equal("1 KEKW", msg.Text);
        Assert.Equal("#FF5733", msg.ColorHex);
        Assert.True(msg.IsModerator);
    }

    [Fact]
    public void ParsesControlFrames()
    {
        Assert.True(KickParser.TryParseFrame("{\"event\":\"pusher:connection_established\",\"data\":\"{\\\"socket_id\\\":\\\"1.2\\\"}\"}", out var evt, out _, out _));
        Assert.Equal("pusher:connection_established", evt);
        Assert.False(KickParser.TryParseFrame("not json", out _, out _, out _));
    }

    [Fact]
    public void BuildsSubscribeFrame()
    {
        Assert.Equal("{\"event\":\"pusher:subscribe\",\"data\":{\"auth\":\"\",\"channel\":\"chatrooms.42.v2\"}}", KickParser.SubscribeFrame(42));
    }

    [Fact]
    public void ReadsChatroomIdAndSlugs()
    {
        Assert.Equal(123456, KickParser.ParseChatroomId("{\"id\":1,\"slug\":\"x\",\"chatroom\":{\"id\":123456,\"chatable_type\":\"App\\\\Models\\\\Channel\"}}"));
        Assert.Equal(0, KickParser.ParseChatroomId("<html>cloudflare</html>"));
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

public class PusherErrorTests
{
    [Fact]
    public void ParsesPusherError()
    {
        var (code, message) = KickParser.ParsePusherError("{\"code\":4001,\"message\":\"App key 32cbd69e4b950bf97679 not in this cluster. Did you forget to specify the cluster?\"}");
        Assert.Equal(4001, code);
        Assert.StartsWith("App key", message);
    }
}
