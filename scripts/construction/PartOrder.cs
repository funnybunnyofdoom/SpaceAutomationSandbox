using System;
using System.Collections.Generic;
using System.Linq;

namespace SpaceAutomationSandbox.Construction;

/// <summary>
/// The order of the builder's parts list (#156; the creator's choices). By type (the default): the palette's categories in their order
/// (structure, propulsion, power, storage, industry, crew and life, weapons and defense, stations and gates), and inside each, every
/// part's tiers side by side, Mk1 to Mk4, families in the order of data/parts/parts.json. By Mk level: every Mk1 part, then every Mk2,
/// Mk3 and Mk4, each by type inside.
/// </summary>
public static class PartOrder
{
    public enum Mode { ByType, ByTier }

    public const Mode ByType = Mode.ByType, ByTier = Mode.ByTier;

    /// <param name="parts">In the order of the parts file: families are placed by it.</param>
    public static List<PartDefinition> Sorted(IEnumerable<PartDefinition> parts, Mode mode)
    {
        var list = parts.ToList();
        static int Tier(PartDefinition p) => NanoBlocks.TryParse(p.Id, out var nano, out _) ? nano : PartTiers.Split(p.Id).Tier; // #161
        var at = list.Select((p, i) => (p.Id, i)).ToDictionary(x => x.Id, x => x.i);
        int Category(PartDefinition p) => Math.Max(0, Array.FindIndex(PartFacts.Categories, c => c.Name == PartFacts.Category(p)));
        // A family is placed by its lowest tier's place in the list, and its category by that tier too, so Mk2 to Mk4 stay with Mk1.
        var families = list.GroupBy(p => PartTiers.Split(p.Id).Base).ToDictionary(g => g.Key, g => g.OrderBy(p => PartTiers.Split(p.Id).Tier).First());
        (int Category, int Family) Type(PartDefinition p)
        {
            var first = families[PartTiers.Split(p.Id).Base];
            return (Category(first), at[first.Id]);
        }
        return mode == Mode.ByType
            ? list.OrderBy(p => Type(p).Category).ThenBy(p => Type(p).Family).ThenBy(Tier).ToList()
            : list.OrderBy(Tier).ThenBy(p => Type(p).Category).ThenBy(p => Type(p).Family).ToList();
    }
}
