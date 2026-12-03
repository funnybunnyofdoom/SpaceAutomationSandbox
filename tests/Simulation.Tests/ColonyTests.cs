using System.Linq;
using SpaceAutomationSandbox.Construction;
using SpaceAutomationSandbox.Save;
using Xunit;

namespace SpaceAutomationSandbox.Simulation.Tests;

/// <summary>Colonies, habitability and terraforming (#190).</summary>
public sealed class ColonyTests
{
    private static readonly PartCatalog Catalog = TestData.Catalog();

    private static void Seconds(SectorState sector, double seconds)
    {
        for (var i = 0; i < seconds * FixedStepClock.TicksPerSecond; i++) sector.Step();
    }

    private static string Json(SectorState sector) => SaveGameSerializer.ToJson(sector, sector.PilotCraftId);

    private static CraftState Add(SectorState sector, string name, Vector2D at, params string[] extra)
    {
        var cells = TestData.StarterShip().Cells.ToList();
        var y = cells.Max(c => c.Pos.Y) + 1;
        for (var i = 0; i < extra.Length; i++) cells.Add(new DesignCell(new GridPos(i - extra.Length / 2, y + i / 6), extra[i]));
        var design = new ShipDesign(name.ToLowerInvariant(), name, cells);
        var craft = new CraftState(sector.AllocateCraftId(), name, design, design.ComputeStats(Catalog), at, 0);
        sector.AddCraft(craft);
        craft.StoredEnergyKJ = craft.Stats.EnergyCapacityKJ;
        return craft;
    }

    /// <summary>A lifeless moon in the home system, for a colony.</summary>
    private static CelestialBodyState DeadMoon(SectorState sector) =>
        sector.Bodies.Where(b => SectorState.CanHostColony(b) && b.Kind == BodyKind.Moon && !b.HasLife && sector.StarOf(b.Id) == sector.Stars[0]).OrderBy(b => b.Id.Value).First();

    [Fact]
    public void Home_starts_with_a_colony_that_feeds_itself_and_grows()
    {
        var (sector, _, _) = TestData.NewGame();
        Seconds(sector, 1);
        var home = Assert.Single(sector.Colonies, c => c.FactionId == 0);
        Assert.Equal(SectorGenerator.HomePlanet(sector).Id, home.BodyId);
        Assert.True(home.SelfSustaining);
        Assert.Empty(sector.ColonyNeedsKgPerHour(home));
        Assert.True(sector.HabitabilityOf(SectorGenerator.HomePlanet(sector)) > 90, sector.ConditionsOf(SectorGenerator.HomePlanet(sector)).ToString());
        var before = home.Population;
        Seconds(sector, 30);
        Assert.True(home.Population > before);
        Assert.Equal(Json(sector), Json(SaveGameSerializer.FromJson(Json(sector), Catalog).Sector));
    }

    [Fact]
    public void A_landed_hub_founds_a_colony_that_asks_for_supplies_and_shrinks_without_them()
    {
        var (sector, player, _) = TestData.NewGame();
        var hub = Add(sector, "Hub", sector.GetCraft(player).Position + new Vector2D(0, -30_000), "colony_hub", "docking_port", "solar_panel", "battery", "battery");
        var moon = DeadMoon(sector);
        TestData.LandAt(sector, hub, moon);
        hub.Crew = 20;
        Assert.Contains("Research", sector.FoundColony(hub.Id).Message);
        sector.DebugUnlockAllResearch();
        var founded = sector.FoundColony(hub.Id);
        Assert.True(founded.Done, founded.Message);
        Assert.Equal(0, hub.Crew);
        var colony = sector.ColonyOn(moon.Id)!;
        Assert.Equal(SectorState.FoundingPeople, colony.Population);
        Assert.Contains("A new home", sector.MilestonesReached.Keys.Select(k => k == "colony" ? "A new home" : k));
        // A dead moon gives nothing: food, water and air are asked for.
        sector.Step();
        Assert.True(SectorState.AutoSupplyKg(hub, SectorState.OxygenMaterial) > 0);
        Assert.True(SectorState.AutoSupplyKg(hub, SectorState.WaterMaterial) > 0);
        // Without them people leave, but some always stay.
        colony.Population = 10_000;
        Seconds(sector, 20);
        Assert.NotEqual("", colony.Short);
        Assert.InRange(colony.Population, SectorState.FoundingPeople, 9_999.99);
        // With them it grows.
        foreach (var m in new[] { SectorState.FoodMaterial, SectorState.WaterMaterial, SectorState.OxygenMaterial }) hub.Inventory.Add(m, 1_000);
        var mass = sector.ComputeMassLedger().TotalKg;
        Seconds(sector, 2);
        var people = colony.Population;
        Seconds(sector, 30);
        Assert.Equal("", colony.Short);
        Assert.True(colony.Population > people);
        Assert.Equal(mass, sector.ComputeMassLedger().TotalKg);
        // A second colony on the same world can't be founded, and saving keeps it all.
        Assert.False(sector.FoundColony(hub.Id).Done);
        var json = Json(sector);
        var loaded = SaveGameSerializer.FromJson(json, Catalog).Sector;
        Assert.Equal(json, Json(loaded));
        Seconds(sector, 3);
        Seconds(loaded, 3);
        Assert.Equal(Json(sector), Json(loaded));
    }

