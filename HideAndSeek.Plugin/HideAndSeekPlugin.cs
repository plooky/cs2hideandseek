using System.Text.Json;
using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Modules.Admin;
using CounterStrikeSharp.API.Modules.Commands;
using CounterStrikeSharp.API.Modules.Menu;
using CounterStrikeSharp.API.Modules.Utils;
using HideAndSeek.Core;
using Microsoft.Extensions.Logging;

namespace HideAndSeek.Plugin;

public sealed partial class HideAndSeekPlugin : BasePlugin
{
    private const string Prefix = "[HNS]";
    private static readonly string[] AdminPermission = { "@hns/admin" };

    private readonly JsonSerializerOptions jsonOptions = new() { WriteIndented = true };
    private readonly SeekerRotation rotation = new();
    private readonly HashSet<ulong> currentSeekers = new();
    private PluginConfig config = new();
    private bool adminStopped;

    public override string ModuleName => "HideAndSeek";
    public override string ModuleVersion => "0.2.3";
    public override string ModuleAuthor => "plooky";
    public override string ModuleDescription => "Hide and Seek game mode controller.";

    private string ConfigPath => Path.Combine(ModuleDirectory, "hns_config.json");

    public override void Load(bool hotReload)
    {
        LoadConfig();

        AddCommand("css_hns", "Open the Hide and Seek admin menu.", OnHnsCommand);
        AddCommand("css_hns_reload", "Reload Hide and Seek configuration.", OnReloadCommand);

        InstallRoundHandlers();
        Logger.LogInformation("Hide and Seek loaded with {Count} maps.", maps.Count);
        if (hotReload) Server.NextFrame(() =>
        {
            MapStarted(Server.MapName);
            StartOrRestart("Hide and Seek hot reload");
        });
    }

    private void OnHnsCommand(CCSPlayerController? player, CommandInfo command)
    {
        if (!HasAdmin(player))
        {
            command.ReplyToCommand($"{Prefix} You do not have access to Hide and Seek admin controls.");
            return;
        }

        if (command.ArgCount <= 1)
        {
            if (player == null)
            {
                command.ReplyToCommand($"{Prefix} Usage: css_hns start|stop|restart|reset|team <ct|t>|threshold <number>|bunny <on|off>|force <player> [player] [player]");
                return;
            }

            OpenMenu(player);
            return;
        }

        var action = command.GetArg(1).ToLowerInvariant();
        switch (action)
        {
            case "start":
            case "resume":
                adminStopped = false;
                StartOrRestart("Hide and Seek started by admin");
                command.ReplyToCommand($"{Prefix} Started.");
                break;
            case "stop":
            case "pause":
                adminStopped = true;
                CancelRound();
                command.ReplyToCommand($"{Prefix} Stopped. Use !hns start when players are ready.");
                Server.PrintToChatAll($"{Prefix} Hide and Seek is stopped.");
                break;
            case "restart":
                StartOrRestart("Hide and Seek round restarted by admin");
                command.ReplyToCommand($"{Prefix} Restarting round.");
                break;
            case "reset":
                ResetRotation();
                StartOrRestart("Hide and Seek rotation reset by admin");
                command.ReplyToCommand($"{Prefix} Rotation reset.");
                break;
            case "team":
                SetTeamCommand(command);
                break;
            case "threshold":
                SetThresholdCommand(command);
                break;
            case "bunny":
            case "bunnymode":
                SetBunnyModeCommand(command);
                break;
            case "force":
                ForceSeekersCommand(command);
                break;
            case "status":
                PrintStatus(command);
                break;
            default:
                command.ReplyToCommand($"{Prefix} Unknown action. Usage: !hns start|stop|restart|reset|team|threshold|bunny|force|status");
                break;
        }
    }

    private void OnReloadCommand(CCSPlayerController? player, CommandInfo command)
    {
        if (!HasAdmin(player))
        {
            command.ReplyToCommand($"{Prefix} You do not have access to reload Hide and Seek.");
            return;
        }

        LoadConfig();
        ApplyServerCvars();
        command.ReplyToCommand($"{Prefix} Hide and Seek config reloaded.");
    }

