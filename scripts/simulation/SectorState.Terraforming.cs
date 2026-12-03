using System;
using System.Collections.Generic;
using System.Linq;

namespace SpaceAutomationSandbox.Simulation;

/// <summary>
/// Terraforming (#190; the creator's choices: megastructures, orbital mirrors, a sunshade, an atmosphere processor and a magnetic shield;
/// ice crashed into a world, thrown by mass drivers, by steering a comet into it, or dropped from orbit; life seeded by a seeder part, faster
/// with biomass from a living world; slow surface parts, heaters and gas plants; tens of hours to turn a dead world green; native life helped
/// or harmed, and the Protect native life law keeps hands off its world). Applied once a second, as an hour's change over 3,600 seconds.
/// </summary>
public sealed partial class SectorState
{
    /// <summary>Kg of ice a gas plant turns into each atm of air.</summary>
    public const double IcePerAtm = 5_000_000;

    /// <summary>Kg of water a world takes per square metre for all its water: ice crashed into it raises its water by that share.</summary>
    public const double WaterKgPerM2 = 0.2;

    /// <summary>Kg of water and biomass a seeder uses an hour per site it greens (biomass makes it three times as fast).</summary>
    public const double SeedWaterKgPerHour = 20, SeedBiomassKgPerHour = 10;

    /// <summary>Air a world beyond its nature loses an hour without a magnetic shield, as a share of the extra.</summary>
    public const double AirLossPerHour = 0.005;

    private static double Hours(double perHour) => perHour / 3600;

    /// <summary>The water one kg of ice gives a world, as a share.</summary>
    private static double WaterShareOf(CelestialBodyState body, double kg) => kg / (4 * Math.PI * body.RadiusM * body.RadiusM * WaterKgPerM2);

    /// <summary>Native life, protected by law, keeps hands off its world (but for seeding more of it).</summary>
    private bool Protected(CelestialBodyState body) => LawActive(Laws.ProtectLife) && body.HasLife && !body.SeededLife;

    private void StepTerraforming()
    {
        if (Tick % FixedStepClock.TicksPerSecond != 4 || Parts is null) return;
        // Surface parts: heaters, gas plants and seeders, landed and powered.
        foreach (var craft in _crafts)
        {
            var s = craft.Stats;
            if (s.HeatKPerHour + s.AirAtmPerHour + s.SeedPerHour <= 0 || !IsPlayers(craft) || craft.IsWreck || !craft.IsLanded || !_byId.TryGetValue(craft.LandedOnBodyId, out var body) || !CanHostColony(body)) continue;
            if (!craft.LegacyFreePower && !TryUsePower(craft, s.TerraformPowerKW)) continue;
            if (!Protected(body))
            {
                if (s.HeatKPerHour > 0) Terraform(body, tempK: Hours(s.HeatKPerHour));
                if (s.AirAtmPerHour > 0 && Burn(craft, CelestialBodyState.IceMaterial, Hours(s.AirAtmPerHour) * IcePerAtm))
                    Terraform(body, airAtm: Hours(s.AirAtmPerHour), breathable: Hours(s.AirAtmPerHour) * (ConditionsOf(body).Water > 0.1 ? 0.5 : 0.1));
            }
            if (s.SeedPerHour > 0) SeedLife(craft, body, s.SeedPerHour);
        }
        // Megastructures: mirrors, sunshades, air processors; what's shielded keeps its air.
        var shielded = new HashSet<BodyId>();
        foreach (var project in _megas)
        {
            if (KindOf(project) is not { } kind || !_byId.TryGetValue(project.BodyId, out var world)) continue;
            var share = Share(project);
            if (share <= 0) continue;
            var effect = kind.Effect;
            if (effect.MagneticShield && share >= 1) shielded.Add(world.Id);
            if (Protected(world)) continue;
            if (effect.TerraformKPerHour != 0) Terraform(world, tempK: Hours(effect.TerraformKPerHour * share));
            if (effect.TerraformAirPerHour > 0)
            {
                var c = ConditionsOf(world);
                if (c.AirAtm < 1) Terraform(world, airAtm: Hours(effect.TerraformAirPerHour * share));
                if (c.Breathable < 1) Terraform(world, breathable: Hours(effect.TerraformAirPerHour * share));
            }
        }
        foreach (var body in _bodies)
        {
            if (!CanHostColony(body)) continue;
            if (body.AirAtm is { } air && !shielded.Contains(body.Id)) // terraformed air thins away without a shield
            {
                var nature = NatureOf(body).Air;
                if (air > nature) body.AirAtm = air - (air - nature) * Hours(AirLossPerHour);
            }
            if (body.HasLife) Breathe(body);
            if (!body.IceTarget.IsNone) ThrowIce(body);
        }
    }

