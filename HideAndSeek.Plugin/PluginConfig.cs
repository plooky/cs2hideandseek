using HideAndSeek.Core;

namespace HideAndSeek.Plugin;

public sealed class PluginConfig
{
    public string SeekerTeam { get; set; } = "CT";

    public int TwoSeekerHiderThreshold { get; set; } = HideAndSeekRules.DefaultTwoSeekerHiderThreshold;

    public bool AutoStart { get; set; } = true;

    public bool BunnyMode { get; set; }
}
