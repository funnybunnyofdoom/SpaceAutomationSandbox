using System.Collections.Generic;
using System.Linq;
using SpaceAutomationSandbox.Save;
using Xunit;

namespace SpaceAutomationSandbox.Simulation.Tests;

/// <summary>Production statistics (#186).</summary>
public sealed class StatsTests
{
    private static long Made(StatsHistory h, string material) => h.Buckets.Sum(b => b.MadeKg.GetValueOrDefault(material));
    private static long Used(StatsHistory h, string material) => h.Buckets.Sum(b => b.UsedKg.GetValueOrDefault(material));

    [Fact]
    public void Making_and_using_count_but_moving_between_your_craft_does_not()
    {
        var (game, player, yard) = Simulation.NewGame.Create(Simulation.NewGame.DefaultSeed, TestData.Catalog(), TestData.StarterShip(), TestData.StarterShipyard());
        Assert.All(game.Stats.Histories, h => Assert.All(h.Buckets, b => Assert.True(b.IsEmpty))); // the start isn't production
        var ship = game.GetCraft(player);
        var station = game.GetCraft(yard);
        ship.Position = game.BerthPosition(station, 0, ship.CollisionRadiusM, station.Position);
        ship.Velocity = station.Velocity;
        Assert.True(game.TryDock(player).Done);
        ship.Inventory.Add("metal", 500); // made
        Assert.True(game.TryTransfer(player, yard, "metal", 200).Done); // moved
        ship.Inventory.TryRemove(new System.Collections.Generic.Dictionary<string, long> { ["metal"] = 100 }); // used
        foreach (var history in game.Stats.Histories)
        {
            Assert.Equal(500, Made(history, "metal"));
            Assert.Equal(100, Used(history, "metal"));
        }

        // A civilization's hold isn't yours.
        var (star, _) = SectorGenerator.GenerateSystem(game, 1);
        game.MeetCivilization(star, cultureId: "pacifist", baseline: 0);
        foreach (var craft in game.Crafts.Where(c => !SectorState.IsPlayers(c))) craft.Inventory.Add("metal", 1000);
        Assert.Equal(500, Made(game.Stats.Histories[0], "metal"));

        var json = SaveGameSerializer.ToJson(game, player);
        Assert.Contains("\"stats\"", json);
        var loaded = SaveGameSerializer.FromJson(json, TestData.Catalog()).Sector;
        Assert.Equal(500, Made(loaded.Stats.Histories[3], "metal"));
        Assert.Equal(json, SaveGameSerializer.ToJson(loaded, player));

        // Ten-second buckets: after ten minutes and more, the shortest history has forgotten it; the hour hasn't.
        for (var i = 0; i < 11 * 60 * FixedStepClock.TicksPerSecond; i++) game.Step();
        Assert.Equal(0, Made(game.Stats.Histories[0], "metal"));
        Assert.Equal(500, Made(game.Stats.Histories[1], "metal"));
    }
}