    /// <summary>Plants make air breathable; native life suffers when its world is pushed too far from what it was.</summary>
    private void Breathe(CelestialBodyState body)
    {
        var c = ConditionsOf(body);
        if (c.AirAtm > 0.2 && c.Breathable < 1) Terraform(body, breathable: Hours(0.002 * c.Life));
        if (body.SeededLife || body.TempOffsetK == 0 && body.AirAtm is null) return; // as it always was: its life is at home
        var natureAir = NatureOf(body).Air;
        var natureTemp = c.TemperatureK - body.TempOffsetK - 15 * (Math.Min(c.AirAtm, 2) - Math.Min(natureAir, 2));
        if (Math.Abs(c.TemperatureK - natureTemp) > 20 || c.AirAtm < Math.Min(0.3, natureAir * 0.5))
            foreach (var site in body.SiteList) if (site.Flora > 0) site.Flora = Math.Max(0, site.Flora - Hours(0.02));
    }

    /// <summary>Takes a second's worth of a material from the craft's hold (into the world, so into the ledger's spent mass). False if it hasn't it.</summary>
    private bool Burn(CraftState craft, string material, double kg)
    {
        var whole = (long)Math.Ceiling(kg);
        if (craft.Inventory[material] < whole) return false;
        craft.Inventory.TryRemove(new Dictionary<string, long> { [material] = whole });
        _ejectedKg[material] = _ejectedKg.GetValueOrDefault(material) + whole;
        return true;
    }

    /// <summary>A seeder greens its world's sites, with water, faster with biomass; a world too cold, hot or dry won't take it.</summary>
    private void SeedLife(CraftState craft, CelestialBodyState body, double perHour)
    {
        var c = ConditionsOf(body);
        if (Math.Abs(c.TemperatureK - IdealTempK) > HopelessK - 10 || c.Water < 0.05 || c.Frozen || body.Sites.Count == 0) return;
        if (!Burn(craft, WaterMaterial, Hours(SeedWaterKgPerHour * perHour))) return;
        var pace = Burn(craft, BiomassMaterial, Hours(SeedBiomassKgPerHour * perHour)) ? 3 : 1;
        foreach (var site in body.SiteList) site.Flora = Math.Min(1, site.Flora + Hours(perHour * pace) / body.Sites.Count * 4);
        if (body.HasLife) return;
        body.HasLife = body.LifeFound = body.LifeSampled = true;
        body.SeededLife = true;
        body.FloraHazard = FloraHazard.None;
        AddEvent($"Life takes hold on {body.Name}: the first seeded plants are growing.", EventKind.Life, TargetRef.Of(body));
    }

    // --- Ice crashed in ---

    /// <summary>Mass drivers anchored on an icy world throw its ice at another world in its system (needs Planetary engineering and drivers).</summary>
    public ActionResult SetIceTarget(BodyId sourceId, BodyId targetId)
    {
        var source = GetBody(sourceId);
        if (targetId.IsNone) { source.IceTarget = BodyId.None; return new(true, $"{source.Name}'s drivers stop throwing ice."); }
        var target = GetBody(targetId);
        if (!IsTechUnlocked("planetary_terraforming")) return new(false, "Research Planetary terraforming first.");
        if (source.BulkMaterialId != CelestialBodyState.IceMaterial || !source.IsDismantlable) return new(false, $"{source.Name} isn't an icy world to throw.");
        if (DriversOn(source).Count == 0) return new(false, $"Anchor mass drivers on {source.Name}.");
        if (!CanHostColony(target) || target == source) return new(false, $"{target.Name} can't take it.");
        if (StarOf(source.Id) != StarOf(target.Id)) return new(false, "Only within one star system.");
        if (_moves.ContainsKey(source.Id)) return new(false, $"{source.Name}'s drivers are moving it.");
        if (Protected(target)) return new(false, $"{target.Name}'s native life is protected by law.");
        source.IceTarget = target.Id;
        return new(true, $"{source.Name}'s mass drivers throw its ice at {target.Name}.");
    }