    private void OpenMenu(CCSPlayerController player)
    {
        var menu = new ChatMenu("Hide and Seek");
        menu.AddMenuOption(adminStopped ? "Start" : "Restart round", (admin, _) =>
        {
            adminStopped = false;
            StartOrRestart("Hide and Seek started from menu");
            admin.PrintToChat($"{Prefix} Round restart queued.");
        });
        menu.AddMenuOption(adminStopped ? "Start" : "Stop", (admin, _) =>
        {
            adminStopped = !adminStopped;
            if (adminStopped) CancelRound();
            admin.PrintToChat(adminStopped ? $"{Prefix} Stopped." : $"{Prefix} Started.");
            if (!adminStopped)
            {
                StartOrRestart("Hide and Seek started from menu");
            }
        });
        menu.AddMenuOption("Reset rotation", (admin, _) =>
        {
            ResetRotation();
            StartOrRestart("Hide and Seek rotation reset from menu");
            admin.PrintToChat($"{Prefix} Rotation reset.");
        });
        menu.AddMenuOption($"Seeker side: {EffectiveSide}", (admin, _) =>
        {
            if (Profile?.SeekerTeam != null)
            {
                admin.PrintToChat($"{Prefix} This map requires {EffectiveSide} seekers.");
                return;
            }
            config.SeekerTeam = NormalizeTeamName(config.SeekerTeam) == "CT" ? "T" : "CT";
            SaveConfig();
            ResetRotation();
            StartOrRestart("Hide and Seek seeker side changed");
            admin.PrintToChat($"{Prefix} Seeker side set to {NormalizeTeamName(config.SeekerTeam)}.");
        });
        menu.AddMenuOption($"Threshold +1 ({config.TwoSeekerHiderThreshold})", (admin, _) =>
        {
            config.TwoSeekerHiderThreshold++;
            SaveConfig();
            admin.PrintToChat($"{Prefix} Two-seeker threshold is now {config.TwoSeekerHiderThreshold} hiders.");
            OpenMenu(admin);
        });
        menu.AddMenuOption($"Threshold -1 ({config.TwoSeekerHiderThreshold})", (admin, _) =>
        {
            config.TwoSeekerHiderThreshold = Math.Max(2, config.TwoSeekerHiderThreshold - 1);
            SaveConfig();
            admin.PrintToChat($"{Prefix} Two-seeker threshold is now {config.TwoSeekerHiderThreshold} hiders.");
            OpenMenu(admin);
        });
        menu.AddMenuOption($"BunnyMode: {(config.BunnyMode ? "On" : "Off")}", (admin, _) =>
        {
            SetBunnyMode(!config.BunnyMode);
            admin.PrintToChat($"{Prefix} BunnyMode {(config.BunnyMode ? "enabled" : "disabled")}.");
            OpenMenu(admin);
        });
        menu.AddMenuOption("Force seeker", (admin, _) => OpenForceSeekerMenu(admin));
        menu.Open(player);
    }

    private void OpenForceSeekerMenu(CCSPlayerController admin)
    {
        var players = ActivePlayers();
        var menu = new ChatMenu("Force seeker");
        foreach (var player in players)
        {
            var target = player;
            menu.AddMenuOption(target.PlayerName, (caller, _) =>
            {
                if (TryGetPlayerId(target, out var id))
                {
                    ForceSeekers(new[] { id });
                    caller.PrintToChat($"{Prefix} Forced {target.PlayerName} as seeker.");
                }
            });
        }

        menu.Open(admin);
    }

    private void SetTeamCommand(CommandInfo command)
    {
        if (Profile?.SeekerTeam != null)
        {
            command.ReplyToCommand($"{Prefix} This map requires {EffectiveSide} seekers.");
            return;
        }
        if (command.ArgCount <= 2)
        {
            command.ReplyToCommand($"{Prefix} Usage: !hns team ct|t");
            return;
        }

        var team = command.GetArg(2).Trim().ToUpperInvariant();
        if (team != "CT" && team != "T")
        {
            command.ReplyToCommand($"{Prefix} Seeker team must be CT or T.");
            return;
        }

        config.SeekerTeam = team;
        SaveConfig();
        ResetRotation();
        StartOrRestart("Hide and Seek seeker side changed by admin");
        command.ReplyToCommand($"{Prefix} Seeker team set to {team}.");
    }

    private void SetThresholdCommand(CommandInfo command)
    {
        if (command.ArgCount <= 2 || !int.TryParse(command.GetArg(2), out var threshold) || threshold < 2)
        {
            command.ReplyToCommand($"{Prefix} Usage: !hns threshold <number greater than 1>");
            return;
        }

        config.TwoSeekerHiderThreshold = threshold;
        SaveConfig();
        command.ReplyToCommand($"{Prefix} Two-seeker threshold set to {threshold} hiders.");
    }

    private void SetBunnyModeCommand(CommandInfo command)
    {
        if (command.ArgCount <= 2)
        {
            command.ReplyToCommand($"{Prefix} Usage: !hns bunny on|off");
            return;
        }

        var value = command.GetArg(2).ToLowerInvariant();
        switch (value)
        {
            case "1":
            case "on":
            case "true":
            case "enable":
            case "enabled":
                SetBunnyMode(true);
                command.ReplyToCommand($"{Prefix} BunnyMode enabled.");
                break;
            case "0":
            case "off":
            case "false":
            case "disable":
            case "disabled":
                SetBunnyMode(false);
                command.ReplyToCommand($"{Prefix} BunnyMode disabled.");
                break;
            default:
                command.ReplyToCommand($"{Prefix} Usage: !hns bunny on|off");
                break;
        }
    }

