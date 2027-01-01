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
    // This queue survives map changes and resets of the ordinary rotation.
    private readonly List<ulong> waiting = new();
    public IReadOnlyList<ulong> Waiting => waiting.AsReadOnly();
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
        waiting.RemoveAll(currentSeekers.Contains);
        repeatSeekers.Clear();
    }

    public void Reset()
    {
        currentSeekers.Clear();
        seekersWhoKilledHiders.Clear();
        qualifyingCandidates.Clear();
        hidersWhoDiedWithoutSeeker.Clear();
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
                if (!waiting.Contains(attackerId.Value)) waiting.Add(attackerId.Value);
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

    public void StartLiveRound(IEnumerable<ulong> selected, IEnumerable<ulong> connected)
    {
        var active = new HashSet<ulong>(connected);
        waiting.RemoveAll(id => !active.Contains(id));
        BeginRound(selected);
    }

    public IReadOnlyList<ulong> ChooseNextSeekers(IEnumerable<ulong> eligibleHiderIds, int seekerCount,
        IEnumerable<ulong>? forced = null, Random? random = null, HashSet<ulong>? connected = null)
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

        Fill(result, waiting, connected ?? eligibleHiders, seekerCount);
        if (forced != null) Fill(result, forced, connected ?? eligibleHiders, seekerCount);
        int ordinary = Math.Min(2, seekerCount);
        if (seekerCount == 1)
        {
            if (!FirstEligibleWasHiderDeathWithoutSeeker(eligibleHiders))
            {
                AddLastEligible(result, repeatSeekers, connected, seekerCount);
            }
            AddFirstEligible(result, qualifyingCandidates, eligibleHiders, seekerCount);
        }
        else
        {
            AddFirstEligible(result, qualifyingCandidates, eligibleHiders, Math.Min(ordinary, result.Count + 1));
            AddLastEligible(result, qualifyingCandidates, eligibleHiders, Math.Min(ordinary, result.Count + 1));
        }

        Fill(result, currentSeekers, connected, ordinary);
        Fill(result, eligibleHiders, eligibleHiders, ordinary);
        if (result.Count < seekerCount)
        {
            var pool = eligibleHiders.Except(result).ToArray();
            if (pool.Length > 0) result.Add(pool[(random ?? new Random()).Next(pool.Length)]);
        }
        if (connected != null) Fill(result, connected, connected, seekerCount);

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
