using System.Collections.Generic;
using System.Linq;
using SpaceAutomationSandbox.Construction;
using SpaceAutomationSandbox.Save;
using Xunit;

namespace SpaceAutomationSandbox.Simulation.Tests;

/// <summary>Von Neumann probes (#196): swarms that build copies of themselves from what they mine.</summary>
public sealed class ReplicationTests
{
    private const int Minute = 60 * FixedStepClock.TicksPerSecond;
    private static readonly PartCatalog Catalog = TestData.Catalog();

    /// <summary>The starter ship with a replicator on its widest side.</summary>
    private static ShipDesign Probe()
    {
        var ship = TestData.StarterShip();
        var edge = ship.Cells.OrderByDescending(c => c.Pos.X).ThenBy(c => c.Pos.Y).First();
        return new ShipDesign("probe", "Probe", ship.Cells.Append(new DesignCell(new GridPos(edge.Pos.X + 1, edge.Pos.Y), "replicator")));
    }

    private static (SectorState Sector, SwarmState Swarm) Swarm(ShipDesign design, int ships = 5)
    {
        var game = TestData.NewGame();
        var sector = game.Sector;
        sector.DebugUnlockAllResearch();
        var yard = sector.GetCraft(game.ShipyardId);
        var rock = sector.Bodies.First(b => b.Name == "Moon");
        rock.AddDeposit("iron_ore", 500_000_000);
        sector.MarkSurveyed(rock.Id);
        var stats = design.ComputeStats(Catalog);
        var ids = new List<CraftId>();
        for (var i = 0; i < ships; i++)
        {
            var craft = new CraftState(sector.AllocateCraftId(), $"P{i}", design, stats, yard.Position + new Vector2D(200 + 30 * i, -300), 0) { Velocity = yard.Velocity };
            sector.AddCraft(craft);
            Assert.True(sector.StartJob(craft.Id, new MiningJob(rock.Id, "iron_ore", yard.Id, 0.25)).Done);
            ids.Add(craft.Id);
        }
        yard.LegacyUnlimitedStorage = true;
        var formed = sector.FormSwarm(ids);
        Assert.True(formed.Done, formed.Message);
        return (sector, sector.Swarms[^1]);
    }

    private static void Run(SectorState s, int ticks) { for (var i = 0; i < ticks; i++) s.Step(); }

    [Fact]
    public void A_swarm_with_replicators_copies_itself_up_to_its_target_and_keeps_every_kilogram()
    {
        var (sector, swarm) = Swarm(Probe());
        Assert.True(swarm.Stats.ReplicateKgPerS > 0);
        var mass = sector.ComputeMassLedger().TotalKg;
        var ejected = sector.EjectedKg.Values.Sum();
        Assert.True(sector.SetReplicateTarget(swarm.Id, 7).Done);
        Run(sector, 1);
        Assert.NotNull(swarm.ReplicateWaitReason); // nothing mined yet

        Run(sector, 240 * Minute);
        Assert.Equal(7, swarm.Count); // and no more
        Assert.Equal(2, swarm.ReplicatedCount);
        Assert.Equal(0, swarm.ReplicateProgressKg);
        Assert.Equal(mass, sector.ComputeMassLedger().TotalKg);
        var shipKg = (long)System.Math.Round(swarm.Stats.TotalMassKg);
        Assert.True(sector.EjectedKg.Values.Sum() - ejected >= 2 * shipKg); // half of each copy's rock is thrown away
        Assert.True(swarm.DeliveredKg > 0); // still mining for its station meanwhile
    }

    [Fact]
    public void Only_swarms_with_replicators_replicate()
    {
        var (sector, swarm) = Swarm(TestData.StarterShip());
        Assert.False(sector.SetReplicateTarget(swarm.Id, 10).Done);
        Assert.Equal(0, swarm.ReplicateTarget);
    }

    [Fact]
    public void Replicating_swarms_save_and_load_the_same()
    {
        var (sector, swarm) = Swarm(Probe());
        sector.SetReplicateTarget(swarm.Id, 50);
        Run(sector, 60 * Minute);
        Assert.True(swarm.ReplicateProgressKg > 0 || swarm.ReplicatedCount > 0);
        var json = SaveGameSerializer.ToJson(sector, sector.PilotCraftId);
        Assert.Contains("replicateTarget", json);
        var loaded = SaveGameSerializer.FromJson(json, Catalog).Sector;
        Assert.Equal(json, SaveGameSerializer.ToJson(loaded, loaded.PilotCraftId));
        Assert.Equal(50, loaded.Swarms[^1].ReplicateTarget);
    }
}
