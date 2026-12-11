using CXRacers.Progression;
using Xunit;

namespace CXRacers.Tests;

public class ProgressionTests
{
    private static readonly DateTime T0 = new(2026, 12, 10, 20, 0, 0, DateTimeKind.Utc);

    [Theory]
    [InlineData(0, 1)]
    [InlineData(59, 1)]
    [InlineData(60, 2)]
    [InlineData(179, 2)]
    [InlineData(180, 3)]
    [InlineData(2700, 10)]
    public void XpMapsToLevels(int xp, int level) => Assert.Equal(level, Levels.LevelFor(xp));

    [Fact]
    public void RaceXpRewardsPlacing()
    {
        Assert.Equal(XpRules.RaceEntered, XpRules.ForRace(5, 8, finished: false));
        int win = XpRules.ForRace(1, 8, true), third = XpRules.ForRace(3, 8, true), last = XpRules.ForRace(8, 8, true);
        Assert.True(win > third && third > last);
        Assert.Equal(XpRules.RaceEntered + 7 * XpRules.PerKartBeaten + XpRules.Podium + XpRules.Win, win);
    }

    [Fact]
    public void ChatXpIsRateLimited()
    {
        var book = new ProfileBook();
        book.OnChat("Kick:1", "alice", "Kick", T0);
        book.OnChat("Kick:1", "alice", "Kick", T0.AddSeconds(10));
        Assert.Equal(XpRules.ChatMessage, book.Find("Kick:1").Xp);
        book.OnChat("Kick:1", "alice", "Kick", T0.AddSeconds(61));
        Assert.Equal(2 * XpRules.ChatMessage, book.Find("Kick:1").Xp);
    }

    [Fact]
    public void LevelUpListsWhatWasUnlocked()
    {
        var book = new ProfileBook();
        var up = book.OnRaceResult("Kick:1", "alice", "Kick", 1, 8, true, T0); // 15 + 28 + 20 + 40 = 103 XP
        Assert.NotNull(up);
        Assert.Equal(1, up.From);
        Assert.Equal(2, up.To);
        Assert.Contains(up.Unlocked, u => u.Contains("!color"));
        var p = book.Find("Kick:1");
        Assert.Equal(1, p.Races);
        Assert.Equal(1, p.Wins);
        Assert.Equal(1, p.Podiums);
    }

    [Fact]
    public void ProfilesSurviveASaveAndLoad()
    {
        var book = new ProfileBook();
        var p = book.GetOrCreate("YouTube:UCx", "bob", "YouTube");
        book.AddXp(p, 400, T0);
        p.KartColor = "ff8800";
        var loaded = ProfileBook.FromJson(book.ToJson());
        var q = loaded.Find("YouTube:UCx");
        Assert.Equal(400, q.Xp);
        Assert.Equal(4, q.Level);
        Assert.Equal("ff8800", q.KartColor);
        Assert.Equal("bob", q.Name);
    }

    [Fact]
    public void DamagedFileGivesAnEmptyBook() => Assert.Equal(0, ProfileBook.FromJson("{not json").Count);

    [Fact]
    public void DescribeShowsLevelProgressAndNextUnlock()
    {
        var book = new ProfileBook();
        var p = book.GetOrCreate("Kick:1", "alice", "Kick");
        book.AddXp(p, 200, T0);
        string text = ProfileBook.Describe(p);
        Assert.Contains("Lv 3", text);
        Assert.Contains("160 XP to Lv 4", text);
        Assert.Contains("Lv 4: start every race holding a Nitro", text);
    }

    [Fact]
    public void TopIsSortedByXp()
    {
        var book = new ProfileBook();
        book.AddXp(book.GetOrCreate("a", "a", "Kick"), 10, T0);
        book.AddXp(book.GetOrCreate("b", "b", "Kick"), 30, T0);
        book.AddXp(book.GetOrCreate("c", "c", "Kick"), 20, T0);
        Assert.Equal(new[] { "b", "c" }, book.Top(2).Select(p => p.Name));
    }

    [Theory]
    [InlineData("red", "e03131")]
    [InlineData("Purple", "ae3ec9")]
    [InlineData("#FF8800", "ff8800")]
    [InlineData("ff8800", "ff8800")]
    [InlineData("chartreuse-ish", null)]
    [InlineData("#12345", null)]
    public void KartColorsParse(string input, string expected) => Assert.Equal(expected, KartColors.Parse(input));
}
