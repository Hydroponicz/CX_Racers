using CXRacers.Audio;
using CXRacers.Race.Items;
using Xunit;

namespace CXRacers.Tests;

public class ItemCatalogTests
{
    [Fact]
    public void EveryItemHasALookAndWeightsForEachBand()
    {
        foreach (var item in ItemCatalog.All)
        {
            Assert.False(string.IsNullOrWhiteSpace(item.Name));
            Assert.False(string.IsNullOrWhiteSpace(item.Icon));
            Assert.Equal(4, item.WeightByBand.Length);
            Assert.True(item.Uses >= 1);
        }
        for (int band = 0; band < 4; band++)
            Assert.True(ItemCatalog.All.Sum(i => i.WeightByBand[band]) > 0);
    }

    [Theory]
    [InlineData(1, 8, 0)]
    [InlineData(2, 8, 1)]
    [InlineData(5, 8, 2)]
    [InlineData(8, 8, 3)]
    [InlineData(1, 1, 0)]
    public void PlacesFallIntoBands(int place, int racers, int band) =>
        Assert.Equal(band, ItemCatalog.Band(place, racers));

    [Fact]
    public void LeaderNeverGetsComebackItems()
    {
        var rng = new Random(1);
        for (int i = 0; i < 2000; i++)
        {
            var item = ItemCatalog.Roll(1, 8, rng);
            Assert.DoesNotContain(item, new[] { ItemKind.BanHammer, ItemKind.LagSpike, ItemKind.DonationTrain, ItemKind.None });
        }
    }

    [Fact]
    public void LastPlaceGetsComebackItemsOften()
    {
        var rng = new Random(2);
        int comeback = 0;
        for (int i = 0; i < 2000; i++)
            if (ItemCatalog.Roll(8, 8, rng) is ItemKind.BanHammer or ItemKind.LagSpike or ItemKind.DonationTrain or ItemKind.TripleNitro) comeback++;
        Assert.True(comeback > 1000, $"only {comeback} of 2000");
    }
}

public class SfxSynthTests
{
    [Fact]
    public void EverySoundIsAudibleAndInRange()
    {
        foreach (var name in SfxSynth.Sounds.Keys)
        {
            var s = SfxSynth.Make(name);
            Assert.True(s.Length > SfxSynth.SampleRate / 50, $"{name} is too short");
            Assert.All(s, x => Assert.True(x >= -1f && x <= 1f && !float.IsNaN(x), $"{name} out of range"));
            Assert.True(s.Max(Math.Abs) > 0.05f, $"{name} is silent");
        }
    }

    [Fact]
    public void LoopsJoinWithoutAClick()
    {
        foreach (var (name, loops) in SfxSynth.Sounds)
        {
            if (!loops) continue;
            var s = SfxSynth.Make(name);
            Assert.True(Math.Abs(s[^1] - s[0]) < 0.25f, $"{name} jumps {s[^1]} -> {s[0]} at the loop point");
        }
    }
}
