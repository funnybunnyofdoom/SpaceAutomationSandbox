using System;
using System.Collections.Generic;
using System.Linq;
using SpaceAutomationSandbox.Construction;

namespace SpaceAutomationSandbox.Simulation;

/// <summary>
/// Repairs and servicing (#3), and automated scouting (#4).
/// <list type="bullet">
/// <item><b>Repairs:</b> a shipyard repairs itself and the craft docked at it, one part at a time,
/// with its fabricator (same rate and power as building; repairs come before the build queue). A
/// damaged part costs its share of the part's materials (health 40% → 60% of the bill, whole kg,
/// rounded up), taken from the yard's stock when the work is done; the worn material is discarded
/// (counted as consumed in <see cref="EjectedKg"/>). A broken-off part is rebuilt at its full bill
/// (the materials become the part again). Damaged parts first, then missing ones in blueprint
/// order. No wear from use yet: only crash damage needs repair.</item>
/// <item><b>Servicing:</b> any automated job takes its craft to the nearest shipyard when a part is
/// below <see cref="ServiceHealthThreshold"/> or broken off, stays docked until fully repaired (or,
/// if the yard lacks materials, until nothing serious is left), then carries on. While the yard lacks
/// materials for its next repair it waits off the port, on the holding ring, so deliveries can dock.
/// Not while landed, mining or climbing off. The job's status says what it is doing and why it's waiting.</item>
/// <item><b>Survey jobs</b> (<see cref="SurveyJob"/>): automated scouts survey bodies by the same rule
/// as the player.</item>
/// </list>
/// </summary>
public sealed partial class SectorState
{
    /// <summary>A part below this health sends an automated craft for repairs.</summary>
    public const double ServiceHealthThreshold = 0.5;

    /// <summary>Has damaged or missing parts.</summary>
    public static bool NeedsRepair(CraftState craft) => craft.HealthList.Count > 0 || craft.IntactDesign is not null;

    /// <summary>Damaged badly enough (or missing parts) that an automated job goes for repairs.</summary>
    public static bool NeedsService(CraftState craft)
    {
        if (craft.IntactDesign is not null) return true;
        foreach (var h in craft.HealthList.Values) if (h < ServiceHealthThreshold) return true;
        return false;
    }

    /// <summary>Parts broken off and not yet rebuilt.</summary>
    public static int MissingParts(CraftState craft) =>
        craft.IntactDesign is { } intact ? intact.Cells.Count - craft.Design.Cells.Count : 0;

    /// <summary>The next repair: the first damaged part (row order), else the first missing part (blueprint order).</summary>
    private static (DesignCell Cell, bool Missing)? NextRepair(CraftState craft, PartCatalog? prioritizeRobotBays = null)
    {
        DesignCell? damaged = null;
        foreach (var pos in craft.HealthList.Keys)
        {
            if (craft.Design.IndexOf(pos) is var at && at < 0) continue;
            var cell = craft.Design.CellArray[at];
            if (damaged is not { } d) { damaged = cell; continue; }
            if (prioritizeRobotBays is not null)
            {
                var bay = prioritizeRobotBays.Get(cell.PartId).RobotCount > 0;
                if (bay != (prioritizeRobotBays.Get(d.PartId).RobotCount > 0))
                {
                    if (bay) damaged = cell;
                    continue;
                }
            }
            if (cell.Pos.Y < d.Pos.Y || (cell.Pos.Y == d.Pos.Y && cell.Pos.X < d.Pos.X)) damaged = cell;
        }
        if (damaged is { } found) return (found, false);
        if (craft.IntactDesign is not { } intact) return null;
        foreach (var cell in intact.CellArray) if (craft.Design.IndexOf(cell.Pos) < 0) return (cell, true);
        return null;
    }

    /// <summary>Materials the repair costs (whole kg).</summary>
    private SortedDictionary<string, long> RepairCost(CraftState craft, DesignCell cell, bool missing)
    {
        var bill = Parts!.Get(cell.PartId).Bill.ToWholeKg();
        if (missing) return bill;
        var worn = 1 - craft.HealthList[cell.Pos];
        var cost = new SortedDictionary<string, long>(StringComparer.Ordinal);
        foreach (var (material, kg) in bill)
        {
            var share = (long)Math.Ceiling(kg * worn - 1e-9);
            if (share > 0) cost[material] = share;
        }
        return cost;
    }

