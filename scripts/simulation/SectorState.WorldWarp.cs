using System;
using System.Collections.Generic;
using System.Linq;

namespace SpaceAutomationSandbox.Simulation;

/// <summary>
/// Warping a whole world to another star system (#132; the creator's choices: a megastructure and mass drivers; arriving round another star;
/// any rocky or icy world, Home too; civilizations are outraged but it's never refused). A world with a finished World warp engine round it and
/// mass drivers anchored on it charges for hours (more for a heavier world), throwing <see cref="WarpThrowShare"/> of its mass as it goes,
/// while its drivers have power; then it jumps onto a circle round the other system's star, with everything on it and round it (its moons, the
/// engine's hub, craft landed on it or on rails round it). A warp is kept as a <see cref="BodyMove"/> with a destination star, so it's saved and
/// shown like any move. Without power the charge is called off, and the rock thrown so far is spent.
/// </summary>
public sealed partial class SectorState
{
    /// <summary>The share of its mass a world throws while it charges.</summary>
    public const double WarpThrowShare = 0.001;

    /// <summary>How long a charge takes: 2 h for a thousand-gigatonne world, by the cube root of its mass, from 2 h to a day.</summary>
    public const double WarpChargeMinH = 2, WarpChargeMaxH = 24;

    /// <summary>Kept from any other orbit round the new star, beyond the world's reach (its radius, its moons and what's on rails round it).</summary>
    public const double WarpClearanceM = 20_000;

    /// <summary>A new orbit round a star at most this far out.</summary>
    public const double WarpMaxRadiusM = 3_000_000;

    /// <summary>The grievance of a civilization whose system a world leaves or arrives in; every other civilization takes <see cref="WarpGrievanceElsewhere"/>.</summary>
    public const double WarpGrievance = 60, WarpGrievanceElsewhere = 20;

    /// <summary>The world's finished, working warp engine, or null.</summary>
    public MegaProject? WarpEngineAt(BodyId world) =>
        _megas.FirstOrDefault(m => m.BodyId == world && KindOf(m) is { Effect.WarpsWorld: true } kind && m.Stages >= kind.Stages.Count && !m.Neglected && _craftsById.ContainsKey(m.HubId));

    /// <summary>The stars a world could be warped to: every other system's, nearest first.</summary>
    public IReadOnlyList<CelestialBodyState> WarpTargets(BodyId world)
    {
        var here = StarOf(world);
        var at = GetPosition(world);
        return _stars.Where(s => s != here).OrderBy(s => GetPosition(s.Id).DistanceTo(at)).ThenBy(s => s.Id.Value).ToList();
    }

    /// <summary>How far round it the world's own things reach: its radius, its moons' orbits and craft on rails round it.</summary>
    private double Reach(CelestialBodyState world)
    {
        var reach = world.RadiusM;
        foreach (var other in _bodies)
            if (other.Orbit is { } o && o.Parent == world.Id) reach = Math.Max(reach, o.RadiusM + other.RadiusM);
        foreach (var craft in _crafts)
            if (craft.RailOrbit is { } r && r.Parent == world.Id) reach = Math.Max(reach, r.RadiusM + craft.CollisionRadiusM);
        return reach;
    }

    /// <summary>How long a world of this mass charges, seconds.</summary>
    public static double WarpChargeS(double massKg) => 3600 * Math.Clamp(WarpChargeMinH * Math.Cbrt(massKg / 1e15), WarpChargeMinH, WarpChargeMaxH);