    private void ThrowIce(CelestialBodyState source)
    {
        if (!_byId.TryGetValue(source.IceTarget, out var target) || source.BulkKg <= 0) { source.IceTarget = BodyId.None; return; }
        if (_moves.ContainsKey(source.Id)) return; // its drivers are busy moving it
        var (count, rate, kw, drivers) = DriversOn(source);
        if (count == 0) return;
        foreach (var craft in drivers) if (!UseMachinePower(craft, kw / drivers.Count)) return;
        var kg = (long)Math.Min(rate, source.BulkKg - source.RemnantKg);
        if (kg <= 0) return;
        source.TakeBulk(kg);
        _ejectedKg[CelestialBodyState.IceMaterial] = _ejectedKg.GetValueOrDefault(CelestialBodyState.IceMaterial) + kg; // it becomes the other world's seas and air
        Terraform(target, water: WaterShareOf(target, kg), airAtm: WaterShareOf(target, kg) * 0.2);
    }

    /// <summary>Steers a comet into a world: mass drivers anchored on it, it strikes in 20 minutes, its ices becoming the world's water and air.</summary>
    public ActionResult CrashComet(BodyId cometId, BodyId targetId)
    {
        var comet = GetBody(cometId);
        var target = GetBody(targetId);
        if (!IsComet(comet) || comet.Kind == BodyKind.Planet) return new(false, $"{comet.Name} isn't a comet.");
        if (!IsTechUnlocked("planetary_terraforming")) return new(false, "Research Planetary terraforming first.");
        if (DriversOn(comet).Count == 0) return new(false, $"Anchor mass drivers on {comet.Name} to steer it.");
        if (!CanHostColony(target) || StarOf(comet.Id) != StarOf(target.Id)) return new(false, $"{comet.Name} can't reach {target.Name}.");
        if (Protected(target)) return new(false, $"{target.Name}'s native life is protected by law.");
        if (_hazards.FirstOrDefault(h => h.Body == comet.Id) is not { } visit) return new(false, $"{comet.Name} is leaving.");
        visit.CrashTarget = target.Id;
        visit.CrashTick = Tick + 20 * 60 * FixedStepClock.TicksPerSecond;
        AddEvent($"{comet.Name} is steered towards {target.Name}: it strikes in 20 minutes.", EventKind.Milestone, TargetRef.Of(comet));
        return new(true, $"{comet.Name} will strike {target.Name}.");
    }

    /// <summary>The comet strikes: its ices become the world's water and air; it's gone.</summary>
    private void CometStrikes(CelestialBodyState comet, CelestialBodyState target)
    {
        var ice = comet.DepositsKg.GetValueOrDefault(CelestialBodyState.IceMaterial) + comet.DepositsKg.GetValueOrDefault("methane_ice") + (comet.BulkMaterialId == CelestialBodyState.IceMaterial ? comet.BulkKg : 0);
        foreach (var craft in _crafts.Where(c => c.LandedOnBodyId == comet.Id).ToList()) craft.LandedOnBodyId = BodyId.None; // whatever was on it is thrown clear
        var before = ComputeMassLedger().TotalKg;
        DetachFrom(comet);
        _ejectedKg[CelestialBodyState.IceMaterial] = _ejectedKg.GetValueOrDefault(CelestialBodyState.IceMaterial) + (before - ComputeMassLedger().TotalKg);
        Terraform(target, water: WaterShareOf(target, ice) * 50, airAtm: WaterShareOf(target, ice) * 20); // a comet's speed melts and spreads it all at once
        Make("explosion", GetPosition(target.Id));
        AddEvent($"{comet.Name} struck {target.Name}: its ices are the world's seas and air now.", EventKind.Milestone, TargetRef.Of(target));
    }

    /// <summary>An Impact step: the ship drops its ice and water on the world below it.</summary>
    private StepResult DoImpact(CraftState craft, ProgramStep step, out string words)
    {
        words = "";
        if (!_byId.TryGetValue(new BodyId(step.BodyId), out var target)) { words = "the world chosen is gone"; return Hold(craft); }
        if (!IsTechUnlocked("surface_terraforming")) { words = "research Surface terraforming first"; return Hold(craft); }
        if (Protected(target)) { words = $"{target.Name}'s native life is protected by law"; return Hold(craft); }
        if (FlyNear(craft, step, out words) is var flying and not StepResult.Done) return flying;
        words = "";
        long kg = 0;
        foreach (var material in new[] { CelestialBodyState.IceMaterial, WaterMaterial })
        {
            var have = craft.Inventory[material];
            if (have <= 0) continue;
            craft.Inventory.TryRemove(new Dictionary<string, long> { [material] = have });
            _ejectedKg[material] = _ejectedKg.GetValueOrDefault(material) + have;
            kg += have;
        }
        if (kg > 0) Terraform(target, water: WaterShareOf(target, kg), airAtm: WaterShareOf(target, kg) * 0.2);
        return StepResult.Done;
    }
}
