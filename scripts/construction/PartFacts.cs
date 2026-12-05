using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace SpaceAutomationSandbox.Construction;

/// <summary>One thing a part does, for its tooltip: an interface icon and a line of text.</summary>
public readonly record struct PartFact(string Icon, string Text);

/// <summary>What a part does, in words, from its data. Every part has at least one line.</summary>
public static class PartFacts
{
    public static IReadOnlyList<PartFact> Of(PartDefinition p, MaterialCatalog materials)
    {
        var facts = new List<PartFact>();
        void Add(bool when, string icon, string text) { if (when) facts.Add(new(icon, text)); }
        string Name(string id) => materials.Contains(id) ? materials.Get(id).Name.ToLowerInvariant() : id;
        string Mix(IEnumerable<KeyValuePair<string, double>> amounts, string unit) => string.Join(" + ", amounts.Select(a => $"{N(a.Value)} {unit} {Name(a.Key)}"));

        if (NanoBlocks.TryParse(p.Id, out var tier, out var inside)) // #161
            Add(true, "swarm", $"Nano block Mk{tier}: {inside.Length} parts in one cell, each at {N(NanoBlocks.Share(tier) * 100)}% of its size, power and cost.");
        Add(p.IsControlSource, "crew", "Control: a ship needs one to be flown or automated.");
        Add(p.ThrustN > 0, "speed", $"Thrust {N(p.ThrustN / 1000)} kN, the way its arrow points.");
        if (p.PropellantKgPerS is { Count: > 0 } burns) Add(true, "mat_" + burns.Keys.First(), $"Burns {Mix(burns, "kg/s")} at full thrust.");
        Add(p.CargoCapacityKg > 0, "cargo", $"Holds {N(p.CargoCapacityKg / 1000)} t.");
        Add(p.EnergyCapacityKJ > 0, "battery", $"Stores {N(p.EnergyCapacityKJ / 1000)} MJ.");
        Add(p.PowerGenerationKW > 0, "power", $"Solar power: {N(p.PowerGenerationKW)} kW at Home's sunlight.");
        if (p.GeneratorKW > 0)
        {
            Add(true, "power", $"Makes up to {N(p.GeneratorKW)} kW, only what solar and batteries can't cover.");
            Add(p.GeneratorBurnsKg is { Count: > 0 }, "mat_" + (p.GeneratorBurnsKg?.Keys.FirstOrDefault() ?? ""), $"Burns {Mix(p.GeneratorBurnsKg ?? new(), "kg")} for {N(p.GeneratorKJPerBatch / 1000)} MJ.");
            Add(p.GeneratorMakesKg is { Count: > 0 }, "mat_" + (p.GeneratorMakesKg?.Keys.FirstOrDefault() ?? ""), $"Leaves {Mix(p.GeneratorMakesKg ?? new(), "kg")}.");
        }
        Add(p.MassDriverKgPerS > 0, "planet", $"Anchored on a rocky or icy body, throws {N(p.MassDriverKgPerS)} kg/s of its rock to move it to a new orbit (Moving worlds).");
        Add(p.GeothermalKW > 0, "power", $"Makes {N(p.GeothermalKW)} kW anchored on a hot spot, or on a body near its star.");
        Add(p.StellarHeatKW > 0, "star", $"Makes up to {N(p.StellarHeatKW)} kW close to a star: none below twice Home's sunlight, full at four times.");
        if (p.ConverterKW > 0)
        {
            Add(true, "work", $"Turns {Mix(p.ConverterInputsKg ?? new(), "kg")} into {Mix(p.ConverterOutputsKg ?? new(), "kg")}, for {N(p.ConverterKJPerBatch / 1000)} MJ.");
            Add(true, "power", $"Uses up to {N(p.ConverterKW)} kW, only spare power.");
        }
        Add(p.MiningRateKgPerS > 0, "mining", $"Mines {N(p.MiningRateKgPerS)} kg/s while landed.");
        Add(p.RefiningRateKgPerS > 0, "work", $"Refines {N(p.RefiningRateKgPerS)} kg/s of ore into materials.");
        Add(p.Id == "paint_bay", "shipyard", "On a shipyard: builds ships with their hull paint, and repaints ships docked there, for 1 kg of metal per cell that changes.");
        Add(p.FabricationRateKgPerS > 0, "shipyard", $"Builds ships at {N(p.FabricationRateKgPerS)} kg/s: makes a station a shipyard.");
        Add(p.EjectionRateKgPerS > 0, "mat_slag", $"Throws out waste at {N(p.EjectionRateKgPerS)} kg/s.");
        Add(p.CrewCapacity > 0, "crew", $"Houses {p.CrewCapacity} crew, who need food and water.");
        Add(p.RobotCount > 0, "crew", $"{p.RobotCount} robots: work like crew, need only power.");
        Add(p.FoodRateKgPerS > 0, "mat_food", $"Grows {N(p.FoodRateKgPerS * 3600)} kg of food an hour, from the same weight of water.");
        Add(p.ResearchRatePerS > 0, "research", $"Makes {N(p.ResearchRatePerS * 60)} research points a minute, from power and electronics.");
        Add(p.IsDockingPort, "docked", "One berth: a ship docks where its arrow points.");
        Add(p.IsAnchorClamp, "landed", "Holds a landed craft to the ground, and lets go again.");
        Add(p.IsFoundation, "landed", "Anchors for good where it lands: stations only.");
        Add(p.IsWarpGate, "gate", "Jumps ships to another star system. The station needs a docking port.");
        Add(p.IsGateLock, "gate", "Lets you close the warp gate it's on (Fleet panel).");
        Add(p.IsGateDefense, "weapon", "Defends a warp gate.");
        if (p.Weapon is { } w)
        {
            Add(true, "weapon", $"{(w.PointDefense ? "Point defense: shoots missiles first" : w.Kind.ToString())}, range {(w.RangeM >= 1000 ? $"{N(w.RangeM / 1000)} km" : $"{N(w.RangeM)} m")}, {(w.ArcDeg >= 360 ? "all round" : $"{N(w.ArcDeg)}° arc")}.");
            Add(true, "danger", $"Damage {N(w.DamagePerShot)} every {N(w.IntervalS)} s ({N(w.DamagePerShot / w.IntervalS)} a second; an ordinary part takes 1).");
            Add(w.EnergyKJPerShot > 0, "battery", $"{N(w.EnergyKJPerShot)} kJ a shot.");
            if (w.AmmoMaterial is { } ammo) Add(true, "mat_" + ammo, $"{w.AmmoKgPerShot} kg of {Name(ammo)} a shot.");
            Add(w.NeedsArmedGates, "laws", "Fires only with the Armed gates law.");
        }
        Add(p.IsArmour, "hull", "Armour: far-off hits land on it first.");
        Add(p.Toughness > 1, "hull", $"Takes {N(p.Toughness)} ordinary parts' worth of damage.");
        Add(p.ShieldCapacity > 0, "shield", $"Shield: takes {N(p.ShieldCapacity)} parts' worth of damage, full again in {N(p.ShieldCapacity / Math.Max(p.ShieldRechargePerS, 1e-9))} s.");
        Add(p.SalvageRateKgPerS > 0, "salvage", $"Cuts up wrecks within reach at {N(p.SalvageRateKgPerS)} kg/s.");
        Add(p.RepairRateKgPerS > 0, "hull", $"Repairs this craft and craft docked to it at {N(p.RepairRateKgPerS)} kg/s.");
        Add(p.IsSailLaser, "speed", "Pushes craft with a light sail from this station to another sail laser's: across the system in minutes, to another system in hours, with no gate. Each push takes stored energy by mass.");
        Add(p.IsGenerationDrive, "speed", "Carries this craft to a new star system in 2 hours, one way, and leaves it in orbit there (right-click the craft). Each drive carries 400 t.");
        Add(p.IsLightSail, "speed", "Lets sail lasers push this craft between their stations, here or in other systems.");
        Add(p.TractorRangeM > 0, "salvage", $"Holds a craft within {N(p.TractorRangeM)} m, up to {N(p.TractorMaxKg / 1000)} t, and tows it without docking, using {N(p.PowerUseKW)} kW while it holds.");
        Add(p.CloakRevealM > 0, "shield", $"Cloaks the craft: unseen and untargetable beyond {N(p.CloakRevealM)} m, using {N(p.PowerUseKW)} kW, until it fires or docks.");
        Add(p.ScoopKgPerS > 0, "mat_fuel", $"Gathers {N(p.ScoopKgPerS)} kg of gas a second while flying in a nebula: fuel, and a little deuterium.");
        Add(p.SurveyRangeM > 0, "survey", $"Surveys bodies within {N(p.SurveyRangeM / 1000)} km of their surface (2 km without a sensor). Only the best sensor aboard counts.");
        Add(p.TeleportRangeM > 0, "freight", $"Teleports cargo, crew and kits to and from your craft within {N(p.TeleportRangeM / 1000)} km, from the cargo panel, without docking.");
        Add(p.TeleportRangeM > 0, "battery", $"Each move takes {N(p.TeleportKJPerTonneKm)} kJ a tonne for every km, plus half that, from stored energy.");
        Add(p.ReplicateKgPerS > 0, "swarm", $"In a swarm, each ship builds copies of itself at {N(p.ReplicateKgPerS)} kg/s, from twice that weight of what it mines, up to the number you set (Swarms panel).");
        Add(p.NanoRepairKgPerS > 0, "hull", $"Nanites repair this craft at {N(p.NanoRepairKgPerS)} kg/s and rebuild lost parts.");
        Add(p.HarvestRateKgPerS > 0, "life", $"Harvests native plants at {N(p.HarvestRateKgPerS)} kg/s.");
        Add(p.IsRepeller, "life", "Keeps native animals off the site it's anchored on.");
        Add(p.RanchRateKgPerS > 0, "mat_food", $"Takes native animals as food at {N(p.RanchRateKgPerS)} kg/s.");
        Add(p.PenCapacityKg > 0, "life", $"Carries up to {N(p.PenCapacityKg / 1000)} t of live animals to another world.");
        Add(p.AntimatterCapacityKg > 0, "mat_antimatter", $"Contains {N(p.AntimatterCapacityKg)} kg of antimatter. It explodes if the power fails for long.");
        Add(p.IsColonyHub, "crew", "Landed on a planet or moon with 20 crew aboard, founds a colony there. The colony's needs and gifts come through it."); // #190
        Add(p.HeatKPerHour > 0, "star", $"Landed and powered, warms its world {N(p.HeatKPerHour)} K an hour.");
        Add(p.AirAtmPerHour > 0, "mat_ice", $"Landed and powered, turns ice in the hold into {N(p.AirAtmPerHour)} atm of air an hour for its world.");
        Add(p.SeedPerHour > 0, "life", "Landed and powered, plants life on a world with water from the hold: three times as fast with biomass. Not on a frozen, dry or scorched world.");
        Add(p.IsQuantumDrive, "speed", "Charges, then jumps to its target within the star system.");
        if (facts.Count == 0) facts.Add(new("hull", "Joins parts together."));
        Add(p.PowerUseKW > 0, "power", $"Uses {N(p.PowerUseKW)} kW while working.");
        return facts;
    }

