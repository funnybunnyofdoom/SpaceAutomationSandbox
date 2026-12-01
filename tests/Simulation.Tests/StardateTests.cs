using System.Linq;
using SpaceAutomationSandbox.Save;
using Xunit;

namespace SpaceAutomationSandbox.Simulation.Tests;

/// <summary>The stardate (#155): years since the game began, a year being one trip of Home round its star as it was at the start.</summary>
public class StardateTests
{
    private const double Day = Stardate.DayS;

    [Theory]
    [InlineData(0, 87 * 3600, "Stardate 0.000", "Year 0, day 1, 00:00")]
    [InlineData(29.58 * 3600, 87 * 3600, "Stardate 0.340", "Year 0, day 2, 05:34")]
    [InlineData(87 * 3600 - 1, 87 * 3600, "Stardate 0.999", "Year 0, day 4, 14:59")] // never rounded up into the next year
    [InlineData(2.5 * 20 * 3600, 20 * 3600, "Stardate 2.500", "Year 2, day 1, 10:00")]
    public void It_counts_years_of_this_world_and_reads_as_a_calendar_too(double timeS, double yearS, string text, string calendar)
    {
        Assert.Equal(text, Stardate.Text(timeS, yearS));
        Assert.Equal(calendar, Stardate.Calendar(timeS, yearS));
    }

    [Fact]
    public void A_seed_picks_its_year_in_the_range_and_the_home_system_turns_to_match()
    {
        var years = Enumerable.Range(1, 200).Select(s => SectorGenerator.YearLengthS((ulong)s, 20, 120)).ToList();
        Assert.All(years, y => Assert.InRange(y, 20 * 3600, 120 * 3600));
        Assert.True(years.Max() - years.Min() > 80 * 3600); // spread over the range
        Assert.Equal(SectorGenerator.YearLengthS(7, 20, 120), SectorGenerator.YearLengthS(7, 20, 120));

        var options = WorldOptions.Usual();
        var game = NewGame.Create(7, TestData.Catalog(), TestData.StarterShip(), TestData.StarterShipyard(), options: options);
        var year = SectorGenerator.YearLengthS(7, 20, 120);
        Assert.Equal(year, game.Sector.YearS);
        var home = game.Sector.Bodies.Single(b => b.Name == SectorGenerator.HomeName);
        Assert.Equal(year, home.Orbit!.PeriodS, 6);
        // The other planets as much faster or slower (round a lighter or heavier star).
        var plain = SectorGenerator.Generate(7);
        var giant = game.Sector.Bodies.Single(b => b.Name == "Giant").Orbit!.PeriodS;
        Assert.Equal(plain.Bodies.Single(b => b.Name == "Giant").Orbit!.PeriodS * year / SectorGenerator.LegacyYearS, giant, 6);
    }

    [Fact]
    public void Older_and_option_less_games_keep_the_old_year_and_the_year_is_saved_never_reworked()
    {
        var legacy = TestData.NewGame().Sector;
        Assert.Equal(SectorGenerator.LegacyYearS, legacy.YearS, 6);
        Assert.DoesNotContain("yearS", SaveGameSerializer.ToJson(legacy, Simulation.CraftId.None));

        var options = WorldOptions.Usual();
        options.YearMinHours = options.YearMaxHours = 30;
        var game = NewGame.Create(11, TestData.Catalog(), TestData.StarterShip(), TestData.StarterShipyard(), options: options);
        Assert.Equal(30 * 3600, game.Sector.YearS, 6);
        var json = SaveGameSerializer.ToJson(game.Sector, game.PlayerCraftId);
        var loaded = SaveGameSerializer.FromJson(json, TestData.Catalog()).Sector;
        Assert.Equal(30 * 3600, loaded.YearS, 6);
        Assert.Equal(json, SaveGameSerializer.ToJson(loaded, game.PlayerCraftId));
        Assert.Contains("year 30–30 h", options.Summary());
    }
}
