using System;
using System.Collections.Generic;
using System.Linq;

namespace SpaceAutomationSandbox.Simulation;

/// <summary>
/// Stellar engines (#200; the creator's choices: a megastructure that pushes a whole star system into another over about 10 hours; any two
/// systems; civilizations involved are outraged). A finished, kept-up engine round a star pushes its system into another known one: after
/// <see cref="StarPushHours"/> hours the star arrives on a circle round the other star, clear of everything there, with its worlds round it
/// and everything in the system (craft flying free move with it). From then on the two are one system: <see cref="SystemStar"/> is the
/// other star, so craft fly between them with no gate. Each star still lights its own worlds. The home star sits at the centre of the
/// galaxy and can't be pushed, but others can be pushed into it.
/// </summary>
public sealed partial class SectorState
{
    public const double StarPushHours = 10;

    /// <summary>Kept between the two systems' furthest worlds.</summary>
    public const double StarPushClearanceM = 200_000;

    /// <summary>The star whose system this star is part of: itself, or the star it was pushed into (and so on).</summary>
    public CelestialBodyState SystemStar(CelestialBodyState star)
    {
        for (var guard = 0; guard < 16; guard++)
        {
            if (star.Orbit is not { PeriodS: < 1e15 } orbit || !_byId.TryGetValue(orbit.Parent, out var parent) || parent.Kind != BodyKind.Star) return star;
            star = parent;
        }
        return star;
    }

    /// <summary>The system a point is in: the nearest star's system (#200).</summary>
    public CelestialBodyState? SystemAt(Vector2D point) => StarAt(point) is { } star ? SystemStar(star) : null;

    /// <summary>The systems a finished engine's star could be pushed into.</summary>
    public IReadOnlyList<CelestialBodyState> PushTargets(MegaProject project)
    {
        if (!_byId.TryGetValue(project.BodyId, out var star)) return Array.Empty<CelestialBodyState>();
        var at = GetPosition(star.Id);
        return _stars.Where(s => s != star && SystemStar(s) == s).OrderBy(s => GetPosition(s.Id).DistanceTo(at)).ThenBy(s => s.Id.Value).ToList();
    }

    /// <summary>Why the engine can't push now, or null.</summary>
    public string? PushBlocker(MegaProject project, BodyId targetId)
    {
        if (KindOf(project) is not { Effect.PushesStar: true } kind) return "Only a stellar engine pushes a star.";
        if (project.Stages < kind.Stages.Count) return "Finish all its stages first.";
        if (project.Neglected) return "It needs its upkeep first.";
        if (project.PushEndTick > 0) return "It's pushing already.";
        if (!_byId.TryGetValue(project.BodyId, out var star)) return "Its star is gone.";
        if (star.Orbit is null) return $"{star.Name} sits at the galaxy's centre and can't be moved: push another system into it.";
        if (SystemStar(star) != star) return $"{star.Name} is part of {SystemStar(star).Name}'s system already.";
        if (!_byId.TryGetValue(targetId, out var target) || !PushTargets(project).Contains(target)) return "Choose another system to push it into.";
        return null;
    }

    public ActionResult StartStarPush(int projectId, BodyId targetId)
    {
        if (_megas.FirstOrDefault(m => m.Id == projectId) is not { } project) return new(false, "No such project.");
        if (PushBlocker(project, targetId) is { } why) return new(false, why);
        var star = GetBody(project.BodyId);
        var target = GetBody(targetId);
        project.PushStarId = targetId;
        project.PushEndTick = Tick + (long)Math.Round(StarPushHours * 3600 * FixedStepClock.TicksPerSecond);
        var owners = new[] { FactionAtStar(star.Id), FactionAtStar(target.Id) }.Where(f => f is not null).Distinct().ToList();
        foreach (var owner in owners)
        {
            owner!.Grievance = Math.Min(100, owner.Grievance + WarpGrievance);
            AddEvent($"The {owner.Name} are outraged: you're pushing {star.Name}'s system {(FactionAtStar(star.Id) == owner ? "away" : "into theirs")}.", EventKind.Civilization, new TargetRef(CraftId.None, owner.HomeStarId));
            Chat(owner, CivMoment.Deed);
        }
        foreach (var faction in _factions.Where(f => !owners.Contains(f))) faction.Grievance = Math.Min(100, faction.Grievance + WarpGrievanceElsewhere);
        AddEvent($"{project.Name} is pushing {star.Name}'s system into {target.Name}'s: it arrives in {StarPushHours:0} hours.", EventKind.Milestone, new TargetRef(CraftId.None, star.Id));
        return new(true, $"{star.Name}'s system arrives in {target.Name}'s in {StarPushHours:0} h.");
    }

    private void StepStarPushes()
    {
        foreach (var project in _megas)
        {
            if (project.PushEndTick <= 0 || Tick < project.PushEndTick) continue;
            var target = project.PushStarId;
            (project.PushStarId, project.PushEndTick) = (BodyId.None, 0);
            if (_byId.TryGetValue(project.BodyId, out var star) && _byId.TryGetValue(target, out var into) && SystemStar(into) == into && SystemStar(star) == star) MergeSystem(star, into);
        }
    }

    /// <summary>How far a system reaches from its star: its furthest world (and the systems pushed into it).</summary>
    private double SystemReach(CelestialBodyState star)
    {
        var centre = GetPosition(star.Id);
        var reach = star.RadiusM;
        foreach (var body in _bodies)
            if (body != star && StarOf(body.Id) is { } own && SystemStar(own) == star) reach = Math.Max(reach, GetPosition(body.Id).DistanceTo(centre) + body.RadiusM);
        return reach;
    }

    /// <summary>The push arrives: the star goes onto a circle round the other, clear of both systems' worlds; free-flying craft come along.</summary>
    private void MergeSystem(CelestialBodyState star, CelestialBodyState into)
    {
        var radius = SystemReach(into) + SystemReach(star) + StarPushClearanceM;
        var period = WarpPeriodS(into, radius);
        var (oldAt, oldVelocity) = (GetPosition(star.Id), GetVelocityAt(star.Id, TimeS));
        var free = _crafts.Where(c => StarAt(c.Position) == star && !c.IsOnRails && !c.IsLanded && !c.IsDocked).ToList();
        var shots = _shots.Where(s => StarAt(s.Position) == star).ToList();
        var from = oldAt - GetPosition(into.Id);
        var angle = Math.Atan2(from.Y, from.X); // it arrives on the side it came from
        star.Orbit = new CircularOrbit(into.Id, radius, period, angle - 2 * Math.PI * TimeS / period);
        ResetMotionCache();
        var shift = GetPosition(star.Id) - oldAt;
        var push = GetVelocityAt(star.Id, TimeS) - oldVelocity;
        foreach (var craft in free)
        {
            craft.Position += shift;
            craft.PreviousPosition += shift;
            craft.Velocity += push;
            if (craft.Transit is { } leg) craft.Transit = leg with { Start = leg.Start + shift };
        }
        foreach (var shot in shots) { shot.Position += shift; shot.Velocity += push; }
        Make("warp", GetPosition(star.Id));
        AddEvent($"{star.Name}'s system has arrived in {into.Name}'s: they are one system now, with no gate needed between them.", EventKind.Milestone, new TargetRef(CraftId.None, star.Id));
        ReachMilestone("moved_world");
        ReachMilestone("moved_star"); // #189
    }
}
