using System.Linq;
using SpaceAutomationSandbox.Save;
using Xunit;

namespace SpaceAutomationSandbox.Simulation.Tests;

/// <summary>The precursor trail (#198).</summary>
public sealed class PrecursorTests
{
    private static void Seconds(SectorState sector, double seconds)
    {
        for (var i = 0; i < seconds * FixedStepClock.TicksPerSecond; i++) sector.Step();
    }

    [Fact]
    public void Six_chapters_in_six_systems_end_in_a_technology_found_nowhere_else()
    {
        var game = TestData.NewGame().Sector;
        game.Options[WorldOptions.PointsOfInterest] = WorldAmount.Normal;
        var pilot = game.PilotCraftId;
        Assert.Contains("can't be researched", game.ResearchBlocker(SectorState.PrecursorTech));
        Seconds(game, 1);
        Assert.Empty(game.TrailSites); // nowhere beyond Home yet
        for (var i = 1; i <= 6; i++) SectorGenerator.GenerateSystem(game, i);
        Seconds(game, 1);
        Assert.Single(game.TrailSites);
        Assert.Contains(game.Events, e => e.Text.StartsWith("Old signals answer"));

        var points = game.ResearchPoints;
        for (var chapter = 1; chapter <= 6; chapter++)
        {
            var site = game.TrailSites[^1];
            Assert.Equal(chapter, game.ChapterOf(site));
            game.DebugFindPoints(pilot, p => p == site);
            game.DebugGoToPoint(pilot, site.Id);
            Seconds(game, 181);
            Assert.True(site.Studied);
            var read = Assert.Single(game.PointChoices(game.GetCraft(pilot), site));
            Assert.Equal("read", read.Id);
            if (chapter == 3)
            {
                var json = SaveGameSerializer.ToJson(game, pilot);
                Assert.Equal(json, SaveGameSerializer.ToJson(SaveGameSerializer.FromJson(json, TestData.Catalog()).Sector, pilot));
            }
            Assert.True(game.ChoosePoint(pilot, site.Id, "read").Done);
            Assert.True(site.Done);
            Seconds(game, 1);
        }

        Assert.Equal(6, game.TrailSites.Count);
        var home = game.StarOf(SectorGenerator.HomePlanet(game).Id);
        var systems = game.TrailSites.Select(p => game.StarOf(p.Parent)).ToList();
        Assert.Equal(6, systems.Distinct().Count());
        Assert.DoesNotContain(home, systems);
        Assert.True(game.IsTechUnlocked(SectorState.PrecursorTech));
        Assert.Contains("precursors", game.MilestonesReached.Keys);
        Assert.True(game.ResearchPoints - points >= SectorState.ChapterResearch * 21 - 1e-9);
        Assert.Contains("precursor", game.CardsFound.Keys);
        Assert.Contains(game.Events, e => e.Text.StartsWith("The precursor trail is complete"));
    }

    [Fact]
    public void With_no_system_free_the_trail_waits_for_the_next_one_opened()
    {
        var game = TestData.NewGame().Sector;
        game.Options[WorldOptions.PointsOfInterest] = WorldAmount.Normal;
        var pilot = game.PilotCraftId;
        SectorGenerator.GenerateSystem(game, 1);
        Seconds(game, 1);
        var site = Assert.Single(game.TrailSites);
        game.DebugFindPoints(pilot, p => p == site);
        game.DebugGoToPoint(pilot, site.Id);
        Seconds(game, 181);
        Assert.True(game.ChoosePoint(pilot, site.Id, "read").Done);
        Assert.Contains(game.Events, e => e.Text.Contains("open another gate"));
        Seconds(game, 2);
        Assert.Single(game.TrailSites);
        SectorGenerator.GenerateSystem(game, 2);
        Seconds(game, 1);
        Assert.Equal(2, game.TrailSites.Count);
    }
}
