using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Modules.Cvars;
using CounterStrikeSharp.API.Modules.Timers;
using CounterStrikeSharp.API.Modules.Utils;
using HideAndSeek.Core;

namespace HideAndSeek.Plugin;

public sealed partial class HideAndSeekPlugin
{
    private ConVarBase?[]? protectedSettings;

    // Read settings on the game thread after map initialization. Never write a cvar
    // from its own change callback or look up players while a level is unloading.
    private void KeepWorkshopRules()
    {
        protectedSettings ??= [
            ConVar<bool>.Find("sv_cheats"),
            ConVar<int>.Find("sv_visiblemaxplayers"),
            ConVar<int>.Find("mp_freezetime"),
            ConVar<int>.Find("mp_solid_teammates"),
            ConVar<float>.Find("mp_roundtime"),
            ConVar<float>.Find("mp_roundtime_defuse"),
            ConVar<float>.Find("mp_roundtime_hostage"),
            ConVar<float>.Find("mp_buytime")
        ];
        foreach (var variable in protectedSettings)
        {
            if (variable == null) continue;
            var target = WorkshopRules.Correction(variable.Name, variable.ValueAsString, Server.MaxPlayers);
            if (target != null) Server.ExecuteCommand($"{variable.Name} {target}");
        }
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
        if (rules.WarmupPeriod)
            Server.ExecuteCommand("mp_warmup_end");
        else if (rules.RoundTime != LiveRound.Duration)
            rules.RoundTime = LiveRound.Duration;
        if (Profile is { HiderSlots: > 0 } profile)
            ShareStarts(Math.Min(profile.HiderSlots, Server.MaxPlayers - 1), rules);
    }

    // Reuse known-safe positions inside the hider area, without moving map geometry.
    // The lower-priority starts are only needed after the original ones fill up.
    private void ShareStarts(int slots, CCSGameRules rules)
    {
        var ct = HiderCsTeam() == CsTeam.CounterTerrorist;
        var team = ct ? "info_player_counterterrorist" : "info_player_terrorist";
        var starts = Utilities.FindAllEntitiesByDesignerName<SpawnPoint>(team)
            .Where(s => s.IsValid && s.Enabled && s.AbsOrigin != null).ToArray();
        if (starts.Length == 0 || starts.Any(s => s.Entity?.Name == "hns_shared_start")) return;
        // The game can reject some authored positions. Only use registered seeds
        // when the map supplies more entities than it has usable starts.
        var count = ct ? rules.SpawnPointCount_CT : rules.SpawnPointCount_Terrorist;
        if (count > 0 && count < starts.Length && count < slots)
        {
            var master = ct ? rules.CTSpawnPointsMasterList : rules.TerroristSpawnPointsMasterList;
            var accepted = master.Select(handle => handle.Value).OfType<SpawnPoint>()
                .Where(s => s.IsValid && s.Enabled && s.AbsOrigin != null).ToArray();
            if (accepted.Length > 0) starts = accepted;
        }
        if (starts.Length >= slots) return;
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
