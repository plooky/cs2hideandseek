# CS2 Hide and Seek

A CounterStrikeSharp Hide-and-Seek game-mode controller for Counter-Strike 2.

## Requirements

- .NET 10 SDK
- CounterStrikeSharp API 1.0.370 or a compatible newer version

## Build and test

```text
dotnet test HideAndSeek.Tests/HideAndSeek.Tests.csproj -c Release
dotnet build HideAndSeek.Plugin/HideAndSeek.Plugin.csproj -c Release
```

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