    /// <summary>The editor palette's groups, in order, with their icons (#102).</summary>
    public static readonly (string Name, string Icon)[] Categories =
    {
        ("Structure", "hull"), ("Propulsion", "speed"), ("Power", "power"), ("Storage", "cargo"), ("Industry", "work"),
        ("Crew and life", "crew"), ("Weapons and defense", "weapon"), ("Stations and gates", "gate"),
        ("Nano blocks", "swarm"),
    };

    public static string Category(PartDefinition p) =>
        NanoBlocks.IsNano(p.Id) ? "Nano blocks"
        : p.Weapon is not null || p.IsArmour || p.ShieldCapacity > 0 ? "Weapons and defense"
        : p.IsDockingPort || p.IsWarpGate || p.IsGateLock ? "Stations and gates"
        : p.ThrustN > 0 || p.IsQuantumDrive ? "Propulsion"
        : p.EnergyCapacityKJ > 0 || p.PowerGenerationKW > 0 || p.GeneratorKW > 0 || p.GeothermalKW > 0 || p.StellarHeatKW > 0 ? "Power"
        : p.CrewCapacity > 0 || p.RobotCount > 0 || p.FoodRateKgPerS > 0 || p.IsRepeller || p.RanchRateKgPerS > 0 || p.PenCapacityKg > 0 || p.HarvestRateKgPerS > 0 ? "Crew and life"
        : p.CargoCapacityKg > 0 || p.AntimatterCapacityKg > 0 || p.TeleportRangeM > 0 ? "Storage"
        : p.IsControlSource || p.IsAnchorClamp || p.IsFoundation ? "Structure"
        : p.Id == "paint_bay" || p.MiningRateKgPerS > 0 || p.RefiningRateKgPerS > 0 || p.FabricationRateKgPerS > 0 || p.ConverterKW > 0 || p.EjectionRateKgPerS > 0
          || p.ResearchRatePerS > 0 || p.SalvageRateKgPerS > 0 || p.RepairRateKgPerS > 0 || p.NanoRepairKgPerS > 0 || p.ReplicateKgPerS > 0 || p.SurveyRangeM > 0 || p.ScoopKgPerS > 0 || p.TractorRangeM > 0 || p.CloakRevealM > 0 || p.IsSailLaser || p.IsLightSail || p.IsGenerationDrive || p.HeatKPerHour > 0 || p.AirAtmPerHour > 0 || p.SeedPerHour > 0 ? "Industry"
        : "Structure";

    private static string N(double value) => value.ToString("#,0.####", CultureInfo.InvariantCulture);
}
