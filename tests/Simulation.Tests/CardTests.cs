using System.Linq;
using SpaceAutomationSandbox.Save;
using Xunit;

namespace SpaceAutomationSandbox.Simulation.Tests;

/// <summary>Discovery cards (#178).</summary>
public sealed class CardTests
{
    private static void Second(SectorState sector)
    {
        for (var i = 0; i < FixedStepClock.TicksPerSecond; i++) sector.Step();
    }

    [Fact]
    public void What_a_game_starts_with_is_kept_quietly_and_new_finds_get_a_card()
    {
        var game = TestData.NewGame().Sector;
        Second(game);
        Assert.True(game.CardsStarted);
        Assert.Equal(0, game.CardsFound["planet"]); // Home: had from the start, no card
        Assert.Equal(0, game.CardsFound["star_yellow"]);
        Assert.DoesNotContain(game.CardsFound.Keys, id => id.StartsWith("civ_"));

        var (star, _) = SectorGenerator.GenerateSystem(game, 1);
        game.MeetCivilization(star, cultureId: "pacifist", baseline: 0);
        Second(game);
        var met = game.CardsFound.Where(c => c.Key.StartsWith("civ_")).ToList();
        Assert.Single(met);
        Assert.True(met[0].Value > 0);
        Assert.Contains(game.Events, e => e.Kind == EventKind.Discovery && e.Text.StartsWith("Discovery: "));
        Assert.All(DiscoveryCards.All, c => Assert.False(string.IsNullOrWhiteSpace(c.Lore)));
        Assert.Equal(DiscoveryCards.All.Count, DiscoveryCards.All.Select(c => c.Id).Distinct().Count());

        var json = SaveGameSerializer.ToJson(game, CraftId.None);
        Assert.Contains("\"cards\"", json);
        var loaded = SaveGameSerializer.FromJson(json, TestData.Catalog()).Sector;
        Assert.Equal(game.CardsFound, loaded.CardsFound);
        Assert.Equal(json, SaveGameSerializer.ToJson(loaded, CraftId.None));
    }
}