    /// <summary>What a repair at this yard still lacks, for the next part (empty when it can go ahead).</summary>
    private SortedDictionary<string, long> RepairShortfall(CraftState yard, CraftState craft) =>
        Parts is not null && NextRepair(craft) is { } next ? yard.Inventory.Shortfall(RepairCost(craft, next.Cell, next.Missing)) : new();

    private static string Describe(IReadOnlyDictionary<string, long> kg) => string.Join(", ", kg.Select(kv => $"{kv.Value} kg {kv.Key}"));

    /// <summary>One tick of repairs at every shipyard: itself first, then the craft docked at it (by id).</summary>
    private readonly HashSet<CraftId> _repairingYards = new();
    private readonly HashSet<CraftId> _activeRepairs = new();

    private void StepRepairs()
    {
        _repairingYards.Clear();
        _activeRepairs.Clear();
        foreach (var craft in _crafts) { craft.RepairStatus = null; craft.YardStatus = null; }
        if (Parts is null) return;
        List<CraftState>? removed = null;
        foreach (var yard in _crafts)
        {
            if (!yard.IsShipyard) continue;
            CraftState? patient = NeedsRepair(yard) ? yard : null;
            if (patient is null)
                foreach (var c in _crafts)
                    if (c.DockedToCraftId == yard.Id && NeedsRepair(c)) { patient = c; break; }
            if (patient is null || NextRepair(patient) is not { } next)
            {
                // No repairs: refits, dismantling and packing (#56, #57).
                if (StepYardWork(yard, removed ??= new())) _repairingYards.Add(yard.Id);
                continue;
            }
            _repairingYards.Add(yard.Id); // the fabricator is busy: no building this tick

            var part = Parts.Get(next.Cell.PartId);
            var cost = RepairCost(patient, next.Cell, next.Missing);
            var work = Math.Max(1, cost.Values.Sum());
            var verb = next.Missing ? "rebuilding" : "repairing";
            if (!Operational(yard)) { patient.RepairStatus = $"repairs at {yard.Name} stopped: {yard.CrewShortReason}"; continue; }
            if (patient.RepairProgressKg < work)
            {
                if (!UseMachinePower(yard, yard.Stats.FabricatorPowerKW * FixedStepClock.TickSeconds))
                {
                    patient.RepairStatus = $"repairs at {yard.Name} stopped: no power";
                    continue;
                }
                _activeRepairs.Add(patient.Id);
                patient.RepairProgressKg = Math.Min(work,
                    patient.RepairProgressKg + FabricationRate(yard) * Tuning.FabricationRateMultiplier * Trait(yard, _building, CrewSkill.Building) * FixedStepClock.TickSeconds);
                patient.RepairStatus = $"{verb} {part.Name} at {yard.Name} ({patient.RepairProgressKg / work * 100:0}%)";
                if (patient.RepairProgressKg < work) continue;
            }
            var shortfall = yard.Inventory.Shortfall(cost);
            if (shortfall.Count > 0)
            {
                patient.RepairStatus = $"waiting: {verb} {part.Name} needs {Describe(shortfall)} more at {yard.Name}";
                continue;
            }
            if (!yard.Inventory.TryRemove(cost)) throw new InvalidOperationException("Inventory changed during a repair.");
            _activeRepairs.Add(patient.Id);
            patient.RepairProgressKg = 0;
            if (next.Missing)
            {
                Rebuild(patient, next.Cell);
            }
            else
            {
                foreach (var (material, kg) in cost) _ejectedKg[material] = (_ejectedKg.TryGetValue(material, out var had) ? had : 0) + kg;
                patient.HealthList.Remove(next.Cell.Pos);
                patient.Stats = patient.Design.ComputeStats(Parts, patient.HealthList);
            }
            patient.RepairStatus = $"{verb} {part.Name} at {yard.Name}: done";
        }
        // Craft dismantled or packed this tick leave after the loop (the list mustn't change while iterated).
        if (removed is not null) foreach (var craft in removed) RemoveCraft(craft);
    }

    // A damaged robot bay can disable the very workers needed to mend it. Restore one
    // attached part at a time, using saved health rather than adding mass or repair credit.
    private const int EmergencyRepairSeconds = 600;

