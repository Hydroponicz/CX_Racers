using CXRacers.Streaming;
using CXRacers.Voting;
using Xunit;

namespace CXRacers.Tests;

public class ChatCommandTests
{
    [Theory]
    [InlineData("2", 3, 2)]
    [InlineData(" 3 ", 3, 3)]
    [InlineData("!2", 3, 2)]
    [InlineData("#1", 3, 1)]
    [InlineData("!vote 3", 3, 3)]
    [InlineData("!VOTE 1 please", 3, 1)]
    [InlineData("!v 2", 3, 2)]
    [InlineData("1 gogogo", 3, 1)]
    [InlineData("4", 3, 0)]
    [InlineData("0", 3, 0)]
    [InlineData("1st place lol", 3, 0)]
    [InlineData("100", 3, 0)]
    [InlineData("!voter 1", 3, 0)]
    [InlineData("hello", 3, 0)]
    [InlineData("", 3, 0)]
    public void ParsesVotes(string text, int options, int expected) =>
        Assert.Equal(expected, ChatCommands.ParseVote(text, options));

    [Fact]
    public void ParsesCommands()
    {
        Assert.True(ChatCommands.IsCommand("!join", "join", out var args));
        Assert.Equal("", args);
        Assert.True(ChatCommands.IsCommand("!Boost now", "boost", out args));
        Assert.Equal("now", args);
        Assert.False(ChatCommands.IsCommand("!joinme", "join", out _));
        Assert.False(ChatCommands.IsCommand("join", "join", out _));
    }
}

public class VoteSessionTests
{
    [Fact]
    public void OneVotePerViewerAndVotesCanChange()
    {
        var vote = new VoteSession(["A", "B", "C"], 10);
        Assert.True(vote.Submit("Twitch:1", 0));
        Assert.True(vote.Submit("Twitch:1", 0));
        Assert.True(vote.Submit("Kick:1", 1));
        Assert.True(vote.Submit("Twitch:1", 1)); // changed mind
        Assert.Equal(0, vote.GetTally(0));
        Assert.Equal(2, vote.GetTally(1));
        Assert.Equal(2, vote.TotalVotes);
        Assert.Equal(1f, vote.GetShare(1));
        Assert.False(vote.Submit("x", 5));
    }

    [Fact]
    public void ClosesWhenTimerRunsOutAndPicksMostVotes()
    {
        var vote = new VoteSession(["A", "B", "C"], 1);
        vote.Submit("a", 2);
        vote.Submit("b", 2);
        vote.Submit("c", 0);
        Assert.False(vote.Tick(0.5, new Random(1)));
        Assert.True(vote.Tick(0.6, new Random(1)));
        Assert.False(vote.IsOpen);
        Assert.Equal(2, vote.WinnerIndex);
        Assert.False(vote.Submit("late", 0));
    }

    [Fact]
    public void TiesAndEmptyVotesPickAmongLeaders()
    {
        for (int seed = 0; seed < 20; seed++)
        {
            var tie = new VoteSession(["A", "B", "C"], 1);
            tie.Submit("a", 0);
            tie.Submit("b", 2);
            Assert.Contains(tie.Close(new Random(seed)), new[] { 0, 2 });

            var empty = new VoteSession(["A", "B"], 1);
            Assert.InRange(empty.Close(new Random(seed)), 0, 1);
        }
    }

    [Fact]
    public void ExtendAndForce()
    {
        var vote = new VoteSession(["A", "B"], 5);
        vote.Extend(10);
        Assert.Equal(15, vote.Remaining);
        vote.Submit("a", 0);
        vote.ForceWinner(1);
        Assert.Equal(1, vote.WinnerIndex);
        Assert.False(vote.IsOpen);
    }

    [Fact]
    public void VoterKeyFallsBackToName()
    {
        var msg = new ChatMessage(ChatPlatform.Local, "", "Alice", "1");
        Assert.Equal("Local:alice", msg.VoterKey);
    }
}
