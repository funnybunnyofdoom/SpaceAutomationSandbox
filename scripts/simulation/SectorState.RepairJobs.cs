using System;
using System.Collections.Generic;
using System.Linq;

namespace SpaceAutomationSandbox.Simulation;

/// <summary>
/// Repair jobs (#153; the creator's choices: the worst-damaged first, through warp gates too, restocking at a home station).
/// The ship picks the damaged craft of yours most in need (one that can't move or work first, then the lowest part health), in its own
/// system before others, and one no other repair ship has picked before one that has. It flies beside it and holds there while its
/// repair drones mend it (field repairs, #151), then picks the next. When its hold lacks the materials for the next repair it flies
/// home, loads what the damage it knows of needs, and goes out again. Craft at a shipyard, or on their way to one, are left to it.
/// Drones can't rebuild parts that broke off: those still need a shipyard.
/// </summary>
public sealed partial class SectorState
{
    public ActionResult StartJob(CraftId craftId, RepairJob job)
    {
        var craft = GetCraft(craftId);
        if (craft.Stats.TotalThrustN <= 0) return new(false, $"{craft.Name} can't fly.");
        if (craft.Stats.RepairRateKgPerS <= 0) return new(false, $"{craft.Name} has no repair drones.");
        if (craft.Stats.CargoCapacityKg <= 0) return new(false, $"{craft.Name} has no cargo bay for repair materials.");
        if (!_craftsById.TryGetValue(job.DestinationId, out var home) || home.Id == craft.Id) return new(false, "The home station must be another craft.");
        if (home.Stats.DockingPorts.Count == 0 || home.IsWreck || !IsPlayers(home)) return new(false, $"{home.Name} has no working docking port.");
        job.Active = true;
        job.WaitReason = null;
        job.PatientId = CraftId.None;
        job.State = RepairJobState.ToPatient;
        craft.Job = job;
        return new(true, $"{craft.Name}: mending your damaged craft, restocking at {home.Name}.");
    }

    /// <summary>Damage a repair ship can mend: a part worn, on a craft of yours that a shipyard isn't seeing to.</summary>
    private bool Repairable(CraftState c) =>
        c.HealthList.Count > 0 && !c.IsWreck && IsPlayers(c) && c.Transit is null && c.ServiceAt.IsNone && !c.SeekRepair
        && !(c.IsDocked && _craftsById.TryGetValue(c.DockedToCraftId, out var at) && at.IsShipyard) && !c.IsShipyard;

    /// <summary>The craft most in need of it, by the rules above; null if none it can reach.</summary>
    private CraftState? PickPatient(CraftState craft)
    {
        var here = StarAt(craft.Position)?.Id;
        CraftState? best = null;
        var bestKey = (Elsewhere: true, Taken: true, Working: true, Health: 2.0, Distance: double.MaxValue);
        foreach (var c in _crafts)
        {
            if (c.Id == craft.Id || !Repairable(c)) continue;
            var elsewhere = StarAt(c.Position)?.Id != here;
            if (elsewhere && GateHop(craft, c.Position, out _) is null) continue;
            var taken = _crafts.Any(o => o.Id != craft.Id && o.Job is RepairJob { Active: true } r && r.PatientId == c.Id);
            var working = c.Stats.TotalThrustN > 0 || c.Design.SuggestedRole(Parts!) == Construction.DesignRole.Station; // a ship that can't move is worse off
            working &= Operational(c);
            var key = (elsewhere, taken, working, c.HealthList.Values.Min(), c.Position.DistanceTo(craft.Position));
            if (best is null || key.CompareTo(bestKey) < 0) { best = c; bestKey = key; }
        }
        return best;
    }

    /// <summary>What mending all of a craft's worn parts takes.</summary>
    private SortedDictionary<string, long> RepairNeeds(CraftState patient)
    {
        var need = new SortedDictionary<string, long>(StringComparer.Ordinal);
        foreach (var pos in patient.HealthList.Keys)
            if (patient.Design.IndexOf(pos) is var i and >= 0)
                foreach (var (m, kg) in RepairCost(patient, patient.Design.CellArray[i], missing: false)) need[m] = need.GetValueOrDefault(m) + kg;
        return need;
    }

    private void WaitRepair(CraftState craft, RepairJob job, string reason)
    {
        job.State = RepairJobState.Waiting;
        job.WaitReason = reason;
        job.RetryAtTick = Tick + (long)(JobStationRetryS * FixedStepClock.TicksPerSecond);
        craft.Controls = new ShipControls(0, 0, !craft.IsDocked && !craft.IsLanded);
    }

