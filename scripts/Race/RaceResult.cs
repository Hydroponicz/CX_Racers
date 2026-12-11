using CXRacers.Streaming;

namespace CXRacers.Race;

/// <summary>One line of the results table. Time is null for racers who didn't finish.</summary>
public sealed record RaceResult(int Place, string Name, bool IsPlayer, double? Time, ChatPlatform? Platform)
{
    /// <summary>Extra text for the results table, e.g. "+52 XP  ⬆ Lv 5".</summary>
    public string Note { get; init; } = "";
}
