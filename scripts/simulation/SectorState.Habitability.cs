using System;
using System.Linq;

namespace SpaceAutomationSandbox.Simulation;

/// <summary>A world's conditions for people (#190): what its card shows, and what terraforming moves.</summary>
public readonly record struct WorldConditions(double TemperatureK, double AirAtm, double Breathable, double Water, bool Frozen, double Life, double Habitability)
{
    public string AirWords => AirAtm < 0.05 ? "none" : AirAtm < 0.5 ? "thin" : Breathable >= 0.8 ? "breathable" : Breathable >= 0.3 ? "stale" : "toxic";
}

/// <summary>
/// Habitability (#190; the creator's choices: a few factors, temperature, air, water and life, with a habitability from 0 to 100% that sets how
/// many people a world holds, what they need delivered and how fast they grow, and where colonies can go at all; mining scars it). Each world
/// starts from its nature (worked out from what it is: nothing to save until terraforming moves it), and terraforming adds to it.
/// </summary>
public sealed partial class SectorState
{
    /// <summary>Earth's temperature, kelvin (where seeded plants grow best; a race's own ideal is its <see cref="Construction.RaceClimate"/>, #205), and how far from an ideal is still fine, and where it's hopeless.</summary>
    public const double IdealTempK = 288, ComfortK = 15, HopelessK = 60;

    /// <summary>Planets and moons (solid ground, gas giants apart), big enough, that stay: where colonies can go.</summary>
    public static bool CanHostColony(CelestialBodyState body) =>
        body.Kind is BodyKind.Planet or BodyKind.Moon && body.Id.Value < PointBodyIdBase && body.RadiusM >= 400;

    /// <summary>Sunlight a world gets, as a share of Home's: by its star and distance (a moon by its planet's).</summary>
    public double SunlightOf(CelestialBodyState body)
    {
        if (StarOf(body.Id) is not { } star) return 0;
        var distance = Math.Max(1, GetPosition(body.Id).DistanceTo(GetPosition(star.Id)));
        return star.SunlightFactor * SectorGenerator.HomeOrbitRadiusM * SectorGenerator.HomeOrbitRadiusM / (distance * distance);
    }

    /// <summary>Home's air and water: as your race likes them (#205), Earth's where it needs none.</summary>
    private (double Air, double Water) HomeNature => (Race.Habitat.Air > 0 ? Race.Habitat.Air : 1.0, Race.Habitat.Water > 0 ? Race.Habitat.Water : 0.6);

    /// <summary>The world a civilization's race thrives on (#205); Earth's for one without a race.</summary>
    public static Construction.RaceClimate ClimateOf(Faction? faction) => faction?.Race?.Habitat ?? Construction.RaceClimate.Usual;

    /// <summary>A world's air and water by nature: from what it is (Home: breathable seas, as your race likes them; living worlds: thick enough; icy: frozen water).</summary>
    private (double Air, double Breathable, double Water) NatureOf(CelestialBodyState body)
    {
        if (!CanHostColony(body)) return (0, 0, 0);
        if (body == SectorGenerator.HomePlanet(this)) return (HomeNature.Air, 1.0, HomeNature.Water);
        var rng = new DeterministicRandom(Seed ^ ((ulong)body.Id.Value * 0x48414249UL));
        var icy = body.BulkMaterialId == CelestialBodyState.IceMaterial;
        if (body.HasLife && !body.SeededLife) return (rng.Range(0.6, 1.3), rng.Range(0.5, 0.9), rng.Range(0.3, 0.6));
        if (body.Kind == BodyKind.Moon) return (rng.Range(0, 0.05), 0, icy ? rng.Range(0.3, 0.6) : rng.Range(0, 0.1));
        return (rng.Range(0, 1.4), rng.Range(0, 0.15), icy ? rng.Range(0.4, 0.8) : rng.Range(0, 0.3));
    }

    /// <summary>How a world is now, for your race.</summary>
    public WorldConditions ConditionsOf(CelestialBodyState body) => ConditionsOf(body, Race.Habitat);

