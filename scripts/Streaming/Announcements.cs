using System.Collections.Generic;
using System.Linq;

namespace CXRacers.Streaming;

/// <summary>Texts the chat bot posts. Kept short: Kick allows 500 characters.</summary>
public static class Announcements
{
    public static string TrackVote(IReadOnlyList<string> tracks, int seconds, bool joinEnabled) =>
        $"🏁 Vote for the next track! Type the number: {Numbered(tracks)} ({seconds}s)" +
        (joinEnabled ? " • Type !join to drive in the next race" : "");

    public static string TrackWinner(string track, int votes, int totalVotes, bool streamerPick) =>
        streamerPick ? $"🏁 The streamer picked {track}!"
        : totalVotes == 0 ? $"🏁 No votes, so it's a random pick: {track}!"
        : $"🏁 {track} wins with {votes} of {totalVotes} vote{(totalVotes == 1 ? "" : "s")}!";

    /// <summary>At GO, when viewers are driving.</summary>
    public static string RaceStart(IReadOnlyList<string> drivers, int boostCooldown)
    {
        string names = string.Join(", ", drivers.Take(10)) + (drivers.Count > 10 ? $" +{drivers.Count - 10} more" : "");
        string boost = boostCooldown > 0 ? $"type boost for a speed boost (every {boostCooldown}s)" : "type boost once for a speed boost";
        return $"🏎️ GO! Driving for chat: {names}. Drivers, {boost}!";
    }

    public static string ChaosVote(IReadOnlyList<string> events, int seconds) =>
        $"💥 CHAOS VOTE! Type the number: {Numbered(events)} ({seconds}s)";

    public static string ChaosResult(string chosen) =>
        chosen == null ? "💥 No chaos votes... the streamer got lucky this time." : $"💥 Chat chose: {chosen}!";

    /// <summary>Top three plus the streamer's place if they're not in it.</summary>
    public static string RaceResults(IReadOnlyList<(int Place, string Name, bool IsStreamer, double? Time)> results)
    {
        var parts = results.Where(r => r.Place <= 3).Select(Line).ToList();
        var streamer = results.FirstOrDefault(r => r.IsStreamer);
        if (streamer.Name != null && streamer.Place > 3) parts.Add($"... {Line(streamer)}");
        return "🏆 Race results: " + string.Join("  ", parts);
    }

    private static string Line((int Place, string Name, bool IsStreamer, double? Time) r) =>
        $"{r.Place}. {r.Name}{(r.Time is double t ? $" ({FormatTime(t)})" : " (DNF)")}";

    public static string FormatTime(double seconds) => $"{(int)(seconds / 60)}:{seconds % 60:00.00}";

    private static string Numbered(IReadOnlyList<string> options) =>
        string.Join("  ", options.Select((o, i) => $"{i + 1}) {o}"));
}
