using CXRacers.Streaming;

namespace CXRacers.Race;

/// <summary>One line of the results table. Time is null for racers who didn't finish.</summary>
public sealed record RaceResult(int Place, string Name, bool IsPlayer, double? Time, ChatPlatform? Platform);
