using HideAndSeek.Core;
using Xunit;

namespace HideAndSeek.Tests;

public sealed class SeekerRotationTests
{
    [Fact]
    public void HiderKilledBySeekerBecomesNextSingleSeeker()
    {
        var rotation = new SeekerRotation();
        rotation.BeginRound(new[] { 1UL });

        rotation.RecordKill(victimId: 2, attackerId: 1, victimWasSeeker: false, attackerWasSeeker: true);

        Assert.Equal(new[] { 2UL }, rotation.ChooseNextSeekers(new[] { 2UL, 3UL }, seekerCount: 1));
    }

    [Fact]
    public void HiderWhoKillsSeekerOverridesEarlierSeekerKillForSingleSeeker()
    {
        var rotation = new SeekerRotation();
        rotation.BeginRound(new[] { 1UL });

        rotation.RecordKill(victimId: 2, attackerId: 1, victimWasSeeker: false, attackerWasSeeker: true);
        rotation.RecordKill(victimId: 1, attackerId: 3, victimWasSeeker: true, attackerWasSeeker: false);

        Assert.Equal(new[] { 3UL }, rotation.ChooseNextSeekers(new[] { 2UL, 3UL, 4UL }, seekerCount: 1));
    }

    [Fact]
    public void SeekerRepeatsAfterWorldDeathWhenNoHiderKilledThem()
    {
        var rotation = new SeekerRotation();
        rotation.BeginRound(new[] { 1UL });

        rotation.RecordKill(victimId: 2, attackerId: 1, victimWasSeeker: false, attackerWasSeeker: true);
        rotation.RecordKill(victimId: 1, attackerId: null, victimWasSeeker: true, attackerWasSeeker: false);

        Assert.Equal(new[] { 1UL }, rotation.ChooseNextSeekers(new[] { 2UL, 3UL }, seekerCount: 1));
    }

    [Fact]
    public void HiderWorldDeathBeforeSeekerKillBecomesNextSingleSeeker()
    {
        var rotation = new SeekerRotation();
        rotation.BeginRound(new[] { 1UL });

        rotation.RecordKill(victimId: 2, attackerId: null, victimWasSeeker: false, attackerWasSeeker: false);
        rotation.RecordKill(victimId: 3, attackerId: 1, victimWasSeeker: false, attackerWasSeeker: true);
        rotation.RecordKill(victimId: 1, attackerId: null, victimWasSeeker: true, attackerWasSeeker: false);

        Assert.Equal(new[] { 2UL }, rotation.ChooseNextSeekers(new[] { 2UL, 3UL, 4UL }, seekerCount: 1));
    }

    [Fact]
    public void HiderSelfDeathBeforeSeekerKillBecomesNextSingleSeeker()
    {
        var rotation = new SeekerRotation();
        rotation.BeginRound(new[] { 1UL });

        rotation.RecordKill(victimId: 2, attackerId: 2, victimWasSeeker: false, attackerWasSeeker: false);
        rotation.RecordKill(victimId: 3, attackerId: 1, victimWasSeeker: false, attackerWasSeeker: true);

        Assert.Equal(new[] { 2UL }, rotation.ChooseNextSeekers(new[] { 2UL, 3UL, 4UL }, seekerCount: 1));
    }

    [Fact]
    public void TwoSeekersUseFirstAndLastDistinctQualifyingCandidates()
    {
        var rotation = new SeekerRotation();
        rotation.BeginRound(new[] { 1UL, 2UL });

        rotation.RecordKill(victimId: 3, attackerId: 1, victimWasSeeker: false, attackerWasSeeker: true);
        rotation.RecordKill(victimId: 4, attackerId: 2, victimWasSeeker: false, attackerWasSeeker: true);
        rotation.RecordKill(victimId: 2, attackerId: 5, victimWasSeeker: true, attackerWasSeeker: false);

        Assert.Equal(new[] { 3UL, 5UL }, rotation.ChooseNextSeekers(new[] { 3UL, 4UL, 5UL, 6UL }, seekerCount: 2));
    }

    [Fact]
    public void TwoSeekersFillFromPreviousSeekersThenEligibleHidersWhenOnlyOneCandidateExists()
    {
        var rotation = new SeekerRotation();
        rotation.BeginRound(new[] { 1UL, 2UL });

        rotation.RecordKill(victimId: 3, attackerId: 1, victimWasSeeker: false, attackerWasSeeker: true);

        Assert.Equal(new[] { 3UL, 1UL }, rotation.ChooseNextSeekers(new[] { 3UL, 4UL, 5UL }, seekerCount: 2));
    }

    [Fact]
    public void TwoSeekersUseFirstAndLastHiderDeathsIncludingWorldAndSelfDeaths()
    {
        var rotation = new SeekerRotation();
        rotation.BeginRound(new[] { 1UL, 2UL });

        rotation.RecordKill(victimId: 3, attackerId: null, victimWasSeeker: false, attackerWasSeeker: false);
        rotation.RecordKill(victimId: 4, attackerId: 1, victimWasSeeker: false, attackerWasSeeker: true);
        rotation.RecordKill(victimId: 5, attackerId: 5, victimWasSeeker: false, attackerWasSeeker: false);

        Assert.Equal(new[] { 3UL, 5UL }, rotation.ChooseNextSeekers(new[] { 3UL, 4UL, 5UL, 6UL }, seekerCount: 2));
    }

    [Theory]
    [InlineData(10, 10, 1)]
    [InlineData(11, 10, 2)]
    [InlineData(5, 4, 2)]
    public void SeekerCountChangesOnlyWhenHidersExceedThreshold(int hiderCount, int threshold, int expected)
    {
        Assert.Equal(expected, HideAndSeekRules.GetSeekerCount(hiderCount, threshold));
    }

    [Theory]
    [InlineData(2, 1, true)]
    [InlineData(1, 1, false)]
    [InlineData(2, 2, false)]
    public void BalanceRequiresMoreHidersThanSeekers(int hiders, int seekers, bool expected)
    {
        Assert.Equal(expected, HideAndSeekRules.HasValidBalance(hiders, seekers));
    }

    [Theory]
    [InlineData(false, "sv_autobunnyhopping 0", "sv_enablebunnyhopping 0")]
    [InlineData(true, "sv_autobunnyhopping 1", "sv_enablebunnyhopping 1")]
    public void BunnyModeCvarsToggleServerSideAutoBhop(bool enabled, string autoBhop, string bunnyHopping)
    {
        Assert.Equal(new[] { autoBhop, bunnyHopping }, BunnyModeCvars.Commands(enabled));
    }
}
