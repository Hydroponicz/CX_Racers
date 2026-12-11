using CXRacers.Race.Items;
using CXRacers.Roster;
using Xunit;

namespace CXRacers.Tests;

public class RosterTests
{
    private static string RepoFile(string path)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "project.godot"))) dir = dir.Parent;
        return File.ReadAllText(Path.Combine(dir!.FullName, path));
    }

    [Fact]
    public void ShippedRosterParsesAndIsValid()
    {
        var racers = RacerRoster.Parse(RepoFile("data/racers.json"), out var error);
        Assert.Equal("", error);
        Assert.True(racers.Count >= 8, "enough racers to fill a grid");
        foreach (var r in racers)
        {
            Assert.Equal(RacerRoster.NormalizeId(r.Id), r.Id);
            Assert.Matches("^[0-9a-f]{6}$", r.Color);
            Assert.True(Enum.TryParse<ItemKind>(r.SignatureItem, out var item) && item != ItemKind.None, $"{r.Name}: bad signature item {r.SignatureItem}");
            Assert.InRange(r.Speed, -2, 2);
            Assert.InRange(r.Acceleration, -2, 2);
            Assert.InRange(r.Handling, -2, 2);
        }
    }

    [Fact]
    public void BadEntriesAreSkippedAndCommentsAllowed()
    {
        var racers = RacerRoster.Parse("""
            { // comment
              "racers": [
                { "name": "Turbo Tom", "color": "ff0000" },
                { "id": "turbo_tom", "name": "Duplicate" },
                { "id": "", "name": "" },
              ]
            }
            """, out var error);
        Assert.Equal("", error);
        Assert.Single(racers);
        Assert.Equal("turbo_tom", racers[0].Id);
    }

    [Fact]
    public void BrokenJsonReportsAnError()
    {
        var racers = RacerRoster.Parse("{ racers: [", out var error);
        Assert.Empty(racers);
        Assert.NotEqual("", error);
    }

    [Theory]
    [InlineData("ice poseidon", "ice_poseidon")]
    [InlineData("Ac7ionMan", "ac7ionman")]
    [InlineData("onlyuse", "onlyusemeblade")]
    [InlineData("buffer", "buffer_betty")]
    [InlineData("zzz", null)]
    public void FindMatchesNamesIdsAndUniquePrefixes(string query, string expectedId)
    {
        var racers = RacerRoster.Parse(RepoFile("data/racers.json"), out _);
        Assert.Equal(expectedId, RacerRoster.Find(racers, query)?.Id);
    }

    [Fact]
    public void DisabledRacersCannotBePicked()
    {
        var racers = RacerRoster.Parse("""{ "racers": [ { "id": "a", "name": "Alpha", "enabled": false } ] }""", out _);
        Assert.Null(RacerRoster.Find(racers, "alpha"));
    }

    [Fact]
    public void SignatureItemIsMoreLikely()
    {
        var rng = new Random(5);
        int plain = 0, boosted = 0;
        for (int i = 0; i < 4000; i++)
        {
            if (ItemCatalog.Roll(4, 8, rng) == ItemKind.ModShield) plain++;
            if (ItemCatalog.Roll(4, 8, rng, ItemKind.ModShield) == ItemKind.ModShield) boosted++;
        }
        Assert.True(boosted > plain * 1.8, $"{boosted} vs {plain}");
    }
}
