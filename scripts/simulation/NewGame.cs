using System;
using System.Collections.Generic;
using System.Linq;
using SpaceAutomationSandbox.Construction;

namespace SpaceAutomationSandbox.Simulation;

/// <summary>What a new game contains, by id.</summary>
public sealed record NewGameResult(SectorState Sector, CraftId PlayerCraftId, CraftId ShipyardId);

/// <summary>
/// Builds the starting state: the seeded sector, the player's ship near the primary, and the
/// starter shipyard on a fixed orbit around the primary with a starting stock of materials.
/// Pure C#, so tests and the game start from exactly the same state. All numbers are placeholders.
/// </summary>
public static class NewGame
{
    public const ulong DefaultSeed = 20261120;

    /// <summary>
    /// The seed for what the player typed (#62): a whole number is used as it is; any other text (a
    /// word or phrase, to share a world easily) becomes a number by a fixed hash (FNV-1a, 64-bit), so
    /// the same text always gives the same world. Leading and trailing spaces are ignored.
    /// </summary>
    public static ulong SeedFromText(string text)
    {
        text = text.Trim();
        if (ulong.TryParse(text, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var number)) return number;
        var hash = 14695981039346656037UL;
        foreach (var b in System.Text.Encoding.UTF8.GetBytes(text))
        {
            hash ^= b;
            hash *= 1099511628211UL;
        }
        return hash;
    }

    /// <summary>Fuel in the player's hold at the start: about 10 minutes of cruise for the starter ship.</summary>
    public const long PlayerStartingFuelKg = 150;

    /// <summary>People at the home shipyard at the start (#11). Its habitat holds a few more, so they can grow.</summary>
    public const int StartingCrew = 4; // Human

    /// <summary>Shipyard orbit height above the home planet's surface. Its period is a real circular orbit there (#32).</summary>
    public const double ShipyardAltitudeM = 600; // 300 m above the player's spawn, so it's in view at the start

    /// <summary>Period used for rails where there is no gravity to set one.</summary>
    public const double ShipyardOrbitPeriodS = 1_800;

    /// <summary>Phase lead over the player's spawn point, so the yard starts in view nearby.</summary>
    public const double ShipyardPhaseLeadRad = 0.04;

    /// <summary>Enough for two starter ships but not three (electronics runs out).</summary>
    public static readonly IReadOnlyDictionary<string, long> StartingStockKg = new SortedDictionary<string, long>(StringComparer.Ordinal)
    {
        ["metal"] = 30_000,
        ["electronics"] = 7_000,
        ["composites"] = 5_000,
        ["slag"] = 5_000, // hull plates contain slag now (#7)
        ["fuel"] = 5_000, // for the cruise drive (#53)
        // Food and water for the yard's crew depend on the starting supplies chosen (see SuppliesKg).
    };

    /// <summary>
    /// The yard's starting food and water (creator request, 2026-11-23): chosen on the new-game screen. Its 4 crew
    /// eat 3 kg and drink 6 kg each an hour, so Lean lasts about 3.5 days, Standard about 17 and Generous about 52.
    /// </summary>
    public static (long FoodKg, long WaterKg) SuppliesKg(StartingSupplies supplies) => supplies switch
    {
        StartingSupplies.Lean => (1_000, 2_000),
        StartingSupplies.Generous => (15_000, 30_000),
        _ => (5_000, 10_000),
    };

    /// <summary>Everything the starting yard holds with these supplies: <see cref="StartingStockKg"/> plus food and water.</summary>
    public static IReadOnlyDictionary<string, long> StartingYardStockKg(StartingSupplies supplies = StartingSupplies.Standard)
    {
        var (food, water) = SuppliesKg(supplies);
        var all = new SortedDictionary<string, long>(StartingStockKg.ToDictionary(kv => kv.Key, kv => kv.Value), StringComparer.Ordinal)
        {
            [SectorState.FoodMaterial] = food,
            [SectorState.WaterMaterial] = water,
        };
        return all;
    }