    private void ForceSeekersCommand(CommandInfo command)
    {
        if (command.ArgCount <= 2)
        {
            command.ReplyToCommand($"{Prefix} Usage: !hns force <player name, slot, or steamid64> [player] [player]");
            return;
        }

        var forced = new List<ulong>();
        for (var i = 2; i < command.ArgCount; i++)
        {
            var player = FindPlayer(command.GetArg(i));
            if (player == null || !TryGetPlayerId(player, out var id))
            {
                command.ReplyToCommand($"{Prefix} Could not find player: {command.GetArg(i)}");
                return;
            }

            forced.Add(id);
        }

        ForceSeekers(forced);
        command.ReplyToCommand($"{Prefix} Forced seeker rotation for the next round.");
    }

    private void ForceSeekers(IEnumerable<ulong> seekerIds)
    {
        forcedNext = seekerIds.Where(id => id != 0).Distinct().Take(3).ToArray();
        adminStopped = false;
        StartOrRestart("Hide and Seek seekers forced by admin");
    }

    private void PrintStatus(CommandInfo command)
    {
        var players = ActivePlayers();
        var desiredSeekers = DesiredSeekerCount(players.Count);
        var hiders = Math.Max(0, players.Count - desiredSeekers);
        command.ReplyToCommand($"{Prefix} map={currentMap}, live={round.Live}, rounds={round.Completed}, queue={rotation.Waiting.Count}, holding={round.Holding(Server.CurrentTime)}, stopped={adminStopped}, players={players.Count}, desired_seekers={desiredSeekers}, hiders={hiders}, threshold={config.TwoSeekerHiderThreshold}, seeker_team={EffectiveSide}, bunny_mode={config.BunnyMode}");
        if (Rules is not { } rules) return;
        var alive = Utilities.GetPlayers().Where(p => p.IsValid && p.PawnIsAlive).ToList();
        int hiderStarts = Utilities.FindAllEntitiesByDesignerName<SpawnPoint>(HiderCsTeam() == CsTeam.CounterTerrorist ?
            "info_player_counterterrorist" : "info_player_terrorist").Count(p => p.IsValid && p.Enabled);
        command.ReplyToCommand($"{Prefix} countdown={(Profile?.MapCountdown == true ? "map" : "server")}, round_seconds={rules.RoundTime}, slots={Server.MaxPlayers}, hider_starts={hiderStarts}, spawns_t={rules.SpawnPointCount_Terrorist}, spawns_ct={rules.SpawnPointCount_CT}, alive_t={alive.Count(p => p.TeamNum == (int)CsTeam.Terrorist)}, alive_ct={alive.Count(p => p.TeamNum == (int)CsTeam.CounterTerrorist)}");
    }

    private void StartOrRestart(string reason)
    {
        CancelRound();
        ApplyServerCvars();
        Server.PrintToChatAll($"{Prefix} {reason}.");
        Server.ExecuteCommand("mp_restartgame 1");
    }

    private void ResetRotation()
    {
        replay = [];
        rotation.Reset();
        currentSeekers.Clear();
    }

    private void PrepareTeams()
    {
        ReleaseAll();
        round.Cancel();
        roster.Clear();
        if (!Enabled || !Ready || round.VoteDue || Rules?.WarmupPeriod != false) return;
        var players = ActivePlayers();
        var active = players.Select(PlayerIdOrZero).ToHashSet();
        if (active.Count < 3) return;
        var count = DesiredSeekerCount(active.Count);
        var hiders = active.Except(rotation.CurrentSeekers);
        var selected = rotation.ChooseNextSeekers(hiders, count, forcedNext.Concat(replay), Random.Shared, active);
        if (!HideAndSeekRules.HasValidBalance(active.Count - selected.Count, selected.Count)) return;
        currentSeekers.Clear();
        currentSeekers.UnionWith(selected);
        roster.UnionWith(active);
        foreach (var player in players)
        {
            var team = currentSeekers.Contains(PlayerIdOrZero(player)) ? SeekerCsTeam() : HiderCsTeam();
            if ((CsTeam)player.TeamNum != team) player.SwitchTeam(team);
        }
    }

    private List<CCSPlayerController> ActivePlayers()
    {
        return Utilities.GetPlayers()
            .Where(player => PlayerIdOrZero(player) != 0)
            .Where(player => (CsTeam)player.TeamNum == CsTeam.Terrorist || (CsTeam)player.TeamNum == CsTeam.CounterTerrorist)
            .ToList();
    }

