using System;
using System.Linq;
using SpaceAutomationSandbox.Construction;
using SpaceAutomationSandbox.Save;
using Xunit;

namespace SpaceAutomationSandbox.Simulation.Tests;

/// <summary>#3 repairs and servicing; #4 survey jobs (automated scouts).</summary>
public class ServiceTests
{
    private static readonly PartCatalog Catalog = TestData.Catalog();
    private const int TicksPerMinute = 60 * FixedStepClock.TicksPerSecond;
    private static readonly GridPos Drill = new(0, -3);
    private static readonly GridPos LeftThruster = new(-1, 1);

    private static (SectorState Sector, CraftState Station) RobotStation()
    {
        var sector = TestData.NewGame().Sector;
        var cells = Enumerable.Range(0, 17).Select(i => new DesignCell(new GridPos(i, 0),
            i switch { 0 => "fabricator", 1 => "robot_bay", 2 => "battery", 3 => "cargo", _ => "hull" })).ToArray();
        var design = new ShipDesign("repair_test", "Station", cells);
        var station = new CraftState(sector.AllocateCraftId(), "Station", design, design.ComputeStats(Catalog),
            sector.GetPosition(sector.Stars[0].Id) + new Vector2D(0, -3_100_000), 0) { LegacyFreePower = true };
        sector.AddCraft(station);
        return (sector, station);
    }

    [Fact]
    public void Stranded_station_recovers_robots_first_then_resumes_normal_repairs()
    {
        var (sector, station) = RobotStation();
        var bay = new GridPos(1, 0);
        sector.DebugDamagePart(station.Id, new GridPos(0, 0), 0.8);
        sector.DebugDamagePart(station.Id, bay, 0.4);
        sector.Step();
        Assert.False(SectorState.Operational(station));
        Assert.Contains("Emergency", station.RepairStatus);
        Assert.True(RunUntil(sector, () => SectorState.Operational(station), 2 * TicksPerMinute));
        Assert.Equal(0.8, station.PartHealth[new GridPos(0, 0)]);
        Assert.InRange(station.PartHealth[bay], 0.49, 0.51);
        Assert.True(station.RepairProgressKg > 0);
        foreach (var id in new[] { "fabricator", "robot_bay" })
            foreach (var (material, kg) in Catalog.Get(id).Bill.ToWholeKg()) station.Inventory.Add(material, kg);
        var mass = sector.ComputeMassLedger().TotalKg;
        Assert.True(RunUntil(sector, () => !SectorState.NeedsRepair(station), TicksPerMinute));
        Assert.Equal(mass, sector.ComputeMassLedger().TotalKg);
    }

    [Fact]
    public void Unpowered_station_mends_in_place_without_stock_but_a_ship_does_not()
    {
        var (sector, station) = RobotStation();
        station.LegacyFreePower = false;
        station.StoredEnergyKJ = 0;
        var ship = sector.Crafts.First(c => c.Stats.TotalThrustN > 0 && !c.IsOnRails);
        var hull = new GridPos(4, 0);
        sector.DebugDamagePart(station.Id, hull, 0.99);
        sector.DebugDamagePart(ship.Id, LeftThruster, 0.99);
        var mass = sector.ComputeMassLedger().TotalKg;
        Assert.True(RunUntil(sector, () => !SectorState.NeedsRepair(station), 7 * FixedStepClock.TicksPerSecond));
        Assert.Equal(0.99, ship.PartHealth[LeftThruster]);
        Assert.Equal(mass, sector.ComputeMassLedger().TotalKg);
    }

    [Fact]
    public void Emergency_rebuild_requires_stock_and_survives_save_load()
    {
        var (sector, station) = RobotStation();
        sector.DebugDamagePart(station.Id, new GridPos(1, 0), 0);
        sector.Step();
        Assert.Equal(0, station.RepairProgressKg);
        foreach (var (material, kg) in Catalog.Get("robot_bay").Bill.ToWholeKg()) station.Inventory.Add(material, kg);
        var mass = sector.ComputeMassLedger().TotalKg;
        sector.Step();
        Assert.True(station.RepairProgressKg > 0);
        var loaded = SaveGameSerializer.FromJson(SaveGameSerializer.ToJson(sector, CraftId.None), Catalog).Sector;
        var restored = loaded.GetCraft(station.Id);
        Assert.Equal(station.RepairProgressKg, restored.RepairProgressKg);
        Assert.True(RunUntil(loaded, () => !SectorState.NeedsRepair(restored), 11 * TicksPerMinute));
        Assert.Equal(mass, loaded.ComputeMassLedger().TotalKg);
    }

    private static (SectorState Sector, CraftState Ship, CraftState Yard) Docked()
    {
        var game = TestData.NewGame();
        var sector = game.Sector;
        var yard = sector.GetCraft(game.ShipyardId);
        var ship = sector.GetCraft(game.PlayerCraftId);
        ship.Position = sector.BerthPosition(yard, 0, ship.CollisionRadiusM, yard.Position);
        ship.Velocity = yard.Velocity;
        Assert.True(sector.TryDock(ship.Id).Done);
        return (sector, ship, yard);
    }

