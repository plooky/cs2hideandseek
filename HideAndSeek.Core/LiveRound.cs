using System;
using System.Collections.Generic;
using System.Linq;

namespace HideAndSeek.Core;

public enum Winner { None, Hiders, Seekers, Draw }

public sealed class LiveRound
{
    public const int Duration = 420;
    public const int HideSeconds = 30;
    public bool Live { get; private set; }
    public double ReleaseAt { get; private set; }
    public double EndAt { get; private set; }
    public int Completed { get; private set; }
    public bool VoteDue => Completed >= 3;

    public void Start(double now, bool mapHandlesDelay)
    {
        if (Live || VoteDue) throw new InvalidOperationException("Round already started or vote pending.");
        Live = true;
        ReleaseAt = now + (mapHandlesDelay ? 0 : HideSeconds);
        EndAt = now + Duration;
    }

    public bool Holding(double now) => Live && now < ReleaseAt;

    public Winner Outcome(double now, int hiders, int seekers)
    {
        if (!Live) return Winner.None;
        if (hiders == 0) return seekers == 0 ? Winner.Draw : Winner.Seekers;
        if (seekers == 0 || now >= EndAt) return Winner.Hiders;
        return Winner.None;
    }

    public bool Finish()
    {
        if (!Live) return false;
        Live = false;
        Completed++;
        return true;
    }

    public void Cancel() => Live = false;
    public void ResetVoteCounter() => Completed = 0;
}

public sealed class MapVote
{
    public const string Extend = "extend";
    private readonly Dictionary<ulong, string> votes = new();
    private readonly string[] options;
    public IReadOnlyList<string> Maps => options;

    public MapVote(IEnumerable<string> maps, string current, Random random)
    {
        var pool = maps.Distinct().Where(id => id != current && id != Extend).ToList();
        if (pool.Count < 5) throw new ArgumentException("Five alternative maps required.");
        for (int i = 0; i < 5; i++)
        {
            int pick = random.Next(i, pool.Count);
            (pool[i], pool[pick]) = (pool[pick], pool[i]);
        }
        options = pool.Take(5).ToArray();
    }

    public bool Cast(ulong id, string choice)
    {
        if (id == 0 || votes.ContainsKey(id) || (choice != Extend && !options.Contains(choice))) return false;
        votes[id] = choice;
        return true;
    }

    public string Resolve(Random random)
    {
        if (votes.Count == 0) return options[random.Next(options.Length)];
        var counts = votes.Values.GroupBy(x => x).ToArray();
        int high = counts.Max(g => g.Count());
        var tied = counts.Where(g => g.Count() == high).ToArray();
        return tied[random.Next(tied.Length)].Key;
    }
}