    private int DesiredSeekerCount(int playerCount)
    {
        return HideAndSeekRules.GetSeekerCountForTotalPlayers(playerCount, config.TwoSeekerHiderThreshold);
    }

    private bool HasAdmin(CCSPlayerController? player)
    {
        return player == null || AdminManager.PlayerHasPermissions(player, AdminPermission);
    }

    private CCSPlayerController? FindPlayer(string token)
    {
        var players = ActivePlayers();
        if (int.TryParse(token, out var slot))
        {
            var bySlot = players.FirstOrDefault(player => player.Slot == slot);
            if (bySlot != null)
            {
                return bySlot;
            }
        }

        if (ulong.TryParse(token, out var steamId64))
        {
            var bySteamId = players.FirstOrDefault(player => player.AuthorizedSteamID?.SteamId64 == steamId64);
            if (bySteamId != null)
            {
                return bySteamId;
            }
        }

        return players.FirstOrDefault(player => player.PlayerName.Contains(token, StringComparison.OrdinalIgnoreCase));
    }

    private static bool TryGetPlayerId(CCSPlayerController? player, out ulong id)
    {
        id = PlayerIdOrZero(player);
        return id != 0;
    }

    private static ulong PlayerIdOrZero(CCSPlayerController? player)
    {
        if (player == null || !player.IsValid || player.IsBot)
        {
            return 0;
        }

        return player.AuthorizedSteamID?.SteamId64 ?? 0;
    }

    private string EffectiveSide => NormalizeTeamName(Profile?.SeekerTeam ?? config.SeekerTeam);

    private CsTeam SeekerCsTeam()
    {
        return EffectiveSide == "T" ? CsTeam.Terrorist : CsTeam.CounterTerrorist;
    }

    private CsTeam HiderCsTeam()
    {
        return SeekerCsTeam() == CsTeam.CounterTerrorist ? CsTeam.Terrorist : CsTeam.CounterTerrorist;
    }

    private static string NormalizeTeamName(string team)
    {
        return team.Trim().Equals("T", StringComparison.OrdinalIgnoreCase) ||
            team.Trim().Equals("TERRORIST", StringComparison.OrdinalIgnoreCase)
            ? "T"
            : "CT";
    }

    private void SetBunnyMode(bool enabled)
    {
        config.BunnyMode = enabled;
        SaveConfig();
        ApplyBunnyModeCvars();
    }

    private void ApplyServerCvars()
    {
        Server.ExecuteCommand("mp_freezetime 0; mp_buytime 0; mp_buy_anywhere 0; mp_startmoney 0");
        Server.ExecuteCommand("mp_roundtime 7; mp_roundtime_defuse 7; mp_roundtime_hostage 7");
        Server.ExecuteCommand("mp_ignore_round_win_conditions 1; mp_maxrounds 0; mp_timelimit 0; mp_halftime 0");
        Server.ExecuteCommand("mp_endmatch_votenextmap 0; mp_match_end_changelevel 0; mp_match_end_restart 0");
        Server.ExecuteCommand("bot_quota 0");
        Server.ExecuteCommand("mp_autokick 0");
        Server.ExecuteCommand("mp_autoteambalance 0");
        Server.ExecuteCommand("mp_limitteams 0");
        Server.ExecuteCommand("mp_warmuptime 5");
        Server.ExecuteCommand("sv_alltalk 1");
        Server.ExecuteCommand("sv_deadtalk 1");
        Server.ExecuteCommand("sv_full_alltalk 1");
        Server.ExecuteCommand("sv_talk_enemy_dead 1");
        Server.ExecuteCommand("sv_talk_enemy_living 1");
        ApplyBunnyModeCvars();
    }

    private void ApplyBunnyModeCvars()
    {
        foreach (var command in BunnyModeCvars.Commands(config.BunnyMode))
        {
            Server.ExecuteCommand(command);
        }
    }

    private void LoadConfig()
    {
        try
        {
            if (File.Exists(ConfigPath))
            {
                config = JsonSerializer.Deserialize<PluginConfig>(File.ReadAllText(ConfigPath), jsonOptions) ?? new PluginConfig();
            }
            else
            {
                config = new PluginConfig();
                SaveConfig();
            }
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "Failed to load Hide and Seek config. Using defaults.");
            config = new PluginConfig();
        }

        config.SeekerTeam = NormalizeTeamName(config.SeekerTeam);
        config.TwoSeekerHiderThreshold = Math.Max(2, config.TwoSeekerHiderThreshold);
    }

    private void SaveConfig()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(ConfigPath) ?? ".");
        File.WriteAllText(ConfigPath, JsonSerializer.Serialize(config, jsonOptions) + Environment.NewLine);
    }
}
