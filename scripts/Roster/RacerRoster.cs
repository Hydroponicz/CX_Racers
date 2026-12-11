using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace CXRacers.Roster;

/// <summary>
/// One playable character. Comes from data/racers.json, so adding a racer needs no code.
/// Stats are small nudges (-2..+2); a racer's signature item turns up more often for them.
/// </summary>
public sealed class RacerDefinition
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Tagline { get; set; } = "";
    /// <summary>Kart paint, hex like "53fc18".</summary>
    public string Color { get; set; } = "";
    public int Speed { get; set; }
    public int Acceleration { get; set; }
    public int Handling { get; set; }
    /// <summary>An ItemKind name, e.g. "BanHammer".</summary>
    public string SignatureItem { get; set; } = "";
    /// <summary>
    /// Turn applied to the racer's model so it faces forward. glTF/Meshy models usually face +Z
    /// and karts drive toward -Z, hence the default of 180.
    /// </summary>
    public float ModelYaw { get; set; } = 180f;
    /// <summary>Only listed as an opponent/pickable when true (e.g. waiting on permission or a model).</summary>
    public bool Enabled { get; set; } = true;

    [JsonIgnore] public float SpeedFactor => 1f + Math.Clamp(Speed, -2, 2) * 0.02f;
    [JsonIgnore] public float AccelerationFactor => 1f + Math.Clamp(Acceleration, -2, 2) * 0.08f;
    [JsonIgnore] public float HandlingFactor => 1f + Math.Clamp(Handling, -2, 2) * 0.06f;
}

public static class RacerRoster
{
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    /// <summary>Parses racers.json: {"racers": [...]}. Bad or duplicate entries are skipped.</summary>
    public static List<RacerDefinition> Parse(string json, out string error)
    {
        error = "";
        var result = new List<RacerDefinition>();
        if (string.IsNullOrWhiteSpace(json)) return result;
        try
        {
            var file = JsonSerializer.Deserialize<RosterFile>(json, Json);
            foreach (var r in file?.Racers ?? new())
            {
                r.Id = NormalizeId(r.Id.Length > 0 ? r.Id : r.Name);
                if (r.Id.Length == 0 || string.IsNullOrWhiteSpace(r.Name) || result.Any(x => x.Id == r.Id)) continue;
                result.Add(r);
            }
        }
        catch (JsonException e)
        {
            error = e.Message;
        }
        return result;
    }

    /// <summary>Lower-case letters, digits and underscores: safe as a file name for the model slot.</summary>
    public static string NormalizeId(string id) =>
        new string((id ?? "").Trim().ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) ? c : '_').ToArray()).Trim('_');

    /// <summary>Finds a racer by id or (case-insensitive, ignoring spaces) name, or a unique prefix of either.</summary>
    public static RacerDefinition Find(IEnumerable<RacerDefinition> racers, string query)
    {
        string q = NormalizeId(query);
        if (q.Length == 0) return null;
        var list = racers.Where(r => r.Enabled).ToList();
        var exact = list.FirstOrDefault(r => r.Id == q || NormalizeId(r.Name) == q);
        if (exact != null) return exact;
        var prefix = list.Where(r => r.Id.StartsWith(q) || NormalizeId(r.Name).StartsWith(q)).ToList();
        return prefix.Count == 1 ? prefix[0] : null;
    }

    private sealed class RosterFile
    {
        public List<RacerDefinition> Racers { get; set; } = new();
    }
}