    /// <summary>The race's own starter ship and shipyard (#116, #97), from the usual ones.</summary>
    public static (ShipDesign Ship, ShipDesign Shipyard) StarterDesigns(RaceDefinition race, ShipDesign starterShip, ShipDesign starterShipyard)
    {
        var ship = race.Ship ?? starterShip; // #116
        var yard = race.Shipyard ?? starterShipyard;
        if (race.ShipyardParts.Count > 0) // #97
            yard = new ShipDesign($"{yard.Id}_{race.Id}", $"{yard.Name} ({race.Name})",
                yard.Cells.Select(c => race.ShipyardParts.TryGetValue(c.PartId, out var instead) ? c with { PartId = instead } : c));
        return (ship, yard);
    }

    public static NewGameResult Create(ulong seed, PartCatalog catalog, ShipDesign starterShip, ShipDesign starterShipyard,
        StartingSupplies supplies = StartingSupplies.Standard, RaceDefinition? race = null, WorldOptions? options = null, Scenario scenario = Scenario.None)
    {
        race ??= catalog.Races.Default;
        if (scenario == Scenario.LoneMachine && race.Crew > 0) race = catalog.Races.Races.FirstOrDefault(r => r.Crew == 0) ?? race; // #188: a robot race's start
        (starterShip, starterShipyard) = StarterDesigns(race, starterShip, starterShipyard);
        Require(starterShip.Validate(catalog, DesignRole.Ship), starterShip);
        Require(starterShipyard.Validate(catalog, DesignRole.Station), starterShipyard);

        // The year (#155): from the seed, in the options' range; without options (tests, the title's world) as in older games.
        // Home's starter ore (#173): from the options; none without (tests, the title's world), as in older games.
        var sector = SectorGenerator.Generate(seed, options is null ? null : SectorGenerator.YearLengthS(seed, options.YearMinHours, options.YearMaxHours),
            options?.HomeResources ?? HomeStock.None);
        sector.Recipes = catalog.Recipes;
        sector.Parts = catalog;
        sector.Race = race;
        sector.RestoreScenario(scenario, ScenarioOutcome.None); // #188
        if (options is not null) sector.Options = options.Copy(); // #119
        sector.PlacePoints(sector.Stars[0], 0);
        var known = race.Tech.ToList();
        if (race.Crew == 0) known.AddRange(Enumerable.Range(1, 5).Select(i => $"ai_engineering_{i}").Where(id => catalog.Research.TryGet(id, out _) && !known.Contains(id))); // robot races know their own minds (#197)
        if (known.Count > 0) sector.RestoreResearch(0, known, allUnlocked: false);
        var primary = SectorGenerator.HomePlanet(sector);

        var homeless = sector.Homeless; // #188: the ship carries the yard as a kit, and its crew (a habitat for them) or a nanite bay
        var shipDesign = !homeless ? starterShip : WithPart(starterShip, race.Crew > 0 ? "habitat" : "nanite_bay", catalog);
        var player = new CraftState(sector.AllocateCraftId(), race.ShipName, shipDesign, shipDesign.ComputeStats(catalog),
            SectorGenerator.PlayerSpawnPoint(sector), headingRad: 0)
        {
            // In a circular orbit around Home (#32): it doesn't fall, and it keeps pace with the yard.
            Velocity = SectorGenerator.PlayerSpawnVelocity(sector)
                       + new Vector2D(SectorState.CircularOrbitSpeedMps(primary, primary.RadiusM + SectorGenerator.PlayerSpawnAltitudeM), 0),
        };
        sector.AddCraft(player);
        sector.SetTarget(player.Id, primary.Id);
        player.Inventory.Add(SectorState.FuelMaterial, PlayerStartingFuelKg);
        sector.PilotCraftId = player.Id;

        if (homeless)
        {
            PackYard(sector, catalog, race, player, starterShipyard);
            (sector.RescueShip, sector.RescueShipyard) = (starterShip, starterShipyard);
            sector.ClearStats();
            return new NewGameResult(sector, player.Id, CraftId.None);
        }
        var yard = new CraftState(sector.AllocateCraftId(), race.ShipyardName, starterShipyard, starterShipyard.ComputeStats(catalog),
            Vector2D.Zero, headingRad: 0);
        sector.AddCraft(yard);
        // Spawn point is straight "up" (−Y) from the primary, i.e. angle −π/2 on its orbit circle.
        var yardRadius = primary.RadiusM + ShipyardAltitudeM;
        sector.PutOnRails(yard.Id, new CircularOrbit(primary.Id, yardRadius,
            SectorState.CircularOrbitPeriodS(primary, yardRadius, ShipyardOrbitPeriodS), -Math.PI / 2 + ShipyardPhaseLeadRad));
        foreach (var (material, kg) in StartingStockKg)
        {
            if (!catalog.Materials.Contains(material)) throw new InvalidOperationException($"Starting stock uses unknown material '{material}'.");
            if (kg + race.StockKg.GetValueOrDefault(material) is > 0 and var stock) yard.Inventory.Add(material, stock);
        }
        foreach (var (material, kg) in race.StockKg.OrderBy(m => m.Key, StringComparer.Ordinal))
            if (kg > 0 && !StartingStockKg.ContainsKey(material)) yard.Inventory.Add(material, kg);
        if (race.Supplies)
        {
            var (food, water) = SuppliesKg(supplies);
            yard.Inventory.Add(SectorState.FoodMaterial, food);
            yard.Inventory.Add(SectorState.WaterMaterial, water);
        }

        sector.RestoreCrew(yard.Id, race.Crew, 0, 0, 0, 0, legacyNoCrew: false);
        (sector.RescueShip, sector.RescueShipyard) = (starterShip, starterShipyard); // what Home sends if all is lost (#202)
        sector.ClearStats(); // what a game starts with isn't production (#186)
        return new NewGameResult(sector, player.Id, yard.Id);
    }