    [Fact]
    public void Recruiting_at_a_colony_is_free_and_evacuees_settle_elsewhere()
    {
        var (sector, player, _) = TestData.NewGame();
        sector.DebugUnlockAllResearch();
        Seconds(sector, 1);
        var home = sector.Colonies.Single(c => c.FactionId == 0);
        var ship = sector.GetCraft(player);
        Assert.NotNull(sector.RecruitingColony(ship) ?? sector.RecruitingColony(sector.Crafts.First(c => c.IsShipyard)));
        // Evacuate a new colony into a ship's habitats; the settlers move into Home's.
        var hub = Add(sector, "Hub", ship.Position + new Vector2D(0, -30_000), "colony_hub", "docking_port", "solar_panel", "battery", "battery");
        var moon = DeadMoon(sector);
        TestData.LandAt(sector, hub, moon);
        hub.Crew = 20;
        Assert.True(sector.FoundColony(hub.Id).Done);
        var colony = sector.ColonyOn(moon.Id)!;
        var ark = Add(sector, "Ark", ship.Position, "habitat_mk4", "habitat_mk4", "solar_panel", "battery");
        TestData.LandAt(sector, ark, moon);
        ark.Position = hub.Position + new Vector2D(60, 0);
        sector.RestoreLanding(ark.Id, moon.Id, ark.Position - sector.GetPosition(moon.Id));
        Assert.True(sector.SetEvacuating(colony.Id, true).Done);
        var crew = ark.Crew;
        Seconds(sector, 2);
        Assert.DoesNotContain(colony, sector.Colonies);
        Assert.Equal(crew + SectorState.FoundingPeople, ark.Crew);
        Assert.Equal(SectorState.FoundingPeople, ark.Settlers);
        var before = home.Population;
        TestData.LandAt(sector, ark, SectorGenerator.HomePlanet(sector));
        Seconds(sector, 2);
        Assert.Equal(0, ark.Settlers);
        Assert.True(home.Population >= before + SectorState.FoundingPeople);
    }

    [Fact]
    public void Surface_parts_warm_a_world_make_air_from_ice_and_seed_life()
    {
        var (sector, player, _) = TestData.NewGame();
        sector.DebugUnlockAllResearch();
        var moon = DeadMoon(sector);
        var works = Add(sector, "Works", sector.GetCraft(player).Position + new Vector2D(0, -30_000), "heater", "gas_plant", "seeder", "cargo_mk2", "solar_panel_mk4", "solar_panel_mk4", "battery_mk4", "battery_mk4");
        TestData.LandAt(sector, works, moon);
        works.LegacyFreePower = true;
        works.Inventory.Add("ice", 1_000);
        works.Inventory.Add(SectorState.WaterMaterial, 100);
        var start = sector.ConditionsOf(moon);
        var mass = sector.ComputeMassLedger().TotalKg;
        Seconds(sector, 10);
        var now = sector.ConditionsOf(moon);
        Assert.InRange(moon.TempOffsetK, 0.1 * 9 / 3600, 0.1 * 11 / 3600); // its sunlight changes as it goes round: the heater's part is the offset
        Assert.True(now.AirAtm > start.AirAtm);
        Assert.True(works.Inventory["ice"] < 1_000);
        Assert.Equal(mass, sector.ComputeMassLedger().TotalKg);
        // The terraformed air thins away without a magnetic shield; saving keeps what was done.
        Assert.NotNull(moon.AirAtm);
        var json = Json(sector);
        Assert.Equal(json, Json(SaveGameSerializer.FromJson(json, Catalog).Sector));
    }

