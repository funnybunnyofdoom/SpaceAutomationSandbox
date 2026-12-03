using System.Linq;
using SpaceAutomationSandbox.Construction;
using SpaceAutomationSandbox.Save;
using Xunit;

namespace SpaceAutomationSandbox.Simulation.Tests;

/// <summary>Boarding and capturing ships (#194).</summary>
public sealed class BoardingTests
{
    private static readonly PartCatalog Catalog = TestData.Catalog();

    private static string Json(SectorState sector) => SaveGameSerializer.ToJson(sector, sector.PilotCraftId);

    private static void ShootOffWeapons(SectorState sector, CraftState craft)
    {
        for (var guard = 0; guard < 50; guard++)
        {
            var index = craft.Design.Cells.ToList().FindIndex(c => Catalog.Get(c.PartId).Weapon is not null);
            if (index < 0) return;
            sector.DebugHit(craft.Id, index, 1_000);
        }
    }

    [Fact]
    public void A_disabled_raider_can_be_boarded_and_taken_or_the_boarders_beaten_back()
    {
        var (sector, _, far, star, ship) = FactionTests.OpenedSystem();
        var faction = sector.MeetCivilization(star, cultureId: "pacifist", baseline: -80);
        sector.StartRaid(faction, far, 1);
        var raider = sector.Crafts.Single(c => c.FactionId == faction.Id && !c.IsPatrol && !c.IsTradeStation);
        sector.PilotCraftId = ship.Id;
        sector.TryUndock(ship.Id);
        ship.Position = raider.Position + new Vector2D(ship.CollisionRadiusM + raider.CollisionRadiusM + 50, 0);
        ship.Velocity = raider.Velocity;
        ship.Crew = ship.Stats.CrewRequired + 4;

        Assert.False(sector.IsDisabled(raider));
        Assert.Contains("disabled first", sector.BoardBlocker(ship, raider));
        ShootOffWeapons(sector, raider);
        Assert.False(raider.IsWreck);
        Assert.True(sector.IsDisabled(raider));
        Assert.Null(sector.BoardBlocker(ship, raider));
        Assert.False(sector.IsDisabled(far)); // a gate isn't boarded

        var mass = sector.ComputeMassLedger().TotalKg;
        faction.Grievance = 20;
        var tries = 0;
        while (!SectorState.IsPlayers(raider) && tries++ < 30)
        {
            ship.Crew = ship.Stats.CrewRequired + 4;
            var result = sector.Board(ship.Id, raider.Id);
            Assert.True(result.Done, result.Message);
            if (!SectorState.IsPlayers(raider)) Assert.Equal(ship.Stats.CrewRequired + 2, ship.Crew); // beaten back: half of 4 lost
            sector.Step();
        }
        Assert.True(SectorState.IsPlayers(raider));
        Assert.Equal(15, faction.Grievance, 3);
        Assert.False(sector.IsEnemy(raider));
        Assert.Equal(mass, sector.ComputeMassLedger().TotalKg);
        Assert.Contains("isn't an enemy ship", sector.BoardBlocker(ship, raider));
        var json = Json(sector);
        Assert.Equal(json, Json(SaveGameSerializer.FromJson(json, Catalog).Sector));
    }

    [Fact]
    public void Boarding_needs_spare_crew_and_to_be_close()
    {
        var (sector, _, far, star, ship) = FactionTests.OpenedSystem();
        var faction = sector.MeetCivilization(star, cultureId: "pacifist", baseline: -80);
        sector.StartRaid(faction, far, 1);
        var raider = sector.Crafts.Single(c => c.FactionId == faction.Id && !c.IsPatrol && !c.IsTradeStation);
        ShootOffWeapons(sector, raider);
        sector.TryUndock(ship.Id);
        ship.Crew = ship.Stats.CrewRequired;
        Assert.Contains("no spare crew", sector.BoardBlocker(ship, raider));
        ship.Crew = ship.Stats.CrewRequired + 3;
        Assert.Contains("Come within", sector.BoardBlocker(ship, raider));
        Assert.False(sector.Board(ship.Id, raider.Id).Done);
        Assert.Equal(3.0 / (3 + SectorState.Defenders(raider)), SectorState.BoardChance(ship, raider), 6);
    }
}