    /// <summary>What a homeless start carries (#188): the yard packed as a kit in the ship's hold, with its crew aboard (a habitat added for them) and a little of its stock; a lone machine's ship mends itself (a nanite bay added).</summary>
    public static readonly IReadOnlyDictionary<string, long> HomelessStockKg = new SortedDictionary<string, long>(StringComparer.Ordinal)
    {
        ["metal"] = 3_000, ["electronics"] = 1_500, ["composites"] = 1_000, ["slag"] = 1_000, ["fuel"] = 2_000, // fuel for the cruise drive
    };

    private static void PackYard(SectorState sector, PartCatalog catalog, RaceDefinition race, CraftState player, ShipDesign yard)
    {
        var bill = yard.ComputeBillOfMaterials(catalog).ToWholeKg();
        player.KitsList.Add(new ConstructionKit(sector.AllocateOrderId(), race.ShipyardName, yard, yard.ComputeStats(catalog), bill));
        foreach (var (material, kg) in HomelessStockKg) player.Inventory.Add(material, kg);
        if (race.Crew > 0)
        {
            sector.RestoreCrew(player.Id, race.Crew, 0, 0, 0, 0, legacyNoCrew: false);
            var (food, water) = SuppliesKg(StartingSupplies.Lean);
            player.Inventory.Add(SectorState.FoodMaterial, food);
            player.Inventory.Add(SectorState.WaterMaterial, water);
        }
    }

    /// <summary>The design with one more of this part, on the first free cell beside the others where it still checks out.</summary>
    private static ShipDesign WithPart(ShipDesign design, string partId, PartCatalog catalog)
    {
        var taken = design.Cells.Select(c => c.Pos).ToHashSet();
        foreach (var cell in design.Cells)
            foreach (var (dx, dy) in new[] { (0, 1), (1, 0), (-1, 0), (0, -1) })
            {
                var at = new GridPos(cell.Pos.X + dx, cell.Pos.Y + dy);
                if (taken.Contains(at)) continue;
                var tried = new ShipDesign(design.Id, design.Name, design.Cells.Append(new DesignCell(at, partId)), design.Paint);
                if (tried.Validate(catalog, DesignRole.Ship).Count == 0) return tried;
            }
        throw new InvalidOperationException($"No room for a {partId} on {design.Name}.");
    }

    private static void Require(IReadOnlyList<string> errors, ShipDesign design)
    {
        if (errors.Count > 0) throw new InvalidOperationException($"Starter design '{design.Id}' is invalid: {string.Join("; ", errors)}");
    }
}

/// <summary>How much food and water the starting yard has (new-game option).</summary>
public enum StartingSupplies
{
    /// <summary>About 3.5 days for the starting crew (the amount before this option existed).</summary>
    Lean,
    /// <summary>About 17 days (the default).</summary>
    Standard,
    /// <summary>About 52 days.</summary>
    Generous,
}
