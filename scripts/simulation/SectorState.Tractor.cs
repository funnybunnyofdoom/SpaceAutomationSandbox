using System;
using System.Linq;

namespace SpaceAutomationSandbox.Simulation;

/// <summary>
/// Tractor beams and cloaking (#193; the creator's choices: a tractor beam tows craft, Mk1 to Mk4 by reach and mass, using power while it
/// holds, with a Tow program step and a menu for you; cloaking is a Mk1 to Mk4 part for you (late research) and for the few civilizations
/// that have it, and their raiders: it costs power, and firing or docking drops it for a while).
/// </summary>
public sealed partial class SectorState
{
    /// <summary>The line is taut at this share of the beam's reach; beyond 1.5 reaches the beam lets go.</summary>
    public const double TowLeashShare = 0.5;

    /// <summary>Firing or docking drops a cloak for this long.</summary>
    public const double CloakBrokenS = 30;

    /// <summary>About one civilization in six has cloaking (#193): their raiders and patrols arrive cloaked.</summary>
    public const double CloakingCivilizationChance = 1.0 / 6;

    /// <summary>Sensors see cloaked craft this share of their survey range further out.</summary>
    public const double SensorCloakShare = 0.05;

    // --- Towing ---

    /// <summary>Why a craft can't take another in tow now, or null.</summary>
    public string? TowBlocker(CraftState tower, CraftState target)
    {
        if (tower.Stats.TractorRangeM <= 0) return $"{tower.Name} has no tractor beam.";
        if (tower == target) return "It can't tow itself.";
        if (!tower.TowingId.IsNone) return $"{tower.Name} is already towing.";
        if (tower.IsDocked || tower.IsLanded || tower.Transit is not null) return $"{tower.Name} must be flying free.";
        if (target.IsDocked || target.IsLanded || target.Transit is not null) return $"{target.Name} is docked or landed.";
        if (target.MassKg > tower.Stats.TractorMaxKg) return $"{target.Name} is {target.MassKg / 1000:N0} t; the beam holds {tower.Stats.TractorMaxKg / 1000:N0} t.";
        var gap = tower.Position.DistanceTo(target.Position) - tower.CollisionRadiusM - target.CollisionRadiusM;
        if (gap > tower.Stats.TractorRangeM) return $"Come within {tower.Stats.TractorRangeM:N0} m of {target.Name}.";
        if (IsHidden(target, tower)) return $"{target.Name} can't be seen.";
        return null;
    }

    public ActionResult StartTow(CraftId towerId, CraftId targetId)
    {
        var tower = GetCraft(towerId);
        var target = GetCraft(targetId);
        if (TowBlocker(tower, target) is { } why) return new(false, why);
        if (target.RailOrbit is { } rail) { target.Velocity = RailVelocityAt(rail, TimeS); target.RailOrbit = null; } // off its rails
        tower.TowingId = target.Id;
        return new(true, $"{tower.Name} has {target.Name} in its tractor beam.");
    }

    public ActionResult StopTow(CraftId towerId)
    {
        var tower = GetCraft(towerId);
        if (tower.TowingId.IsNone) return new(false, $"{tower.Name} isn't towing anything.");
        tower.TowingId = CraftId.None;
        return new(true, $"{tower.Name} let go.");
    }

    /// <summary>Every tick, after craft have moved: a taut beam pulls the two together, sharing their momentum; it costs the tower power.</summary>
    private void StepTows()
    {
        foreach (var tower in _crafts)
        {
            if (tower.TowingId.IsNone) continue;
            if (!_craftsById.TryGetValue(tower.TowingId, out var towed) || tower.IsWreck || tower.IsDocked || tower.IsLanded || tower.Transit is not null || towed.IsDocked || towed.IsLanded || towed.Transit is not null
                || tower.Stats.TractorRangeM <= 0 || towed.MassKg > tower.Stats.TractorMaxKg)
            { Drop(tower, towed, "the beam let go"); continue; }
            if (!tower.LegacyFreePower && !TryUsePower(tower, tower.Stats.TractorPowerKW * FixedStepClock.TickSeconds)) { Drop(tower, towed, "no power for the beam"); continue; }
            var offset = towed.Position - tower.Position;
            var distance = offset.Length;
            var leash = tower.Stats.TractorRangeM * TowLeashShare + tower.CollisionRadiusM + towed.CollisionRadiusM;
            if (distance > leash * 3 + tower.Stats.TractorRangeM) { Drop(tower, towed, "it got away"); continue; }
            if (distance <= leash) continue;
            var direction = offset * (1 / distance);
            var closing = (towed.Velocity - tower.Velocity).X * direction.X + (towed.Velocity - tower.Velocity).Y * direction.Y;
            if (closing > 0) // moving apart along the line: share the momentum along it
            {
                var (a, b) = (tower.MassKg, towed.MassKg);
                tower.Velocity += direction * (closing * b / (a + b));
                towed.Velocity -= direction * (closing * a / (a + b));
            }
            towed.Position = tower.Position + direction * leash;
        }

        void Drop(CraftState tower, CraftState? towed, string why)
        {
            tower.TowingId = CraftId.None;
            if (IsPlayers(tower)) AddEvent($"{tower.Name} lost hold of {towed?.Name ?? "its tow"}: {why}.", EventKind.Fleet, TargetRef.Of(tower));
        }
    }

