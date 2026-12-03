using System;
using System.Collections.Generic;
using System.Linq;

namespace SpaceAutomationSandbox.Simulation;

/// <summary>
/// Black holes, pulsars, nebulae and rogue planets (#191; the creator's choices: in systems opened from now on, by chance; a black hole is a
/// dark system with a deadly pull, the accretion tap megastructure and faster research; a pulsar sweeps a beam that wears parts, gives a
/// quarter of the light, has more exotic ore and speeds research; a nebula has gas to scoop and hides things; rogue planets drift through
/// like comets). Their chances come from streams of their own, so the rest of every system is as it was.
/// </summary>
public sealed partial class SectorState
{
    /// <summary>A black hole's pull reaches this many of its radii, at this strength at its edge (m/s²): a starter ship can still climb away from most of it.</summary>
    public const double BlackHoleReachRadii = 12, BlackHoleGravityMps2 = 12;

    /// <summary>Craft closer than this many of its radii are lost; warned at <see cref="BlackHoleWarnRadii"/>.</summary>
    public const double BlackHoleHorizonRadii = 1.3, BlackHoleWarnRadii = 4;

    /// <summary>A pulsar's beam sweeps for this long every period (4 to 6 minutes, by the star).</summary>
    public const double PulsarSweepS = 15;
    private const int PulsarWearTicks = 5 * FixedStepClock.TicksPerSecond;
    private const double PulsarWear = 0.06;

    /// <summary>Research labs work this much faster in such a system.</summary>
    public static double ResearchFactorOf(StarClass star) => star switch { StarClass.BlackHole => 1.5, StarClass.Pulsar => 1.25, _ => 1 };

    public static bool IsBlackHole(CelestialBodyState body) => body.Kind == BodyKind.Star && body.StarClass == StarClass.BlackHole;

    /// <summary>A pulsar's period, seconds: 4 to 6 minutes, by the star.</summary>
    public static double PulsarPeriodS(CelestialBodyState star) => 240 + star.Id.Value * 37 % 120;

    /// <summary>Seconds until a pulsar's next sweep, or 0 while one is on.</summary>
    public double PulsarSweepIn(CelestialBodyState star)
    {
        var into = TimeS % PulsarPeriodS(star);
        return into < PulsarSweepS ? 0 : PulsarPeriodS(star) - into;
    }

    /// <summary>The beam's direction now (radians), for drawing: round once a period.</summary>
    public double PulsarBeamRad(CelestialBodyState star, double timeS) => 2 * Math.PI * (timeS / PulsarPeriodS(star) % 1);

    private void StepStrangeStars()
    {
        foreach (var star in _stars)
        {
            if (star.StarClass == StarClass.BlackHole) StepBlackHole(star);
            else if (star.StarClass == StarClass.Pulsar && PulsarSweepIn(star) == 0) StepPulsar(star);
        }
        if (Tick % FixedStepClock.TicksPerSecond == 0) StepScoops();
    }

    private void StepBlackHole(CelestialBodyState hole)
    {
        var centre = GetPosition(hole.Id);
        var horizon = hole.RadiusM * BlackHoleHorizonRadii;
        var warn = hole.RadiusM * BlackHoleWarnRadii;
        for (var i = _crafts.Count - 1; i >= 0; i--)
        {
            var craft = _crafts[i];
            if (craft.Transit is not null || craft.IsDocked) continue; // docked craft go with their station
            var distance = craft.Position.DistanceTo(centre);
            if (distance > warn) continue;
            if (IsPlayers(craft) && !craft.IsWreck && craft.PreviousPosition.DistanceTo(centre) > warn)
                AddEvent($"{craft.Name} is deep in {hole.Name}'s pull: thrust away before it's too late.", EventKind.Danger, TargetRef.Of(craft));
            if (distance <= horizon) Swallow(craft, hole);
        }
    }

    /// <summary>Past the edge: lost, mass and all (into the ledger's lost mass). The ship you fly stays, a wreck held at the edge.</summary>
    private void Swallow(CraftState craft, CelestialBodyState hole)
    {
        var yours = IsPlayers(craft) && !craft.IsWreck;
        if (craft.Id == PilotCraftId)
        {
            if (!craft.IsWreck) MakeWreck(craft, IsGate(craft));
            var radius = hole.RadiusM * (BlackHoleHorizonRadii + 0.2);
            PutOnRails(craft.Id, new CircularOrbit(hole.Id, radius, 600, Math.Atan2(craft.Position.Y - GetPosition(hole.Id).Y, craft.Position.X - GetPosition(hole.Id).X)));
            AddEvent($"{craft.Name} is caught at {hole.Name}'s edge, wrecked. Its crew got away; take another craft.", EventKind.Danger, TargetRef.Of(craft));
            return;
        }
        var before = ComputeMassLedger().TotalKg;
        foreach (var docked in _crafts.Where(c => c.DockedToCraftId == craft.Id).ToList()) TryUndock(docked.Id);
        if (yours) CrewEscape(craft); // #176: the pods get away
        RemoveCraft(craft);
        _ejectedKg[ScrapMaterial] = _ejectedKg.GetValueOrDefault(ScrapMaterial) + (before - ComputeMassLedger().TotalKg); // gone past the edge
        if (yours) AddEvent($"{craft.Name} fell into {hole.Name}.", EventKind.Danger, new TargetRef(CraftId.None, hole.Id));
    }