    private static bool RunUntil(SectorState sector, Func<bool> done, int maxTicks)
    {
        for (var i = 0; i < maxTicks; i++)
        {
            if (done()) return true;
            sector.Step();
        }
        return done();
    }

    [Fact]
    public void DockedAtAShipyard_DamageIsRepaired_ForItsShareOfTheMaterials()
    {
        var (sector, ship, yard) = Docked();
        var massBefore = sector.ComputeMassLedger().TotalKg;
        sector.DebugDamagePart(ship.Id, LeftThruster, 0.4);
        var thrustDamaged = ship.Stats.TotalThrustN;
        var bill = Catalog.Get(ship.Design.Cells.First(c => c.Pos == LeftThruster).PartId).Bill.ToWholeKg();
        var stockBefore = bill.Keys.ToDictionary(m => m, m => yard.Inventory[m]);

        Assert.True(RunUntil(sector, () => !SectorState.NeedsRepair(ship), 10 * TicksPerMinute), ship.RepairStatus);

        Assert.True(ship.Stats.TotalThrustN > thrustDamaged);
        foreach (var (material, kg) in bill)
            Assert.Equal((long)Math.Ceiling(kg * 0.6 - 1e-9), stockBefore[material] - yard.Inventory[material]);
        Assert.Equal(massBefore, sector.ComputeMassLedger().TotalKg); // the worn material is counted as consumed
    }

    [Fact]
    public void BrokenOffPart_IsRebuilt_AtFullCost_AndTheCraftIsWholeAgain()
    {
        var (sector, ship, yard) = Docked();
        var cells = ship.Design.Cells.Count;
        var massBefore = sector.ComputeMassLedger().TotalKg;
        sector.DebugDamagePart(ship.Id, Drill, 0);
        Assert.Equal(cells - 1, ship.Design.Cells.Count);
        Assert.Equal(1, SectorState.MissingParts(ship));
        Assert.Equal(0, ship.Stats.MiningRateKgPerS);
        Assert.Equal(massBefore, sector.ComputeMassLedger().TotalKg); // the drill is debris now

        Assert.True(RunUntil(sector, () => !SectorState.NeedsRepair(ship), 20 * TicksPerMinute), ship.RepairStatus);

        Assert.Equal(cells, ship.Design.Cells.Count);
        Assert.Null(ship.IntactDesign);
        Assert.True(ship.Stats.MiningRateKgPerS > 0);
        Assert.True(ship.IsDocked && ship.DockedToCraftId == yard.Id);
        Assert.Equal(massBefore, sector.ComputeMassLedger().TotalKg);
    }

    [Fact]
    public void WithoutMaterials_TheRepairWaits_AndSaysWhatIsMissing()
    {
        var (sector, ship, yard) = Docked();
        sector.DebugDamagePart(ship.Id, Drill, 0);
        var bill = Catalog.Get("drill").Bill.ToWholeKg();
        foreach (var material in bill.Keys) yard.Inventory.TryRemove(new System.Collections.Generic.Dictionary<string, long> { [material] = yard.Inventory[material] });

        for (var i = 0; i < 10 * TicksPerMinute; i++) sector.Step();

        Assert.Equal(1, SectorState.MissingParts(ship));
        Assert.StartsWith("waiting:", ship.RepairStatus);
        Assert.Contains(bill.Keys.First(), ship.RepairStatus);
    }

    [Fact]
    public void AutomatedMiner_GoesForRepairs_ThenCarriesOn()
    {
        var game = TestData.NewGame();
        var sector = game.Sector;
        var yard = sector.GetCraft(game.ShipyardId);
        var rock = TestData.HomeRocks(sector)[0];
        var design = TestData.StarterShip();
        var miner = new CraftState(sector.AllocateCraftId(), "M", design, design.ComputeStats(Catalog), yard.Position + new Vector2D(300, -300), 0)
        {
            Velocity = yard.Velocity,
        };
        sector.AddCraft(miner);
        var job = new MiningJob(rock.Id, rock.DepositsKg.Keys.First(), yard.Id, 0.25);
        Assert.True(sector.StartJob(miner.Id, job).Done);
        sector.DebugDamagePart(miner.Id, LeftThruster, 0.3);
        var massBefore = sector.ComputeMassLedger().TotalKg;

        var sawStatus = false;
        Assert.True(RunUntil(sector, () =>
        {
            sawStatus |= job.Status.Contains("repairs at " + yard.Name);
            return !SectorState.NeedsRepair(miner);
        }, 20 * TicksPerMinute), job.Status);
        Assert.True(sawStatus);
        Assert.True(miner.ServiceAt.IsNone || SectorState.NeedsRepair(miner) == false);

        // Back to work: it completes a mining cycle.
        Assert.True(RunUntil(sector, () => job.CompletedCycles >= 1, 60 * TicksPerMinute), job.Status);
        Assert.Equal(massBefore, sector.ComputeMassLedger().TotalKg);
    }

