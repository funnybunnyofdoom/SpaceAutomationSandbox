using System;
using System.Linq;
using SpaceAutomationSandbox.Construction;
using SpaceAutomationSandbox.Save;
using Xunit;

namespace SpaceAutomationSandbox.Simulation.Tests;

/// <summary>Warping a whole world to another star system (#132).</summary>
public sealed class WorldWarpTests
{
    private static readonly PartCatalog Catalog = TestData.Catalog();

    private static readonly ShipDesign Drivers = new("drivers", "Mass driver base", new[]
    {
        new DesignCell(new GridPos(-1, 0), "mass_driver"), new DesignCell(new GridPos(0, 0), "mass_driver"), new DesignCell(new GridPos(1, 0), "mass_driver"),
        new DesignCell(new GridPos(0, -1), "battery"), new DesignCell(new GridPos(-1, 1), "foundation"), new DesignCell(new GridPos(0, 1), "foundation"), new DesignCell(new GridPos(1, 1), "foundation"),
    });

    /// <summary>
    /// Two star systems made for the test: star S1 with world A (planet) and a 40 m rock W round it, W with a pebble moon; star S2 far off with
    /// planet B. Everything researched, a finished World warp engine round W and mass drivers on it.
    /// </summary>
    private static (SectorState Sector, CelestialBodyState W, CelestialBodyState Pebble, CelestialBodyState S2, CraftState Base) Game(bool engine = true)
    {
        var sector = new SectorState(11) { Parts = Catalog };
        sector.DebugUnlockAllResearch();
        CelestialBodyState Add(string name, BodyKind kind, double radius, double density, bool mineable, CircularOrbit? orbit)
        {
            var body = new CelestialBodyState(sector.AllocateBodyId(), name, kind, Math.Round(CelestialBodyState.MassFromRadius(radius, density)), density, mineable, orbit);
            sector.AddBody(body);
            return body;
        }
        var s1 = Add("S1", BodyKind.Star, 30_000, 1400, false, null);
        Add("A", BodyKind.Planet, 3_000, 5500, false, new CircularOrbit(s1.Id, 500_000, 300_000, 0));
        var w = Add("W", BodyKind.Asteroid, 40, 2500, true, new CircularOrbit(s1.Id, 800_000, 400_000, 1));
        var pebble = Add("Pebble", BodyKind.Asteroid, 10, 2500, true, new CircularOrbit(w.Id, 600, 900, 0));
        var s2 = Add("S2", BodyKind.Star, 30_000, 1400, false, new CircularOrbit(s1.Id, SectorGenerator.SystemSpacingM, 1e18, 0));
        Add("B", BodyKind.Planet, 3_000, 5500, false, new CircularOrbit(s2.Id, 500_000, 300_000, 2));
        var station = new CraftState(sector.AllocateCraftId(), "Drivers", Drivers, Drivers.ComputeStats(Catalog), sector.GetPosition(w.Id), 0);
        sector.AddCraft(station);
        sector.RestoreLanding(station.Id, w.Id, new Vector2D(0, -(w.RadiusM + 6)));
        sector.SetAnchoredForTest(station.Id);
        if (engine)
        {
            Assert.True(sector.FoundMega("world_engine", w.Id).Done);
            sector.DebugBuildMega(sector.Megas[0].Id, 3);
        }
        return (sector, w, pebble, s2, station);
    }

    private static void Powered(SectorState sector, CraftState station, long ticks)
    {
        for (var i = 0; i < ticks; i++) { station.StoredEnergyKJ = station.Stats.EnergyCapacityKJ; sector.Step(); }
    }

