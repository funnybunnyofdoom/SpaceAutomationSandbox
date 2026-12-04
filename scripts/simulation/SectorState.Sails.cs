using System;
using System.Linq;

namespace SpaceAutomationSandbox.Simulation;

/// <summary>
/// Lasers and light sails (#201; the creator's choices: cargo and ships; across a system fast and to another system in hours, needing only a
/// laser at each end, no gate and no fuel; jobs use them). A craft with a light sail, docked at or near one of your stations with a sail
/// laser, is pushed to another station with one: its trip is an abstract leg (#17) that runs its course even while you watch, and it arrives
/// beside the far station, matched to it. The push takes the launching station's stored energy by mass, ten times as much to another system.
/// </summary>
public sealed partial class SectorState
{
    /// <summary>Energy a push takes, kJ per tonne of the craft and its cargo: within a system, and to another one.</summary>
    public const double SailKJPerTonne = 2_000, SailInterstellarKJPerTonne = 20_000;

    /// <summary>Speed across a system, and hours between systems (plus as many again per system spacing).</summary>
    public const double SailSpeedMps = 3_000, SailInterstellarHours = 2;

    /// <summary>A craft can be pushed by a laser station it's docked at or this close to.</summary>
    public const double SailReachM = 2_000;

    /// <summary>The sail laser station a craft would be pushed from: the one it's docked at, else the nearest of yours within reach.</summary>
    public CraftState? SailLauncher(CraftState craft)
    {
        if (craft.IsDocked && _craftsById.TryGetValue(craft.DockedToCraftId, out var dock) && dock.Stats.SailLaserCount > 0 && IsPlayers(dock)) return dock;
        return _crafts.Where(c => c != craft && IsPlayers(c) && !c.IsWreck && c.Stats.SailLaserCount > 0 && c.Position.DistanceTo(craft.Position) <= SailReachM + c.CollisionRadiusM)
            .OrderBy(c => c.Position.DistanceTo(craft.Position)).ThenBy(c => c.Id.Value).FirstOrDefault();
    }

    private bool SameSystem(CraftState a, CraftState b) => SystemAt(a.Position)?.Id == SystemAt(b.Position)?.Id;

    /// <summary>The energy a push to <paramref name="to"/> takes.</summary>
    public double SailCostKJ(CraftState craft, CraftState from, CraftState to) => craft.MassKg / 1000 * (SameSystem(from, to) ? SailKJPerTonne : SailInterstellarKJPerTonne);

    /// <summary>How long the trip takes, seconds.</summary>
    public double SailSeconds(CraftState from, CraftState to)
    {
        var distance = from.Position.DistanceTo(to.Position);
        return SameSystem(from, to) ? distance / SailSpeedMps + 60 : 3600 * (SailInterstellarHours + 2 * distance / SectorGenerator.SystemSpacingM);
    }

    /// <summary>Why a craft can't sail to a station now, or null.</summary>
    public string? SailBlocker(CraftState craft, CraftState to)
    {
        if (craft.Stats.LightSailCount == 0) return $"{craft.Name} has no light sail.";
        if (craft.Transit is not null) return $"{craft.Name} is under way.";
        if (craft.IsLanded) return "Lift off first.";
        if (!IsPlayers(to) || to.IsWreck || to.Stats.SailLaserCount == 0) return $"{to.Name} has no sail laser of yours.";
        if (SailLauncher(craft) is not { } from) return $"Dock at, or come within {SailReachM / 1000:0} km of, a station of yours with a sail laser.";
        if (from == to) return $"{craft.Name} is already at {to.Name}.";
        var cost = SailCostKJ(craft, from, to);
        if (!from.LegacyFreePower && TeleportEnergyKJ(from) + 1e-9 < cost) return $"The push takes {cost / 1000:N0} MJ; {from.Name} has {TeleportEnergyKJ(from) / 1000:N0} MJ stored.";
        return null;
    }

    public ActionResult StartSail(CraftId craftId, CraftId toId)
    {
        var craft = GetCraft(craftId);
        var to = GetCraft(toId);
        if (SailBlocker(craft, to) is { } why) return new(false, why);
        var from = SailLauncher(craft)!;
        if (!from.LegacyFreePower) TryUsePower(from, SailCostKJ(craft, from, to));
        if (craft.IsDocked) TryUndock(craft.Id);
        craft.RailOrbit = null;
        craft.TowingId = CraftId.None;
        var seconds = SailSeconds(from, to);
        var bearing = craft.Position - to.Position;
        craft.Transit = new TransitLeg(Tick, Tick + Math.Max(1, (long)Math.Ceiling(seconds * FixedStepClock.TicksPerSecond)), craft.Position, BodyId.None, to.Id,
            Math.Atan2(bearing.Y, bearing.X), to.CollisionRadiusM + craft.CollisionRadiusM + HoldDistanceM + 40, Sail: true);
        craft.Controls = ShipControls.Idle;
        Make("warp", from.Position);
        var time = seconds >= 3600 ? $"{seconds / 3600:0.#} h" : $"{seconds / 60:0} min";
        if (IsPlayers(craft) && craft.Id == PilotCraftId) AddEvent($"{from.Name}'s laser pushes {craft.Name} towards {to.Name}: {time}.", EventKind.Fleet, TargetRef.Of(craft));
        return new(true, $"{craft.Name} is sailing to {to.Name}: {time}.");
    }

    /// <summary>For a job with no gate or wormhole route: a sail laser here and one in the target's system, if the craft has a sail.</summary>
    private (CraftState From, CraftState To)? SailHop(CraftState craft, Vector2D target)
    {
        if (craft.Stats.LightSailCount == 0 || SystemAt(target) is not { } there || SystemAt(craft.Position) is not { } here || here.Id == there.Id) return null;
        CraftState? Nearest(BodyId star, Vector2D to) => _crafts.Where(c => IsPlayers(c) && !c.IsWreck && c.Stats.SailLaserCount > 0 && c.Stats.DockingPorts.Count > 0 && StarAt(c.Position)?.Id == star)
            .OrderBy(c => c.Position.DistanceTo(to)).ThenBy(c => c.Id.Value).FirstOrDefault();
        return Nearest(here.Id, craft.Position) is { } from && Nearest(there.Id, target) is { } far ? (from, far) : null;
    }
}
