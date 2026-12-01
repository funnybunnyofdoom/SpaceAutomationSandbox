using System.Collections.Generic;
using System.Linq;
using SpaceAutomationSandbox.Save;
using Xunit;

namespace SpaceAutomationSandbox.Simulation.Tests;

/// <summary>Ejecting cargo (#175): a cargo pod left beside the craft, from a kit aboard or built from its own stock, placed so it can't hit it.</summary>
public class EjectTests
{
    private const int Second = FixedStepClock.TicksPerSecond;

    /// <summary>A starter ship with some stock, in open space far from every body (or where given).</summary>
    private static (SectorState Sector, CraftState Ship) Game(Vector2D? at = null)
    {
        var sector = TestData.NewGame().Sector;
        var design = TestData.StarterShip();
        var ship = new CraftState(sector.AllocateCraftId(), "Hauler", design, design.ComputeStats(TestData.Catalog()), at ?? new Vector2D(3e6, 3e6), 0);
        sector.AddCraft(ship);
        ship.Inventory.Add(new Dictionary<string, long> { ["metal"] = 5_000, ["electronics"] = 1_000, ["composites"] = 1_000, ["iron_ore"] = 12_000, ["fuel"] = 500 });
        return (sector, ship);
    }

    private static void Run(SectorState sector, double seconds) { for (var i = 0; i < seconds * Second; i++) sector.Step(); }

    private static CraftState Pod(SectorState sector, CraftState ship) => sector.Crafts.Single(c => c.Id != ship.Id && c.Inventory.TotalKg > 0 && c.Stats.TotalThrustN <= 0 && !c.IsShipyard);

    [Fact]
    public void A_pod_is_built_from_its_own_stock_and_holds_everything_but_fuel()
    {
        var (sector, ship) = Game();
        var mass = sector.ComputeMassLedger().TotalKg;
        var result = sector.TryEjectCargo(ship.Id);
        Assert.True(result.Done, result.Message);
        var pod = Pod(sector, ship);
        Assert.StartsWith("Cargo pod", pod.Name);
        Assert.Equal(new[] { "fuel" }, ship.Inventory.Kg.Keys); // only fuel stays
        // The pod (a docking port and a cargo bay: 450 + 1,200 kg metal, 150 kg electronics, 300 kg composites) came out of the stock.
        Assert.Equal(new Dictionary<string, long> { ["composites"] = 700, ["electronics"] = 850, ["iron_ore"] = 12_000, ["metal"] = 3_350 }, pod.Inventory.Kg);
        Assert.Single(pod.Stats.DockingPorts);
        Assert.Equal(mass, sector.ComputeMassLedger().TotalKg);
        Assert.True(pod.Position.DistanceTo(ship.Position) >= pod.CollisionRadiusM + ship.CollisionRadiusM);
        Run(sector, 30);
        Assert.False(SectorState.NeedsRepair(ship)); // never touched
        Assert.False(SectorState.NeedsRepair(pod));
    }

    [Fact]
    public void A_bigger_load_gets_silos()
    {
        var (sector, ship) = Game();
        ship.Inventory.Add("silicate", 300_000);
        Assert.True(sector.TryEjectCargo(ship.Id).Done);
        var pod = Pod(sector, ship);
        Assert.Equal(2, pod.Design.Cells.Count(c => c.PartId == "storage_silo"));
        Assert.True(pod.Stats.CargoCapacityKg >= pod.Inventory.TotalKg);
    }

    [Fact]
    public void One_material_can_be_ejected_and_a_kit_aboard_is_used_first()
    {
        var (sector, ship) = Game();
        var design = SectorState.PodDesign(0);
        var bill = design.ComputeBillOfMaterials(TestData.Catalog()).ToWholeKg();
        sector.RestoreKit(ship.Id, new ConstructionKit(new OrderId(900), "Depot", design, design.ComputeStats(TestData.Catalog()), bill));
        var mass = sector.ComputeMassLedger().TotalKg;
        Assert.True(sector.TryEjectCargo(ship.Id, "iron_ore").Done);
        var pod = Pod(sector, ship);
        Assert.Equal("Depot", pod.Name);
        Assert.Empty(ship.Kits);
        Assert.Equal(new Dictionary<string, long> { ["iron_ore"] = 12_000 }, pod.Inventory.Kg);
        Assert.Equal(5_000, ship.Inventory["metal"]); // nothing else used
        Assert.Equal(mass, sector.ComputeMassLedger().TotalKg);
    }

