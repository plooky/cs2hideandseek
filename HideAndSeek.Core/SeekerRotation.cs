using System;
using System.Collections.Generic;
using System.Linq;

namespace HideAndSeek.Core;

public sealed class SeekerRotation
{
    private readonly List<ulong> currentSeekers = new();
    private readonly HashSet<ulong> seekersWhoKilledHiders = new();
    private readonly List<ulong> qualifyingCandidates = new();
    private readonly HashSet<ulong> hidersWhoDiedWithoutSeeker = new();
    private readonly List<ulong> hidersWhoKilledSeekers = new();
    private readonly List<ulong> repeatSeekers = new();

    public IReadOnlyList<ulong> CurrentSeekers => currentSeekers.AsReadOnly();

    public void BeginRound(IEnumerable<ulong> seekerIds)
    {
        if (seekerIds == null)
        {
            throw new ArgumentNullException(nameof(seekerIds));
        }

        currentSeekers.Clear();
        currentSeekers.AddRange(DistinctNonZero(seekerIds));
        seekersWhoKilledHiders.Clear();
        qualifyingCandidates.Clear();
        hidersWhoDiedWithoutSeeker.Clear();
        hidersWhoKilledSeekers.Clear();
        repeatSeekers.Clear();
    }

    public void Reset()
    {
        currentSeekers.Clear();
        seekersWhoKilledHiders.Clear();
        qualifyingCandidates.Clear();
        hidersWhoDiedWithoutSeeker.Clear();
        hidersWhoKilledSeekers.Clear();
        repeatSeekers.Clear();
    }

    public void RecordKill(ulong victimId, ulong? attackerId, bool victimWasSeeker, bool attackerWasSeeker)
    {
        if (victimId == 0)
        {
            return;
        }

        if (victimWasSeeker)
        {
            if (attackerId.HasValue && attackerId.Value != 0 && attackerId.Value != victimId && !attackerWasSeeker)
            {
                qualifyingCandidates.Add(attackerId.Value);
                hidersWhoKilledSeekers.Add(attackerId.Value);
                return;
            }

            if (seekersWhoKilledHiders.Contains(victimId))
            {
                repeatSeekers.Add(victimId);
            }

            return;
        }

        if (attackerId.HasValue && attackerId.Value != 0 && attackerId.Value != victimId && attackerWasSeeker)
        {
            qualifyingCandidates.Add(victimId);
            seekersWhoKilledHiders.Add(attackerId.Value);
            return;
        }

        if (!attackerId.HasValue || attackerId.Value == 0 || attackerId.Value == victimId)
        {
            qualifyingCandidates.Add(victimId);
            hidersWhoDiedWithoutSeeker.Add(victimId);
        }
    }

    public IReadOnlyList<ulong> ChooseNextSeekers(IEnumerable<ulong> eligibleHiderIds, int seekerCount)
    {
        if (eligibleHiderIds == null)
        {
            throw new ArgumentNullException(nameof(eligibleHiderIds));
        }

        if (seekerCount <= 0)
        {
            return Array.Empty<ulong>();
        }

        var eligibleHiders = new HashSet<ulong>(DistinctNonZero(eligibleHiderIds));
        var result = new List<ulong>(seekerCount);

        if (seekerCount == 1)
        {
            AddLastEligible(result, hidersWhoKilledSeekers, eligibleHiders, seekerCount);
            if (!FirstEligibleWasHiderDeathWithoutSeeker(eligibleHiders))
            {
                AddLastEligible(result, repeatSeekers, null, seekerCount);
            }
            AddFirstEligible(result, qualifyingCandidates, eligibleHiders, seekerCount);
        }
        else
        {
            AddFirstEligible(result, qualifyingCandidates, eligibleHiders, Math.Min(seekerCount, result.Count + 1));
            AddLastEligible(result, qualifyingCandidates, eligibleHiders, Math.Min(seekerCount, result.Count + 1));
        }

        Fill(result, currentSeekers, null, seekerCount);
        Fill(result, eligibleHiders, eligibleHiders, seekerCount);

        return result;
    }

    private static IEnumerable<ulong> DistinctNonZero(IEnumerable<ulong> ids)
    {
        var seen = new HashSet<ulong>();
        foreach (var id in ids)
        {
            if (id == 0 || !seen.Add(id))
            {
                continue;
            }

            yield return id;
        }
    }

    private static void AddFirstEligible(List<ulong> result, IEnumerable<ulong> candidates, HashSet<ulong>? eligible, int limit)
    {
        Fill(result, candidates, eligible, limit);
    }

    private static void AddLastEligible(List<ulong> result, IEnumerable<ulong> candidates, HashSet<ulong>? eligible, int limit)
    {
        Fill(result, candidates.Reverse(), eligible, limit);
    }

    private bool FirstEligibleWasHiderDeathWithoutSeeker(HashSet<ulong> eligible)
    {
        foreach (var candidate in qualifyingCandidates)
        {
            if (candidate == 0 || !eligible.Contains(candidate))
            {
                continue;
            }

            return hidersWhoDiedWithoutSeeker.Contains(candidate);
        }

        return false;
    }

    private static void Fill(List<ulong> result, IEnumerable<ulong> candidates, HashSet<ulong>? eligible, int limit)
    {
        foreach (var candidate in candidates)
        {
            if (result.Count >= limit)
            {
                return;
            }

            if (candidate == 0 || result.Contains(candidate))
            {
                continue;
            }

            if (eligible != null && !eligible.Contains(candidate))
            {
                continue;
            }

            result.Add(candidate);
        }
    }
}
