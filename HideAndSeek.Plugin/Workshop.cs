using System.Text.Json;
using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Modules.Menu;
using HideAndSeek.Core;
using Microsoft.Extensions.Logging;

namespace HideAndSeek.Plugin;

public sealed partial class HideAndSeekPlugin
{
    private sealed record MapSettings(string Title, string Name = "", bool MapCountdown = false,
        string? SeekerTeam = null, bool MapEquipment = false, int HiderSlots = 0);
    private Dictionary<string, MapSettings> maps = new();
    private string currentMap = "", requested = "";
    private double loadDeadline, ballotEnd;
    private MapVote? vote;
    private readonly Dictionary<ulong, IMenuInstance> menus = new();
    private readonly HashSet<string> failed = new();
    private bool Ready => maps.Count == 0 || (requested == "" && maps.ContainsKey(currentMap));
    private MapSettings? Profile => maps.GetValueOrDefault(currentMap);

    private void LoadMaps()
    {
        var path = Path.Combine(ModuleDirectory, "maps.json");
        if (!File.Exists(path)) return; // Standalone installations can still use manual maps.
        maps = JsonSerializer.Deserialize<Dictionary<string, MapSettings>>(File.ReadAllText(path))!;
        if (maps == null || maps.Count < 6 || maps.Any(pair => !ulong.TryParse(pair.Key, out var id)
            || id == 0 || id.ToString() != pair.Key || string.IsNullOrWhiteSpace(pair.Value.Title)))
            throw new InvalidDataException("maps.json requires at least six distinct Workshop IDs and titles.");
    }

    private void MapStarted(string name)
    {
        proxy = null;
        nextCheck = nextRestart = 0;
        replay = forcedNext = [];
        roster.Clear();
        currentSeekers.Clear();
        round.Cancel();
        round.ResetVoteCounter();
        if (maps.Count == 0) return;
        currentMap = "";
        ScheduleWorkshopRules();
        IdentifyMap("", name);
        if (!Ready)
        {
            // ServerSpawn can supply the addon ID after OnMapStart.
            loadDeadline = Server.CurrentTime + (name == "de_dust2" ? 90 : 8);
        }
    }

    private void IdentifyMap(string addon, string name)
    {
        if (maps.Count == 0) return;
        var id = maps.ContainsKey(addon ?? "") ? addon :
            maps.FirstOrDefault(m => name.Contains(m.Key, StringComparison.Ordinal) ||
                (m.Value.Name.Length != 0 && string.Equals(Path.GetFileName(name), m.Value.Name,
                    StringComparison.OrdinalIgnoreCase))).Key;
        if (id == null && !name.StartsWith("de_", StringComparison.Ordinal))
        {
            // Source 2 may report only the internal map name. Verify the loaded VPK.
            id = MountedWorkshopId(requested);
        }
        if (string.IsNullOrEmpty(id) || (requested != "" && requested != id)) return;
        currentMap = id;
        requested = "";
        failed.Clear();
        Server.PrintToConsole($"{Prefix} Workshop {id} {name}, map countdown: {Profile?.MapCountdown}");
    }

    private string? MountedWorkshopId(string expected)
    {
        if (!OperatingSystem.IsLinux()) return null;
        try
        {
            foreach (var fd in Directory.EnumerateFiles("/proc/self/fd"))
            {
                var path = new FileInfo(fd).LinkTarget;
                if (path == null || !path.EndsWith(".vpk", StringComparison.OrdinalIgnoreCase)) continue;
                var match = maps.Keys.FirstOrDefault(id => path.Contains("/730/" + id + "/"));
                if (match != null && (expected == "" || expected == match)) return match;
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return null;
    }

    private void StartVote()
    {
        if (vote != null) return;
        if (!Ready || maps.Count < 6) { round.ResetVoteCounter(); return; }
        vote = new MapVote(maps.Keys, currentMap, Random.Shared);
        ballotEnd = Server.CurrentTime + 15;
        Server.PrintToChatAll($"{Prefix} Vote for the next map! Type !hnsvote to reopen the vote.");
        foreach (var p in Utilities.GetPlayers().Where(p => PlayerIdOrZero(p) != 0))
            if (MenuManager.GetActiveMenu(p) == null) ShowVote(p);
    }

    private void ShowVote(CCSPlayerController player)
    {
        var ballot = vote;
        if (ballot == null) { player.PrintToChat($"{Prefix} No vote is open."); return; }
        var menu = new ChatMenu("Next map");
        foreach (var id in ballot.Maps.Append(MapVote.Extend))
        {
            string label = id == MapVote.Extend ? "Extend (3 more rounds)" : maps[id].Title;
            menu.AddMenuOption(label, (voter, _) =>
            {
                if (ballot != vote) return;
                voter.PrintToChat(ballot.Cast(PlayerIdOrZero(voter), id)
                    ? $"{Prefix} Voted for {label}." : $"{Prefix} Already voted.");
            });
        }
        menu.Open(player);
        if (MenuManager.GetActiveMenu(player) is { } active) menus[PlayerIdOrZero(player)] = active;
    }

    private void FinishMenus()
    {
        vote = null;
        if (menus.Count == 0) return;
        foreach (var player in Utilities.GetPlayers())
            if (menus.TryGetValue(PlayerIdOrZero(player), out var instance) &&
                ReferenceEquals(MenuManager.GetActiveMenu(player), instance)) instance.Close();
        menus.Clear();
    }

    private void LoadWorkshop(string id, double now)
    {
        if (!maps.ContainsKey(id)) return;
        requested = id;
        loadDeadline = now + 150;
        Server.PrintToChatAll($"{Prefix} Loading {maps[id].Title}...");
        Server.ExecuteCommand($"host_workshop_map {id}");
    }

    private bool ProcessVote(double now)
    {
        if (vote != null)
        {
            if (now < ballotEnd) return true;
            var choice = vote.Resolve(Random.Shared);
            FinishMenus();
            round.ResetVoteCounter();
            if (choice == MapVote.Extend)
            {
                Server.PrintToChatAll($"{Prefix} Map extended for three rounds.");
                if (Rules?.RoundWinStatus == 0) Server.ExecuteCommand("mp_restartgame 1");
            }
            else LoadWorkshop(choice, now);
            return true;
        }
        if (Ready) return false;
        if (now < loadDeadline) return true;
        var mounted = MountedWorkshopId(requested);
        if (mounted != null)
        {
            IdentifyMap(mounted, Server.MapName);
            return false;
        }
        if (requested != "")
        {
            Logger.LogWarning("Workshop map {Id} did not load before timeout", requested);
            failed.Add(requested);
        }
        var next = maps.Keys.FirstOrDefault(id => !failed.Contains(id) && id != currentMap);
        if (next != null) LoadWorkshop(next, now);
        else
        {
            failed.Clear();
            requested = "";
            loadDeadline = now + 60;
            if (Ready) Server.ExecuteCommand("mp_restartgame 1");
        }
        return true;
    }
}
