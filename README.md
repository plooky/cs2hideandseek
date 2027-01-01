# CS2 Hide and Seek

A CounterStrikeSharp Hide-and-Seek game-mode controller for Counter-Strike 2.

## Requirements

- .NET 10 SDK
- CounterStrikeSharp API 1.0.381 or a compatible newer version

## Public server mode

Use CS2 custom mode, disable automatic team balancing, buying, default pistols
and the shared freeze. The plugin assigns teams before spawn and resolves
seven-minute rounds. With 3–11 players there is one seeker, with 12–22 two,
and with 23 or more three. A hider who kills a seeker earns the next free
turn. The queue survives map changes. Any free third spot goes to a random
remaining hider. Only humans on active teams count.

Place an optional `maps.json` beside the plugin to enable voting every three
completed rounds. Use at least six different numeric Workshop IDs. Each
value has a Title and optional internal Name, SeekerTeam (CT or T),
MapEquipment (leave all equipment to the map), and MapCountdown (skip
the server hold). An optional HiderSlots target adds lower-priority shared
starts at existing hider positions for small maps. It defaults to zero.
Check both the entity count and the number of live players before relying
on shared starts for a full server. A sample entry follows.

```json
{ "3567294048": { "Title": "Parkour", "Name": "hns_parkour_nodoors", "MapCountdown": true } }
```

Map profiles take precedence over the default seeker team in the admin menu.
Run `css_hns status` to see the effective team, countdown owner, server clock,
spawn counts and living players on each side. The living counts include
bots for capacity tests. The rotation and vote only count humans. Workshop
mode keeps cheats off and disables teammate collision for shared starts.

For other maps the server holds seekers for the first 30 seconds. They can
look around, cannot attack, and are protected from other players. All
players can reopen a ballot with `!hnsvote`. Five alternatives and Extend
are available for 15 seconds. Each player votes once. Ties are broken at
random. A vote with no responses chooses one of the five alternatives.

## Build and test

```text
dotnet test HideAndSeek.Tests/HideAndSeek.Tests.csproj -c Release
dotnet build HideAndSeek.Plugin/HideAndSeek.Plugin.csproj -c Release
```

For a server with a pinned API assembly pass
`-p:CounterStrikeSharpApiPath=/absolute/path/to/CounterStrikeSharp.API.dll`
to the build. Use a matching CounterStrikeSharp runtime on the server.

## Install

Copy these Release build artifacts into:

```text
game/csgo/addons/counterstrikesharp/plugins/HideAndSeek/
```

Required artifacts:

- `HideAndSeek.dll`
- `HideAndSeek.Core.dll`
- `HideAndSeek.deps.json`
- `HideAndSeek.pdb`

Restart the server and verify the plugin with `css_plugins list`.

## Administration

The `css_hns` console command is available as `!hns` in public chat and `/hns` in silent chat. In-game use requires the CounterStrikeSharp permission `@hns/admin`; the server console is always allowed.
