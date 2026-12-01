using System;
using System.Collections.Generic;
using System.Linq;

namespace SpaceAutomationSandbox.Simulation;

/// <summary>
/// Moving worlds between parents (#131; the creator's choices: a smooth blend like same-parent moves; moons and rocks only, to another planet or
/// gas giant in the same system; the path checked beforehand for clearance; its moons and riders come along). A transfer is an
/// <see cref="OrbitMove"/> whose <see cref="OrbitMove.FromParent"/> is the old parent: the body eases from its old circle to the new one while the
/// old parent's offset from the new one fades out, all a pure function of time (<see cref="CircularOrbit.Transfer"/>). It costs 1.5 times the sum
/// of its speed on the old circle, the difference of the two parents' velocities and its speed on the new circle, thrown as its own rock by
/// mass drivers, as same-parent moves are. Its path is sampled before it starts: it's refused if it would pass within
/// <see cref="MoveClearanceM"/> of another body, a point of interest or a station of yours on rails.
/// </summary>
public sealed partial class SectorState
{
    /// <summary>A new orbit round another world may be at most this many of its radii out.</summary>
    public const double TransferMaxRadii = 10;

    /// <summary>A transfer never crosses faster than this on average, however many drivers push.</summary>
    public const double TransferMaxMps = 200;

    /// <summary>Points along the path checked for clearance.</summary>
    public const int TransferSamples = 160;

    /// <summary>A circle's period round a body: by its gravity within its reach, beyond it by Kepler's law from the edge of its reach.</summary>
    public static double TransferPeriodS(CelestialBodyState parent, double radiusM)
    {
        var reach = parent.RadiusM * GravityReachRadii;
        var r = Math.Min(radiusM, reach);
        var period = 2 * Math.PI * r / Math.Max(CircularOrbitSpeedMps(parent, r), 1e-9);
        return radiusM <= reach ? period : period * Math.Pow(radiusM / reach, 1.5);
    }

    /// <summary>The worlds a body could be moved to orbit: other planets and gas giants in its star system, nearest first.</summary>
    public IReadOnlyList<CelestialBodyState> TransferTargets(BodyId bodyId)
    {
        var body = GetBody(bodyId);
        if (body.Kind is not (BodyKind.Moon or BodyKind.Asteroid) || body.Orbit is not { } orbit) return Array.Empty<CelestialBodyState>();
        var star = StarOf(bodyId);
        var at = GetPosition(bodyId);
        return _bodies.Where(b => b.Kind is BodyKind.Planet or BodyKind.GasGiant && b.Id != orbit.Parent && StarOf(b.Id) == star && b.Id.Value < PointBodyIdBase)
            .OrderBy(b => GetPosition(b.Id).DistanceTo(at)).ThenBy(b => b.Id.Value).ToList();
    }

    /// <summary>Whether <paramref name="id"/> is <paramref name="ancestor"/> or orbits it, however deep.</summary>
    private bool IsWithin(BodyId id, BodyId ancestor)
    {
        for (var guard = 0; guard < 64 && !id.IsNone; guard++)
        {
            if (id == ancestor) return true;
            id = _byId.TryGetValue(id, out var b) && b.Orbit is { } o ? o.Parent : BodyId.None;
        }
        return false;
    }

    /// <summary>What moving a body to a circle of <paramref name="radiusM"/> round another world would take, and what stands in the way.</summary>
    private MovePlan PlanTransfer(CelestialBodyState body, CircularOrbit orbit, BodyId toParent, double radiusM)
    {
        var problems = new List<string>();
        if (!_byId.TryGetValue(toParent, out var target)) return new(0, 0, 0, 0, 0, 0, new[] { "That world isn't there." });
        if (!IsTechUnlocked("planetary_engineering")) problems.Add("Research Planetary engineering first.");
        if (_moves.ContainsKey(body.Id)) problems.Add("It's moving already.");
        if (orbit.Eccentricity > 0 || orbit.Move is not null && orbit.Move.EndS > TimeS) problems.Add("Its orbit can't be changed.");
        if (body.Kind is not (BodyKind.Moon or BodyKind.Asteroid)) problems.Add("Only moons and rocks can be moved to another world.");
        if (!body.IsDismantlable) problems.Add("Only rocky or icy bodies have rock for mass drivers to throw.");
        if (target.Kind is not (BodyKind.Planet or BodyKind.GasGiant) || StarOf(toParent) != StarOf(body.Id) || IsWithin(toParent, body.Id))
            problems.Add($"It can only go round another planet or gas giant in its own star system.");
        if (radiusM < target.RadiusM + body.RadiusM + MoveClearanceM) problems.Add($"Too close to {target.Name}.");
        if (radiusM > target.RadiusM * TransferMaxRadii) problems.Add($"Too far from {target.Name} to orbit it: at most {target.RadiusM * TransferMaxRadii / 1000:0} km.");
        // The new circle must clear the other things round the new world, as a same-parent move's does.
        foreach (var other in _bodies)
            if (other != body && other.Orbit is { } o && o.Parent == toParent && Math.Abs(o.RadiusM - radiusM) < body.RadiusM + other.RadiusM + MoveClearanceM)
            { problems.Add($"Its new orbit would come near {other.Name}'s."); break; }

        var period = TransferPeriodS(target, radiusM);
        var start = (Tick + 1) * FixedStepClock.TickSeconds;
        var deltaV = SpiralFactor * (orbit.SpeedMps + (GetVelocityAt(orbit.Parent, start) - GetVelocityAt(toParent, start)).Length + 2 * Math.PI * radiusM / period);
        var reaction = (long)Math.Ceiling(body.MassKg * (1 - Math.Exp(-deltaV / DriverExhaustMps)));
        var (count, rate, kw, _) = DriversOn(body);
        if (count == 0) problems.Add($"Anchor mass drivers on {body.Name}.");
        if (reaction > body.BulkKg) problems.Add($"It would take {reaction / 1000.0:N0} t of rock, more than it has to spare.");
        var seconds = rate > 0 ? reaction / rate : double.PositiveInfinity;
        seconds = Math.Max(seconds, Math.Max(60, GetPositionAt(body.Id, start).DistanceTo(GetPositionAt(toParent, start)) / TransferMaxMps));
        if (problems.Count == 0 && PathBlocker(body, orbit, toParent, radiusM, period, start, start + seconds) is { } blocked) problems.Add(blocked);
        return new(deltaV, reaction, count, rate, seconds, kw, problems);
    }

