using HideAndSeek.Core;
using Xunit;

namespace HideAndSeek.Tests;

public class PublicServerTests
{
    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 0)]
    [InlineData(2, 0)]
    [InlineData(3, 1)]
    [InlineData(11, 1)]
    [InlineData(12, 2)]
    [InlineData(22, 2)]
    [InlineData(23, 3)]
    [InlineData(32, 3)]
    public void PopulationControlsCapacity(int count, int expected)
    {
        Assert.Equal(expected, HideAndSeekRules.GetSeekerCountForTotalPlayers(count, 10));
    }

    [Fact]
    public void WaitingHiderIsAheadOfLaterKillsAcrossMapAndRestart()
    {
        var r = new SeekerRotation();
        r.BeginRound([1, 2, 3]);
        r.RecordKill(1, 5, true, false);
        r.RecordKill(2, 6, true, false);
        r.RecordKill(3, 7, true, false);
        ulong[] active = [4, 5, 6, 7, 8];
        Assert.Equal(new ulong[] {5, 6}, r.ChooseNextSeekers(active, 2));
        Assert.Equal(new ulong[] {5, 6, 7}, r.Waiting);
        r.StartLiveRound([5, 6], active);
        r.RecordKill(5, 8, true, false);
        r.RecordKill(6, 7, true, false);
        r.Reset();
        Assert.Equal(new ulong[] {7, 8}, r.Waiting);
        Assert.Equal(new ulong[] {7}, r.ChooseNextSeekers(active, 1, [4]));
        r.StartLiveRound([7], active);
        Assert.Equal(new ulong[] {8}, r.Waiting);
    }

    [Fact]
    public void OneSpotPerKillerEvenAfterDying()
    {
        var r = new SeekerRotation();
        r.BeginRound([1, 2, 3]);
        r.RecordKill(4, 1, false, true);
        r.RecordKill(1, 5, true, false);
        r.RecordKill(2, 5, true, false);
        r.RecordKill(5, 3, false, true);
        r.RecordKill(6, 3, false, true);
        Assert.Equal(new ulong[] {5}, r.Waiting);
        Assert.Equal(new ulong[] {5, 4}, r.ChooseNextSeekers([4, 5, 6], 2));
        r.StartLiveRound([5, 4], [4, 5, 6]);
        Assert.Empty(r.Waiting);
    }

    [Fact]
    public void ThirdIsRandomAndCanBeASurvivor()
    {
        var r = new SeekerRotation();
        r.BeginRound([1, 2]);
        r.RecordKill(3, 1, false, true);
        r.RecordKill(4, 1, false, true);
        var random = new Random(1234);
        var seen = new HashSet<ulong>();
        for (int i = 0; i < 100; i++)
        {
            var players = r.ChooseNextSeekers([3, 4, 5, 6, 7], 3, random: random);
            Assert.Equal(new ulong[] {3, 4}, players.Take(2));
            seen.Add(players[2]);
        }
        Assert.True(seen.SetEquals([5, 6, 7]));
    }

    [Fact]
    public void SkipDisconnectedSeekersAndQueueEntries()
    {
        var r = new SeekerRotation();
        r.BeginRound([1, 2]);
        r.RecordKill(1, 3, true, false);
        var active = new HashSet<ulong>{4, 5, 6, 7, 8};
        var picks = r.ChooseNextSeekers(active, 3, connected: active);
        Assert.Equal(3, picks.Distinct().Count());
        Assert.All(picks, id => Assert.Contains(id, active));
        r.StartLiveRound(picks, active);
        Assert.Empty(r.Waiting);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void CountdownAndTimeoutShareOneClock(bool usesMapTimer)
    {
        var r = new LiveRound();
        r.Start(100, usesMapTimer);
        Assert.Equal(!usesMapTimer, r.Holding(100));
        Assert.Equal(!usesMapTimer, r.Holding(129.99));
        Assert.False(r.Holding(130));
        Assert.Equal(Winner.None, r.Outcome(519.9, 1, 1));
        Assert.Equal(Winner.Hiders, r.Outcome(520, 1, 1));
        Assert.Equal(Winner.Seekers, r.Outcome(200, 0, 2));
        Assert.Equal(Winner.Hiders, r.Outcome(200, 2, 0));
    }

    [Fact]
    public void OneVoteAfterThreeLiveResultsOnly()
    {
        var r = new LiveRound();
        r.Start(1, false);
        r.Cancel();
        Assert.False(r.Finish());
        Assert.False(r.Holding(2));
        for (int n = 1; n <= 3; n++)
        {
            r.Start(n, false);
            Assert.True(r.Finish());
            Assert.False(r.Finish());
            Assert.Equal(n == 3, r.VoteDue);
        }
        Assert.Throws<InvalidOperationException>(() => r.Start(5, true));
        r.ResetVoteCounter();
        r.Start(6, false);
        Assert.Equal(0, r.Completed);
    }

    [Fact]
    public void BallotExcludesCurrentAndAcceptsOnlyOneChoicePerHuman()
    {
        var random = new Random(88);
        var vote = new MapVote(Enumerable.Range(1, 14).Select(i => i.ToString()), "5", random);
        Assert.Equal(5, vote.Maps.Distinct().Count());
        Assert.DoesNotContain("5", vote.Maps);
        Assert.Contains(vote.Resolve(random), vote.Maps);
        Assert.False(vote.Cast(0, MapVote.Extend));
        Assert.False(vote.Cast(1, "5"));
        Assert.True(vote.Cast(1, MapVote.Extend));
        Assert.False(vote.Cast(1, vote.Maps[0]));
        Assert.True(vote.Cast(2, vote.Maps[0]));
        Assert.Contains(vote.Resolve(random), new[] {vote.Maps[0], MapVote.Extend});
        Assert.True(vote.Cast(3, MapVote.Extend));
        Assert.Equal(MapVote.Extend, vote.Resolve(random));
    }
}
