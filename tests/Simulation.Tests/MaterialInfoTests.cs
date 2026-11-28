using System.Linq;
using Xunit;

namespace SpaceAutomationSandbox.Simulation.Tests;

/// <summary>The material card: where a material comes from and what it's for.</summary>
public class MaterialInfoTests
{
    [Fact]
    public void Superconductors_say_a_refinery_makes_them_from_exotic_ore()
    {
        var sector = TestData.NewGame().Sector;
        var lines = sector.MaterialSources("superconductors");
        Assert.Contains(lines, l => l.Text.StartsWith("A refinery makes it: 1 t exotic ore → 300 kg") && l.Text.Contains("slag"));
        Assert.Contains(lines, l => l.Text.StartsWith("Used to build") && l.Text.EndsWith("parts"));
    }

    [Fact]
    public void Exotic_ore_not_found_yet_gives_the_hint_and_ore_near_home_names_the_surveyed_body()
    {
        var sector = TestData.NewGame(surveyAll: false).Sector;
        var exotic = sector.MaterialSources("exotic_ore");
        Assert.Contains(exotic, l => l.Text.Contains("other star systems"));
        Assert.Contains(exotic, l => l.Text == "Refined into superconductors");

        Assert.DoesNotContain(sector.MaterialSources("iron_ore"), l => l.Text.StartsWith("Mine it on")); // nothing surveyed yet
        var rock = sector.Bodies.First(b => b.IsMineable && b.DepositsKg.ContainsKey("iron_ore"));
        sector.MarkSurveyed(rock.Id);
        var iron = sector.MaterialSources("iron_ore");
        var line = Assert.Single(iron, l => l.Text.StartsWith("Mine it on"));
        Assert.Equal(rock.Id, line.Target.Body);
        Assert.DoesNotContain(iron, l => l.Text.Contains("Survey them")); // the hint is only for when nothing is known
    }

    [Fact]
    public void Converted_and_grown_materials_name_the_part_and_the_research_it_needs()
    {
        var sector = TestData.NewGame().Sector;
        sector.RestoreResearch(0, System.Array.Empty<string>(), allUnlocked: false);
        Assert.Contains(sector.MaterialSources("hydrogen"), l => l.Text.StartsWith("Electrolyser") && l.Text.Contains("9 kg water") && l.Text.Contains("on spare power"));
        Assert.Contains(sector.MaterialSources("food"), l => l.Text.StartsWith("Grown by farms"));
        Assert.Contains(sector.MaterialSources("shells"), l => l.Text.EndsWith("when a station asks for it"));
        Assert.Contains(sector.MaterialSources("spent_fuel"), l => l.Text.Contains("research"));
    }
}
