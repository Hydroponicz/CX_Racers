using System;

namespace CXRacers.Streaming;

/// <summary>Parses the chat commands viewers can type.</summary>
public static class ChatCommands
{
    /// <summary>
    /// Returns a 1-based option number for vote messages like "2", "!2", "#2", "!vote 2", "!v 2";
    /// returns 0 if the message isn't a vote for one of <paramref name="optionCount"/> options.
    /// </summary>
    public static int ParseVote(string text, int optionCount)
    {
        if (string.IsNullOrWhiteSpace(text) || optionCount <= 0) return 0;
        string t = text.Trim();

        if (StartsWithWord(t, "!vote", out var rest) || StartsWithWord(t, "!v", out rest)) t = rest;
        else if (t.StartsWith('!') || t.StartsWith('#')) t = t[1..];

        // Only the first token counts and it must be the whole token: "1st place lol" isn't a vote.
        string token = t.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries) is { Length: > 0 } parts ? parts[0] : "";
        if (token.Length is 0 or > 2) return 0;
        return int.TryParse(token, out int n) && n >= 1 && n <= optionCount ? n : 0;
    }

    /// <summary>
    /// "boost", "!boost", "Boost!", "BOOST" or "boost pls": the first word is boost, with or without "!".
    /// </summary>
    public static bool IsBoost(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        string word = text.Trim().Split(' ', 2)[0].Trim('!');
        return word.Equals("boost", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>True if the message is <c>!command</c> (case-insensitive), with any arguments in <paramref name="args"/>.</summary>
    public static bool IsCommand(string text, string command, out string args)
    {
        args = "";
        if (string.IsNullOrWhiteSpace(text)) return false;
        return StartsWithWord(text.Trim(), "!" + command.TrimStart('!'), out args);
    }

    private static bool StartsWithWord(string text, string word, out string rest)
    {
        rest = "";
        if (!text.StartsWith(word, StringComparison.OrdinalIgnoreCase)) return false;
        if (text.Length == word.Length) return true;
        if (text[word.Length] != ' ') return false;
        rest = text[(word.Length + 1)..].Trim();
        return true;
    }
}