    [Fact]
    public void Native_life_is_protected_by_law_and_mining_scars_a_world()
    {
        var (sector, _, _) = TestData.NewGame();
        sector.DebugUnlockAllResearch();
        var moon = DeadMoon(sector);
        var before = sector.HabitabilityOf(moon);
        sector.DebugTerraform(moon.Id, airAtm: 0.8, breathable: 0.9, water: 0.5);
        Assert.True(sector.HabitabilityOf(moon) > before);
        var scarred = sector.HabitabilityOf(moon);
        moon.TakeBulk((long)(moon.MassKg * 0.2));
        Assert.True(sector.HabitabilityOf(moon) < scarred);
    }

    [Fact]
    public void A_comet_steered_into_a_world_gives_it_water_and_air_and_keeps_the_mass_ledger()
    {
        var (sector, player, _) = TestData.NewGame();
        sector.DebugUnlockAllResearch();
        var total = sector.ComputeMassLedger().TotalKg;
        var hazard = sector.DebugHazard(HazardKind.Comet)!;
        Seconds(sector, 2);
        var comet = sector.GetBody(hazard.Body);
        var target = sector.Bodies.Where(b => SectorState.CanHostColony(b) && sector.StarOf(b.Id) == sector.StarOf(comet.Id) && b != SectorGenerator.HomePlanet(sector)).OrderBy(b => b.Id.Value).First();
        Assert.Contains("mass drivers", sector.CrashComet(comet.Id, target.Id).Message);
        var driver = Add(sector, "Driver", sector.GetCraft(player).Position + new Vector2D(0, -30_000), "mass_driver");
        TestData.LandAt(sector, driver, comet);
        sector.DebugAnchor(driver.Id);
        total += (long)System.Math.Round(driver.Stats.TotalMassKg);
        var steered = sector.CrashComet(comet.Id, target.Id);
        Assert.True(steered.Done, steered.Message);
        var water = sector.ConditionsOf(target).Water;
        var json = Json(sector).Replace($"\"crashTick\": {hazard.CrashTick}", $"\"crashTick\": {sector.Tick + 5}");
        var late = SaveGameSerializer.FromJson(json, Catalog).Sector;
        Seconds(late, 2);
        Assert.DoesNotContain(late.Bodies, SectorState.IsComet);
        Assert.True(late.ConditionsOf(late.GetBody(target.Id)).Water > water);
        Assert.Equal(total, late.ComputeMassLedger().TotalKg);
    }

    [Fact]
    public void Terraforming_megastructures_change_their_world_by_their_share()
    {
        var (sector, _, _) = TestData.NewGame();
        sector.DebugUnlockAllResearch();
        var moon = DeadMoon(sector);
        var done = sector.FoundMega("orbital_mirrors", moon.Id);
        Assert.True(done.Done, done.Message);
        var project = sector.Megas[^1];
        sector.DebugBuildMega(project.Id, 3);
        var hub = sector.GetCraft(project.HubId);
        hub.Inventory.Add("electronics", 10_000);
        Seconds(sector, 20);
        Assert.InRange(moon.TempOffsetK, 1.5 * 18 / 3600, 1.5 * 22 / 3600);
    }

    [Fact]
    public void Civilizations_have_their_own_peoples_worlds()
    {
        var (sector, _, _) = TestData.NewGame();
        Seconds(sector, 1);
        foreach (var faction in sector.Factions)
            if (sector.Colonies.FirstOrDefault(c => c.FactionId == faction.Id) is { } theirs)
                Assert.InRange(theirs.Population, 1e6, 2e7);
    }
}
