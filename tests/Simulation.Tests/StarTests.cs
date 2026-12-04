using System.Linq;
using SpaceAutomationSandbox.Construction;
using SpaceAutomationSandbox.Save;
using Xunit;

namespace SpaceAutomationSandbox.Simulation.Tests;

/// <summary>Starlifting (#199) and stellar engines (#200).</summary>
public sealed class StarTests
{
    private static readonly PartCatalog Catalog = TestData.Catalog();

    private static string Json(SectorState sector) => SaveGameSerializer.ToJson(sector, sector.PilotCraftId);

    private static void Minutes(SectorState sector, double minutes)
    {
        for (var i = 0; i < minutes * 60 * FixedStepClock.TicksPerSecond; i++) sector.Step();
    }

    private static MegaProject Build(SectorState sector, string kind, CelestialBodyState star)
    {
        var founded = sector.FoundMega(kind, star.Id);
        Assert.True(founded.Done, founded.Message);
        var project = sector.Megas[^1];
        sector.DebugBuildMega(project.Id, 3);
        sector.GetCraft(project.HubId).Inventory.Add("electronics", 5_000);
        return project;
    }

    [Fact]
    public void A_star_lifter_fills_its_hub_and_the_star_dims_until_it_goes_out()
    {
        var (sector, _, _) = TestData.NewGame();
        sector.DebugUnlockAllResearch();
        var star = sector.Stars[0];
        var project = Build(sector, "star_lifter", star);
        var hub = sector.GetCraft(project.HubId);
        var mass = sector.ComputeMassLedger().TotalKg;
        var light = star.SunlightFactor;
        Minutes(sector, 2.05);
        var lifts = hub.Inventory["hydrogen"] / 8_000; // 10 t a minute: 8 t hydrogen, 0.8 t deuterium, 1 t metal, 0.2 t exotic ore
        Assert.InRange(lifts, 2, 3);
        Assert.Equal(lifts * 8_000, hub.Inventory["hydrogen"]);
        Assert.Equal(lifts * 800, hub.Inventory["deuterium"]);
        Assert.Equal(lifts * 1_000, hub.Inventory["metal"]);
        Assert.Equal(mass, sector.ComputeMassLedger().TotalKg); // what's lifted is counted as found
        Assert.True(star.MassKg < star.OriginalMassKg);
        Assert.True(star.SunlightFactor < light);
        var json = Json(sector);
        Assert.Equal(json, Json(SaveGameSerializer.FromJson(json, Catalog).Sector));

        // Lifted to just above half its mass, the next minute puts it out: no light, no more lifting, nothing new founded round it.
        star.TakeBulk((long)(star.MassKg - star.OriginalMassKg * 0.5001));
        Assert.False(star.IsBurnedOut);
        Minutes(sector, 1);
        Assert.True(star.IsBurnedOut);
        Assert.Equal(0, star.SunlightFactor);
        var hydrogen = hub.Inventory["hydrogen"];
        Minutes(sector, 2);
        Assert.Equal(hydrogen, hub.Inventory["hydrogen"]);
        Assert.NotNull(sector.FoundBlocker(Catalog.Megastructures.Find("solar_swarm")!, star));
        Assert.Equal(0.1, sector.SolarFactorAt(sector.GetPosition(SectorGenerator.HomePlanet(sector).Id)), 6);
    }

    [Fact]
    public void A_stellar_engine_pushes_a_system_into_another_and_they_become_one()
    {
        var (sector, _, far, star, ship) = FactionTests.OpenedSystem();
        sector.DebugUnlockAllResearch();
        var home = sector.Stars[0];
        Assert.Contains("galaxy's centre", sector.PushBlocker(Build(sector, "stellar_engine", home), star.Id));
        var engine = Build(sector, "stellar_engine", star);
        Assert.Contains(home, sector.PushTargets(engine));
        Assert.Null(sector.PushBlocker(engine, home.Id));

        sector.TryUndock(ship.Id);
        sector.PilotCraftId = ship.Id;
        var shipFromStar = ship.Position - sector.GetPosition(star.Id);
        var gateFromStar = far.Position - sector.GetPosition(star.Id);
        var homePlanet = SectorGenerator.HomePlanet(sector);
        Assert.Contains("another system", sector.FlyToBlocker(ship, new TargetRef(CraftId.None, homePlanet.Id)));
        var mass = sector.ComputeMassLedger().TotalKg;

        var pushed = sector.StartStarPush(engine.Id, home.Id);
        Assert.True(pushed.Done, pushed.Message);
        Assert.NotNull(sector.PushBlocker(engine, home.Id));
        var json = Json(sector);
        Assert.Contains("\"pushEndTick\"", json);
        Assert.Equal(json, Json(SaveGameSerializer.FromJson(json, Catalog).Sector));

        engine.PushEndTick = sector.Tick + 5; // not ten hours in a test
        for (var i = 0; i < 10; i++) sector.Step();
        Assert.Equal(0, engine.PushEndTick);
        Assert.Same(home, sector.SystemStar(star));
        Assert.Same(home, sector.SystemAt(ship.Position));
        Assert.True(sector.GetPosition(star.Id).DistanceTo(sector.GetPosition(home.Id)) < 1e8); // in Home's system now
        Assert.True((ship.Position - sector.GetPosition(star.Id) - shipFromStar).Length < 2_000); // it came along
        Assert.True((far.Position - sector.GetPosition(star.Id) - gateFromStar).Length < 5_000);
        Assert.DoesNotContain("another system", sector.FlyToBlocker(ship, new TargetRef(CraftId.None, homePlanet.Id)) ?? "");
        Assert.DoesNotContain(sector.PushTargets(engine), s => s == star);
        Assert.Equal(mass, sector.ComputeMassLedger().TotalKg);
        json = Json(sector);
        Assert.Equal(json, Json(SaveGameSerializer.FromJson(json, Catalog).Sector));
    }
}
