using System.Linq;
using SpaceAutomationSandbox.Save;
using Xunit;

namespace SpaceAutomationSandbox.Simulation.Tests;

/// <summary>Named crew and the captain's log (#176).</summary>
public sealed class CrewTests
{
    private static void Seconds(SectorState sector, double seconds)
    {
        for (var i = 0; i < seconds * FixedStepClock.TicksPerSecond; i++) sector.Step();
    }

    [Fact]
    public void Crewed_craft_get_a_captain_and_specialists_who_speak_now_and_then_and_escape_a_wreck()
    {
        var game = TestData.NewGame();
        var sector = game.Sector;
        var yard = sector.GetCraft(game.ShipyardId);
        Seconds(sector, 1);
        var people = sector.PeopleOn(yard.Id);
        Assert.True(yard.Crew > 0);
        Assert.Equal(CrewRole.Captain, people[0].Role);
        Assert.Equal(1 + (yard.Crew >= SectorState.SecondSpecialistCrew ? 2 : yard.Crew >= SectorState.FirstSpecialistCrew ? 1 : 0), people.Count);
        Assert.All(people, p => Assert.Contains(' ', p.Name));

        sector.AddEvent($"{yard.Name} was hit.", EventKind.Danger, TargetRef.Of(yard));
        Assert.Contains(sector.Events, e => e.Kind == EventKind.Message && e.Text.StartsWith($"{yard.Name}, Captain {people[0].Name}: \""));
        var lines = sector.Events.Count(e => e.Kind == EventKind.Message);
        sector.AddEvent($"{yard.Name} was hit again.", EventKind.Danger, TargetRef.Of(yard));
        Assert.Equal(lines, sector.Events.Count(e => e.Kind == EventKind.Message)); // at most every few minutes

        var json = SaveGameSerializer.ToJson(sector, game.PlayerCraftId);
        Assert.Contains("\"people\"", json);
        var loaded = SaveGameSerializer.FromJson(json, TestData.Catalog()).Sector;
        Assert.Equal(people.Select(p => p.Name), loaded.PeopleOn(yard.Id).Select(p => p.Name));
        Assert.Equal(json, SaveGameSerializer.ToJson(loaded, game.PlayerCraftId));

        // Lost: the people go off duty and are first in line for the next post.
        var captain = people[0];
        sector.DebugWreck(yard.Id);
        Assert.Contains(sector.Events, e => e.Text.Contains("got away in the pods"));
        Seconds(sector, 1);
        Assert.True(captain.Craft.IsNone);
        Assert.Empty(sector.PeopleOn(yard.Id));
    }
}
