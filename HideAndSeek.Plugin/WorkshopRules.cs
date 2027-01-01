using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Modules.Cvars;
using CounterStrikeSharp.API.Modules.Timers;
using CounterStrikeSharp.API.Modules.Utils;
using HideAndSeek.Core;

namespace HideAndSeek.Plugin;

public sealed partial class HideAndSeekPlugin
{
    private bool correcting;
    private void KeepWorkshopRules(ConVarBase variable)
    {
        if (correcting || !Ready) return;
        var name = variable.Name;
        if (name != "sv_cheats" && !name.StartsWith("mp_") && name != "sv_visiblemaxplayers") return;
        var target = WorkshopRules.Correction(name, variable.ValueAsString, Server.MaxPlayers);
        if (target == null) return;
        try
        {
            correcting = true;
            variable.ValueAsString = target;
        }
        finally { correcting = false; }
    }

    // Workshop logic_auto outputs can run after both server.cfg and round_start.
    private void ScheduleWorkshopRules()
    {
        Server.NextFrame(ApplyWorkshopRules);
        AddTimer(0.5f, ApplyWorkshopRules, TimerFlags.STOP_ON_MAPCHANGE);
    }

    private void ApplyWorkshopRules()
    {
        if (!Ready) return;
        Server.ExecuteCommand("sv_cheats 0; mp_freezetime 0; mp_solid_teammates 0; mp_buytime 0");
        Server.ExecuteCommand("mp_roundtime 7; mp_roundtime_defuse 7; mp_roundtime_hostage 7");
        Server.ExecuteCommand($"sv_visiblemaxplayers {Server.MaxPlayers}");
        if (Rules is not { } rules) return;
        if (!rules.WarmupPeriod && rules.RoundTime != LiveRound.Duration)
            rules.RoundTime = LiveRound.Duration;
        if (Profile is { HiderSlots: > 0 } profile)
            ShareStarts(Math.Min(profile.HiderSlots, Server.MaxPlayers - 1));
    }

    // Reuse known-safe positions inside the hider area, without moving map geometry.
    // The lower-priority starts are only needed after the original ones fill up.
    private void ShareStarts(int slots)
    {
        var team = HiderCsTeam() == CsTeam.CounterTerrorist ? "info_player_counterterrorist" : "info_player_terrorist";
        var starts = Utilities.FindAllEntitiesByDesignerName<SpawnPoint>(team)
            .Where(s => s.IsValid && s.Enabled && s.AbsOrigin != null).ToArray();
        if (starts.Length == 0 || starts.Length >= slots) return;
        var priority = starts.Max(s => s.Priority) + 1;
        for (int i = starts.Length; i < slots; ++i)
        {
            var seed = starts[i % starts.Length];
            var extra = Utilities.CreateEntityByName<SpawnPoint>(team);
            if (extra == null) break;
            using var values = new CEntityKeyValues();
            values.SetVector("origin", seed.AbsOrigin!);
            if (seed.AbsRotation is { } angles) values.SetAngle("angles", angles);
            values.SetBool("enabled", true);
            values.SetInt("priority", priority);
            values.SetString("targetname", "hns_shared_start");
            extra.DispatchSpawn(values);
        }
    }
}
