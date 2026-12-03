using System.Linq;
using Xunit;

namespace SpaceAutomationSandbox.Simulation.Tests;

/// <summary>Radio chatter (#177).</summary>
public sealed class ChatterTests
{
    [Fact]
    public void Civilizations_speak_at_contact_when_their_mood_changes_and_at_big_deeds_but_not_too_often()
    {
        var sector = TestData.NewGame().Sector;
        var (star, _) = SectorGenerator.GenerateSystem(sector, 1);
        var faction = sector.MeetCivilization(star, cultureId: "pacifist", baseline: 0);
        var hello = Assert.Single(sector.Chatter);
        Assert.Equal(CivMoment.FirstContact, hello.Moment);
        Assert.Contains(sector.Events, e => e.Kind == EventKind.Civilization && e.Text.StartsWith($"The {faction.Name}: \""));

        // A mood change soon after: quiet (at most every 10 minutes); a turn to hostile always speaks.
        faction.Attitude = 40;
        for (var i = 0; i < 2 * FixedStepClock.TicksPerSecond; i++) sector.Step();
        Assert.Single(sector.Chatter);
        faction.Attitude = -90;
        for (var i = 0; i < 2 * FixedStepClock.TicksPerSecond; i++) sector.Step();
        Assert.Equal(CivMoment.Hostile, sector.Chatter[^1].Moment);
        Assert.All(new[] { "human", "robotic", "alien", "technophile", "" }, race => Assert.False(string.IsNullOrWhiteSpace(CivLines.Say(CivMoment.Deed, "conservationist", race, 7))));
    }
}
