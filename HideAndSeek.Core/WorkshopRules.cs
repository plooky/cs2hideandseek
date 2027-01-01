using System;
using System.Globalization;

namespace HideAndSeek.Core;

public static class WorkshopRules
{
    // Only protect server invariants. Doors, scripted loadouts and map effects stay local.
    public static string? Correction(string name, string value, int slots)
    {
        int target;
        switch (name)
        {
            case "sv_cheats":
                return value == "0" || value.Equals("false", StringComparison.OrdinalIgnoreCase) ? null : "0";
            case "mp_roundtime":
            case "mp_roundtime_defuse":
            case "mp_roundtime_hostage":
                target = LiveRound.Duration / 60;
                break;
            case "mp_freezetime":
            case "mp_solid_teammates":
            case "mp_buytime":
                target = 0;
                break;
            case "sv_visiblemaxplayers":
                if (slots <= 0) return null;
                target = slots;
                break;
            default:
                return null;
        }
        return double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var current)
            && current == target ? null : target.ToString(CultureInfo.InvariantCulture);
    }
}