    /// <summary>How a world is now, for a race that thrives in the given climate (#205): its habitability measures the world against it.</summary>
    public WorldConditions ConditionsOf(CelestialBodyState body, Construction.RaceClimate climate)
    {
        var (air, breathable, water) = NatureOf(body);
        air = Math.Max(0, body.AirAtm ?? air);
        breathable = Math.Clamp(body.Breathable ?? breathable, 0, 1);
        water = Math.Clamp(body.Water ?? water, 0, 1);
        var sunlight = SunlightOf(body);
        var temperature = Math.Max(30, IdealTempK * Math.Pow(Math.Max(sunlight, 1e-6), 0.25) - (body == SectorGenerator.HomePlanet(this) ? 0 : 15)) + 15 * Math.Min(air, 2) + body.TempOffsetK;
        if (body == SectorGenerator.HomePlanet(this)) temperature = Race.Habitat.TempK + body.TempOffsetK + 15 * (Math.Min(air, 2) - Math.Min(HomeNature.Air, 2)); // Home is as your race likes it
        var life = body == SectorGenerator.HomePlanet(this) ? 1 : body.HasLife && body.Sites.Count > 0 ? body.Sites.Average(s => s.Flora) : 0; // Home is green
        var frozen = temperature < 273;
        var tempScore = Math.Clamp(1 - (Math.Abs(temperature - climate.TempK) - ComfortK) / (HopelessK - ComfortK), 0, 1);
        var thick = air / Math.Max(climate.Air, 1e-9); // as a share of what the race likes
        var airScore = climate.Air <= 0 ? 1 : Math.Clamp(thick / 0.6, 0, 1) * (thick > 2.5 ? 2.5 / thick : 1) * (0.3 + 0.7 * breathable);
        var (dry, wet) = (climate.Water / 3, Math.Min(1, climate.Water + 0.25)); // Earth's: 20% to 85% is fine
        var waterScore = climate.Water <= 0 ? 1 : frozen ? water * 0.3 : water < dry ? water / dry : water > wet ? 1 - (water - wet) * 2 : 1;
        var scarred = body.OriginalMassKg > 0 ? Math.Clamp((body.OriginalMassKg - body.MassKg) / body.OriginalMassKg * 2, 0, 0.5) : 0; // mining scars it
        var habitability = CanHostColony(body) ? 100 * (0.35 * tempScore + 0.3 * airScore + 0.2 * waterScore + 0.15 * life) * (1 - scarred) : 0;
        return new WorldConditions(temperature, air, breathable, water, frozen, life, habitability);
    }

    public double HabitabilityOf(CelestialBodyState body) => ConditionsOf(body).Habitability;

    public double HabitabilityOf(CelestialBodyState body, Construction.RaceClimate climate) => ConditionsOf(body, climate).Habitability;

    /// <summary>A world you founded a colony on, 80% habitable or more (a milestone and a card).</summary>
    public bool GardenWorld() => _colonies.Any(c => c.FactionId == 0 && !c.SelfSustaining && c.MegaId == 0 && _byId.TryGetValue(c.BodyId, out var b) && HabitabilityOf(b) >= 80);

    /// <summary>A body by id, or null if it's gone.</summary>
    public CelestialBodyState? BodyOrNull(BodyId id) => _byId.TryGetValue(id, out var body) ? body : null;

    /// <summary>Sets a world's conditions, starting from its nature the first time terraforming touches them.</summary>
    private void Terraform(CelestialBodyState body, double airAtm = 0, double breathable = 0, double water = 0, double tempK = 0)
    {
        var (natureAir, natureBreathable, natureWater) = NatureOf(body);
        if (airAtm != 0) body.AirAtm = Math.Clamp((body.AirAtm ?? natureAir) + airAtm, 0, 3);
        if (breathable != 0) body.Breathable = Math.Clamp((body.Breathable ?? natureBreathable) + breathable, 0, 1);
        if (water != 0) body.Water = Math.Clamp((body.Water ?? natureWater) + water, 0, 1);
        if (tempK != 0) body.TempOffsetK = Math.Clamp(body.TempOffsetK + tempK, -200, 200);
    }
}
