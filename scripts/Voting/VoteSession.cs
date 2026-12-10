using System;
using System.Collections.Generic;
using System.Linq;

namespace CXRacers.Voting;

/// <summary>
/// A timed poll. Each voter key (platform + user id) holds one vote and may change it.
/// Godot-free so it can be unit tested.
/// </summary>
public sealed class VoteSession
{
    private readonly Dictionary<string, int> _ballots = new();
    private readonly int[] _tallies;

    public VoteSession(IEnumerable<string> options, double durationSeconds)
    {
        Options = options.ToList();
        if (Options.Count == 0) throw new ArgumentException("A vote needs at least one option.", nameof(options));
        _tallies = new int[Options.Count];
        Duration = Math.Max(0, durationSeconds);
        Remaining = Duration;
    }

    public IReadOnlyList<string> Options { get; }
    public double Duration { get; }
    public double Remaining { get; private set; }
    public bool IsOpen { get; private set; } = true;
    public int TotalVotes => _ballots.Count;
    public int WinnerIndex { get; private set; } = -1;

    public int GetTally(int optionIndex) => _tallies[optionIndex];

    public float GetShare(int optionIndex) => TotalVotes == 0 ? 0f : (float)_tallies[optionIndex] / TotalVotes;

    /// <summary>Records or changes a vote. Returns false if closed or the option is out of range.</summary>
    public bool Submit(string voterKey, int optionIndex)
    {
        if (!IsOpen || optionIndex < 0 || optionIndex >= Options.Count || string.IsNullOrEmpty(voterKey)) return false;
        if (_ballots.TryGetValue(voterKey, out int previous))
        {
            if (previous == optionIndex) return true;
            _tallies[previous]--;
        }
        _ballots[voterKey] = optionIndex;
        _tallies[optionIndex]++;
        return true;
    }

    /// <summary>Advances the timer. Returns true on the tick the vote closes.</summary>
    public bool Tick(double deltaSeconds, Random rng)
    {
        if (!IsOpen) return false;
        Remaining = Math.Max(0, Remaining - deltaSeconds);
        if (Remaining > 0) return false;
        Close(rng);
        return true;
    }

    /// <summary>Adds time to an open vote.</summary>
    public void Extend(double seconds)
    {
        if (IsOpen && seconds > 0) Remaining += seconds;
    }

    /// <summary>Closes the vote and picks a winner: most votes, ties broken randomly; random if nobody voted.</summary>
    public int Close(Random rng)
    {
        if (!IsOpen) return WinnerIndex;
        IsOpen = false;
        Remaining = 0;
        int best = _tallies.Max();
        var leaders = Enumerable.Range(0, Options.Count).Where(i => _tallies[i] == best).ToList();
        WinnerIndex = leaders[rng.Next(leaders.Count)];
        return WinnerIndex;
    }

    /// <summary>Closes the vote with a forced result (e.g. the streamer clicked an option).</summary>
    public void ForceWinner(int optionIndex)
    {
        if (optionIndex < 0 || optionIndex >= Options.Count) throw new ArgumentOutOfRangeException(nameof(optionIndex));
        IsOpen = false;
        Remaining = 0;
        WinnerIndex = optionIndex;
    }
}