    /// <summary>What warping a world to a circle of <paramref name="radiusM"/> round <paramref name="starId"/> would take, and what's in the way.</summary>
    private MovePlan PlanWorldWarp(CelestialBodyState world, BodyId starId, double radiusM)
    {
        var problems = new List<string>();
        if (!_byId.TryGetValue(starId, out var star) || star.Kind != BodyKind.Star) return new(0, 0, 0, 0, 0, 0, new[] { "That star isn't there." });
        if (!IsTechUnlocked("world_warping")) problems.Add("Research World warping first.");
        if (world.Kind is not (BodyKind.Planet or BodyKind.Moon or BodyKind.Asteroid) || world.Id.Value >= PointBodyIdBase) problems.Add("Only planets, moons and rocks can be warped.");
        if (_moves.ContainsKey(world.Id)) problems.Add("It's moving already.");
        if (world.Orbit is null || world.Orbit.Eccentricity > 0 || world.Orbit.Move is not null && world.Orbit.Move.EndS > TimeS) problems.Add("Its orbit can't be changed.");
        if (StarOf(world.Id) == star) problems.Add("It's in that system already.");
        if (WarpEngineAt(world.Id) is null) problems.Add($"Build a World warp engine round {world.Name} first (all its stages, kept up).");
        var reach = Reach(world);
        if (radiusM < star.RadiusM + reach + WarpClearanceM) problems.Add($"Too close to {star.Name}.");
        if (radiusM > WarpMaxRadiusM) problems.Add($"Too far from {star.Name}: at most {WarpMaxRadiusM / 1000:N0} km.");
        foreach (var other in _bodies)
            if (other.Orbit is { } o && o.Parent == starId && other.Id.Value < CometBodyIdBase && Math.Abs(o.RadiusM - radiusM) < reach + Reach(other) + WarpClearanceM)
            { problems.Add($"It would come near {other.Name}'s orbit."); break; }
        foreach (var craft in _crafts)
            if (craft.RailOrbit is { } r && r.Parent == starId && Math.Abs(r.RadiusM - radiusM) < reach + craft.CollisionRadiusM + WarpClearanceM)
            { problems.Add($"It would come near {craft.Name}'s orbit."); break; }
        foreach (var point in _points)
            if (point.Orbit is { } p && point.Parent == starId && Math.Abs(p.RadiusM - radiusM) < reach + WarpClearanceM)
            { problems.Add($"It would come near {point.Name}."); break; }

        var reaction = (long)Math.Ceiling(world.MassKg * WarpThrowShare);
        var (count, rate, kw, _) = DriversOn(world);
        if (count == 0) problems.Add($"Anchor mass drivers on {world.Name}.");
        var seconds = WarpChargeS(world.MassKg);
        return new(0, reaction, count, rate, seconds, kw, problems);
    }

    /// <summary>Starts charging: rock begins to leave it; when the charge is full, it jumps.</summary>
    private ActionResult StartWorldWarp(CelestialBodyState world, BodyId starId, double radiusM)
    {
        var plan = PlanWorldWarp(world, starId, radiusM);
        if (!plan.CanStart) return new(false, plan.Problems[0]);
        var star = GetBody(starId);
        var start = Tick + 1;
        var end = start + (long)Math.Ceiling(plan.Seconds * FixedStepClock.TicksPerSecond);
        _moves[world.Id] = new BodyMove(start, end, plan.ReactionKg, 0) { WarpStar = starId, WarpRadiusM = radiusM };
        Outrage(world, star);
        AddEvent($"{world.Name}'s warp engine is charging to carry it to {star.Name}'s system: {plan.Seconds / 3600:0.#} h.", EventKind.Milestone, TargetRef.Of(world));
        return new(true, $"{world.Name} is charging: {plan.Seconds / 3600:0.#} h, throwing {plan.ReactionKg / 1000.0:N0} t of its rock, then it jumps to {star.Name}.");
    }

    /// <summary>The civilizations of the system it leaves and the one it goes to take it very badly; everyone else, badly.</summary>
    private void Outrage(CelestialBodyState world, CelestialBodyState star)
    {
        var owners = new[] { ClaimantOf(world.Id), FactionAtStar(star.Id) }.Where(f => f is not null).Distinct().ToList();
        foreach (var owner in owners)
        {
            owner!.Grievance = Math.Min(100, owner.Grievance + WarpGrievance);
            AddEvent($"The {owner.Name} are outraged: you're warping {world.Name} {(StarOf(world.Id) == FactionHome(owner) ? "out of" : "into")} their system.", EventKind.Civilization, new TargetRef(CraftId.None, owner.HomeStarId));
            Chat(owner!, CivMoment.Deed); // #177
        }
        foreach (var faction in _factions.Where(f => !owners.Contains(f))) faction.Grievance = Math.Min(100, faction.Grievance + WarpGrievanceElsewhere);
    }