    private void StepPulsar(CelestialBodyState pulsar)
    {
        if (Parts is null) return;
        foreach (var craft in _crafts)
        {
            if ((Tick + craft.Id.Value * 7) % PulsarWearTicks != 0) continue;
            if (!IsPlayers(craft) || craft.IsWreck || craft.IsDocked || craft.Transit is not null || StarAt(craft.Position)?.Id != pulsar.Id || InShadowAt(craft.Position)) continue;
            var rng = new DeterministicRandom(Seed ^ (craft.Id.Value * 0x9E3779B97F4A7C15UL) ^ (ulong)Tick);
            var cells = craft.Design.CellArray.Length;
            for (var n = Math.Clamp(cells / 8, 1, 8); n > 0; n--) Wear(craft, (int)(rng.NextDouble() * cells), PulsarWear);
        }
    }

    // --- Nebulae ---

    /// <summary>Kg of gas a scoop part gathers a second at full health, and the share of it that's deuterium.</summary>
    public const double DeuteriumShare = 1.0 / 40;

    /// <summary>Whether a point is in a nebula: its star system is draped in one.</summary>
    public bool InNebula(Vector2D point) => StarAt(point) is { Nebula: true };

    /// <summary>How far a craft surveys here: half as far in a nebula.</summary>
    public double SurveyRangeHere(CraftState craft) => SurveyRangeOf(craft) * (InNebula(craft.Position) ? 0.5 : 1);

    /// <summary>Once a second: gas scoops on craft flying in a nebula fill with fuel, and a little deuterium. New mass (a world of gas, discovered).</summary>
    private void StepScoops()
    {
        foreach (var craft in _crafts)
        {
            if (craft.Stats.ScoopKgPerS <= 0 || !IsPlayers(craft) || craft.IsWreck || craft.IsDocked || craft.IsLanded || craft.Transit is not null || !InNebula(craft.Position)) continue;
            var kg = Math.Min((long)Math.Floor(craft.Stats.ScoopKgPerS), (long)craft.FreeCargoKg);
            if (kg <= 0) continue;
            // Whole kg a second, and one of them deuterium every so often: nothing to carry over, so nothing to save.
            var deuterium = Parts?.Materials.Contains("deuterium") == true && (Tick / FixedStepClock.TicksPerSecond + craft.Id.Value) % (long)Math.Max(1, Math.Round(1 / (DeuteriumShare * kg))) == 0 ? 1 : 0;
            craft.Inventory.Add(FuelMaterial, kg - deuterium);
            if (deuterium > 0) craft.Inventory.Add("deuterium", deuterium);
            DiscoveredKg += kg;
        }
    }

    // --- Rogue planets ---

    /// <summary>A rogue planet's visit: a dark world on a long, open path through the system, rich in metals and ice.</summary>
    private void MakeRogue(Hazard hazard, CelestialBodyState star)
    {
        var rng = new DeterministicRandom(hazard.Roll);
        const double perihelion = 700_000, aphelion = 6_000_000, period = 48 * 3600;
        var axis = (perihelion + aphelion) / 2;
        var middle = (hazard.StartTick + hazard.EndTick) / 2 * FixedStepClock.TickSeconds;
        var orbit = new CircularOrbit(star.Id, axis, period, -2 * Math.PI * (middle / period % 1)) { Eccentricity = (aphelion - perihelion) / (aphelion + perihelion), PeriapsisRad = rng.Range(-Math.PI, Math.PI) };
        var deposits = new Dictionary<string, long>
        {
            ["iron_ore"] = (long)rng.Range(2_000_000, 4_000_000), ["copper_ore"] = (long)rng.Range(800_000, 2_000_000), ["ice"] = (long)rng.Range(1_000_000, 3_000_000),
            ["uranium_ore"] = (long)rng.Range(100_000, 400_000), ["exotic_ore"] = (long)rng.Range(20_000, 80_000),
        };
        if (Parts is { } parts) foreach (var id in deposits.Keys.Where(id => !parts.Materials.Contains(id)).ToList()) deposits.Remove(id);
        var body = new CelestialBodyState(new BodyId(CometBodyIdBase + (uint)hazard.Id), $"Rogue world {hazard.Id}", BodyKind.Planet,
            Math.Round(CelestialBodyState.MassFromRadius(rng.Range(1_500, 2_400), SectorGenerator.PlanetDensityKgPerM3)), SectorGenerator.PlanetDensityKgPerM3, true, orbit, deposits) { DepositsOnly = true };
        var before = ComputeMassLedger().TotalKg;
        AddBody(body);
        DiscoveredKg += ComputeMassLedger().TotalKg - before;
        hazard.Body = body.Id;
    }

    /// <summary>A rogue world (a visitor like a comet, but a planet).</summary>
    public bool IsRogue(CelestialBodyState body) => IsComet(body) && body.Kind == BodyKind.Planet;
}