    private void StepStationRecovery()
    {
        if (Parts is null) return;
        foreach (var station in _crafts)
        {
            if (!NeedsRepair(station) || station.IsWreck || !IsPlayers(station) || station.Transit is not null ||
                _activeRepairs.Contains(station.Id)) continue;
            if (!station.IsOnRails && (station.Stats.TotalThrustN > 0 || station.Stats.NonForwardThrustN > 0 ||
                station.IntactDesign?.Cells.Any(c => Parts.Get(c.PartId).ThrustN > 0) == true)) continue;

            if (station.HealthList.Count > 0)
            {
                station.RepairStatus = "Emergency self-repair" + (station.RepairStatus is { } reason ? $" — {reason}" : "");
                if (Tick % FixedStepClock.TicksPerSecond != 0) continue;
                if (NextRepair(station, Parts) is not { Missing: false } damaged) continue;
                var cell = damaged.Cell;
                var health = station.HealthList[cell.Pos] + 1.0 / EmergencyRepairSeconds;
                if (health < 1 - 1e-9) station.HealthList[cell.Pos] = health;
                else
                {
                    if (NextRepair(station)?.Cell.Pos == cell.Pos) station.RepairProgressKg = 0;
                    station.HealthList.Remove(cell.Pos);
                }
                station.HealthChanged(Parts);
                continue;
            }

            // Detached parts need real stock. Share the saved work counter with normal repairs.
            if (NextRepair(station) is not { Missing: true } next) continue;
            var cost = RepairCost(station, next.Cell, true);
            var shortage = station.Inventory.Shortfall(cost);
            var name = Parts.Get(next.Cell.PartId).Name;
            if (shortage.Count > 0)
            {
                station.RepairStatus ??= $"Emergency rebuild of {name} needs {Describe(shortage)}";
                continue;
            }
            var work = Math.Max(1, cost.Values.Sum());
            station.RepairProgressKg += work * FixedStepClock.TickSeconds / EmergencyRepairSeconds;
            station.RepairStatus = $"Emergency rebuild of {name} ({station.RepairProgressKg / work:P0})";
            if (station.RepairProgressKg < work - 1e-9 || !station.Inventory.TryRemove(cost)) continue;
            station.RepairProgressKg = 0;
            Rebuild(station, next.Cell);
        }
    }

    /// <summary>Puts a broken-off part back (its materials were just taken from the yard).</summary>
    private void Rebuild(CraftState craft, DesignCell cell)
    {
        var intact = craft.IntactDesign!;
        var had = craft.Design;
        var complete = had.CellArray.Length + (had.IndexOf(cell.Pos) < 0 ? 1 : 0) == intact.CellArray.Length;
        var design = complete ? intact : intact.Keep(c => c.Pos == cell.Pos || had.IndexOf(c.Pos) >= 0);
        if (complete) craft.IntactDesign = null;
        ReplaceDesign(craft, design);
    }

    /// <summary>Restores saved repair state: the blueprint before parts broke off, and progress on the current repair.</summary>
    public void RestoreRepair(CraftId craftId, ShipDesign? intactDesign, double progressKg, CraftId serviceAt)
    {
        var craft = GetCraft(craftId);
        if (intactDesign is not null)
        {
            var cells = intactDesign.Cells.ToDictionary(c => c.Pos);
            foreach (var cell in craft.Design.Cells)
                if (!cells.TryGetValue(cell.Pos, out var whole) || whole.PartId != cell.PartId)
                    throw new ArgumentException($"{craftId}'s intact design doesn't contain its part at ({cell.Pos.X},{cell.Pos.Y}).");
            if (intactDesign.Cells.Count == craft.Design.Cells.Count) intactDesign = null; // nothing missing
        }
        if (!(progressKg >= 0)) throw new ArgumentOutOfRangeException(nameof(progressKg));
        if (!serviceAt.IsNone) GetCraft(serviceAt);
        craft.IntactDesign = intactDesign;
        craft.RepairProgressKg = progressKg;
        craft.ServiceAt = serviceAt;
    }

    private CraftState? NearestShipyard(CraftState craft, bool thisSystem = false)
    {
        var here = thisSystem ? StarAt(craft.Position)?.Id : null;
        CraftState? best = null;
        var bestDistance = double.MaxValue;
        foreach (var c in _crafts)
        {
            if (c.Id == craft.Id || !c.IsShipyard || c.IsWreck || (c.Stats.TotalThrustN > 0 && !c.IsOnRails && !c.IsLanded) || // not a ship that may fly off (#83)
                c.Stats.DockingPorts.Count == 0 || (thisSystem && StarAt(c.Position)?.Id != here)) continue;
            var d = c.Position.DistanceTo(craft.Position);
            if (d < bestDistance) { best = c; bestDistance = d; }
        }
        return best;
    }

