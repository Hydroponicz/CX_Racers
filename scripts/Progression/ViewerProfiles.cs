using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace CXRacers.Progression;

/// <summary>One viewer's progress, kept between streams. Keyed by voter key (platform + user id).</summary>
public sealed class ViewerProfile
{
    public string Key { get; set; } = "";
    public string Name { get; set; } = "";
    public string Platform { get; set; } = "";
    public int Xp { get; set; }
    public int Races { get; set; }
    public int Wins { get; set; }
    public int Podiums { get; set; }
    public int Votes { get; set; }
    /// <summary>Kart colour picked with !color (hex, blank = random).</summary>
    public string KartColor { get; set; } = "";
    /// <summary>Roster racer picked with !racer (id, blank = none).</summary>
    public string Racer { get; set; } = "";
    public DateTime LastSeenUtc { get; set; }

    [JsonIgnore] public int Level => Levels.LevelFor(Xp);
}

public enum Perk
{
    KartColor,      // !color
    LevelBadge,     // name tag shows the level
    StartNitro,     // starts each race holding a Nitro
    FasterBoost,    // "boost" cooldown 25% shorter
    PickRacer,      // !racer
    GoldTag,        // gold name tag
    StartShield,    // starts each race holding a Mod Shield
}

/// <summary>XP curve, titles and what each level unlocks.</summary>
public static class Levels
{
    public const int MaxLevel = 50;

    /// <summary>Total XP needed to reach <paramref name="level"/>: 0, 60, 180, 360, 600 … (30·L·(L−1)).</summary>
    public static int XpToReach(int level) => level <= 1 ? 0 : 30 * level * (level - 1);

    public static int LevelFor(int xp)
    {
        int level = 1;
        while (level < MaxLevel && xp >= XpToReach(level + 1)) level++;
        return level;
    }

    public static readonly IReadOnlyList<(int Level, Perk Perk, string Description)> Unlocks =
    [
        (2, Perk.KartColor, "pick your kart colour with !color"),
        (3, Perk.LevelBadge, "your level on your name tag"),
        (4, Perk.StartNitro, "start every race holding a Nitro"),
        (6, Perk.FasterBoost, "\"boost\" recharges 25% faster"),
        (8, Perk.PickRacer, "drive as a racer from the roster with !racer"),
        (10, Perk.GoldTag, "a gold name tag"),
        (12, Perk.StartShield, "start every race holding a Mod Shield"),
    ];

    public static bool Has(int level, Perk perk) => Unlocks.Any(u => u.Perk == perk && level >= u.Level);

    public static IEnumerable<string> UnlockedBetween(int fromExclusive, int toInclusive) =>
        Unlocks.Where(u => u.Level > fromExclusive && u.Level <= toInclusive).Select(u => u.Description);

    public static (int Level, string Description)? NextUnlock(int level) =>
        Unlocks.Where(u => u.Level > level).Select(u => ((int, string)?)(u.Level, u.Description)).FirstOrDefault();

    public static string Title(int level) => level switch
    {
        >= 20 => "Legend",
        >= 15 => "Pro",
        >= 10 => "Veteran",
        >= 5 => "Regular",
        _ => "Rookie",
    };
}

/// <summary>How much XP things are worth.</summary>
public static class XpRules
{
    public const int ChatMessage = 2;
    public const double ChatCooldownSeconds = 60;
    public const int TrackVote = 5;
    public const int ChaosVote = 3;
    public const int RaceEntered = 15;
    public const int PerKartBeaten = 4;
    public const int Podium = 20;
    public const int Win = 40;

    /// <summary>XP for finishing <paramref name="place"/> of <paramref name="racers"/> (DNF = entry XP only).</summary>
    public static int ForRace(int place, int racers, bool finished)
    {
        int xp = RaceEntered;
        if (!finished) return xp;
        xp += Math.Max(0, racers - place) * PerKartBeaten;
        if (place <= 3) xp += Podium;
        if (place == 1) xp += Win;
        return xp;
    }
}

/// <summary>A level-up to celebrate: who, from which level to which, and what they unlocked.</summary>
public sealed record LevelUp(ViewerProfile Profile, int From, int To, IReadOnlyList<string> Unlocked);

/// <summary>All viewer profiles. Godot-free: the game saves <see cref="ToJson"/> to user://viewers.json.</summary>
public sealed class ProfileBook
{
    private readonly Dictionary<string, ViewerProfile> _profiles = new();
    private readonly Dictionary<string, DateTime> _lastChatXp = new();

    public int Count => _profiles.Count;
    public bool Dirty { get; private set; }
    public IEnumerable<ViewerProfile> All => _profiles.Values;

