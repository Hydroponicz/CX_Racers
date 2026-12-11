using System;
using System.Collections.Generic;
using System.Linq;

namespace CXRacers.Race.Items;

public enum ItemKind
{
    None,
    Nitro,          // one short boost
    TripleNitro,    // three boosts
    OilDrop,        // drop a slick behind you
    HypeRocket,     // homes in on the kart ahead
    ModShield,      // blocks the next hit
    BanHammer,      // flies to the leader and smashes them
    LagSpike,       // everyone ahead of you stutters and slows down
    DonationTrain,  // long boost, can't be hit, bumps karts aside
    AdBreak,        // everyone else slows down while "the ad plays"
    SubBomb,        // lobbed forward, explodes where it lands
    EmoteSpam,      // drops three emote puddles behind you (images from art/emotes/)
}

/// <summary>One item's look and how likely each place is to roll it. Godot-free so it can be unit tested.</summary>
public sealed record ItemInfo(ItemKind Kind, string Name, string Icon, string ColorHex, int Uses, float[] WeightByBand);

/// <summary>
/// All the items and the position-weighted roulette. Karts at the front mostly get defensive
/// items, karts at the back get the comeback items (Ban Hammer, Lag Spike, Donation Train).
/// </summary>
public static class ItemCatalog
{
    // Weights for four bands of the field: leader, front half, back half, last few.
    public static readonly IReadOnlyList<ItemInfo> All =
    [
        new(ItemKind.Nitro,         "Nitro",          "N",  "ff922b", 1, [3, 4, 3, 1]),
        new(ItemKind.TripleNitro,   "Triple Nitro",   "N3", "ff6b00", 3, [0, 1, 3, 3]),
        new(ItemKind.OilDrop,       "Oil Drop",       "O",  "343a40", 1, [5, 3, 1, 0]),
        new(ItemKind.HypeRocket,    "Hype Rocket",    "R",  "f03e3e", 1, [1, 4, 4, 2]),
        new(ItemKind.ModShield,     "Mod Shield",     "S",  "4dabf7", 1, [4, 2, 1, 0]),
        new(ItemKind.BanHammer,     "Ban Hammer",     "B",  "be4bdb", 1, [0, 0, 1, 2]),
        new(ItemKind.LagSpike,      "Lag Spike",      "L",  "fab005", 1, [0, 0, 1, 2]),
        new(ItemKind.DonationTrain, "Donation Train", "$",  "40c057", 1, [0, 0, 1, 3]),
        new(ItemKind.AdBreak,       "Ad Break",       "AD", "fd7e14", 1, [0, 0, 1, 2]),
        new(ItemKind.SubBomb,       "Sub Bomb",       "SB", "9775fa", 1, [1, 3, 3, 1]),
        new(ItemKind.EmoteSpam,     "Emote Spam",     "GG", "20c997", 3, [3, 2, 1, 0]),
    ];

    public static ItemInfo Get(ItemKind kind) => All.FirstOrDefault(i => i.Kind == kind);

    /// <summary>Which band of the field a place falls in (0 = leader … 3 = last few).</summary>
    public static int Band(int place, int racers)
    {
        if (place <= 1 || racers <= 1) return 0;
        float f = (place - 1) / (float)(racers - 1);
        return f < 0.5f ? 1 : f < 0.8f ? 2 : 3;
    }

    /// <summary>
    /// Picks an item for a kart in <paramref name="place"/> out of <paramref name="racers"/>.
    /// A racer's <paramref name="signature"/> item is 2.5× as likely (and possible in any band).
    /// </summary>
    public static ItemKind Roll(int place, int racers, Random rng, ItemKind signature = ItemKind.None)
    {
        int band = Band(place, racers);
        float Weight(ItemInfo i) => i.Kind == signature ? Math.Max(0.5f, i.WeightByBand[band] * 2.5f) : i.WeightByBand[band];
        float total = All.Sum(Weight);
        float pick = (float)rng.NextDouble() * total;
        foreach (var item in All)
        {
            pick -= Weight(item);
            if (pick < 0) return item.Kind;
        }
        return ItemKind.Nitro;
    }
}
