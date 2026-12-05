using System.Linq;
using SpaceAutomationSandbox.Construction;
using SpaceAutomationSandbox.Save;
using Xunit;

namespace SpaceAutomationSandbox.Simulation.Tests;

/// <summary>Ways back from catastrophe (#202): a lifeboat, Home's emergency kit, aid from friendly civilizations.</summary>
public sealed class RescueTests
{
    private static readonly PartCatalog Catalog = TestData.Catalog();

    private static void Seconds(SectorState s, double seconds) { for (var i = 0; i < seconds * FixedStepClock.TicksPerSecond; i++) s.Step(); }

    [Fact]
    public void The_lifeboat_design_is_a_working_ship()
    {
        Assert.Empty(SectorState.LifeboatDesign.Validate(Catalog, DesignRole.Ship));
        Assert.True(SectorState.LifeboatDesign.ComputeStats(Catalog).TotalThrustN > 0);
    }

    [Fact]
    public void When_the_ship_you_fly_is_destroyed_you_fly_on_in_a_lifeboat()
    {
        var (sector, playerId, _) = TestData.NewGame();
        var ship = sector.GetCraft(playerId);
        var fuel = ship.Inventory[SectorState.FuelMaterial];
        var mass = sector.ComputeMassLedger().TotalKg;
        sector.DebugWreck(playerId);
        var boat = sector.GetCraft(sector.PilotCraftId);
        Assert.NotEqual(playerId, boat.Id);
        Assert.Equal(SectorState.LifeboatDesignId, boat.Design.Id);
        Assert.False(boat.IsWreck);
        Assert.Equal(System.Math.Min(fuel, SectorState.LifeboatFuelKg), boat.Inventory[SectorState.FuelMaterial]);
        Assert.True(boat.Position.DistanceTo(ship.Position) > ship.CollisionRadiusM);
        Assert.True(sector.InTrouble);
        Assert.Equal(mass, sector.ComputeMassLedger().TotalKg);
        Assert.Contains(sector.Events, e => e.Text.Contains("lifeboat"));
    }

    [Fact]
    public void With_no_shipyard_left_Home_sends_one_and_a_ship_but_not_again_at_once()
    {
        var (sector, _, yardId) = TestData.NewGame();
        var mass = sector.ComputeMassLedger().TotalKg;
        sector.DebugWreck(yardId);
        Seconds(sector, 61);
        var yards = sector.Crafts.Where(c => c.IsShipyard && !c.IsWreck).ToList();
        var yard = Assert.Single(yards);
        Assert.Equal("Emergency shipyard", yard.Name);
        Assert.True(yard.Crew > 0);
        Assert.Contains(sector.Crafts, c => c.Name == "Emergency ship");
        Assert.Equal(mass, sector.ComputeMassLedger().TotalKg);
        Assert.False(sector.InTrouble);

        sector.DebugWreck(yard.Id);
        Seconds(sector, 120);
        Assert.DoesNotContain(sector.Crafts, c => c.IsShipyard && !c.IsWreck); // Home needs a while before it can again
        Assert.True(sector.NextKitTick > sector.Tick);
    }

    [Fact]
    public void A_friendly_civilization_sends_aid_in_trouble_and_saves_when_it_can_again()
    {
        var (sector, playerId, yardId) = TestData.NewGame();
        var friend = sector.MeetCivilization(sector.Stars[0], baseline: 90);
        Assert.Equal(Disposition.Friendly, friend.Disposition);
        var mass = sector.ComputeMassLedger().TotalKg;
        sector.DebugWreck(playerId); // flying a lifeboat: in trouble, though the shipyard stands
        Seconds(sector, 61);
        var yard = sector.GetCraft(yardId);
        Assert.Contains(sector.Events, e => e.Text.Contains(friend.Name) && e.Text.Contains("aid"));
        Assert.Equal(mass, sector.ComputeMassLedger().TotalKg);
        Assert.True(sector.NextAidTick > sector.Tick);

        var json = SaveGameSerializer.ToJson(sector, sector.PilotCraftId);
        Assert.Contains("nextAidTick", json);
        var loaded = SaveGameSerializer.FromJson(json, Catalog).Sector;
        Assert.Equal(sector.NextAidTick, loaded.NextAidTick);
        Assert.Equal(json, SaveGameSerializer.ToJson(loaded, loaded.PilotCraftId));
        Assert.True(yard.Inventory["electronics"] > 0);
    }
}
