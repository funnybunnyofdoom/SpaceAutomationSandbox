using System;
using System.Linq;
using System.Text.Json.Nodes;
using SpaceAutomationSandbox.Construction;
using SpaceAutomationSandbox.Save;
using Xunit;

namespace SpaceAutomationSandbox.Simulation.Tests;

/// <summary>#2 storage limits and #26 save migrations.</summary>
public class StorageAndMigrationTests
{
    private static readonly PartCatalog Catalog = TestData.Catalog();

    [Fact]
    public void StarterShipyard_StoresUpTo400Tonnes()
    {
        var game = TestData.NewGame();
        var yard = game.Sector.GetCraft(game.ShipyardId);

        Assert.True(yard.HasCargoLimit);
        Assert.Equal(400_000, yard.CargoCapacityKg);
        Assert.Equal(400_000 - NewGame.StartingYardStockKg().Values.Sum(), yard.FreeCargoKg);
    }

    [Fact]
    public void StationWithoutStorage_CannotReceiveCargo()
    {
        var game = TestData.NewGame();
        var sector = game.Sector;
        var yard = sector.GetCraft(game.ShipyardId);
        var bare = new ShipDesign("bare", "Bare dock", new[] { new DesignCell(new GridPos(0, 0), "docking_port"), new DesignCell(new GridPos(0, 1), "hull") });
        var station = new CraftState(sector.AllocateCraftId(), "Bare dock", bare, bare.ComputeStats(Catalog), yard.Position, 0);
        sector.AddCraft(station);
        sector.PutOnRails(station.Id, yard.RailOrbit! with { PhaseAtZeroRad = yard.RailOrbit!.PhaseAtZeroRad + 0.3 });
        var ship = sector.GetCraft(game.PlayerCraftId);
        ship.Inventory.Add("metal", 1_000);
        ship.Position = sector.BerthPosition(station, 0, ship.CollisionRadiusM, station.Position);
        ship.Velocity = station.Velocity;
        Assert.True(sector.TryDock(ship.Id).Done);

        var result = sector.TryTransfer(ship.Id, station.Id, "metal", 1_000);

        Assert.False(result.Done);
        Assert.Contains("room for only 0 kg", result.Message);
    }

    [Fact]
    public void Refinery_WaitsWhenStorageIsFull_ThenFinishesOnceThereIsRoom()
    {
        // A small refinery station (20 t storage, solar power, no slag ejector) on the yard's orbit.
        var game = TestData.NewGame();
        var sector = game.Sector;
        var yard = sector.GetCraft(game.ShipyardId);
        var design = new ShipDesign("refinery_station", "Refinery", new[]
        {
            new DesignCell(new GridPos(0, 0), "refinery"), new DesignCell(new GridPos(1, 0), "cargo"),
            new DesignCell(new GridPos(-1, 0), "solar_panel"),
        });
        var station = new CraftState(sector.AllocateCraftId(), "Refinery", design, design.ComputeStats(Catalog), yard.Position, 0);
        sector.AddCraft(station);
        sector.PutOnRails(station.Id, yard.RailOrbit! with { PhaseAtZeroRad = yard.RailOrbit!.PhaseAtZeroRad + 0.3 });
        station.Inventory.Add("slag", station.FreeCargoKg - 500); // 500 kg free
        station.Inventory.Add("iron_ore", 1_000);                 // setup only: the batch takes it out again, leaving 500 kg free

        for (var i = 0; i < 30 * FixedStepClock.TicksPerSecond; i++) sector.Step();
        Assert.NotNull(station.RefiningBatch);                    // finished, but its 1 t of output doesn't fit in 500 kg
        Assert.Contains("waiting for storage room", sector.RefiningStatus(station));
        var slag = station.Inventory["slag"];

        station.Inventory.TryRemove(new System.Collections.Generic.Dictionary<string, long> { ["slag"] = 2_000 });
        sector.Step();
        Assert.Null(station.RefiningBatch);
        Assert.Equal(slag - 2_000 + 300, station.Inventory["slag"]);
        Assert.Equal(700, station.Inventory["metal"]);
    }