    // --- Cloaking ---

    /// <summary>Whether a civilization cloaks (from the seed and its number: nothing to save).</summary>
    public bool Cloaks(Faction faction) => new DeterministicRandom(Seed ^ NewGame.SeedFromText("cloaking") ^ ((ulong)faction.Id * 0x9E3779B97F4A7C15UL)).NextDouble() < CloakingCivilizationChance;

    /// <summary>How close a cloaked craft can be seen from (a civilization's without the part, as a Mk1).</summary>
    public static double RevealM(CraftState craft) => craft.Stats.CloakRevealM > 0 ? craft.Stats.CloakRevealM : 1000;

    /// <summary>Is the craft hidden from an observer: cloaked, not just fired or docked, and further than it shows (sensors see a little further).</summary>
    public bool IsHidden(CraftState craft, CraftState observer)
    {
        if (!craft.Cloaked || Tick < craft.CloakBrokenUntilTick || craft.FactionId == observer.FactionId) return false;
        return craft.Position.DistanceTo(observer.Position) > RevealM(craft) + SurveyRangeOf(observer) * SensorCloakShare;
    }

    /// <summary>Hidden from every craft of yours (for the view and your guns).</summary>
    public bool HiddenFromYou(CraftState craft)
    {
        if (!craft.Cloaked || IsPlayers(craft) || Tick < craft.CloakBrokenUntilTick) return false;
        foreach (var mine in _crafts) if (IsPlayers(mine) && !mine.IsWreck && !IsHidden(craft, mine)) return false;
        return true;
    }

    public ActionResult SetCloak(CraftId craftId, bool on)
    {
        var craft = GetCraft(craftId);
        if (on && craft.Stats.CloakRevealM <= 0) return new(false, $"{craft.Name} has no cloaking device.");
        if (on && craft.IsDocked) return new(false, "Undock first.");
        craft.Cloaked = on;
        return new(true, on ? $"{craft.Name} is cloaked: hidden beyond {craft.Stats.CloakRevealM:N0} m." : $"{craft.Name} is visible.");
    }

    /// <summary>Firing or docking drops the cloak for a while.</summary>
    private void BreakCloak(CraftState craft)
    {
        if (craft.Cloaked) craft.CloakBrokenUntilTick = Tick + (long)(CloakBrokenS * FixedStepClock.TicksPerSecond);
    }

    /// <summary>Every tick: your cloaked craft pay for it; without the power or the part, the cloak goes.</summary>
    private void StepCloaks()
    {
        foreach (var craft in _crafts)
        {
            if (!craft.Cloaked) continue;
            if (craft.IsWreck) { craft.Cloaked = false; continue; }
            if (!IsPlayers(craft) || Tick < craft.CloakBrokenUntilTick) continue; // civilizations' cloaks are theirs to run
            if (craft.Stats.CloakRevealM <= 0 || !craft.LegacyFreePower && !TryUsePower(craft, craft.Stats.CloakPowerKW * FixedStepClock.TickSeconds))
            {
                craft.Cloaked = false;
                AddEvent($"{craft.Name}'s cloak failed: {(craft.Stats.CloakRevealM <= 0 ? "no working device" : "not enough power")}.", EventKind.Fleet, TargetRef.Of(craft));
            }
        }
    }
}
