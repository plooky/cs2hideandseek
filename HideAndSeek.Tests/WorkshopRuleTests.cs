using HideAndSeek.Core;
using Xunit;

namespace HideAndSeek.Tests;

public class WorkshopRuleTests
{
    [Theory]
    [InlineData("mp_roundtime", "10.84", "7")]
    [InlineData("mp_roundtime_defuse", "4", "7")]
    [InlineData("mp_roundtime_hostage", "7.000000", null)]
    [InlineData("mp_freezetime", "5", "0")]
    [InlineData("mp_solid_teammates", "1", "0")]
    [InlineData("sv_visiblemaxplayers", "24", "32")]
    [InlineData("sv_cheats", "true", "0")]
    [InlineData("sv_cheats", "false", null)]
    [InlineData("mp_ct_default_grenades", "weapon_decoy", null)]
    [InlineData("mp_buytime", "0", null)]
    public void CorrectOnlyConflictingSettings(string name, string current, string? expected)
    {
        Assert.Equal(expected, WorkshopRules.Correction(name, current, 32));
    }
}
