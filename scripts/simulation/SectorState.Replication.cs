using System;
using System.Collections.Generic;
using System.Linq;

namespace SpaceAutomationSandbox.Simulation;

/// <summary>
/// Von Neumann probes (#196): a swarm whose design has replicators builds copies of its own ships from what it mines, with no
/// shipyard, until it has as many ships as the player set. Each ship's replicators work at their rate (kg of ship a second), so the
/// swarm grows faster the bigger it gets. A copy needs twice its mass of the swarm's mined material, set aside from the holds as it's
/// mined (so less is delivered meanwhile); when it's done the copy's mass becomes the new ship and the rest is thrown away. The swarm stays on its job and its body.
/// </summary>
public sealed partial class SectorState
{
    /// <summary>Most ships a swarm may be told to replicate to.</summary>
    public const int MaxReplicateTarget = 100_000;

    /// <summary>Mined material a copy takes for each kg of ship.</summary>
    public const int ReplicateRockPerKg = 2;

    /// <summary>Copies a swarm may finish in one tick (a huge swarm builds many at once).</summary>
    private const int MaxCopiesPerTick = 1000;

    /// <summary>Tells a swarm with replicators to build copies of itself until it has <paramref name="target"/> ships; 0 stops it.</summary>
    public ActionResult SetReplicateTarget(SwarmId id, int target)
    {
        var swarm = GetSwarm(id);
        if (target <= 0)
        {
            swarm.ReplicateTarget = 0;
            swarm.ReplicateProgressKg = 0;
            return new(true, $"{swarm.Name} stops replicating.");
        }
        if (!(swarm.Stats.ReplicateKgPerS > 0)) return new(false, $"{swarm.Name}'s ships have no replicator.");
        if (LockedPartsReason(swarm.Design.Cells.Select(c => c.PartId)) is { } locked) return new(false, locked);
        swarm.ReplicateTarget = Math.Min(target, MaxReplicateTarget);
        return swarm.ReplicateTarget <= swarm.Count
            ? new(true, $"{swarm.Name} already has {swarm.Count:N0} ships.")
            : new(true, $"{swarm.Name} replicates up to {swarm.ReplicateTarget:N0} ships.");
    }

    /// <summary>Kg of ship one copy is (as the mass ledger counts it).</summary>
    private static long CopyKg(SwarmState swarm) => Math.Max(1, (long)Math.Round(swarm.Stats.TotalMassKg));

    private void StepSwarmReplication()
    {
        foreach (var swarm in _swarms)
        {
            swarm.ReplicateWaitReason = null;
            if (swarm.ReplicateTarget <= swarm.Count || !(swarm.Stats.ReplicateKgPerS > 0)) { swarm.ReplicateProgressKg = 0; continue; }
            var shipKg = CopyKg(swarm);
            var rockKg = ReplicateRockPerKg * shipKg;
            swarm.ReplicateProgressKg += swarm.Count * swarm.Stats.ReplicateKgPerS * FixedStepClock.TickSeconds; // a big swarm builds several a tick
            for (var made = 0; made < MaxCopiesPerTick && swarm.Count < swarm.ReplicateTarget; made++)
            {
                SetAsideRock(swarm, rockKg);
                if (swarm.ReplicateRockKg < rockKg)
                {
                    swarm.ReplicateWaitReason = $"setting aside {swarm.MaterialId} for a copy: {swarm.ReplicateRockKg / 1000.0:N1} of {rockKg / 1000.0:N1} t";
                    break;
                }
                if (swarm.ReplicateProgressKg < shipKg) break;
                swarm.ReplicateRockKg -= rockKg;
                _ejectedKg[swarm.MaterialId] = _ejectedKg.GetValueOrDefault(swarm.MaterialId) + rockKg - shipKg; // what didn't go into the copy
                swarm.Count++;
                swarm.StoredEnergyKJ += swarm.Stats.EnergyCapacityKJ; // a new ship starts charged, as from a shipyard
                swarm.ReplicatedCount++;
                swarm.ReplicateProgressKg -= shipKg;
            }
            // Waiting for material builds no credit beyond one copy.
            swarm.ReplicateProgressKg = swarm.Count >= swarm.ReplicateTarget ? 0 : Math.Min(swarm.ReplicateProgressKg, shipKg);
        }
    }

    /// <summary>Takes what it mines from the holds, as it comes, until there's enough for a copy (counted as the swarm's in the ledger).</summary>
    private static void SetAsideRock(SwarmState swarm, long rockKg)
    {
        var take = Math.Min(swarm.Inventory[swarm.MaterialId], rockKg - swarm.ReplicateRockKg);
        if (take <= 0) return;
        swarm.Inventory.TryRemove(new Dictionary<string, long> { [swarm.MaterialId] = take });
        swarm.ReplicateRockKg += take;
    }
}