    private CelestialBodyState? FactionHome(Faction faction) => _byId.GetValueOrDefault(faction.HomeStarId);

    /// <summary>Rock thrown while charging: from any world (Home too), never below what's left of its deposits and remnant.</summary>
    private void ThrowForWarp(CelestialBodyState world, long kg)
    {
        kg = Math.Min(kg, world.WholeMassKg - world.DepositsKg.Values.Sum() - world.RemnantKg);
        if (kg <= 0) return;
        world.TakeBulk(kg);
        _ejectedKg[world.BulkMaterialId] = _ejectedKg.GetValueOrDefault(world.BulkMaterialId) + kg;
    }

    /// <summary>The charge is full: onto a circle round the new star, at the free spot furthest from everything there.</summary>
    private void Jump(CelestialBodyState world, BodyMove move)
    {
        ThrowForWarp(world, move.ReactionKg - move.ThrownKg);
        _moves.Remove(world.Id);
        if (!_byId.TryGetValue(move.WarpStar, out var star)) return;
        var from = StarOf(world.Id);
        var period = WarpPeriodS(star, move.WarpRadiusM);
        var centre = GetPosition(star.Id);
        var others = _bodies.Where(b => b != world && b.Orbit is { } o && o.Parent == star.Id).Select(b => GetPosition(b.Id)).ToList();
        var (best, bestGap) = (0.0, -1.0);
        for (var i = 0; i < 72; i++)
        {
            var angle = 2 * Math.PI * i / 72;
            var spot = centre + new Vector2D(Math.Cos(angle), Math.Sin(angle)) * move.WarpRadiusM;
            var gap = others.Count == 0 ? double.MaxValue : others.Min(p => p.DistanceTo(spot));
            if (gap > bestGap) (best, bestGap) = (angle, gap);
        }
        world.Orbit = new CircularOrbit(star.Id, move.WarpRadiusM, period, best - 2 * Math.PI * TimeS / period);
        ResetMotionCache();
        // Craft flying close to it in the old system are left there; those landed on it or on rails round it come along with it.
        AddEvent($"{world.Name} warped from {from?.Name ?? "its system"} to {star.Name}'s system, with everything on it and round it.", EventKind.Milestone, TargetRef.Of(world));
        ReachMilestone("moved_world");
    }

    /// <summary>A circle's period round a star: by Kepler's law from the nearest planet's orbit round it, else as round the home star.</summary>
    private double WarpPeriodS(CelestialBodyState star, double radiusM)
    {
        var reference = _bodies.Where(b => b.Orbit is { Eccentricity: 0, Move: null } o && o.Parent == star.Id && b.Kind is BodyKind.Planet or BodyKind.GasGiant && o.PeriodS < 1e15)
            .OrderBy(b => Math.Abs(b.Orbit!.RadiusM - radiusM)).ThenBy(b => b.Id.Value).FirstOrDefault()?.Orbit;
        reference ??= SectorGenerator.HomePlanet(this).Orbit is { PeriodS: < 1e15 } home ? home : null;
        return reference is null ? YearS : reference.PeriodS * Math.Pow(radiusM / reference.RadiusM, 1.5);
    }

    /// <summary>Its drivers lost power while charging: the warp is called off.</summary>
    private void CallOffWarp(CelestialBodyState world)
    {
        _moves.Remove(world.Id);
        AddEvent($"{world.Name}'s warp was called off: its mass drivers have no power. The rock thrown so far is spent.", EventKind.Danger, TargetRef.Of(world));
    }
}
