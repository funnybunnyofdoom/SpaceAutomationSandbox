using System;
using System.Linq;
using System.Text.RegularExpressions;
using SpaceAutomationSandbox.Construction;
using SpaceAutomationSandbox.Save;
using Xunit;

namespace SpaceAutomationSandbox.Simulation.Tests;

/// <summary>Long goals and scenarios (#188).</summary>
public sealed class GoalTests
{
    private static readonly PartCatalog Catalog = TestData.Catalog();
    private const int Second = FixedStepClock.TicksPerSecond;

    private static NewGameResult Start(Scenario scenario, RaceDefinition? race = null) =>
        NewGame.Create(NewGame.DefaultSeed, Catalog, TestData.StarterShip(), TestData.StarterShipyard(), race: race, scenario: scenario);

    private static void Run(SectorState sector, int seconds)
    {
        for (var i = 0; i < seconds * Second; i++) sector.Step();
    }

    private static string Json(SectorState sector) => SaveGameSerializer.ToJson(sector, sector.PilotCraftId);

    [Fact]
    public void The_Kardashev_scale_has_its_levels_20_times_apart()
    {
        Assert.Equal(0, SectorState.KardashevOf(0));
        Assert.Equal(0, SectorState.KardashevOf(SectorState.TypeOneKW / 20));
        Assert.Equal(1, SectorState.KardashevOf(SectorState.TypeOneKW), 9);
        Assert.Equal(2, SectorState.KardashevOf(SectorState.TypeTwoKW), 9);
        Assert.Equal(3, SectorState.KardashevOf(SectorState.TypeThreeKW), 9);
        Assert.Equal(1.5, SectorState.KardashevOf(Math.Sqrt(SectorState.TypeOneKW * SectorState.TypeTwoKW)), 9);
    }

    [Fact]
    public void A_new_civilization_makes_a_little_power_and_a_Dyson_sphere_makes_it_Type_II()
    {
        var sector = TestData.NewGame().Sector;
        Run(sector, 2);
        Assert.InRange(sector.CivilizationKW, 100, SectorState.TypeOneKW / 20);
        sector.DebugUnlockAllResearch();
        var star = sector.Stars[0];
        Assert.True(sector.FoundMega("solar_swarm", star.Id).Done);
        sector.DebugBuildMega(sector.Megas[^1].Id, 10);
        Assert.True(sector.FoundMega("dyson_sphere", star.Id).Done);
        sector.DebugBuildMega(sector.Megas[^1].Id, 10);
        Run(sector, 2);
        Assert.InRange(sector.Kardashev, 2, 2.1);
        Assert.Contains("type_one", sector.MilestonesReached.Keys);
        Assert.Contains("type_two", sector.MilestonesReached.Keys);
        Assert.DoesNotContain("type_three", sector.MilestonesReached.Keys);
    }

    [Fact]
    public void Uniting_the_civilizations_takes_three_met_all_friendly()
    {
        var sector = TestData.NewGame().Sector;
        var met = Enumerable.Range(0, 3).Select(_ => sector.MeetCivilization(sector.Stars[0], baseline: 100)).ToList();
        foreach (var f in met) f.Attitude = 100;
        met[2].Attitude = -50;
        Run(sector, 2);
        Assert.False(sector.United);
        Assert.Equal((3, 2), sector.Unity);
        met[2].Attitude = 100;
        Assert.True(sector.United);
        Run(sector, 1);
        Assert.Contains("united", sector.MilestonesReached.Keys);
    }

    [Fact]
    public void No_Home_starts_with_one_ship_carrying_the_yard_and_its_crew()
    {
        var game = Start(Scenario.NoHome);
        var sector = game.Sector;
        var ship = sector.GetCraft(game.PlayerCraftId);
        Assert.True(game.ShipyardId.IsNone);
        Assert.Single(sector.Crafts);
        Assert.Contains(ship.Design.Cells, c => c.PartId == "habitat");
        Assert.Equal(sector.Race.Crew, ship.Crew);
        var kit = Assert.Single(ship.Kits);
        Assert.True(kit.Stats.FabricationRateKgPerS > 0);
        Assert.True(ship.FreeCargoKg >= 0);
        Run(sector, 90);
        Assert.DoesNotContain(sector.Colonies, c => c.FactionId == 0); // no Home colony
        Assert.Single(sector.Crafts); // and no emergency kit from Home
        Assert.Null(ship.CrewShortReason);
        var again = SaveGameSerializer.FromJson(Json(sector), Catalog).Sector;
        Assert.Equal(Scenario.NoHome, again.Scenario);
        Assert.Equal(Json(sector), Json(again));
    }

    [Fact]
    public void A_lone_machine_is_a_robot_ship_that_mends_itself_among_colder_civilizations()
    {
        var game = Start(Scenario.LoneMachine, Catalog.Races.Races.First(r => r.Crew > 0));
        var sector = game.Sector;
        var ship = sector.GetCraft(game.PlayerCraftId);
        Assert.Equal(0, sector.Race.Crew);
        Assert.Contains(ship.Design.Cells, c => c.PartId == "nanite_bay");
        Assert.Single(ship.Kits);
        var usual = NewGame.Create(NewGame.DefaultSeed, Catalog, TestData.StarterShip(), TestData.StarterShipyard(), race: sector.Race).Sector;
        Assert.Equal(usual.MeetCivilization(usual.Stars[0]).Attitude - SectorState.LoneMachineColder, sector.MeetCivilization(sector.Stars[0]).Attitude, 6);
    }

    [Fact]
    public void A_timed_scenario_is_won_in_time_or_told_it_is_out_of_time()
    {
        var sector = Start(Scenario.Dismantle).Sector;
        Assert.Equal(50L * 3600 * Second, sector.ScenarioEndTick);
        sector.ReachMilestone("dismantled");
        Run(sector, 1);
        Assert.Equal(ScenarioOutcome.Won, sector.ScenarioOutcome);
        Assert.Contains("beat_dismantle", sector.MilestonesReached.Keys);

        var late = Start(Scenario.TypeOne).Sector;
        Run(late, 1);
        var json = new Regex("\"tick\": [0-9]+").Replace(Json(late), $"\"tick\": {late.ScenarioEndTick - 1}", 1);
        var loaded = SaveGameSerializer.FromJson(json, Catalog).Sector;
        Run(loaded, 1);
        Assert.Equal(ScenarioOutcome.TimeUp, loaded.ScenarioOutcome);
        Assert.Contains("\"scenarioOutcome\": \"timeup\"", Json(loaded));
        Assert.Equal(ScenarioOutcome.TimeUp, SaveGameSerializer.FromJson(Json(loaded), Catalog).Sector.ScenarioOutcome);
    }
}