    [Fact]
    public void LightDamage_DoesntInterruptTheJob()
    {
        var game = TestData.NewGame();
        var sector = game.Sector;
        var yard = sector.GetCraft(game.ShipyardId);
        var rock = TestData.HomeRocks(sector)[0];
        var design = TestData.StarterShip();
        var miner = new CraftState(sector.AllocateCraftId(), "M", design, design.ComputeStats(Catalog), yard.Position + new Vector2D(300, -300), 0)
        {
            Velocity = yard.Velocity,
        };
        sector.AddCraft(miner);
        Assert.True(sector.StartJob(miner.Id, new MiningJob(rock.Id, rock.DepositsKg.Keys.First(), yard.Id, 0.25)).Done);
        sector.DebugDamagePart(miner.Id, LeftThruster, 0.8);
        for (var i = 0; i < TicksPerMinute; i++)
        {
            sector.Step();
            Assert.True(miner.ServiceAt.IsNone);
        }
    }

    [Fact]
    public void Scout_SurveysBodies_SoJobsCanUseThem()
    {
        var game = TestData.NewGame(surveyAll: false);
        var sector = game.Sector;
        var yard = sector.GetCraft(game.ShipyardId);
        var design = TestData.StarterShip();
        var scout = new CraftState(sector.AllocateCraftId(), "Scout", design, design.ComputeStats(Catalog), yard.Position + new Vector2D(300, -300), 0)
        {
            Velocity = yard.Velocity,
        };
        sector.AddCraft(scout);
        sector.PilotCraftId = CraftId.None; // nobody visits anything: only the scout surveys
        var rocks = TestData.HomeRocks(sector);
        Assert.All(rocks, r => Assert.False(r.Surveyed));
        var job = new SurveyJob();
        Assert.True(sector.StartJob(scout.Id, job).Done);

        Assert.True(RunUntil(sector, () => rocks.All(r => r.Surveyed), 60 * TicksPerMinute), job.Status);
        Assert.True(job.CompletedCycles >= rocks.Count);

        // A miner can now work a rock nobody piloted to.
        var miner = new CraftState(sector.AllocateCraftId(), "M", design, design.ComputeStats(Catalog), yard.Position + new Vector2D(600, -300), 0)
        {
            Velocity = yard.Velocity,
        };
        sector.AddCraft(miner);
        Assert.True(sector.StartJob(miner.Id, new MiningJob(rocks[0].Id, rocks[0].DepositsKg.Keys.First(), yard.Id, 0.25)).Done);
    }

    [Fact]
    public void Scout_WithNothingLeft_WaitsWithAReason()
    {
        var game = TestData.NewGame(); // everything surveyed
        var sector = game.Sector;
        var ship = sector.GetCraft(game.PlayerCraftId);
        var job = new SurveyJob();
        Assert.True(sector.StartJob(ship.Id, job).Done);
        sector.Step();
        Assert.Equal(SurveyJobState.Waiting, job.State);
        Assert.Contains("every body", job.Status);
    }

    [Fact]
    public void SaveLoad_MidRepair_AndScouting_ContinuesExactly()
    {
        SectorState Make()
        {
            var (sector, ship, _) = Docked();
            sector.DebugDamagePart(ship.Id, Drill, 0);
            sector.DebugDamagePart(ship.Id, LeftThruster, 0.4);
            var design = TestData.StarterShip();
            var yard = sector.Crafts.First(c => c.IsShipyard);
            var scout = new CraftState(sector.AllocateCraftId(), "Scout", design, design.ComputeStats(Catalog), yard.Position + new Vector2D(300, -300), 0)
            {
                Velocity = yard.Velocity,
            };
            sector.AddCraft(scout);
            foreach (var body in sector.Bodies.Where(b => b.IsMineable)) body.Surveyed = false;
            sector.StartJob(scout.Id, new SurveyJob());
            return sector;
        }
        var reference = Make();
        var sector = Make();
        var ship = sector.GetCraft(sector.PilotCraftId);
        // Save while the broken-off drill is being rebuilt.
        for (var i = 0; i < 2 * TicksPerMinute && !(SectorState.MissingParts(ship) == 1 && ship.PartHealth.Count == 0 && ship.RepairProgressKg > 0); i++)
        {
            reference.Step();
            sector.Step();
        }
        Assert.True(SectorState.NeedsRepair(ship) && ship.RepairProgressKg > 0, $"needs {SectorState.NeedsRepair(ship)} progress {ship.RepairProgressKg} docked {ship.DockedToCraftId} status {ship.RepairStatus} damaged {ship.PartHealth.Count} missing {SectorState.MissingParts(ship)}");

        var json = SaveGameSerializer.ToJson(sector, sector.PilotCraftId);
        Assert.Contains("\"intactDesign\"", json);
        Assert.Contains("\"survey\"", json);
        var loaded = SaveGameSerializer.FromJson(json, Catalog).Sector;
        for (var i = 0; i < 5 * TicksPerMinute; i++) { reference.Step(); loaded.Step(); }

        Assert.Equal(SaveGameSerializer.ToJson(reference, reference.PilotCraftId), SaveGameSerializer.ToJson(loaded, loaded.PilotCraftId));
    }
}
