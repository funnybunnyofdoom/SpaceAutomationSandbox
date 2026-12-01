using System;
using System.Linq;
using SpaceAutomationSandbox.Construction;
using SpaceAutomationSandbox.Save;
using Xunit;

namespace SpaceAutomationSandbox.Simulation.Tests;

/// <summary>Repair jobs (#153): worst-damaged first, restocking at home, through saves.</summary>
public class RepairJobTests
{
    private static readonly PartCatalog Catalog = TestData.Catalog();
    private const int TicksPerMinute = 60 * FixedStepClock.TicksPerSecond;
    private static readonly GridPos LeftThruster = new(-1, 1), Hull = new(-1, -1);

    /// <summary>The starter ship with repair drones in place of its drill.</summary>
    private static ShipDesign Mender()
    {
        var starter = TestData.StarterShip();
        return new ShipDesign("mender", "Mender", starter.Cells.Select(c => c.PartId == "drill" ? c with { PartId = "repair_drones" } : c));
    }

    /// <summary>A craft parked on the yard's own orbit, a little ahead of it.</summary>
    private static CraftState Parked(SectorState sector, CraftState yard, string name, double ahead)
    {
        var design = TestData.StarterShip();
        var craft = new CraftState(sector.AllocateCraftId(), name, design, design.ComputeStats(Catalog), yard.Position, 0);
        sector.AddCraft(craft);
        var rail = yard.RailOrbit!;
        sector.PutOnRails(craft.Id, new CircularOrbit(rail.Parent, rail.RadiusM, rail.PeriodS, rail.PhaseAtZeroRad + ahead / rail.RadiusM));
        return craft;
    }

    private static (SectorState Sector, CraftState Yard, CraftState Mender) Game()
    {
        var game = TestData.NewGame();
        var sector = game.Sector;
        var yard = sector.GetCraft(game.ShipyardId);
        yard.Inventory.Add(NewGame.StartingStockKg);
        var design = Mender();
        var mender = new CraftState(sector.AllocateCraftId(), "Mender", design, design.ComputeStats(Catalog), yard.Position + new Vector2D(400, -300), 0) { Velocity = yard.Velocity };
        sector.AddCraft(mender);
        return (sector, yard, mender);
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
    public void It_restocks_at_home_then_mends_the_worst_damaged_first_then_the_next()
    {
        var (sector, yard, mender) = Game();
        var light = Parked(sector, yard, "Scratched", 1_500);
        var bad = Parked(sector, yard, "Battered", 2_500);
        sector.DebugDamagePart(light.Id, Hull, 0.8);
        sector.DebugDamagePart(bad.Id, LeftThruster, 0.2);
        sector.DebugDamagePart(bad.Id, Hull, 0.5);
        var mass = sector.ComputeMassLedger().TotalKg;

        var started = sector.StartJob(mender.Id, new RepairJob(yard.Id));
        Assert.True(started.Done, started.Message);
        var job = (RepairJob)mender.Job!;
        Assert.True(RunUntil(sector, () => job.State == RepairJobState.ToHome, TicksPerMinute), job.Status); // an empty hold: home first
        Assert.Equal(bad.Id, job.PatientId); // the worst first
        Assert.True(RunUntil(sector, () => bad.PartHealth.Count == 0, 60 * TicksPerMinute), $"{job.Status} / {bad.RepairStatus}");
        Assert.NotEmpty(light.PartHealth); // not yet
        Assert.True(RunUntil(sector, () => light.PartHealth.Count == 0, 60 * TicksPerMinute), $"{job.Status} / {light.RepairStatus}");
        Assert.True(job.CompletedCycles >= 1);
        Assert.True(RunUntil(sector, () => job.State == RepairJobState.Waiting, 10 * TicksPerMinute), job.Status);
        Assert.Contains("needs mending", job.Status);
        Assert.Equal(mass, sector.ComputeMassLedger().TotalKg);
    }

    [Fact]
    public void It_is_refused_without_drones_or_a_home_with_a_port()
    {
        var (sector, yard, mender) = Game();
        var plain = Parked(sector, yard, "Plain", 1_000);
        Assert.Contains("repair drones", sector.StartJob(plain.Id, new RepairJob(yard.Id)).Message);
        Assert.Contains("another craft", sector.StartJob(mender.Id, new RepairJob(mender.Id)).Message);
    }

    [Fact]
    public void A_repair_job_survives_a_save_exactly()
    {
        var (sector, yard, mender) = Game();
        var bad = Parked(sector, yard, "Battered", 2_000);
        sector.DebugDamagePart(bad.Id, LeftThruster, 0.3);
        Assert.True(sector.StartJob(mender.Id, new RepairJob(yard.Id)).Done);
        RunUntil(sector, () => ((RepairJob)mender.Job!).State == RepairJobState.ToPatient && mender.Inventory.TotalKg > 0, 20 * TicksPerMinute);
        for (var i = 0; i < 300; i++) sector.Step();
        var json = SaveGameSerializer.ToJson(sector, CraftId.None);
        var loaded = SaveGameSerializer.FromJson(json, Catalog).Sector;
        Assert.Equal(json, SaveGameSerializer.ToJson(loaded, CraftId.None));
        for (var i = 0; i < 2 * TicksPerMinute; i++) { sector.Step(); loaded.Step(); }
        Assert.Equal(SaveGameSerializer.ToJson(sector, CraftId.None), SaveGameSerializer.ToJson(loaded, CraftId.None));
    }
}