    [Fact]
    public void Migrations_CoverEveryOlderVersion_InOrder()
    {
        Assert.Equal(Enumerable.Range(1, SaveGameSerializer.SchemaVersion - 1), SaveMigrations.UpgradableFrom);
    }

    [Fact]
    public void Version8Save_ShipyardWithoutStorage_KeepsUnlimitedStorage()
    {
        // A v8 game: the old starter shipyard (hull where the silos are now) holding 500 t.
        var game = TestData.NewGame();
        var json = SaveGameSerializer.ToJson(game.Sector, game.PlayerCraftId).Replace("\"storage_silo\"", "\"hull\"");
        var root = JsonNode.Parse(json)!.AsObject();
        root["schemaVersion"] = 8;
        var yardNode = root["sector"]!["crafts"]!.AsArray().Single(c => c!["name"]!.GetValue<string>() == "Shipyard")!.AsObject();
        yardNode["inventoryKg"]!["metal"] = 500_000;

        var steps = SaveMigrations.Migrate(root, Catalog);
        Assert.Equal(SaveGameSerializer.SchemaVersion - 8, steps.Count); // v8 → current
        var loaded = SaveGameSerializer.FromJson(root.ToJsonString(), Catalog).Sector;
        var yard = loaded.GetCraft(game.ShipyardId);

        Assert.True(yard.LegacyUnlimitedStorage);
        Assert.False(yard.HasCargoLimit);
        Assert.Equal(500_000, yard.Inventory["metal"]);
        Assert.False(loaded.GetCraft(game.PlayerCraftId).LegacyUnlimitedStorage); // ships always had a limit

        // Saving again keeps the flag (it is part of v9).
        var again = SaveGameSerializer.FromJson(SaveGameSerializer.ToJson(loaded, game.PlayerCraftId), Catalog).Sector;
        Assert.True(again.GetCraft(game.ShipyardId).LegacyUnlimitedStorage);
    }

    [Fact]
    public void Version43Save_KeepsTheTiersSuperconductorsAndExoticEngineeringOpened()
    {
        var game = TestData.NewGame();
        var root = JsonNode.Parse(SaveGameSerializer.ToJson(game.Sector, game.PlayerCraftId))!.AsObject();
        root["schemaVersion"] = 43;
        root["sector"]!["unlockedTech"] = new JsonArray("exotic_engineering", "superconductors", "warp_theory");
        SaveMigrations.Migrate(root, Catalog);
        var loaded = SaveGameSerializer.FromJson(root.ToJsonString(), Catalog).Sector;
        Assert.All(new[] { "thruster_mk3", "storage_silo_mk3", "laser_mk3", "drill_mk4", "habitat_mk4", "fabricator_mk4" }, p => Assert.True(loaded.IsPartUnlocked(p), p));

        var mk3Only = JsonNode.Parse(SaveGameSerializer.ToJson(game.Sector, game.PlayerCraftId))!.AsObject();
        mk3Only["schemaVersion"] = 43;
        mk3Only["sector"]!["unlockedTech"] = new JsonArray("superconductors");
        SaveMigrations.Migrate(mk3Only, Catalog);
        var partway = SaveGameSerializer.FromJson(mk3Only.ToJsonString(), Catalog).Sector;
        Assert.True(partway.IsPartUnlocked("cargo_mk3"));
        Assert.False(partway.IsPartUnlocked("cargo_mk4"));
    }

    [Fact]
    public void Version1Save_IsUpgradedThroughEveryStep()
    {
        var game = TestData.NewGame();
        var root = JsonNode.Parse(SaveGameSerializer.ToJson(game.Sector, game.PlayerCraftId))!.AsObject();
        root["schemaVersion"] = 1;

        var steps = SaveMigrations.Migrate(root, Catalog);

        Assert.Equal(SaveGameSerializer.SchemaVersion - 1, steps.Count);
        Assert.Equal(SaveGameSerializer.SchemaVersion, root["schemaVersion"]!.GetValue<int>());
        Assert.All(root["sector"]!["bodies"]!.AsArray(), b => Assert.True(b!["surveyed"]!.GetValue<bool>()));
    }
}
