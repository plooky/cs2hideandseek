using System;

namespace HideAndSeek.Core;

public enum HideAndSeekSide
{
    Terrorist,
    CounterTerrorist
}

public static class HideAndSeekRules
{
    public const int DefaultTwoSeekerHiderThreshold = 10;

    public static int GetSeekerCount(int hiderCount, int twoSeekerHiderThreshold)
    {
        if (hiderCount < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(hiderCount));
        }

        return hiderCount > Math.Max(0, twoSeekerHiderThreshold) ? 2 : 1;
    }

    public static int GetSeekerCountForTotalPlayers(int playerCount, int twoSeekerHiderThreshold)
    {
        if (playerCount < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(playerCount));
        }

        if (playerCount == 0)
        {
            return 0;
        }

        if (playerCount >= 23) return 3;
        var singleSeekerHiderCount = Math.Max(0, playerCount - 1);
        return GetSeekerCount(singleSeekerHiderCount, twoSeekerHiderThreshold);
    }

    public static bool HasValidBalance(int hiderCount, int seekerCount)
    {
        return hiderCount > seekerCount && seekerCount > 0;
    }
}
