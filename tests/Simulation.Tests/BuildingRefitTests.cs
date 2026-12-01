using System;
using System.Linq;
using SpaceAutomationSandbox.Construction;
using Xunit;

namespace SpaceAutomationSandbox.Simulation.Tests;

/// <summary>#170: buildings, which can't fly to a shipyard, are refitted where they stand by a yard within reach.</summary>
public class BuildingRefitTests
{
    private static readonly PartCatalog Catalog = TestData.Catalog();

    /// <summary>A craft set down on a body at an angle round it (radians from "up").</summary>
    private static CraftState Landed(SectorState sector, ShipDesign design, string name, CelestialBodyState body, double angle)
    {
        var craft = new CraftState(sector.AllocateCraftId(), name, design, design.ComputeStats(Catalog), Vector2D.Zero, angle);
        sector.AddCraft(craft);
        var offset = new Vector2D(Math.Sin(angle), -Math.Cos(angle)) * (body.RadiusM + craft.CollisionRadiusM + 1);
        craft.Position = craft.PreviousPosition = sector.GetPosition(body.Id) + offset;
        craft.Velocity = sector.GetVelocityAt(body.Id, sector.TimeS);
        sector.RestoreLanding(craft.Id, body.Id, offset);
        return craft;
    }

    [Fact]
    public void A_yard_landed_beside_a_building_refits_it_where_it_stands()
    {
        var game = TestData.NewGame();
        var sector = game.Sector;
        var rock = sector.Bodies.Where(b => b.IsMineable && b.Kind == BodyKind.Asteroid).OrderByDescending(b => b.RadiusM).First();
        var depot = Landed(sector, TestData.SurfaceDepot(), "Depot", rock, 0);
        sector.RestoreAnchored(depot.Id, true);
        var yard = Landed(sector, TestData.StarterShipyard(), "Ground yard", rock, 150 / rock.RadiusM);
        yard.LegacyFreePower = yard.LegacyNoCrew = true;
        yard.Inventory.Add(NewGame.StartingStockKg);
        for (var i = 0; i < 20; i++) sector.Step(); // both settle on the ground
        Assert.True(sector.InYardReach(yard, depot));

        var bigger = new ShipDesign("depot2", "Bigger depot", TestData.SurfaceDepot().Cells.Select(c => c.PartId == "hull" ? c with { PartId = "storage_silo" } : c));
        var mass = sector.ComputeMassLedger().TotalKg;
        var ordered = sector.OrderRefit(yard.Id, depot.Id, bigger);
        Assert.True(ordered.Done, ordered.Message);
        for (var i = 0; i < 20 * 60 * FixedStepClock.TicksPerSecond && depot.YardOrder is not null; i++) sector.Step();
        Assert.Null(depot.YardOrder);
        Assert.Contains(depot.Design.Cells, c => c.PartId == "storage_silo");
        Assert.True(depot.IsLanded && depot.IsAnchored);
        Assert.InRange(sector.SurfaceGap(depot, rock), -0.01, 0.01); // still resting on the ground
        Assert.Equal(mass, sector.ComputeMassLedger().TotalKg);

        var loose = new ShipDesign("depot3", "No foundation", bigger.Cells.Where(c => c.PartId != "foundation"));
        Assert.Contains("foundation", sector.OrderRefit(yard.Id, depot.Id, loose).Message); // it must stay anchored
    }

    [Fact]
    public void A_building_out_of_any_yard_s_reach_says_so()
    {
        var game = TestData.NewGame();
        var sector = game.Sector;
        var rock = sector.Bodies.First(b => b.IsMineable && b.Kind == BodyKind.Asteroid);
        var depot = Landed(sector, TestData.SurfaceDepot(), "Depot", rock, 0);
        sector.RestoreAnchored(depot.Id, true);
        var yard = sector.GetCraft(game.ShipyardId);
        Assert.Contains("must be within", sector.OrderRefit(yard.Id, depot.Id, TestData.SurfaceDepot()).Message);
    }
}