    /// <summary>
    /// Jobs mid-landing, mining or climbing off finish that first (a miner breaks off on its way out). Breaking off
    /// mid-climb would cut across other miners, and resume the climb at full throttle beside the yard afterwards.
    /// </summary>
    private static bool CanBreakForService(ShipJob job) => job switch
    {
        ProgramJob { Mining: { } mining } => CanBreakForService(mining),
        MiningJob m => (m.State == MiningJobState.Waiting ? m.ResumeState : m.State) is not (MiningJobState.Landing or MiningJobState.Mining or MiningJobState.Lifting),
        _ => true,
    };

    /// <summary>
    /// Servicing for automated craft: returns true when it flies the craft this tick (going to a
    /// shipyard, or docked there for repairs). Decided from saved state only. <paramref name="forced"/>: a repair trip you ordered
    /// (#148), for any damage and with or without a job (a craft with no job only looks in its own system); it ends when every part is
    /// mended, waiting for materials if it must.
    /// </summary>
    private bool StepService(CraftState craft, ShipJob? job, bool forced = false)
    {
        if (job is not null) job.ServiceStatus = null;
        void Status(string text)
        {
            if (job is not null) job.ServiceStatus = text;
            if (forced) craft.SeekRepairStatus = text;
        }
        if (craft.ServiceAt.IsNone)
        {
            if (forced && craft.IsLanded) { Status("waiting: landed; take off to go for repairs"); return false; }
            if (!(forced ? NeedsRepair(craft) : NeedsService(craft)) || craft.IsLanded || job is not null && !CanBreakForService(job)) return false;
            if (NearestShipyard(craft, thisSystem: job is null) is not { } nearest)
            {
                if (forced) { Status("waiting: no shipyard with a docking port" + (job is null ? " in this system" : "")); craft.Controls = new ShipControls(0, 0, !craft.IsDocked); }
                return false; // nowhere to go: keep working
            }
            craft.ServiceAt = nearest.Id;
        }
        if (!_craftsById.TryGetValue(craft.ServiceAt, out var yard) || !yard.IsShipyard || yard.Stats.DockingPorts.Count == 0)
        {
            craft.ServiceAt = CraftId.None;
            return false;
        }
        // Done when fully repaired; or when only light damage is left and the yard lacks the materials for it (a trip you ordered waits).
        if (!NeedsRepair(craft) || (!forced && !NeedsService(craft) && RepairShortfall(yard, craft).Count > 0))
        {
            craft.ServiceAt = CraftId.None;
            if (craft.DockedToCraftId == yard.Id) TryUndock(craft.Id);
            return false;
        }

        if (SystemAt(yard.Position)?.Id != SystemAt(craft.Position)?.Id) // yard in another system (#23)
        {
            if (job is not null) return StepGateRoute(craft, job);
            craft.ServiceAt = CraftId.None;
            return false;
        }
        var damaged = craft.HealthList.Count;
        var missing = MissingParts(craft);
        var what = string.Join(", ", new[] { damaged > 0 ? $"{damaged} damaged" : "", missing > 0 ? $"{missing} broken off" : "" }.Where(s => s.Length > 0));
        // A repair the yard lacks materials for doesn't hold (or claim) a port: whatever brings the materials needs
        // one. The ship waits on the holding ring until the yard has them. One that can't fly stays docked.
        var shortfall = RepairShortfall(yard, craft);
        var blocked = shortfall.Count > 0 && craft.Stats.TotalThrustN > 0;
        if (blocked && craft.DockedToCraftId == yard.Id) TryUndock(craft.Id);
        var approach = FlyToDock(craft, yard, claimBerth: !blocked);
        if (shortfall.Count > 0)
        {
            if (approach == DockApproach.Docked) craft.Controls = ShipControls.Idle;
            else if (approach == DockApproach.NoFreePort) craft.Controls = new ShipControls(0, 0, true);
            Status(craft.Position.DistanceTo(yard.Position) - yard.CollisionRadiusM > ClaimRangeM
                ? $"flying to {yard.Name} for repairs ({what})"
                : $"waiting: repairs at {yard.Name} need {Describe(shortfall)} more");
            return true;
        }
        switch (approach)
        {
            case DockApproach.Docked:
                craft.Controls = ShipControls.Idle;
                Status($"in for repairs at {yard.Name} ({what})");
                break;
            case DockApproach.NoFreePort:
                craft.Controls = new ShipControls(0, 0, true);
                Status($"queued for repairs at {yard.Name}");
                break;
            default:
                Status($"flying to {yard.Name} for repairs ({what})");
                break;
        }
        return true;
    }

