using System;
using System.Linq;
using SpaceAutomationSandbox.Construction;
using SpaceAutomationSandbox.Save;
using Xunit;

namespace SpaceAutomationSandbox.Simulation.Tests;

/// <summary>Nano blocks (#161): several parts in one cell, each at its tier's share.</summary>
public sealed class NanoBlockTests
{
    private static readonly PartCatalog Catalog = TestData.Catalog();

    private static ShipStats Stats(string partId, double? health = null) =>
        new ShipDesign("t", "t", new[] { new DesignCell(new GridPos(0, 0), partId) })
            .ComputeStats(Catalog, health is { } h ? new System.Collections.Generic.Dictionary<GridPos, double> { [new GridPos(0, 0)] = h } : null);

    [Fact]
    public void A_block_does_what_its_parts_do_at_its_share()
    {
        var drill = Catalog.Get("drill");
        var cargo = Catalog.Get("cargo");
        var solar = Catalog.Get("solar_panel");
        var s = Stats("nano1:drill+cargo");
        Assert.Equal(drill.MiningRateKgPerS * 0.5, s.MiningRateKgPerS, 9);
        Assert.Equal(cargo.CargoCapacityKg * 0.5, s.CargoCapacityKg, 9);
        Assert.Equal(drill.PowerUseKW * 0.5, s.DrillPowerKW, 9); // the drill's power still goes to mining
        Assert.Equal(1, s.CellCount);

        var four = Stats("nano3:drill+cargo+solar_panel+battery");
        Assert.Equal(drill.MiningRateKgPerS * 0.26, four.MiningRateKgPerS, 9);
        Assert.Equal(solar.PowerGenerationKW * 0.26, four.PowerGenerationKW, 9);

        var damaged = Stats("nano1:drill+cargo", health: 0.5); // output scales with health, storage doesn't
        Assert.Equal(drill.MiningRateKgPerS * 0.25, damaged.MiningRateKgPerS, 9);
        Assert.Equal(cargo.CargoCapacityKg * 0.5, damaged.CargoCapacityKg, 9);
    }

    [Fact]
    public void A_block_costs_and_weighs_its_share_in_whole_kilograms()
    {
        var block = Catalog.Get("nano2:drill_mk2+cargo_mk2+sensor_mk2");
        var raw = new[] { "drill_mk2", "cargo_mk2", "sensor_mk2" }.Sum(id => Catalog.Get(id).MassKg) * 0.34;
        Assert.InRange(block.MassKg, raw - 3, raw + 3);
        Assert.All(block.MaterialsKg!.Values, kg => Assert.Equal(Math.Floor(kg), kg));
        Assert.Equal(block.MassKg, block.MaterialsKg!.Values.Sum());
        var design = new ShipDesign("t", "t", new[] { new DesignCell(new GridPos(0, 0), block.Id) });
        Assert.Equal(block.MassKg, design.ComputeStats(Catalog).TotalMassKg, 6); // the pieces add up to the block
        Assert.Equal(block.MassKg, design.ComputeBillOfMaterials(Catalog).Kg.Values.Sum(), 6);
        Assert.Equal("Nano blocks", PartFacts.Category(block));
    }

    [Theory]
    [InlineData("nano1:drill_mk2+cargo")] // Mk2 part in a Mk1 block
    [InlineData("nano1:drill+cargo+battery")] // too many for Mk1
    [InlineData("nano2:drill")] // one part
    [InlineData("nano2:drill+habitat")] // crew
    [InlineData("nano2:drill+docking_port")]
    [InlineData("nano2:drill+laser")]
    [InlineData("nano2:drill+fuel_generator")]
    [InlineData("nano2:drill+warp_gate")]
    [InlineData("nano2:drill+nope")]
    [InlineData("nano5:drill+cargo")]
    public void Some_parts_and_mixes_are_not_blocks(string id)
    {
        Assert.False(Catalog.TryGet(id, out _));
    }

    [Fact]
    public void A_block_needs_its_tier_researched_and_every_part_in_it()
    {
        var (sector, _, _) = TestData.NewGame();
        var block = "nano2:drill_mk2+cargo";
        Assert.False(sector.IsPartUnlocked(block));
        Assert.Equal("nano_blocks_2", sector.LockingTech(block)!.Id);
        Assert.NotNull(sector.NanoBlocker(2, new[] { "drill_mk2", "cargo" }));
        Assert.Equal(0, sector.NanoTier());

        sector.RestoreResearch(0, new[] { "nano_blocks", "nano_blocks_2" }, false);
        Assert.Equal(2, sector.NanoTier());
        Assert.Equal(Catalog.Research.TechFor("drill_mk2")!.Id, sector.LockingTech(block)!.Id); // the drill isn't researched yet

        sector.DebugUnlockAllResearch();
        Assert.True(sector.IsPartUnlocked(block));
        var (entry, error) = sector.AddNanoBlock(2, new[] { "drill_mk2", "cargo" }, "  Pocket miner  ");
        Assert.Null(error);
        Assert.Equal(("Pocket miner", block), (entry!.Name, entry.PartId));
        sector.AddNanoBlock(2, new[] { "drill_mk2", "cargo" }, "Renamed");
        Assert.Single(sector.NanoBlocks);
        Assert.Equal("Renamed", sector.NanoBlocks[0].Name);
        Assert.NotNull(sector.AddNanoBlock(1, new[] { "drill", "habitat" }, "x").Error);
    }

    [Fact]
    public void Blocks_and_ships_built_with_them_save_and_load_the_same()
    {
        var (sector, _, _) = TestData.NewGame();
        sector.DebugUnlockAllResearch();
        sector.AddNanoBlock(1, new[] { "drill", "cargo" }, "Pocket miner");
        var player = sector.GetCraft(sector.PilotCraftId);
        var design = new ShipDesign("n", "Nano", player.Design.Cells.Append(new DesignCell(new GridPos(9, 9), "nano1:drill+cargo")));
        var craft = new CraftState(sector.AllocateCraftId(), "Nano", design, design.ComputeStats(Catalog), player.Position + new Vector2D(500, 0), 0);
        sector.AddCraft(craft);
        var mass = sector.ComputeMassLedger().TotalKg;

        var json = SaveGameSerializer.ToJson(sector, sector.PilotCraftId);
        Assert.Contains("nanoBlocks", json);
        var loaded = SaveGameSerializer.FromJson(json, Catalog).Sector;
        Assert.Equal(json, SaveGameSerializer.ToJson(loaded, loaded.PilotCraftId));
        Assert.Equal("Pocket miner", loaded.NanoBlocks.Single().Name);
        Assert.Equal(mass, loaded.ComputeMassLedger().TotalKg);
        Assert.Equal(craft.Stats.MiningRateKgPerS, loaded.GetCraft(craft.Id).Stats.MiningRateKgPerS, 9);
    }
}