    public ViewerProfile Find(string key) => key != null && _profiles.TryGetValue(key, out var p) ? p : null;

    public ViewerProfile GetOrCreate(string key, string name, string platform)
    {
        if (!_profiles.TryGetValue(key, out var p))
        {
            p = new ViewerProfile { Key = key, Name = name, Platform = platform };
            _profiles[key] = p;
        }
        if (!string.IsNullOrWhiteSpace(name)) p.Name = name; // keep up with renames
        Dirty = true;
        return p;
    }

    /// <summary>Adds XP and returns a level-up if one happened.</summary>
    public LevelUp AddXp(ViewerProfile p, int xp, DateTime nowUtc)
    {
        if (xp <= 0) return null;
        int before = p.Level;
        p.Xp += xp;
        p.LastSeenUtc = nowUtc;
        Dirty = true;
        int after = p.Level;
        return after > before ? new LevelUp(p, before, after, Levels.UnlockedBetween(before, after).ToList()) : null;
    }

    /// <summary>Chatting earns a little XP, at most once a minute per viewer.</summary>
    public LevelUp OnChat(string key, string name, string platform, DateTime nowUtc)
    {
        if (_lastChatXp.TryGetValue(key, out var last) && (nowUtc - last).TotalSeconds < XpRules.ChatCooldownSeconds)
            return null;
        _lastChatXp[key] = nowUtc;
        return AddXp(GetOrCreate(key, name, platform), XpRules.ChatMessage, nowUtc);
    }

    public LevelUp OnRaceResult(string key, string name, string platform, int place, int racers, bool finished, DateTime nowUtc)
    {
        var p = GetOrCreate(key, name, platform);
        p.Races++;
        if (finished && place <= 3) p.Podiums++;
        if (finished && place == 1) p.Wins++;
        return AddXp(p, XpRules.ForRace(place, racers, finished), nowUtc);
    }

    public LevelUp OnVote(string key, string name, string platform, int xp, DateTime nowUtc)
    {
        var p = GetOrCreate(key, name, platform);
        p.Votes++;
        return AddXp(p, xp, nowUtc);
    }

    public IReadOnlyList<ViewerProfile> Top(int count) =>
        _profiles.Values.OrderByDescending(p => p.Xp).ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase).Take(count).ToList();

    public static string Describe(ViewerProfile p)
    {
        int level = p.Level;
        string progress = level >= Levels.MaxLevel ? "max level" : $"{Levels.XpToReach(level + 1) - p.Xp} XP to Lv {level + 1}";
        string record = $"{p.Races} race{(p.Races == 1 ? "" : "s")}, {p.Wins} win{(p.Wins == 1 ? "" : "s")}";
        var next = Levels.NextUnlock(level);
        string unlock = next is { } n ? $" • Lv {n.Level}: {n.Description}" : "";
        return $"{p.Name}: Lv {level} {Levels.Title(level)} • {p.Xp} XP ({progress}) • {record}{unlock}";
    }

    // ---- persistence ----

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = false };

    public string ToJson()
    {
        Dirty = false;
        return JsonSerializer.Serialize(_profiles.Values.OrderBy(p => p.Key).ToList(), Json);
    }

    public static ProfileBook FromJson(string json)
    {
        var book = new ProfileBook();
        if (string.IsNullOrWhiteSpace(json)) return book;
        try
        {
            var list = JsonSerializer.Deserialize<List<ViewerProfile>>(json, Json) ?? new();
            foreach (var p in list.Where(p => !string.IsNullOrEmpty(p.Key))) book._profiles[p.Key] = p;
        }
        catch (JsonException)
        {
            // A damaged file shouldn't stop the game; the caller keeps a backup.
        }
        return book;
    }
}

/// <summary>Kart colours viewers can pick with !color.</summary>
public static class KartColors
{
    public static readonly IReadOnlyDictionary<string, string> Named = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["red"] = "e03131", ["orange"] = "f76707", ["yellow"] = "fcc419", ["lime"] = "74b816",
        ["green"] = "2f9e44", ["teal"] = "0ca678", ["cyan"] = "15aabf", ["blue"] = "1c7ed6",
        ["indigo"] = "4263eb", ["purple"] = "ae3ec9", ["pink"] = "f06595", ["white"] = "f1f3f5",
        ["black"] = "212529", ["gold"] = "e8b923", ["brown"] = "8d5524",
    };

    /// <summary>A name from the list or a hex code like #ff8800; null if neither.</summary>
    public static string Parse(string text)
    {
        text = (text ?? "").Trim().TrimStart('#');
        if (Named.TryGetValue(text, out var hex)) return hex;
        return text.Length == 6 && text.All(Uri.IsHexDigit) ? text.ToLowerInvariant() : null;
    }
}
