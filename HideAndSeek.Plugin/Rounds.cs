using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Modules.Cvars;
using CounterStrikeSharp.API.Modules.Entities.Constants;
using CounterStrikeSharp.API.Modules.Utils;
using HideAndSeek.Core;

namespace HideAndSeek.Plugin;

public sealed partial class HideAndSeekPlugin
{
    private readonly LiveRound round = new();
    private readonly HashSet<ulong> roster = new();
    private ulong[] forcedNext = [];
    private ulong[] replay = [];
    private bool Enabled => !adminStopped && config.AutoStart;
    private CCSGameRulesProxy? proxy;
    private double nextCheck, nextRestart;
    private CCSGameRules? Rules
    {
        get
        {
            if (proxy?.IsValid != true)
                proxy = Utilities.FindAllEntitiesByDesignerName<CCSGameRulesProxy>("cs_gamerules").FirstOrDefault();
            return proxy?.GameRules;
        }
    }

    private void InstallRoundHandlers()
    {
        LoadMaps();
        RegisterListener<Listeners.OnMapStart>(MapStarted);
        RegisterListener<Listeners.OnMapEnd>(() =>
        {
            CancelRound();
            FinishMenus();
            round.ResetVoteCounter();
            proxy = null;
            currentMap = "";
        });
        RegisterListener<Listeners.OnTick>(Tick);
        RegisterListener<Listeners.OnPlayerTakeDamagePre>(Protect);
        RegisterEventHandler<EventServerSpawn>((ev, _) =>
        {
            IdentifyMap(ev.Addonname, ev.Mapname);
            return HookResult.Continue;
        });
        RegisterEventHandler<EventRoundPrestart>((_, _) =>
        {
            PrepareTeams();
            return HookResult.Continue;
        });
        RegisterEventHandler<EventPlayerSpawn>((ev, _) =>
        {
            if (ev.Userid is { IsValid: true } player && ShouldHold(player))
                Hold(player);
            return HookResult.Continue;
        });
        RegisterEventHandler<EventRoundStart>((_, _) =>
        {
            StartRound();
            return HookResult.Continue;
        });
        RegisterEventHandler<EventPlayerDeath>((ev, _) =>
        {
            if (!round.Live || !TryGetPlayerId(ev.Userid, out var victim) || !roster.Contains(victim))
                return HookResult.Continue;
            ulong? attacker = TryGetPlayerId(ev.Attacker, out var id) && roster.Contains(id) ? id : null;
            rotation.RecordKill(victim, attacker, currentSeekers.Contains(victim),
                attacker.HasValue && currentSeekers.Contains(attacker.Value));
            return HookResult.Continue;
        }, HookMode.Pre);
        RegisterEventHandler<EventRoundEnd>((ev, _) =>
        {
            // Scripted maps can finish independently of the server clock.
            if (ev.Winner is 2 or 3 && Rules?.GameRestart != true && round.Finish())
            {
                ReleaseAll();
                if (round.VoteDue) StartVote();
            }
            return HookResult.Continue;
        });
        AddCommand("css_hnsvote", "Reopen the current map ballot.", (player, _) =>
        {
            if (player != null) ShowVote(player);
        });
        foreach (var command in new[] { "buy", "autobuy", "rebuy", "buyrandom" })
            AddCommandListener(command, (_, _) => Enabled ? HookResult.Handled : HookResult.Continue);
        AddCommandListener("jointeam", (player, cmd) =>
        {
            if (player == null || !round.Live || !roster.Contains(PlayerIdOrZero(player)) ||
                cmd.ArgCount < 2 || cmd.GetArg(1) == "1") return HookResult.Continue;
            player.PrintToChat($"{Prefix} Teams are assigned at round start.");
            return HookResult.Handled;
        });
    }

    private void StartRound()
    {
        ApplyServerCvars();
        if (maps.Count != 0) Server.NextFrame(ApplyWorkshopRules);
        if (!Enabled || !Ready || round.Live || round.VoteDue || Rules?.WarmupPeriod != false)
        {
            if (!round.Live) ReleaseAll();
            return;
        }
        // Some maps reload the plugin after prestart. Restart once players are ready.
        if (roster.Count < 3 || !roster.SetEquals(ActivePlayers().Select(PlayerIdOrZero)))
        {
            CancelRound();
            return;
        }
        rotation.StartLiveRound(currentSeekers, roster);
        forcedNext = replay = [];
        round.Start(Server.CurrentTime, Profile?.MapCountdown == true);
        foreach (var player in ActivePlayers())
        {
            bool seeker = currentSeekers.Contains(PlayerIdOrZero(player));
            if (ShouldHold(player)) Hold(player);
            player.PrintToChat($"{Prefix} You are a {(seeker ? "seeker" : "hider")}.");
        }
        if (Profile?.MapEquipment != true) Server.NextFrame(EnsureKnives);
        if (round.Holding(Server.CurrentTime)) Server.PrintToChatAll($"{Prefix} Hide now! Seekers released in 30 seconds.");
    }

