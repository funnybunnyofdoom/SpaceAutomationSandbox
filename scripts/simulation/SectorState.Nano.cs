using System;
using System.Collections.Generic;
using System.Linq;
using SpaceAutomationSandbox.Construction;

namespace SpaceAutomationSandbox.Simulation;

/// <summary>A nano block the player made (#161): its part id (which says what's in it) and the name it has in the palette.</summary>
public sealed record NanoBlockEntry(string PartId, string Name);

/// <summary>
/// Nano blocks the player has made (#161), kept with the game for the ship editor's palette. The block itself is its part id
/// (<see cref="Construction.NanoBlocks"/>), so designs that use one work without this list; the list is only what the palette offers.
/// </summary>
public sealed partial class SectorState
{
    public const int MaxNanoNameLength = 40;

    private readonly List<NanoBlockEntry> _nanoBlocks = new();

    /// <summary>The player's nano blocks, oldest first (saved).</summary>
    public IReadOnlyList<NanoBlockEntry> NanoBlocks => _nanoBlocks;

    /// <summary>The best nano block tier researched, 0 for none.</summary>
    public int NanoTier()
    {
        var best = 0;
        for (var tier = 1; tier <= Construction.NanoBlocks.MaxTier; tier++)
            if (Tech.TryGet(Construction.NanoBlocks.TierTechs[tier - 1], out var tech) && IsTechUnlocked(tech.Id)) best = tier;
        return best;
    }

    /// <summary>Why these parts can't be made into a nano block of this tier now, or null if they can.</summary>
    public string? NanoBlocker(int tier, IReadOnlyList<string> partIds)
    {
        if (Parts is not { } parts) return "No parts are known.";
        if (tier >= 1 && tier <= Construction.NanoBlocks.MaxTier && Tech.TryGet(Construction.NanoBlocks.TierTechs[tier - 1], out var tech) && !IsTechUnlocked(tech.Id))
            return $"Research {tech.Name} first.";
        if (Construction.NanoBlocks.Blocker(parts, tier, partIds) is { } why) return why;
        var locked = partIds.FirstOrDefault(id => !IsPartUnlocked(id));
        return locked is null ? null : $"{parts.Get(locked).Name} isn't researched yet.";
    }

    /// <summary>Makes a nano block and puts it in the palette; the same parts again just rename it. Returns its entry, or why not.</summary>
    public (NanoBlockEntry? Entry, string? Error) AddNanoBlock(int tier, IReadOnlyList<string> partIds, string name)
    {
        if (NanoBlocker(tier, partIds) is { } why) return (null, why);
        var id = Construction.NanoBlocks.IdOf(tier, partIds);
        name = name.Trim();
        if (name.Length == 0) name = Parts!.Get(id).Name;
        if (name.Length > MaxNanoNameLength) name = name[..MaxNanoNameLength].TrimEnd();
        var entry = new NanoBlockEntry(id, name);
        var at = _nanoBlocks.FindIndex(e => e.PartId == id);
        if (at >= 0) _nanoBlocks[at] = entry;
        else _nanoBlocks.Add(entry);
        return (entry, null);
    }

    /// <summary>Takes a nano block out of the palette. Craft built with it keep it.</summary>
    public bool RemoveNanoBlock(string partId) => _nanoBlocks.RemoveAll(e => e.PartId == partId) > 0;

    /// <summary>Loading a save: the palette's nano blocks, as they were (ids not checked, so a save always loads).</summary>
    public void RestoreNanoBlocks(IEnumerable<NanoBlockEntry> entries)
    {
        _nanoBlocks.Clear();
        _nanoBlocks.AddRange(entries);
    }
}
