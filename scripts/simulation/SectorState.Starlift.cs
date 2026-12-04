using System;
using System.Collections.Generic;
using System.Linq;

namespace SpaceAutomationSandbox.Simulation;

/// <summary>
/// Starlifting (#199; the creator's choices: a star megastructure; hydrogen, deuterium and some metal; the star shrinks and dims, and goes
/// out if taken far enough). A star lifter round a shining star lifts its rate into its hub once a minute, split
/// <see cref="StarliftShares"/>, as far as the hub has room (freight carries it off as usual). A star isn't part of the mass ledger (only
/// what can be mined is), so what's lifted is counted as found. For each full rate an hour the star loses <see cref="StarliftStripShare"/>
/// of its starting mass (far more than is caught): it shrinks with its mass, its light falls as mass^3.5, and at
/// <see cref="StarOutShare"/> of its starting mass it goes out and the lifter stops.
/// </summary>
public sealed partial class SectorState
{
    /// <summary>What a lifted kilogram is.</summary>
    public static readonly (string Material, double Share)[] StarliftShares = { ("hydrogen", 0.80), ("deuterium", 0.08), ("metal", 0.10), ("exotic_ore", 0.02) };

    /// <summary>The share of a star's starting mass a finished lifter strips an hour.</summary>
    public const double StarliftStripShare = 0.01;

    /// <summary>A star goes out at this share of its starting mass.</summary>
    public const double StarOutShare = 0.5;

    private const long StarliftTicks = 60 * FixedStepClock.TicksPerSecond;

    /// <summary>Once a minute: lifters fill their hubs and strip their stars.</summary>
    private void StepStarlift()
    {
        if (_megas.Count == 0 || Tick % StarliftTicks != 0) return;
        foreach (var project in _megas)
        {
            if (KindOf(project) is not { Effect.StarliftKgPerHour: > 0 } kind || Share(project) is var share && share <= 0) continue;
            if (!_craftsById.TryGetValue(project.HubId, out var hub) || !_byId.TryGetValue(project.BodyId, out var star) || star.Kind != BodyKind.Star || star.IsBurnedOut) continue;
            var full = kind.Effect.StarliftKgPerHour * share / 60;
            var kg = Math.Min(full, hub.FreeCargoKg);
            if (kg < 1) continue; // the hub is full: nothing is lifted until freight takes some away
            long added = 0;
            foreach (var (material, part) in StarliftShares)
            {
                var amount = (long)Math.Floor(kg * part);
                if (amount <= 0) continue;
                hub.Inventory.Add(material, amount);
                added += amount;
            }
            DiscoveredKg += added; // from the star, which isn't in the ledger
            var strip = (long)Math.Round(star.OriginalMassKg * StarliftStripShare / 60 * (kg / (kind.Effect.StarliftKgPerHour / 60)));
            star.TakeBulk(Math.Min(strip, (long)Math.Max(0, star.MassKg - star.OriginalMassKg * StarOutShare)));
            if (!star.IsBurnedOut) continue;
            AddEvent($"{star.Name} has gone out: lifted down to half its mass, it no longer shines. {project.Name} stops.", EventKind.Danger, new TargetRef(CraftId.None, star.Id));
            Object(project, kind, hub);
        }
    }
}
