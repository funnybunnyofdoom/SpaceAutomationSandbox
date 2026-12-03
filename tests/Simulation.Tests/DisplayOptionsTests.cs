using System.Linq;
using SpaceAutomationSandbox.Core;
using Xunit;

namespace SpaceAutomationSandbox.Simulation.Tests;

/// <summary>What each view shows (#203).</summary>
public sealed class DisplayOptionsTests
{
    [Fact]
    public void Only_population_numbers_start_hidden_and_every_key_belongs_to_a_tab()
    {
        Assert.Equal(new[] { "galaxy.population", "map.population", "screen.population" },
            DisplayOptions.All.Where(o => !o.OnByDefault).Select(o => o.Key).OrderBy(k => k));
        Assert.Equal(DisplayOptions.All.Count, DisplayOptions.Tabs.Sum(t => DisplayOptions.In(t.Id).Count()));
        Assert.Equal(DisplayOptions.All.Count, DisplayOptions.All.Select(o => o.Key).Distinct().Count());
        Assert.False(DisplayOptions.Default("map.population"));
        Assert.True(DisplayOptions.Default("map.planet"));
        Assert.True(DisplayOptions.Known("map.freight"));
        Assert.False(DisplayOptions.Known("map.nonsense"));
        // The map panel's filter buttons flip these keys.
        foreach (var icon in new[] { "planet", "moon", "asteroid", "orbit", "gate", "fleet", "freight", "discovery" })
            Assert.True(DisplayOptions.Known("map." + icon), icon);
    }
}
