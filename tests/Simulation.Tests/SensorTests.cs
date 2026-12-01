using System.Linq;
using SpaceAutomationSandbox.Construction;
using Xunit;

namespace SpaceAutomationSandbox.Simulation.Tests;

/// <summary>Sensor arrays (#172): a craft surveys from as far as its best sensor reaches; 2 km without one.</summary>
public class SensorTests
{
    private static readonly PartCatalog Catalog = TestData.Catalog();

    /// <summary>The starter ship with these parts added beside it.</summary>
    private static ShipDesign WithParts(params string[] parts)
    {
        var design = TestData.StarterShip();
        var right = design.Cells.Max(c => c.Pos.X);
        var cells = design.Cells.Concat(parts.Select((p, i) => new DesignCell(new GridPos(right + 1 + i, design.Cells[0].Pos.Y), p, 0)));
        return new ShipDesign("test", "Test", cells);
    }

    [Theory]
    [InlineData(new string[0], 2_000)]
    [InlineData(new[] { "sensor" }, 5_000)]
    [InlineData(new[] { "sensor_mk2" }, 10_000)]
    [InlineData(new[] { "sensor_mk3" }, 20_000)]
    [InlineData(new[] { "sensor_mk4", "sensor_mk2", "sensor" }, 50_000)] // the best counts: they don't add up
    public void The_best_sensor_aboard_sets_the_range(string[] parts, double rangeM)
    {
        var design = WithParts(parts);
        var craft = new CraftState(new CraftId(1), "Ship", design, design.ComputeStats(Catalog), Vector2D.Zero, 0);
        Assert.Equal(rangeM, SectorState.SurveyRangeOf(craft));
    }

    [Fact]
    public void A_broken_sensor_doesnt_count()
    {
        var design = WithParts("sensor_mk3");
        var at = design.Cells.Single(c => c.PartId == "sensor_mk3").Pos;
        var stats = design.ComputeStats(Catalog, new System.Collections.Generic.Dictionary<GridPos, double> { [at] = 0 });
        Assert.Equal(0, stats.SurveyRangeM);
    }

    [Fact]
    public void The_ship_you_fly_surveys_from_its_sensors_range()
    {
        var sector = TestData.NewGame(surveyAll: false).Sector;
        var rock = sector.Bodies.Single(b => b.Name == "Rock-2");
        var design = WithParts("sensor_mk3");
        var ship = new CraftState(sector.AllocateCraftId(), "Scout", design, design.ComputeStats(Catalog), Vector2D.Zero, 0);
        sector.AddCraft(ship);
        sector.PilotCraftId = ship.Id;
        ship.Position = sector.GetPosition(rock.Id) + new Vector2D(0, -(rock.RadiusM + 19_000));
        ship.Velocity = sector.GetVelocityAt(rock.Id, sector.TimeS);
        sector.Step();
        Assert.True(rock.AnySiteSurveyed);

        var plain = TestData.NewGame(surveyAll: false);
        var rock2 = plain.Sector.Bodies.Single(b => b.Name == "Rock-2");
        var pilot = plain.Sector.GetCraft(plain.PlayerCraftId);
        pilot.RailOrbit = null;
        pilot.Position = plain.Sector.GetPosition(rock2.Id) + new Vector2D(0, -(rock2.RadiusM + 19_000));
        plain.Sector.Step();
        Assert.False(rock2.AnySiteSurveyed); // without a sensor, 19 km is too far
    }

    [Fact]
    public void Sensors_research_like_other_tiers()
    {
        var research = Catalog.Research;
        Assert.Null(research.TechFor("sensor"));
        Assert.Equal("sensors", research.TechFor("sensor_mk2")!.Id);
        Assert.Equal("advanced_sensors", research.TechFor("sensor_mk3")!.Id);
        Assert.Equal("exotic_sensors", research.TechFor("sensor_mk4")!.Id);
        Assert.Contains("Survey range", string.Join("\n", PartTiers.Compare(Catalog.Get("sensor"), Catalog.Get("sensor_mk2"))));
        Assert.Contains(PartFacts.Of(Catalog.Get("sensor_mk4"), TestData.Materials()), f => f.Text.Contains("50 km"));
    }
}