    // Workshop logic_auto outputs can run after server.cfg and after round_start.
    // Leave the map's doors, teleports, equipment and health triggers alone.
    private void ApplyWorkshopRules()
    {
        Server.ExecuteCommand("sv_cheats 0; mp_freezetime 0; mp_solid_teammates 0; mp_buytime 0");
        Server.ExecuteCommand("mp_roundtime 7; mp_roundtime_defuse 7; mp_roundtime_hostage 7");
        Server.ExecuteCommand($"sv_visiblemaxplayers {Server.MaxPlayers}");
        if (Rules is { WarmupPeriod: false } rules && rules.RoundTime != LiveRound.Duration)
            rules.RoundTime = LiveRound.Duration;
    }

    private void EnsureKnives()
    {
        if (!round.Live || Profile?.MapEquipment == true) return;
        foreach (var player in ActivePlayers())
        {
            if (!player.PawnIsAlive || !roster.Contains(PlayerIdOrZero(player))) continue;
            var services = player.PlayerPawn.Value?.WeaponServices;
            // The server preset disables stock pistols. Never strip a scripted map loadout.
            if (services != null && !services.MyWeapons.Any(w => w.Value?.IsValid == true))
                player.GiveNamedItem("weapon_knife");
        }
    }

    private void CancelRound()
    {
        if (round.Live) replay = currentSeekers.ToArray();
        round.Cancel();
        roster.Clear();
        ReleaseAll();
    }

    private void Tick()
    {
        double now = Server.CurrentTime;
        if (round.Holding(now))
        {
            foreach (var id in currentSeekers)
            {
                if (!held.TryGetValue(id, out var state)) continue;
                if (state.Pawn.Value is { } pawn && pawn.TeamNum != (byte)SeekerCsTeam())
                {
                    state.Restore();
                    held.Remove(id);
                }
                else state.BlockAttacks();
            }
        }
        else if (held.Count > 0 && round.Live)
        {
            ReleaseAll();
            Server.PrintToChatAll($"{Prefix} Seekers released!");
        }
        if (now < nextCheck) return;
        nextCheck = now + 0.15;
        if (maps.Count != 0 && ConVar.Find("sv_cheats") is { } cheats && cheats.GetPrimitiveValue<bool>())
            cheats.SetValue(false);
        if (ProcessVote(now) || !Enabled || !Ready || Rules is not { WarmupPeriod: false } rules) return;
        if (!round.Live)
        {
            if (now >= nextRestart && rules.RoundWinStatus == 0 && !rules.GameRestart &&
                roster.Count == 0 && ActivePlayers().Count >= 3)
            {
                nextRestart = now + 6;
                Server.ExecuteCommand("mp_restartgame 1");
            }
            return;
        }
        if (now < round.EndAt - LiveRound.Duration + 0.75) return;
        int hiders = 0, seekers = 0;
        foreach (var player in ActivePlayers())
        {
            ulong id = PlayerIdOrZero(player);
            if (!roster.Contains(id) || !player.PawnIsAlive) continue;
            if (currentSeekers.Contains(id)) seekers++;
            else hiders++;
        }
        var result = round.Outcome(now, hiders, seekers);
        if (result == Winner.None || !round.Finish()) return;
        ReleaseAll();
        var side = result == Winner.Seekers ? SeekerCsTeam() : HiderCsTeam();
        var reason = result == Winner.Draw ? RoundEndReason.RoundDraw :
            side == CsTeam.CounterTerrorist ? RoundEndReason.CTsWin : RoundEndReason.TerroristsWin;
        Server.PrintToChatAll($"{Prefix} " + (result == Winner.Draw ? "Draw." : $"{result} win!"));
        // Reserve intermission for the complete vote before CS2 starts another round.
        rules.TerminateRound(round.VoteDue && maps.Count >= 6 ? 19f : 4f, reason);
        if (round.VoteDue) StartVote();
    }

    public override void Unload(bool hotReload)
    {
        CancelRound();
        FinishMenus();
        if (!hotReload) Server.ExecuteCommand("mp_ignore_round_win_conditions 0");
    }
}
