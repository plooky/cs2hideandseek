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

public sealed class HideAndSeekPlugin : BasePlugin
{
    private const string Prefix = "[HNS]";
    private static readonly string[] AdminPermission = { "@hns/admin" };

    private readonly JsonSerializerOptions jsonOptions = new() { WriteIndented = true };
    private readonly SeekerRotation rotation = new();
    private readonly HashSet<ulong> currentSeekers = new();
    private PluginConfig config = new();
    private bool adminStopped;

    public override string ModuleName => "HideAndSeek";
    public override string ModuleVersion => "0.1.4";
    public override string ModuleAuthor => "plooky";
    public override string ModuleDescription => "Hide and Seek game mode controller.";

    private string ConfigPath => Path.Combine(ModuleDirectory, "hns_config.json");

    public override void Load(bool hotReload)
    {
        LoadConfig();

        AddCommand("css_hns", "Open the Hide and Seek admin menu.", OnHnsCommand);
        AddCommand("css_hns_reload", "Reload Hide and Seek configuration.", OnReloadCommand);

        RegisterEventHandler<EventRoundStart>(OnRoundStart);
        RegisterEventHandler<EventPlayerDeath>(OnPlayerDeath);

        Logger.LogInformation("Hide and Seek plugin loaded. Server CVars will be applied after game initialization.");

        if (hotReload)
        {
            adminStopped = false;
            Server.NextFrame(() => StartOrRestart("Hide and Seek hot reload"));
        }
    }

    private HookResult OnRoundStart(EventRoundStart @event, GameEventInfo info)
    {
        ApplyServerCvars();

        if (adminStopped || !config.AutoStart)
        {
            return HookResult.Continue;
        }

        ApplyTeamsForRound();
        return HookResult.Continue;
    }

    private HookResult OnPlayerDeath(EventPlayerDeath @event, GameEventInfo info)
    {
        var victim = @event.Userid;
        if (!TryGetPlayerId(victim, out var victimId))
        {
            return HookResult.Continue;
        }

        ulong? attackerId = null;
        if (TryGetPlayerId(@event.Attacker, out var parsedAttackerId))
        {
            attackerId = parsedAttackerId;
        }

        var victimWasSeeker = currentSeekers.Contains(victimId);
        var attackerWasSeeker = attackerId.HasValue && currentSeekers.Contains(attackerId.Value);
        rotation.RecordKill(victimId, attackerId, victimWasSeeker, attackerWasSeeker);

        return HookResult.Continue;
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
                command.ReplyToCommand($"{Prefix} Usage: css_hns start|stop|restart|reset|team <ct|t>|threshold <number>|bunny <on|off>|force <player> [player]");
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
        menu.AddMenuOption($"Seeker side: {NormalizeTeamName(config.SeekerTeam)}", (admin, _) =>
        {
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
        if (command.ArgCount <= 2)
        {
            command.ReplyToCommand($"{Prefix} Usage: !hns team ct|t");
            return;
        }

        var team = NormalizeTeamName(command.GetArg(2));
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
            command.ReplyToCommand($"{Prefix} Usage: !hns force <player name, slot, or steamid64> [second player]");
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
        var players = ActivePlayers();
        var forced = seekerIds.Where(id => id != 0).Distinct().ToList();
        var seekerCount = DesiredSeekerCount(players.Count);
        if (forced.Count > seekerCount)
        {
            forced = forced.Take(seekerCount).ToList();
        }

        var filler = players
            .Select(PlayerIdOrZero)
            .Where(id => id != 0 && !forced.Contains(id));
        forced.AddRange(filler.Take(Math.Max(0, seekerCount - forced.Count)));

        currentSeekers.Clear();
        foreach (var id in forced)
        {
            currentSeekers.Add(id);
        }

        rotation.BeginRound(currentSeekers);
        adminStopped = false;
        StartOrRestart("Hide and Seek seekers forced by admin");
    }

    private void PrintStatus(CommandInfo command)
    {
        var players = ActivePlayers();
        var desiredSeekers = DesiredSeekerCount(players.Count);
        var hiders = Math.Max(0, players.Count - desiredSeekers);
        command.ReplyToCommand($"{Prefix} stopped={adminStopped}, players={players.Count}, desired_seekers={desiredSeekers}, hiders={hiders}, threshold={config.TwoSeekerHiderThreshold}, seeker_team={NormalizeTeamName(config.SeekerTeam)}, bunny_mode={config.BunnyMode}");
    }

    private void StartOrRestart(string reason)
    {
        ApplyServerCvars();
        if (!ApplyTeamsForRound())
        {
            return;
        }

        Server.PrintToChatAll($"{Prefix} {reason}.");
        Server.ExecuteCommand("mp_restartgame 1");
    }

    private void ResetRotation()
    {
        rotation.Reset();
        currentSeekers.Clear();
    }

    private bool ApplyTeamsForRound()
    {
        var players = ActivePlayers();
        var seekerCount = DesiredSeekerCount(players.Count);
        var hiderCount = Math.Max(0, players.Count - seekerCount);
        if (!HideAndSeekRules.HasValidBalance(hiderCount, seekerCount))
        {
            Server.PrintToChatAll($"{Prefix} Waiting for more hiders than seekers.");
            return false;
        }

        var connectedIds = players.Select(PlayerIdOrZero).Where(id => id != 0).ToHashSet();
        currentSeekers.RemoveWhere(id => !connectedIds.Contains(id));

        var eligibleHiders = connectedIds.Where(id => !currentSeekers.Contains(id));
        var nextSeekers = rotation.ChooseNextSeekers(eligibleHiders, seekerCount).ToList();
        if (nextSeekers.Count < seekerCount)
        {
            foreach (var id in connectedIds)
            {
                if (nextSeekers.Count >= seekerCount)
                {
                    break;
                }

                if (!nextSeekers.Contains(id))
                {
                    nextSeekers.Add(id);
                }
            }
        }

        if (!HideAndSeekRules.HasValidBalance(players.Count - nextSeekers.Count, nextSeekers.Count))
        {
            Server.PrintToChatAll($"{Prefix} Waiting for team balance before starting Hide and Seek.");
            return false;
        }

        var seekerTeam = SeekerCsTeam();
        var hiderTeam = HiderCsTeam();
        currentSeekers.Clear();
        foreach (var id in nextSeekers)
        {
            currentSeekers.Add(id);
        }

        foreach (var player in players)
        {
            var id = PlayerIdOrZero(player);
            var targetTeam = currentSeekers.Contains(id) ? seekerTeam : hiderTeam;
            if ((CsTeam)player.TeamNum != targetTeam)
            {
                player.SwitchTeam(targetTeam);
            }
        }

        rotation.BeginRound(currentSeekers);
        return true;
    }

    private List<CCSPlayerController> ActivePlayers()
    {
        return Utilities.GetPlayers()
            .Where(player => player.IsValid && !player.IsBot)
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

        return player.AuthorizedSteamID?.SteamId64 ?? (ulong)(player.Slot + 1);
    }

    private CsTeam SeekerCsTeam()
    {
        return NormalizeTeamName(config.SeekerTeam) == "T" ? CsTeam.Terrorist : CsTeam.CounterTerrorist;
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
