using System;
using System.Collections.Generic;
using System.Linq;

namespace SpaceAutomationSandbox.Simulation;

/// <summary>One stretch of time in <see cref="ProductionStats"/>: kg of each material made and used in it.</summary>
public sealed class StatsBucket
{
    public SortedDictionary<string, long> MadeKg { get; } = new(StringComparer.Ordinal);
    public SortedDictionary<string, long> UsedKg { get; } = new(StringComparer.Ordinal);
    public bool IsEmpty => MadeKg.Count == 0 && UsedKg.Count == 0;
    public void Clear() { MadeKg.Clear(); UsedKg.Clear(); }
}

/// <summary>A history at one resolution: <see cref="Slots"/> buckets of <see cref="BucketTicks"/> each, the newest last.</summary>
public sealed class StatsHistory
{
    public const int Slots = 60;

    private readonly StatsBucket[] _buckets = Enumerable.Range(0, Slots).Select(_ => new StatsBucket()).ToArray();

    public StatsHistory(long bucketTicks) => BucketTicks = bucketTicks;

    public long BucketTicks { get; }

    /// <summary>The bucket counting now: its number since tick 0 (tick / BucketTicks).</summary>
    public long Current { get; private set; }

    /// <summary>The buckets, oldest first; the last is the one still filling.</summary>
    public IEnumerable<StatsBucket> Buckets => Enumerable.Range(1, Slots).Select(i => _buckets[(int)((Current + i) % Slots)]);

    internal void Count(long tick, string material, long kg)
    {
        MoveTo(tick / BucketTicks);
        var bucket = _buckets[(int)(Current % Slots)];
        var into = kg > 0 ? bucket.MadeKg : bucket.UsedKg;
        into[material] = into.GetValueOrDefault(material) + Math.Abs(kg);
    }

    /// <summary>Moves on to a later bucket, emptying those passed over.</summary>
    internal void MoveTo(long bucket)
    {
        if (bucket <= Current) return;
        for (var b = Math.Max(Current + 1, bucket - Slots + 1); b <= bucket; b++) _buckets[(int)(b % Slots)].Clear();
        Current = bucket;
    }

    internal StatsBucket At(int slot) => _buckets[slot];

    internal void Restore(long current) => Current = current;
}

/// <summary>
/// Production statistics (#186; the creator's choices: every change counts; 10 minutes, 1, 10 and 50 hours; saved). Kg of each material
/// made and used by your craft and swarms, from any cause: mined, harvested, refined, built, burned, eaten, ejected, traded. Moving cargo
/// between your own craft isn't counted (<see cref="Inventory.Moving"/>). Four histories of 60 buckets each: 10 s, 1 min, 10 min and
/// 50 min of game time, so 10 minutes, 1 hour, 10 hours and 50 hours.
/// </summary>
public sealed class ProductionStats
{
    public static readonly long[] BucketSeconds = { 10, 60, 600, 3000 };

    public ProductionStats() => Histories = BucketSeconds.Select(s => new StatsHistory(s * FixedStepClock.TicksPerSecond)).ToArray();

    public IReadOnlyList<StatsHistory> Histories { get; }

    internal void Count(long tick, string material, long kg)
    {
        if (kg == 0) return;
        foreach (var history in Histories) history.Count(tick, material, kg);
    }

    /// <summary>Keeps the histories moving on while nothing changes, so an idle stretch shows as nothing.</summary>
    internal void Advance(long tick)
    {
        foreach (var history in Histories) history.MoveTo(tick / history.BucketTicks);
    }

    internal void Clear()
    {
        foreach (var history in Histories)
        {
            for (var i = 0; i < StatsHistory.Slots; i++) history.At(i).Clear();
            history.Restore(0);
        }
    }
}

public sealed partial class SectorState
{
    /// <summary>Production statistics (#186). Saved.</summary>
    public ProductionStats Stats { get; } = new();

    /// <summary>An inventory of a craft or swarm changed: counted when it's yours.</summary>
    private void CountFlow(bool yours, string material, long kg)
    {
        if (yours && !Inventory.Moving) Stats.Count(Tick, material, kg);
    }

    /// <summary>What a game starts with, or a save holds, isn't production.</summary>
    internal void ClearStats() => Stats.Clear();
}
