using System.Linq;
using SpaceAutomationSandbox.Construction;
using SpaceAutomationSandbox.Save;
using Xunit;

namespace SpaceAutomationSandbox.Simulation.Tests;

/// <summary>Generation ships (#195).</summary>
public sealed class GenerationShipTests
{
    private static readonly PartCatalog Catalog = TestData.Catalog();

    private static string Json(SectorState sector) => SaveGameSerializer.ToJson(sector, sector.PilotCraftId);

    private static CraftState Ark(SectorState sector, int drives = 1, params string[] extra)
    {
        var cells = TestData.StarterShip().Cells.ToList();
        var y = cells.Max(c => c.Pos.Y) + 1;
        var parts = Enumerable.Repeat("generation_drive", drives).Concat(extra).ToList();
        for (var i = 0; i < parts.Count; i++) cells.Add(new DesignCell(new GridPos(i % 5 - 2, y + i / 5), parts[i]));
        var design = new ShipDesign("ark", "Ark", cells);
        var home = SectorGenerator.HomePlanet(sector);
        var craft = new CraftState(sector.AllocateCraftId(), "Ark", design, design.ComputeStats(Catalog), sector.GetPosition(home.Id) + new Vector2D(0, -(home.RadiusM + 40_000)), 0);
        sector.AddCraft(craft);
        return craft;
    }

    [Fact]
    public void A_generation_ship_needs_no_research_and_opens_a_new_star_two_hours_away()
    {
        var (sector, _, _) = TestData.NewGame();
        Assert.True(sector.IsPartUnlocked("generation_drive"));
        var ark = Ark(sector);
        Assert.Null(sector.VoyageBlocker(ark));
        var mass = sector.ComputeMassLedger().TotalKg;
        var stars = sector.Stars.Count;
        var sent = sector.StartVoyage(ark.Id);
        Assert.True(sent.Done, sent.Message);
        Assert.Equal(stars + 1, sector.Stars.Count);
        var star = sector.Stars[^1];
        Assert.NotNull(sector.VoyageBlocker(ark)); // one way: it can't be sent again (or turned) on the way
        Assert.False(sector.StartVoyage(ark.Id).Done);

        // Saved half way, it continues exactly.
        var half = (long)(SectorState.VoyageHours * 3600 * FixedStepClock.TicksPerSecond / 2);
        for (var i = 0; i < half; i++) sector.Step();
        Assert.NotNull(ark.Transit);
        var json = Json(sector);
        Assert.Contains("\"voyage\": true", json);
        var loaded = SaveGameSerializer.FromJson(json, Catalog).Sector;
        Assert.Equal(json, Json(loaded));
        for (var i = 0; i < half + 40; i++) { sector.Step(); loaded.Step(); }
        Assert.Equal(Json(sector), Json(loaded));

        // It arrives in orbit round the new system's planet, a station there.
        Assert.Null(ark.Transit);
        Assert.True(ark.IsOnRails);
        Assert.Equal(star.Id, sector.StarAt(ark.Position)!.Id);
        Assert.Equal(mass, sector.ComputeMassLedger().TotalKg);
    }

    [Fact]
    public void A_heavy_craft_needs_a_drive_per_400_tonnes()
    {
        var (sector, _, _) = TestData.NewGame();
        var ark = Ark(sector, 1);
        ark.Inventory.Add("metal", 500_000);
        Assert.Contains("needs 2 generation drives", sector.VoyageBlocker(ark));
        Assert.False(sector.StartVoyage(ark.Id).Done);
        Assert.Single(sector.Stars);
    }

    [Fact]
    public void A_new_gate_can_be_aimed_at_a_system_a_generation_ship_opened()
    {
        var game = TestData.NewGame();
        var sector = game.Sector;
        var ark = Ark(sector);
        Assert.True(sector.StartVoyage(ark.Id).Done);
        var star = sector.Stars[^1];
        sector.DebugUnlockAllResearch();
        var gate = FactionTests.DeployGate(sector, sector.GetCraft(game.ShipyardId));
        Assert.Contains(sector.GateAimChoices(gate), s => s.Id == star.Id);
        Assert.True(sector.SetGateAim(gate.Id, star.Id).Done);
        var json = Json(sector);
        Assert.Equal(json, Json(SaveGameSerializer.FromJson(json, Catalog).Sector));

        // A ship docked at the gate jumps: the gate's twin is built in the ark's system, and no other system opens.
        var design = TestData.StarterShip();
        var ship = new CraftState(sector.AllocateCraftId(), "Ship", design, design.ComputeStats(Catalog), gate.Position, 0);
        sector.AddCraft(ship);
        ship.Position = sector.BerthPosition(gate, 0, ship.CollisionRadiusM, gate.Position);
        ship.Velocity = gate.Velocity;
        Assert.True(sector.TryDock(ship.Id).Done);
        var stars = sector.Stars.Count;
        Assert.Contains(star.Name, sector.RequestJump(ship.Id).Message);
        for (var i = 0; i < 30 * FixedStepClock.TicksPerSecond && sector.StarAt(ship.Position)!.Id != star.Id; i++) sector.Step();
        Assert.Equal(star.Id, sector.StarAt(ship.Position)!.Id);
        Assert.Equal(stars, sector.Stars.Count);
        Assert.True(gate.GateAimStarId.IsNone);
        Assert.Empty(sector.GateAimChoices(gate));
    }
}
