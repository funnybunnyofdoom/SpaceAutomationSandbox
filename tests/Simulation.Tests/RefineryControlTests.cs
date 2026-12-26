using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using SpaceAutomationSandbox.Save;
using Xunit;

namespace SpaceAutomationSandbox.Simulation.Tests;

public class RefineryControlTests
{
    private static void Run(SectorState sector, int seconds)
    {
        for (var i = 0; i < seconds * FixedStepClock.TicksPerSecond; i++) sector.Step();
    }

    [Fact]
    public void Separate_lines_respect_reserve_target_and_mass_after_reload()
    {
        var g = TestData.NewGame();
        var s = g.Sector;
        var yard = s.GetCraft(g.ShipyardId);
        yard.Inventory.Add("exotic_ore", 3000);
        yard.Inventory.Add("iridium_ore", 3000);
        var mass = s.ComputeMassLedger().TotalKg;
        Assert.True(s.SetRefineryRule(yard.Id, "make_superconductors", RefineryMode.Reserve, 1200).Done);
        Assert.True(s.SetRefineryRule(yard.Id, "refine_iridium", RefineryMode.OnDemand, 350).Done);
        s.Step();
        var json = SaveGameSerializer.ToJson(s, g.PlayerCraftId);
        s = SaveGameSerializer.FromJson(json, TestData.Catalog()).Sector;
        Assert.Equal(json, SaveGameSerializer.ToJson(s, g.PlayerCraftId));
        yard = s.GetCraft(yard.Id);
        Run(s, 30);
        Assert.Equal(2000, yard.Inventory["exotic_ore"]);
        Assert.Equal(300, yard.Inventory["superconductors"]);
        Assert.Equal(1000, yard.Inventory["iridium_ore"]);
        Assert.Equal(400, yard.Inventory["iridium"]);
        Assert.Equal(mass, s.ComputeMassLedger().TotalKg);
        Assert.True(yard.Inventory.TryRemove(new Dictionary<string, long> { ["iridium"] = 100 }));
        Run(s, 10);
        Assert.Equal(500, yard.Inventory["iridium"]);
    }

    [Fact]
    public void Disabled_recipes_yield_to_later_ones_and_ammunition_still_follows_requests()
    {
        var g = TestData.NewGame();
        var s = g.Sector;
        var yard = s.GetCraft(g.ShipyardId);
        yard.Inventory.Add("exotic_ore", 2000);
        yard.Inventory.Add("iridium_ore", 1000);
        Assert.True(s.SetRefineryRule(yard.Id, "make_superconductors", RefineryMode.Disabled).Done);
        Assert.False(s.SetRefineryRule(yard.Id, "make_superconductors", RefineryMode.Reserve, -1).Done);
        var shells = yard.Inventory["shells"];
        Run(s, 10);
        Assert.Equal(200, yard.Inventory["iridium"]);
        Assert.Equal(2000, yard.Inventory["exotic_ore"]);
        Assert.Equal(shells, yard.Inventory["shells"]);
        Assert.True(s.SetRequest(yard.Id, "shells", shells + 100).Done);
        Run(s, 5);
        Assert.Equal(shells + 100, yard.Inventory["shells"]);
    }

    [Fact]
    public void Disable_finishes_paid_batch_and_reenabling_resumes()
    {
        var g = TestData.NewGame();
        var s = g.Sector;
        var yard = s.GetCraft(g.ShipyardId);
        yard.Inventory.Add("iridium_ore", 2000);
        s.Step();
        Assert.True(s.SetRefineryRule(yard.Id, "refine_iridium", RefineryMode.Disabled).Done);
        Run(s, 20);
        Assert.Equal(200, yard.Inventory["iridium"]);
        Assert.Equal(1000, yard.Inventory["iridium_ore"]);
        Assert.True(s.SetRefineryRule(yard.Id, "refine_iridium", RefineryMode.Automatic).Done);
        Run(s, 10);
        Assert.Equal(400, yard.Inventory["iridium"]);
    }

    [Fact]
    public void Visited_planets_gain_iridium_once_without_gaining_mass()
    {
        var g = TestData.NewGame();
        var s = g.Sector;
        Assert.DoesNotContain(s.Bodies, b => b.DepositsKg.ContainsKey("iridium_ore"));
        var (_, planet) = SectorGenerator.GenerateSystem(s, 1);
        Assert.Equal(300000, planet.Extract("iridium_ore", 300000));
        var mass = s.ComputeMassLedger().TotalKg;
        var old = JsonNode.Parse(SaveGameSerializer.ToJson(s, g.PlayerCraftId))!;
        old["schemaVersion"] = 44;
        var upgraded = SaveGameSerializer.FromJson(old.ToJsonString(), TestData.Catalog()).Sector;
        var body = upgraded.GetBody(planet.Id);
        Assert.Equal(mass, upgraded.ComputeMassLedger().TotalKg);
        Assert.Equal(300000, body.Sites.Sum(site => site.DepositsKg.GetValueOrDefault("iridium_ore")));
        Assert.Equal(300000, body.Extract("iridium_ore", 300000));
        var again = SaveGameSerializer.FromJson(SaveGameSerializer.ToJson(upgraded, g.PlayerCraftId), TestData.Catalog()).Sector;
        Assert.False(again.GetBody(body.Id).DepositsKg.ContainsKey("iridium_ore"));
    }
}
