using System;
using System.Linq;
using SpaceAutomationSandbox.Construction;
using SpaceAutomationSandbox.Save;
using Xunit;

namespace SpaceAutomationSandbox.Simulation.Tests;

/// <summary>Each race thrives on its own kind of world (#205): habitability, Home, civilizations' colonies, the race creator's files.</summary>
public sealed class ClimateTests
{
    private static readonly PartCatalog Catalog = TestData.Catalog();
    private const int Second = FixedStepClock.TicksPerSecond;

    private static RaceDefinition Race(string id) => Catalog.Races.Races.First(r => r.Id == id);

    private static SectorState Start(string race) =>
        NewGame.Create(NewGame.DefaultSeed, Catalog, TestData.StarterShip(), TestData.StarterShipyard(), race: Race(race)).Sector;

    private static string Json(SectorState sector) => SaveGameSerializer.ToJson(sector, sector.PilotCraftId);

    [Fact]
    public void The_built_in_races_thrive_on_different_worlds_and_Human_on_Earths()
    {
        Assert.Null(Race("human").Climate);
        Assert.Equal(RaceClimate.Usual, Race("human").Habitat);
        Assert.Equal(SectorState.IdealTempK, RaceClimate.Usual.TempK);
        var climates = Catalog.Races.Races.Where(r => !r.IsCustom).Select(r => r.Habitat).ToList();
        Assert.Equal(climates.Count, climates.Distinct().Count());
        Assert.Equal(0, Race("robotic").Habitat.Air);
        Assert.True(Race("alien").Habitat.TempK > Race("technophile").Habitat.TempK);
    }

    [Fact]
    public void Home_is_as_each_race_likes_it()
    {
        var human = Start("human");
        var homeScore = human.HabitabilityOf(SectorGenerator.HomePlanet(human));
        foreach (var id in new[] { "alien", "technophile", "robotic" })
        {
            var sector = Start(id);
            var home = SectorGenerator.HomePlanet(sector);
            Assert.Equal(homeScore, sector.HabitabilityOf(home), 6);
            Assert.Equal(Race(id).Habitat.TempK, sector.ConditionsOf(home).TemperatureK, 6);
        }
    }

    [Fact]
    public void The_same_world_suits_one_race_better_than_another()
    {
        var sector = TestData.NewGame().Sector;
        var (alien, techno) = (Race("alien").Habitat, Race("technophile").Habitat);
        var worlds = sector.Bodies.Where(b => SectorState.CanHostColony(b) && b != SectorGenerator.HomePlanet(sector)).ToList();
        Assert.Contains(worlds, w => Math.Abs(sector.HabitabilityOf(w, alien) - sector.HabitabilityOf(w, techno)) > 5);
        var world = worlds[0]; // made to suit the alien exactly
        sector.DebugTerraform(world.Id, airAtm: alien.Air - sector.ConditionsOf(world).AirAtm, breathable: 1, water: alien.Water - sector.ConditionsOf(world).Water);
        sector.DebugTerraform(world.Id, tempK: alien.TempK - sector.ConditionsOf(world).TemperatureK);
        Assert.True(sector.HabitabilityOf(world, alien) > sector.HabitabilityOf(world, techno) + 15);
        Assert.True(sector.HabitabilityOf(world, alien) > sector.HabitabilityOf(world, RaceClimate.Usual));
    }

    [Fact]
    public void Machines_that_need_no_air_or_water_mind_only_the_temperature()
    {
        var sector = TestData.NewGame().Sector;
        var machine = Race("robotic").Habitat;
        var dead = sector.Bodies.First(b => SectorState.CanHostColony(b) && !b.HasLife && b != SectorGenerator.HomePlanet(sector) && b.OriginalMassKg <= b.MassKg);
        sector.DebugTerraform(dead.Id, tempK: machine.TempK - sector.ConditionsOf(dead, machine).TemperatureK);
        Assert.Equal(85, sector.HabitabilityOf(dead, machine), 6); // all but life
    }

    [Fact]
    public void A_civilizations_colony_is_measured_by_and_terraformed_toward_its_own_race()
    {
        var sector = TestData.NewGame().Sector;
        var faction = sector.MeetCivilization(sector.Stars[0]);
        sector.RestoreFactionRace(faction.Id, "alien", faction.RaceView, null);
        for (var i = 0; i < 70 * Second; i++) sector.Step();
        var colony = Assert.Single(sector.Colonies, c => c.FactionId == faction.Id);
        var world = sector.BodyOrNull(colony.BodyId)!;
        var alien = Race("alien").Habitat;
        Assert.Equal(sector.HabitabilityOf(world, alien), sector.HabitabilityFor(colony), 6);
        var before = Math.Abs(sector.ConditionsOf(world).TemperatureK - alien.TempK);
        for (var i = 0; i < 60 * Second; i++) sector.Step();
        Assert.True(Math.Abs(sector.ConditionsOf(world).TemperatureK - alien.TempK) < before);
    }

    [Fact]
    public void A_race_of_your_own_keeps_its_climate_in_files_and_saves_and_must_be_sensible()
    {
        var own = Race("human") with { Id = "custom_frost", Name = "Frost", Order = 100, Climate = new RaceClimate { TempK = 230, Air = 0.4, Water = 0 } };
        var read = System.Text.Json.JsonSerializer.Deserialize<RaceDefinition>(RaceFiles.ToJson(own), RaceFiles.Options)!;
        Assert.Equal(own.Climate, read.Climate);
        Assert.Contains("\"water\": 0", RaceFiles.ToJson(own));
        Assert.Contains("Thrives at -43 °C, 0.4 atm of air, no water needed", SectorState.Describe(own, Catalog));
        var laws = Laws.All.Select(l => l.Id).ToList();
        Assert.Throws<FormatException>(() => RaceCatalog.Check(own with { Climate = new RaceClimate { TempK = 900 } }, Catalog, laws));
        Assert.Throws<FormatException>(() => RaceCatalog.Check(own with { Climate = new RaceClimate { Water = 2 } }, Catalog, laws));

        var sector = NewGame.Create(3, Catalog, TestData.StarterShip(), TestData.StarterShipyard(), race: own).Sector;
        var loaded = SaveGameSerializer.FromJson(Json(sector), Catalog).Sector;
        Assert.Equal(own.Climate, loaded.Race.Climate);
        Assert.Equal(Json(sector), Json(loaded));
    }
}