    // --- Survey jobs (#4) -----------------------------------------------------------------------

    /// <summary>Gives a craft a survey job.</summary>
    public ActionResult StartJob(CraftId craftId, SurveyJob job)
    {
        var craft = GetCraft(craftId);
        if (craft.Stats.TotalThrustN <= 0) return new(false, $"{craft.Name} can't fly.");
        job.Active = true;
        job.WaitReason = null;
        job.State = SurveyJobState.Flying;
        job.TargetBodyId = BodyId.None;
        craft.Job = job;
        return new(true, $"{craft.Name}: surveying the unsurveyed bodies, nearest first.");
    }

    /// <summary>The nearest unsurveyed body (not the star), ties by id; null when all are surveyed.</summary>
    private CelestialBodyState? NearestUnsurveyed(Vector2D from)
    {
        CelestialBodyState? best = null;
        var bestDistance = double.MaxValue;
        foreach (var body in _bodies)
        {
            if (body.Surveyed || body.Unscanned || body.Kind == BodyKind.Star) continue;
            var d = GetPosition(body.Id).DistanceTo(from) - body.RadiusM;
            if (d < bestDistance) { best = body; bestDistance = d; }
        }
        return best;
    }

    /// <summary>Where a scout heads: half its survey range above the body (#172: further with a sensor), on the side it comes from.</summary>
    private double SurveyRadius(CelestialBodyState body, CraftState craft) => body.RadiusM + craft.CollisionRadiusM + SurveyRangeHere(craft) / 2;

    private void StepSurveyJob(CraftState craft, SurveyJob job)
    {
        if (job.State == SurveyJobState.Waiting)
        {
            if (Tick < job.RetryAtTick) { craft.Controls = new ShipControls(0, 0, !craft.IsDocked && !craft.IsLanded); return; }
            job.State = SurveyJobState.Flying;
            job.WaitReason = null;
        }
        if (!job.TargetBodyId.IsNone && _byId.TryGetValue(job.TargetBodyId, out var done) && done.Surveyed)
            job.TargetBodyId = BodyId.None; // surveyed (by this scout, or anyone else meanwhile): on to the next
        if (job.TargetBodyId.IsNone || !_byId.ContainsKey(job.TargetBodyId))
        {
            if (NearestUnsurveyed(craft.Position) is not { } next)
            {
                job.State = SurveyJobState.Waiting;
                job.WaitReason = "every body in the system is surveyed";
                job.RetryAtTick = Tick + (long)(JobStationRetryS * FixedStepClock.TicksPerSecond);
                job.TargetBodyId = BodyId.None;
                craft.Controls = new ShipControls(0, 0, !craft.IsDocked && !craft.IsLanded);
                return;
            }
            job.TargetBodyId = next.Id;
        }
        var target = _byId[job.TargetBodyId];
        job.TargetName = target.Name;

        if (craft.IsDocked) { TryUndock(craft.Id); craft.Controls = ShipControls.Idle; return; }
        if (craft.IsLanded)
        {
            if (craft.IsAnchored) TryRelease(craft.Id);
            var outward = craft.Position - GetPosition(craft.LandedOnBodyId);
            craft.Controls = Autopilot.ThrustAlong(craft, outward * (1 / Math.Max(outward.Length, 1e-9)));
            return;
        }
        SetTarget(craft.Id, target.Id);
        var centre = GetPosition(target.Id);
        var bearing = craft.Position - centre;
        var goal = centre + bearing * (SurveyRadius(target, craft) / Math.Max(bearing.Length, 1e-9));
        craft.Controls = NavigateTo(craft, goal, GetVelocityAt(target.Id, TimeS), BodyId.None, JobCruiseSpeedMps, 0);
    }
}
