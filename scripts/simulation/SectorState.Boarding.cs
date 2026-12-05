using System;
using System.Linq;

namespace SpaceAutomationSandbox.Simulation;

/// <summary>
/// Boarding and capturing ships (#194; the creator's choices: kept simple, no new parts). An enemy ship that's disabled (every weapon
/// or every engine shot off, or half its mass gone) can be boarded: fly within <see cref="BoardReachM"/> with a ship of yours that has
/// spare crew and right-click it. Your spare crew go across against its crew; the chance is boarders ÷ (boarders + defenders). Taken,
/// the ship is yours, with as many of the boarders as its habitats hold (the rest come back) and its crew sent home; its civilization's
/// grievance eases a little, as taking a ship alive is kinder than destroying it. Beaten back, half the boarders are lost.
/// </summary>
public sealed partial class SectorState
{
    /// <summary>How close (gap between hulls) a ship must be to board.</summary>
    public const double BoardReachM = 200;

    /// <summary>Grievance eased when a civilization's ship is taken alive and its crew sent home.</summary>
    public const double CaptureGrievanceEased = 5;

    /// <summary>Is an enemy ship disabled enough to board: no weapons, no engines, or half its mass shot away? (Stations and gates aren't boarded.)</summary>
    public bool IsDisabled(CraftState craft)
    {
        if (IsPlayers(craft) || craft.IsWreck || IsGate(craft) || craft.IsTradeStation || Parts is null) return false;
        var intact = craft.IntactDesign ?? craft.Design;
        var intactStats = intact.ComputeStats(Parts);
        if (intactStats.TotalThrustN <= 0) return false; // a station
        return craft.Stats.WeaponList.Count == 0 || craft.Stats.TotalThrustN <= 0 || craft.Shape.TotalMassKg < 0.5 * intact.MassKg(Parts);
    }

    /// <summary>Its crew who fight back: its crew, or as many as its size needs if it has none recorded.</summary>
    public static int Defenders(CraftState craft) => craft.Crew > 0 ? craft.Crew : Math.Max(1, craft.Stats.CrewRequired);

    /// <summary>The crew a ship can send: those it doesn't need to fly.</summary>
    public static int Boarders(CraftState ship) => Math.Max(0, ship.Crew - ship.Stats.CrewRequired);

    /// <summary>The chance boarding works.</summary>
    public static double BoardChance(CraftState ship, CraftState target) =>
        Boarders(ship) == 0 ? 0 : (double)Boarders(ship) / (Boarders(ship) + Defenders(target));

    /// <summary>Why a ship can't board a target now, or null.</summary>
    public string? BoardBlocker(CraftState ship, CraftState target)
    {
        if (!IsPlayers(ship) || ship.IsWreck) return $"{ship.Name} isn't yours.";
        if (!IsEnemy(target) || target.IsWreck) return $"{target.Name} isn't an enemy ship.";
        if (!IsDisabled(target)) return $"{target.Name} must be disabled first: shoot off its weapons or engines.";
        if (Boarders(ship) == 0) return $"{ship.Name} has no spare crew to send ({ship.Crew} aboard, {ship.Stats.CrewRequired} needed to fly).";
        var gap = ship.Position.DistanceTo(target.Position) - ship.CollisionRadiusM - target.CollisionRadiusM;
        return gap > BoardReachM ? $"Come within {BoardReachM:0} m of it." : null;
    }

    /// <summary>Sends the ship's spare crew across: the target is taken, or they're beaten back with losses.</summary>
    public ActionResult Board(CraftId shipId, CraftId targetId)
    {
        var ship = GetCraft(shipId);
        var target = GetCraft(targetId);
        if (BoardBlocker(ship, target) is { } why) return new(false, why);
        var boarders = Boarders(ship);
        var defenders = Defenders(target);
        var chance = BoardChance(ship, target);
        var rng = new DeterministicRandom(Seed ^ ((ulong)target.Id.Value * 0x9E3779B97F4A7C15UL) ^ ((ulong)Tick * 0xB0A4D1E5UL));
        if (rng.NextDouble() >= chance)
        {
            var lost = (boarders + 1) / 2;
            ship.Crew -= lost;
            AddEvent($"{ship.Name}'s boarders were beaten back from {target.Name}: {lost} lost.", EventKind.Danger, TargetRef.Of(ship));
            return new(true, $"Beaten back from {target.Name}: {lost} of {boarders} crew lost.");
        }
        var faction = FactionById(target.FactionId);
        var stay = Math.Min(boarders, Math.Max(0, target.Stats.CrewCapacity));
        ship.Crew -= stay;
        target.Crew = stay;
        target.FactionId = 0;
        target.IsPatrol = false;
        target.IsStranded = false;
        target.Job = null;
        target.Controls = ShipControls.Idle;
        target.WeaponReadyTicks.Clear();
        if (faction is not null) faction.Grievance = Math.Max(0, faction.Grievance - CaptureGrievanceEased);
        Make("dock", target.Position);
        AddEvent($"{ship.Name} took {target.Name}{(faction is null ? "" : $"; its {faction.Name} crew of {defenders} were sent home")}. It's yours now.", EventKind.Fleet, TargetRef.Of(target));
        ReachMilestone("captured"); // #189
        return new(true, $"Captured {target.Name}.");
    }
}
