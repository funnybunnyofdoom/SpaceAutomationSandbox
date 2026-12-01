using System;
using System.Linq;
using SpaceAutomationSandbox.Construction;
using Xunit;

namespace SpaceAutomationSandbox.Simulation.Tests;

/// <summary>The builder's parts list order (#156).</summary>
public class PartOrderTests
{
    private static readonly PartCatalog Catalog = TestData.Catalog();
    private static int Category(PartDefinition p) => Array.FindIndex(PartFacts.Categories, c => c.Name == PartFacts.Category(PartTiers.TiersOf(Catalog, p.Id)[0]));

    [Fact]
    public void By_type_keeps_categories_in_order_and_each_parts_tiers_side_by_side()
    {
        var list = PartOrder.Sorted(Catalog.Parts, PartOrder.ByType);
        Assert.Equal(Catalog.Parts.Count, list.Count);
        Assert.Equal("hull", list[0].Id);
        for (var i = 1; i < list.Count; i++) Assert.True(Category(list[i]) >= Category(list[i - 1]), $"{list[i].Id} after {list[i - 1].Id}");
        var ids = list.Select(p => p.Id).ToList();
        foreach (var family in new[] { "drill", "storage_silo", "laser", "fabricator" })
        {
            var at = ids.IndexOf(family);
            Assert.Equal(new[] { family, family + "_mk2", family + "_mk3", family + "_mk4" }, ids.Skip(at).Take(4));
        }
    }

    [Fact]
    public void By_Mk_puts_every_Mk1_part_first_then_each_tier()
    {
        var tiers = PartOrder.Sorted(Catalog.Parts, PartOrder.ByTier).Select(p => PartTiers.Split(p.Id).Tier).ToList();
        Assert.Equal(tiers.OrderBy(t => t), tiers);
        Assert.Equal(1, tiers[0]);
        Assert.Equal(4, tiers[^1]);
    }
}