    private void StepRepairJob(CraftState craft, RepairJob job)
    {
        if (job.State == RepairJobState.Waiting)
        {
            if (Tick < job.RetryAtTick) { craft.Controls = new ShipControls(0, 0, !craft.IsDocked && !craft.IsLanded); return; }
            job.State = RepairJobState.ToPatient;
            job.WaitReason = null;
        }
        if (!_craftsById.TryGetValue(job.DestinationId, out var home) || home.IsWreck) { WaitRepair(craft, job, StationGone("home station")); return; }
        switch (job.State)
        {
            case RepairJobState.ToPatient:
            case RepairJobState.Mending:
                var patient = job.PatientId.IsNone ? null : _craftsById.GetValueOrDefault(job.PatientId);
                if (patient is null || !Repairable(patient))
                {
                    if (patient is not null && job.State == RepairJobState.Mending && patient.HealthList.Count == 0) CycleDone(craft, job);
                    job.State = RepairJobState.ToPatient;
                    patient = PickPatient(craft);
                    job.PatientId = patient?.Id ?? CraftId.None;
                    if (patient is null) { WaitRepair(craft, job, "none of your craft needs mending"); return; }
                }
                job.PatientName = patient.Name;
                // Short of materials for its next repair: home to restock (unless the patient's station stock is at hand, #151).
                if (NextRepair(patient) is { Missing: false } next && craft.Inventory.Shortfall(RepairCost(patient, next.Cell, next.Missing)).Count > 0)
                {
                    job.State = RepairJobState.ToHome;
                    return;
                }
                if (craft.IsDocked) { TryUndock(craft.Id); craft.Controls = ShipControls.Idle; return; }
                if (craft.IsLanded)
                {
                    if (craft.IsAnchored) TryRelease(craft.Id);
                    var outward = craft.Position - GetPosition(craft.LandedOnBodyId);
                    craft.Controls = Autopilot.ThrustAlong(craft, outward * (1 / Math.Max(outward.Length, 1e-9)));
                    return;
                }
                var away = craft.Position - patient.Position;
                var ring = patient.CollisionRadiusM + craft.CollisionRadiusM + FieldRepairReachM / 2;
                var spot = patient.Position + (away.Length > 1 ? away * (ring / away.Length) : new Vector2D(ring, 0));
                var gap = away.Length - patient.CollisionRadiusM - craft.CollisionRadiusM;
                if (gap <= FieldRepairReachM)
                {
                    job.State = RepairJobState.Mending;
                    if (spot.DistanceTo(craft.Position) < 15) { craft.Controls = new ShipControls(0, 0, true); return; } // hold beside it
                }
                else job.State = RepairJobState.ToPatient;
                craft.Controls = NavigateTo(craft, spot, CraftVelocityAt(patient, TimeS), BodyId.None, DockingSpeedLimit(craft, patient), 0); // steering clear of the patient too
                if (!craft.Cruising) SetTargetCraft(craft.Id, patient.Id);
                return;

            case RepairJobState.ToHome:
                switch (FlyToDock(craft, home))
                {
                    case DockApproach.Docked: job.State = RepairJobState.Restocking; break;
                    case DockApproach.NoFreePort: WaitRepair(craft, job, $"queued for a berth at {home.Name}"); job.RetryAtTick = Tick; break;
                }
                return;

            case RepairJobState.Restocking:
                craft.Controls = ShipControls.Idle;
                if (!craft.IsDocked) { job.State = RepairJobState.ToHome; return; }
                // Enough for the damage it knows of: its patient first, then the worst others, as far as the hold allows.
                var want = new SortedDictionary<string, long>(StringComparer.Ordinal);
                var known = new List<CraftState>();
                if (_craftsById.TryGetValue(job.PatientId, out var mine) && Repairable(mine)) known.Add(mine);
                known.AddRange(_crafts.Where(c => c.Id != craft.Id && c != mine && Repairable(c)).OrderBy(c => c.HealthList.Values.Min()).ThenBy(c => c.Id.Value).Take(4));
                foreach (var c in known)
                    foreach (var (m, kg) in RepairNeeds(c)) want[m] = want.GetValueOrDefault(m) + kg;
                long loaded = 0;
                foreach (var (m, kg) in want)
                {
                    var more = kg - craft.Inventory[m];
                    if (more <= 0) continue;
                    var take = Math.Min(more, MaxTransferKg(home.Id, craft.Id, m));
                    if (take > 0 && TryTransfer(home.Id, craft.Id, m, take).Done) loaded += take;
                }
                var stillShort = known.Count > 0 && NextRepair(known[0]) is { Missing: false } first && craft.Inventory.Shortfall(RepairCost(known[0], first.Cell, first.Missing)) is { Count: > 0 } lack
                    ? lack : null;
                if (stillShort is not null) { WaitRepair(craft, job, $"{home.Name} lacks {Describe(stillShort)} for repairs"); return; }
                job.DeliveredKg += loaded;
                job.State = RepairJobState.ToPatient;
                return;
        }
    }
}
