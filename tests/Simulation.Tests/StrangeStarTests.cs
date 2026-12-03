using System.Linq;
using SpaceAutomationSandbox.Save;
using Xunit;

namespace SpaceAutomationSandbox.Simulation.Tests;

/// <summary>Black holes, pulsars, nebulae and rogue worlds (#191), and wormholes (#192).</summary>
public sealed class StrangeStarTests
{
    private static void Seconds(SectorState sector, double seconds)
    {
        for (var i = 0; i < seconds * FixedStepClock.TicksPerSecond; i++) sector.Step();
    }

    private static CraftState Ship(SectorState sector, Vector2D at, string name = "Probe")
    {
        var design = TestData.StarterShip();
        var craft = new CraftState(sector.AllocateCraftId(), name, design, design.ComputeStats(TestData.Catalog()), at, 0);
        sector.AddCraft(craft);
        return craft;
    }

    [Fact]
    public void New_systems_are_sometimes_strange_and_a_pulsars_worlds_are_rich()
    {
        var game = TestData.NewGame().Sector;
        for (var i = 1; i <= 80; i++) SectorGenerator.GenerateSystem(game, i);
        Assert.Contains(game.Stars, s => s.StarClass == StarClass.BlackHole);
        Assert.Contains(game.Stars, s => s.StarClass == StarClass.Pulsar);
        Assert.Contains(game.Stars, s => s.Nebula);
        Assert.Equal(StarClass.Yellow, game.Stars[0].StarClass); // home is as it was
        var pulsar = game.Stars.First(s => s.StarClass == StarClass.Pulsar);
        Assert.All(game.Bodies.Where(b => game.StarOf(b.Id) == pulsar && b.Kind == BodyKind.Planet && b.IsMineable && b.Orbit?.Parent == pulsar.Id), b => Assert.True(b.DepositsKg.ContainsKey("exotic_ore")));
        Assert.Equal(0, game.Stars.First(s => s.StarClass == StarClass.BlackHole).SunlightFactor);
    }

    [Fact]
    public void A_black_hole_swallows_what_falls_past_its_edge_and_the_ledger_stays_balanced()
    {
        var game = TestData.NewGame().Sector;
        var (star, _) = SectorGenerator.GenerateSystem(game, 1);
        star.StarClass = StarClass.BlackHole;
        var centre = game.GetPosition(star.Id);
        var probe = Ship(game, centre + new Vector2D(star.RadiusM * 1.2, 0));
        var total = game.ComputeMassLedger().TotalKg;
        game.Step();
        Assert.DoesNotContain(game.Crafts, c => c.Id == probe.Id);
        Assert.Equal(total, game.ComputeMassLedger().TotalKg);
        Assert.True(game.GravityAt(centre + new Vector2D(star.RadiusM * 6, 0), game.TimeS).Length > 0.1); // a strong pull far out
    }

    [Fact]
    public void A_nebula_fills_a_flying_scoop_with_fuel_and_halves_sensors()
    {
        var game = TestData.NewGame().Sector;
        game.DebugUnlockAllResearch();
        var (star, planet) = SectorGenerator.GenerateSystem(game, 1);
        star.Nebula = true;
        var design = new Construction.ShipDesign("scoop", "Scooper", TestData.StarterShip().Cells.Append(new Construction.DesignCell(new Construction.GridPos(0, 6), "gas_scoop")).ToList());
        var craft = new CraftState(game.AllocateCraftId(), "Scooper", design, design.ComputeStats(TestData.Catalog()), game.GetPosition(planet.Id) + new Vector2D(0, 200_000), 0);
        game.AddCraft(craft);
        craft.Velocity = game.GetVelocityAt(planet.Id, game.TimeS);
        var fuel = craft.Inventory["fuel"];
        var total = game.ComputeMassLedger().TotalKg;
        var discovered = game.DiscoveredKg;
        Seconds(game, 60);
        Assert.True(craft.Inventory["fuel"] + craft.Inventory["deuterium"] - fuel >= 100);
        Assert.Equal(total, game.ComputeMassLedger().TotalKg); // balanced: new gas counts as discovered
        Assert.True(game.DiscoveredKg - discovered >= 100);
        Assert.Equal(SectorState.SurveyRangeOf(craft) / 2, game.SurveyRangeHere(craft));
    }

    [Fact]
    public void A_wormhole_carries_a_ship_across_is_saved_closes_and_an_anchor_holds_it()
    {
        var (game, player, _) = TestData.NewGame();
        game.DebugUnlockAllResearch();
        var home = game.Stars[0];
        var (far, _) = SectorGenerator.GenerateSystem(game, 1);
        var hole = game.DebugWormhole(home, far, hours: 1);
        var ship = game.GetCraft(player);
        var mouth = game.GetPosition(hole.MouthA);
        ship.Position = ship.PreviousPosition = mouth + new Vector2D(100, 0);
        ship.Velocity = game.GetVelocityAt(hole.MouthA, game.TimeS) + new Vector2D(-5, 0);
        game.Step();
        Assert.Same(far, game.StarAt(ship.Position));
        Assert.Contains(game.Events, e => e.Text.Contains("came through the wormhole"));

        var json = SaveGameSerializer.ToJson(game, player);
        Assert.Contains("\"wormholes\"", json);
        Assert.Equal(json, SaveGameSerializer.ToJson(SaveGameSerializer.FromJson(json, TestData.Catalog()).Sector, player));

        // A second one, anchored, stays; the first closes after its hour.
        var kept = game.DebugWormhole(home, far, hours: 1);
        Assert.True(game.FoundMega("wormhole_anchor", kept.MouthA).Done);
        game.DebugBuildMega(game.Megas.Last().Id, 2);
        Seconds(game, 3605);
        Assert.DoesNotContain(hole, game.Wormholes);
        Assert.DoesNotContain(game.Bodies, b => b.Id == hole.MouthA);
        Assert.Contains(kept, game.Wormholes);
        Assert.True(kept.Anchored);
    }
}
