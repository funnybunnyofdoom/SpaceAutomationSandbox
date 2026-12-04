using System;
using System.Collections.Generic;
using System.Linq;

namespace SpaceAutomationSandbox.Simulation;

/// <summary>
/// Generation ships (#195; the creator's choices: a cheap, early but slow way to new stars, before warp gates take over in the Mk3 era).
/// Any craft with generation drives (no research needed) can set out for a new star: the system is opened when it leaves, and the
/// voyage takes <see cref="VoyageHours"/> hours of game time, one way, and can't be stopped or turned. The craft can be flown (watched)
/// on the way, but not steered. It arrives in orbit round the new system's first planet and stays a station there, with its cargo and
/// crew; a colony hub aboard can found a colony as usual. A warp gate's first jump can later be aimed at a system a generation ship
/// opened (or any other known system with no gate of yours), building the far gate there instead of opening another new system.
/// </summary>
public sealed partial class SectorState
{
    /// <summary>How long a voyage takes.</summary>
    public const double VoyageHours = 2;

    /// <summary>What one generation drive can carry, kg of craft and cargo.</summary>
    public const double GenerationDriveKg = 400_000;

    /// <summary>Why a craft can't set out for a new star now, or null.</summary>
    public string? VoyageBlocker(CraftState craft)
    {
        if (craft.Stats.GenerationDriveCount == 0) return $"{craft.Name} has no generation drive.";
        if (!IsPlayers(craft) || craft.IsWreck) return $"{craft.Name} isn't yours to send.";
        if (craft.Transit is not null) return $"{craft.Name} is under way.";
        if (craft.IsLanded) return "Lift off first.";
        if (craft.IsDocked && _craftsById.TryGetValue(craft.DockedToCraftId, out var host) && host.Transit is not null) return $"{craft.Name} is aboard a craft under way.";
        var drives = (int)Math.Ceiling(craft.MassKg / GenerationDriveKg);
        if (drives > craft.Stats.GenerationDriveCount)
            return $"{craft.Name} weighs {craft.MassKg / 1000:N0} t: it needs {drives} generation drives ({GenerationDriveKg / 1000:N0} t each), it has {craft.Stats.GenerationDriveCount}.";
        if (Parts is null) return "No part catalog.";
        return null;
    }

    /// <summary>Opens a new star system and sends the craft there: one way, arriving in <see cref="VoyageHours"/> hours.</summary>
    public ActionResult StartVoyage(CraftId craftId)
    {
        var craft = GetCraft(craftId);
        if (VoyageBlocker(craft) is { } why) return new(false, why);
        var (star, planet) = OpenStarSystem();
        if (craft.IsDocked) TryUndock(craft.Id);
        craft.RailOrbit = null;
        craft.TowingId = CraftId.None;
        craft.JumpRequestTick = 0;
        craft.FlyToPhase = 0;
        craft.Cruising = false;
        var seconds = VoyageHours * 3600;
        craft.Transit = new TransitLeg(Tick, Tick + (long)Math.Ceiling(seconds * FixedStepClock.TicksPerSecond), craft.Position, planet.Id, CraftId.None,
            0, VoyageOrbitM(planet, craft), Voyage: true);
        craft.Controls = ShipControls.Idle;
        Make("warp", craft.Position);
        AddEvent($"{craft.Name} sets out for a new star, {star.Name}. It arrives in {VoyageHours:0.#} hours; there's no turning back.", EventKind.Fleet, TargetRef.Of(craft));
        return new(true, $"{craft.Name} is on its way to {star.Name}: {VoyageHours:0.#} h, one way.");
    }

    private static double VoyageOrbitM(CelestialBodyState planet, CraftState craft) => planet.RadiusM + craft.CollisionRadiusM + 700;

    /// <summary>A voyage ends: the craft stays in orbit round the new system's planet, a station there.</summary>
    private void EndVoyage(CraftState craft, TransitLeg leg)
    {
        if (!_byId.TryGetValue(leg.TargetBody, out var planet)) return;
        var radius = VoyageOrbitM(planet, craft);
        PutOnRails(craft.Id, new CircularOrbit(planet.Id, radius, CircularOrbitPeriodS(planet, radius, DeployOrbitPeriodS), 0));
        Make("warp", craft.Position);
        var star = StarOf(planet.Id);
        AddEvent($"{craft.Name} reaches {star?.Name ?? planet.Name} after {VoyageHours:0.#} hours and settles in orbit round {planet.Name}.", EventKind.Fleet, TargetRef.Of(craft));
    }

    /// <summary>Generates the next star system (as a gate's first jump does), keeping the mass ledger, its points and its civilization.</summary>
    private (CelestialBodyState Star, CelestialBodyState Planet) OpenStarSystem()
    {
        var index = _stars.Count; // the home star is 0, so the next system is number _stars.Count
        var before = ComputeMassLedger().DepositsKg;
        var (star, planet) = SectorGenerator.GenerateSystem(this, index);
        DiscoveredKg += ComputeMassLedger().DepositsKg - before; // new world: the ledger stays balanced
        PlacePoints(star, index); // #122
        MaybeMeetCivilization(star, index); // a civilization may claim it (#36)
        return (star, planet);
    }

    // --- Aiming a new gate (#195) ---

    /// <summary>Known systems a new gate's first jump can be aimed at: those with no warp gate of yours, other than the gate's own.</summary>
    public IReadOnlyList<CelestialBodyState> GateAimChoices(CraftState gate)
    {
        if (!IsGate(gate) || !gate.GateLinkId.IsNone || !gate.GateLostStarId.IsNone) return Array.Empty<CelestialBodyState>();
        var here = SystemAt(gate.Position)?.Id;
        var gated = _crafts.Where(c => IsGate(c) && IsPlayers(c) && !c.IsWreck).Select(c => SystemAt(c.Position)?.Id).ToHashSet();
        return _stars.Where(s => s.Id != here && !gated.Contains(s.Id)).ToList();
    }

    /// <summary>Aims a gate's first jump at a known system (or, with None, at a new one).</summary>
    public ActionResult SetGateAim(CraftId gateId, BodyId starId)
    {
        var gate = GetCraft(gateId);
        if (!IsGate(gate) || !gate.GateLinkId.IsNone) return new(false, $"{gate.Name} is already linked.");
        if (starId.IsNone) { gate.GateAimStarId = BodyId.None; return new(true, $"{gate.Name}'s first jump opens a new star system."); }
        if (!GateAimChoices(gate).Any(s => s.Id == starId)) return new(false, "That system can't be chosen.");
        gate.GateAimStarId = starId;
        return new(true, $"{gate.Name}'s first jump builds its twin in the {GetBody(starId).Name} system.");
    }

    public void RestoreGateAim(CraftId craftId, BodyId starId) => GetCraft(craftId).GateAimStarId = starId;
}
