using System.Linq;
using SpaceAutomationSandbox.Construction;
using SpaceAutomationSandbox.Save;
using Xunit;

namespace SpaceAutomationSandbox.Simulation.Tests;

/// <summary>O'Neill cylinders and the Dyson sphere (#204).</summary>
public sealed class DysonTests
{
    private static readonly PartCatalog Catalog = TestData.Catalog();

    private static SectorState Game()
    {
        var game = TestData.NewGame();
        game.Sector.DebugUnlockAllResearch();
        return game.Sector;
    }

    private static MegaProject Found(SectorState sector, string kind, BodyId at)
    {
        var done = sector.FoundMega(kind, at);
        Assert.True(done.Done, done.Message);
        return sector.Megas[^1];
    }

    private static MegaKind Kind(string id) => Catalog.Megastructures.Find(id)!;

    private static string Json(SectorState sector) => SaveGameSerializer.ToJson(sector, sector.PilotCraftId);

    private static double AllMegaPower(SectorState sector) => sector.Crafts.Where(SectorState.IsPlayers).Sum(sector.MegaPowerKW);

    [Fact]
    public void A_Dyson_sphere_needs_a_finished_solar_swarm_round_its_star()
    {
        var sector = Game();
        var star = sector.Stars[0];
        Assert.Contains("solar swarm", sector.FoundBlocker(Kind("dyson_sphere"), star));
        var swarm = Found(sector, "solar_swarm", star.Id);
        sector.DebugBuildMega(swarm.Id, Kind("solar_swarm").Stages.Count - 1);
        Assert.NotNull(sector.FoundBlocker(Kind("dyson_sphere"), star)); // not finished yet
        sector.DebugBuildMega(swarm.Id, 1);
        Assert.Null(sector.FoundBlocker(Kind("dyson_sphere"), star));
    }

    [Fact]
    public void A_Dyson_sphere_darkens_its_star_and_powers_your_stations_everywhere()
    {
        var sector = Game();
        var star = sector.Stars[0];
        var swarm = Found(sector, "solar_swarm", star.Id);
        sector.DebugBuildMega(swarm.Id, Kind("solar_swarm").Stages.Count);
        var before = AllMegaPower(sector);
        var sunlight = star.SunlightFactor;
        var sphere = Found(sector, "dyson_sphere", star.Id);
        var stages = Kind("dyson_sphere").Stages.Count;
        sector.DebugBuildMega(sphere.Id, stages / 2);
        Assert.Equal(sunlight / 2, star.SunlightFactor, 6); // half the shell, half the light
        sector.DebugBuildMega(sphere.Id, stages);
        Assert.Equal(0, star.SunlightFactor);
        Assert.Equal(1, star.Brightness); // the star still shines: its light is shut in
        Assert.Equal(Kind("dyson_sphere").Effect.PowerKW, AllMegaPower(sector) - before, 0); // shared among every station of yours
        Assert.Equal(0, sector.MegaPowerKW(sector.GetCraft(sector.PilotCraftId))); // not ships

        var again = SaveGameSerializer.FromJson(Json(sector), Catalog).Sector;
        Assert.Equal(0, again.Stars[0].SunlightFactor); // worked out again on loading
        Assert.Equal(Json(sector), Json(again));
    }

    [Fact]
    public void An_ONeill_cylinder_takes_in_a_colony_from_Home_that_grows_as_it_is_built()
    {
        var sector = Game();
        var home = SectorGenerator.HomePlanet(sector);
        for (var i = 0; i < 40; i++) sector.Step(); // Home's colony starts
        var homeColony = sector.ColonyOn(home.Id)!;
        var people = homeColony.Population;
        var project = Found(sector, "oneill_cylinder", home.Id);
        Assert.DoesNotContain(sector.Colonies, c => c.MegaId == project.Id); // nobody until its first section is built
        sector.DebugBuildMega(project.Id, 1);
        var colony = Assert.Single(sector.Colonies, c => c.MegaId == project.Id);
        Assert.Equal(1000, colony.Population);
        Assert.Equal(people - 1000, homeColony.Population);
        Assert.Equal(project.HubId, colony.StationId);
        Assert.Same(homeColony, sector.ColonyOn(home.Id)); // Home's colony is still Home's
        Assert.Equal(project.Name, sector.ColonyName(colony));
        var holds = Kind("oneill_cylinder").Effect.ColonyHolds;
        var stages = Kind("oneill_cylinder").Stages.Count;
        Assert.Equal(holds / stages, sector.CapacityOf(colony), 3);
        Assert.Equal((1, 0.5, 0.5), sector.SelfSufficiency(colony));
        Assert.True(sector.GrowthPerHour(colony) > 0.09 * (1 - 1000 / (holds / stages))); // ideal conditions, whatever its planet
        sector.DebugBuildMega(project.Id, stages);
        Assert.Single(sector.Colonies, c => c.MegaId == project.Id); // one colony, more room
        Assert.Equal(holds, sector.CapacityOf(colony), 3);

        var json = Json(sector);
        Assert.Contains("\"megaId\"", json);
        var again = SaveGameSerializer.FromJson(json, Catalog).Sector;
        Assert.Equal(json, Json(again));
        Assert.Equal(project.Id, again.Colonies.Single(c => c.MegaId != 0).MegaId);
    }
}