    [Fact]
    public void A_world_charges_then_jumps_with_everything_on_it_and_round_it()
    {
        var (sector, w, pebble, s2, station) = Game();
        var hub = sector.GetCraft(sector.Megas[0].HubId);
        sector.GetCraft(hub.Id).Inventory.Add("electronics", 10_000); // upkeep
        var plan = sector.PlanMove(w.Id, 1_200_000, s2.Id);
        Assert.True(plan.CanStart, string.Join("; ", plan.Problems));
        Assert.Equal(SectorState.WarpChargeMinH * 3600, plan.Seconds); // a small world: the shortest charge
        var total = sector.ComputeMassLedger().TotalKg;
        var mass = w.WholeMassKg;
        Assert.True(sector.StartMove(w.Id, 1_200_000, s2.Id).Done);
        var move = sector.Moves[w.Id];
        Assert.True(move.IsWarp);
        Powered(sector, station, (move.EndTick - sector.Tick) / 2);
        var json = SaveGameSerializer.ToJson(sector, CraftId.None);
        Assert.Contains("warpStarId", json);
        Assert.Equal(json, SaveGameSerializer.ToJson(SaveGameSerializer.FromJson(json, Catalog).Sector, CraftId.None));
        Powered(sector, station, move.EndTick - sector.Tick + 2);

        Assert.Empty(sector.Moves);
        Assert.Equal(s2.Id, w.Orbit!.Parent);
        Assert.Equal(1_200_000, w.Orbit.RadiusM, 3);
        Assert.Same(s2, sector.StarOf(w.Id));
        Assert.Same(s2, sector.StarOf(pebble.Id)); // its moon came along
        Assert.True(station.Position.DistanceTo(sector.GetPosition(w.Id)) < w.RadiusM + 50); // so did what's on it
        Assert.True(hub.Position.DistanceTo(sector.GetPosition(w.Id)) < 10_000); // and round it
        Assert.Equal(mass - plan.ReactionKg, w.WholeMassKg);
        Assert.Equal(total, sector.ComputeMassLedger().TotalKg);
        Assert.Contains(sector.Events, e => e.Text.Contains("warped from S1 to S2"));
    }

    [Fact]
    public void It_needs_research_an_engine_drivers_and_a_clear_orbit()
    {
        var (sector, w, _, s2, _) = Game(engine: false);
        Assert.Contains(sector.PlanMove(w.Id, 1_200_000, s2.Id).Problems, p => p.Contains("World warp engine"));
        var (s, w2, _, s22, _) = Game();
        Assert.Contains(s.PlanMove(w2.Id, 500_000, s22.Id).Problems, p => p.Contains("near B"));
        Assert.Contains(s.PlanMove(w2.Id, 40_000, s22.Id).Problems, p => p.Contains("Too close"));
        Assert.Equal(new[] { s22.Id }, s.WarpTargets(w2.Id).Select(t => t.Id));

        // Home can go too (the creator's choice).
        var game = TestData.NewGame().Sector;
        game.DebugUnlockAllResearch();
        var (other, _) = SectorGenerator.GenerateSystem(game, 1);
        var home = SectorGenerator.HomePlanet(game);
        Assert.True(game.FoundMega("world_engine", home.Id).Done);
        game.DebugBuildMega(game.Megas.Last().Id, 3);
        var problems = game.PlanMove(home.Id, 1_500_000, other.Id).Problems;
        Assert.DoesNotContain(problems, p => p.Contains("Only planets"));
        Assert.Contains(problems, p => p.Contains("Anchor mass drivers"));
    }

    [Fact]
    public void Without_power_it_is_called_off_and_civilizations_are_outraged()
    {
        var (sector, w, _, s2, station) = Game();
        var there = sector.MeetCivilization(s2, cultureId: "pacifist", baseline: 0);
        var orbit = w.Orbit;
        Assert.True(sector.StartMove(w.Id, 1_200_000, s2.Id).Done);
        Assert.True(there.Grievance >= SectorState.WarpGrievance);
        Powered(sector, station, 100);
        station.StoredEnergyKJ = 0;
        for (var i = 0; i < 3 && sector.Moves.Count > 0; i++) sector.Step();
        Assert.Empty(sector.Moves);
        Assert.Equal(orbit, w.Orbit); // still where it was
        Assert.Contains(sector.Events, e => e.Text.Contains("called off"));
    }
}