    [Fact]
    public void Without_a_kit_or_the_materials_it_says_why()
    {
        var (sector, ship) = Game();
        Assert.True(ship.Inventory.TryRemove(new Dictionary<string, long> { ["electronics"] = 1_000 }));
        var result = sector.TryEjectCargo(ship.Id);
        Assert.False(result.Done);
        Assert.Contains("short of", result.Message);
        Assert.Contains("electronics", result.Message.ToLowerInvariant());
        Assert.Contains("Nothing to eject", sector.TryEjectCargo(ship.Id, "silicate").Message.Replace("No silicate aboard.", "Nothing to eject"));
    }

    [Fact]
    public void Near_a_body_it_goes_on_a_free_orbit_and_landed_beside_the_ship()
    {
        var (sector, ship) = Game(Vector2D.Zero);
        var rock = sector.Bodies.Single(b => b.Name == "Rock-2");
        ship.Position = sector.GetPosition(rock.Id) + new Vector2D(0, -(rock.RadiusM + 2_000));
        ship.Velocity = sector.GetVelocityAt(rock.Id, sector.TimeS) + new Vector2D(50, 0); // even moving fast: the pod can't fall
        Assert.True(sector.TryEjectCargo(ship.Id, "iron_ore").Done);
        var pod = Pod(sector, ship);
        Assert.True(pod.IsOnRails);
        Run(sector, 60);
        Assert.False(SectorState.NeedsRepair(ship));

        var (landed, hauler) = Game(Vector2D.Zero);
        var moon = landed.Bodies.Single(b => b.Name == "Moon");
        TestData.LandAt(landed, hauler, moon);
        Run(landed, 1);
        Assert.True(landed.TryEjectCargo(hauler.Id).Done);
        var set = Pod(landed, hauler);
        Assert.True(set.IsLanded);
        Assert.Equal(moon.Id, set.LandedOnBodyId);
    }

    [Fact]
    public void Not_while_docked_and_a_pod_is_saved_like_any_station()
    {
        var game = TestData.NewGame();
        var sector = game.Sector;
        var player = sector.GetCraft(game.PlayerCraftId);
        var yard = sector.GetCraft(game.ShipyardId);
        if (!player.IsDocked) { player.Position = sector.BerthPosition(yard, 0, player.CollisionRadiusM, yard.Position); player.Velocity = yard.Velocity; sector.SetTargetCraft(player.Id, yard.Id); sector.TryDock(player.Id); }
        Assert.True(player.IsDocked);
        player.Inventory.Add("iron_ore", 1_000);
        Assert.Contains("Undock first", sector.TryEjectCargo(player.Id).Message);

        var (s2, ship) = Game();
        Assert.True(s2.TryEjectCargo(ship.Id).Done);
        var json = SaveGameSerializer.ToJson(s2, ship.Id);
        Assert.Equal(json, SaveGameSerializer.ToJson(SaveGameSerializer.FromJson(json, TestData.Catalog()).Sector, ship.Id));
    }

    [Fact]
    public void A_program_step_ejects()
    {
        var (sector, ship) = Game();
        var saved = sector.SaveProgram(0, "Dump ore", new[] { new ProgramStep { Id = 1, Kind = StepKind.Eject, Material = "iron_ore" } }, out var id);
        Assert.True(saved.Done, saved.Message);
        Assert.Equal("Eject iron ore in a cargo pod", sector.Describe(sector.ProgramById(id)!.Steps[0]));
        Assert.True(sector.StartJob(ship.Id, new ProgramJob(id)).Done);
        Run(sector, 2);
        Assert.Equal(0, ship.Inventory["iron_ore"]);
        Assert.Equal(12_000, Pod(sector, ship).Inventory["iron_ore"]);
        Run(sector, 5);
        Assert.Single(sector.Crafts, c => c.Name.StartsWith("Cargo pod")); // once there's none left, the step is done: no empty pods
    }
}