    /// <summary>The transfer orbit for a move starting and ending at these times: arriving on the side of the new world facing the old one.</summary>
    private CircularOrbit TransferOrbit(CircularOrbit orbit, BodyId toParent, double radiusM, double period, double startS, double endS)
    {
        var toward = GetPositionAt(orbit.Parent, endS) - GetPositionAt(toParent, endS);
        return CircularOrbit.Transfer(orbit, startS, endS, toParent, radiusM, period, Math.Atan2(toward.Y, toward.X));
    }

    /// <summary>Where a body on this orbit is at a time (the transfer's blend included), without changing anything.</summary>
    private Vector2D TransferPosition(CircularOrbit orbit, double timeS)
    {
        var at = GetPositionAt(orbit.Parent, timeS) + orbit.OffsetAt(timeS);
        if (orbit.Move is { IsTransfer: true } m && _byId.ContainsKey(m.FromParent))
            at += (GetPositionAt(m.FromParent, timeS) - GetPositionAt(orbit.Parent, timeS)) * orbit.FromParentWeight(timeS).Weight;
        return at;
    }

    /// <summary>The first thing the path would pass too near, sampled along the way; null when it's clear.</summary>
    private string? PathBlocker(CelestialBodyState body, CircularOrbit orbit, BodyId toParent, double radiusM, double period, double startS, double endS)
    {
        var path = TransferOrbit(orbit, toParent, radiusM, period, startS, endS);
        var others = _bodies.Where(b => !IsWithin(b.Id, body.Id) && b.Id.Value < CometBodyIdBase).ToList();
        var rails = _crafts.Where(c => IsPlayers(c) && c.RailOrbit is { } r && !IsWithin(r.Parent, body.Id)).ToList();
        var points = _points.Where(p => p.Orbit is not null && p.CraftId.IsNone && p.BodyId.IsNone && _byId.ContainsKey(p.Parent)).ToList();
        for (var i = 0; i <= TransferSamples; i++)
        {
            var t = startS + (endS - startS) * i / TransferSamples;
            var at = TransferPosition(path, t);
            foreach (var other in others)
                if (GetPositionAt(other.Id, t).DistanceTo(at) < other.RadiusM + body.RadiusM + MoveClearanceM)
                    return $"It would pass near {other.Name} on the way{(i == 0 || i == TransferSamples ? "" : ": try again later, as everything moves")}.";
            foreach (var craft in rails)
                if (RailPositionAt(craft.RailOrbit!, t).DistanceTo(at) < craft.CollisionRadiusM + body.RadiusM + MoveClearanceM)
                    return $"It would pass near {craft.Name} on the way.";
            foreach (var point in points)
                if (PointPosition(point, t) is { } p && p.DistanceTo(at) < body.RadiusM + MoveClearanceM)
                    return $"It would pass near {point.Name} on the way.";
        }
        return null;
    }

    /// <summary>Starts a move to another world: its orbit becomes the transfer, and rock begins to leave it.</summary>
    private ActionResult StartTransfer(CelestialBodyState body, BodyId toParent, double radiusM)
    {
        var orbit = body.Orbit!;
        var plan = PlanTransfer(body, orbit, toParent, radiusM);
        if (!plan.CanStart) return new(false, plan.Problems[0]);
        var target = GetBody(toParent);
        var start = Tick + 1;
        var end = start + (long)Math.Ceiling(plan.Seconds * FixedStepClock.TicksPerSecond);
        body.Orbit = TransferOrbit(orbit, toParent, radiusM, TransferPeriodS(target, radiusM), start * FixedStepClock.TickSeconds, end * FixedStepClock.TickSeconds);
        ResetMotionCache();
        _moves[body.Id] = new BodyMove(start, end, plan.ReactionKg, 0);
        Object(body, 30);
        AddEvent($"{body.Name} is leaving {GetBody(orbit.Parent).Name} for an orbit {radiusM / 1000:0.#} km from {target.Name}: {plan.Seconds / 3600:0.#} h.", EventKind.Milestone, TargetRef.Of(body));
        return new(true, $"{body.Name} is under way to {target.Name}: {plan.Seconds / 3600:0.#} h, throwing {plan.ReactionKg / 1000.0:N0} t of its rock.");
    }

    /// <summary>A transfer stalled: it stays on a circle round whichever of the two worlds it's nearer, where it is.</summary>
    private CircularOrbit StoppedTransfer(CircularOrbit orbit)
    {
        var m = orbit.Move!;
        var at = TransferPosition(orbit, TimeS);
        var parentId = _byId.ContainsKey(m.FromParent) && GetPosition(m.FromParent).DistanceTo(at) < GetPosition(orbit.Parent).DistanceTo(at) ? m.FromParent : orbit.Parent;
        var offset = at - GetPosition(parentId);
        var radius = Math.Max(offset.Length, 1);
        var period = TransferPeriodS(GetBody(parentId), radius);
        return new CircularOrbit(parentId, radius, period, Math.Atan2(offset.Y, offset.X) - 2 * Math.PI * TimeS / period);
    }
}
