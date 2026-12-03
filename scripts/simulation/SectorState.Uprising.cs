using System;
using System.Collections.Generic;
using System.Linq;

namespace SpaceAutomationSandbox.Simulation;

/// <summary>
/// A machine uprising (#197; the creator's choices: craft stop obeying; very rare, warned well ahead, eased by cutting back on robots for a
/// while; robot races are immune; a world option, off by default, that can be turned on mid-game; AI engineering I to V lowers the risk and V
/// ends it, robot races start with all five; a Machine rights law lowers it and Organic crews only raises it; settled by a reset in person,
/// by letting them go, or by a fight). Unrest grows while you have many more robot-run craft than crewed ones, and falls otherwise; warnings
/// at 40 and 70; at 100 some robot-run craft stop obeying.
/// </summary>
public sealed partial class SectorState
{
    /// <summary>The side rebels you fight are on: not yours, hostile to you, no civilization.</summary>
    public const int RebelFactionId = -2;

    public const double UprisingWarnFirst = 40, UprisingWarnSecond = 70, ResetReachM = 1_000;

    /// <summary>Unrest among your machines, 0 to 100. Saved.</summary>
    public double MachineUnrest { get; internal set; }

    /// <summary>The robot-run craft beyond what crews can keep in line: two for each crewed craft, and four besides.</summary>
    public int MachineExcess()
    {
        int robots = 0, crewed = 0;
        foreach (var craft in _crafts)
        {
            if (!IsPlayers(craft) || craft.IsWreck || craft.Rebel) continue;
            if (craft.Crew > 0) crewed++;
            else if (craft.Stats.RobotCount > 0) robots++;
        }
        return robots - 2 * crewed - 4;
    }

    /// <summary>How much your research and laws let unrest grow: 1 with neither, 0 with AI engineering V.</summary>
    public double UnrestFactor()
    {
        var tier = Enumerable.Range(1, 5).Count(i => IsTechUnlocked($"ai_engineering_{i}"));
        var factor = new[] { 1, 0.7, 0.45, 0.25, 0.1, 0 }[tier];
        if (LawActive(Laws.MachineRights)) factor *= 0.5;
        if (LawActive(Laws.OrganicCrews)) factor *= 1.5;
        return factor;
    }

    /// <summary>Robot races don't rise against themselves.</summary>
    public bool ImmuneToUprising => Race.Crew == 0;

    /// <summary>Once a second: unrest grows or falls; warnings; at 100, an uprising. Rebels drop whatever job they're given.</summary>
    private void StepUprising()
    {
        if (Tick % FixedStepClock.TicksPerSecond != 1) return;
        foreach (var craft in _crafts) if (craft.Rebel && craft.Job is not null) craft.Job = null; // they refuse orders
        var amount = Options[WorldOptions.MachineUprising];
        if (amount == WorldAmount.Off || ImmuneToUprising) { MachineUnrest = 0; return; }
        var excess = MachineExcess();
        var perHour = excess > 0 ? excess * UnrestFactor() * amount switch { WorldAmount.Rare => 0.5, WorldAmount.Often => 2, _ => 1 } : -20;
        var before = MachineUnrest;
        MachineUnrest = Math.Clamp(MachineUnrest + perHour / 3600, 0, 100);
        if (before < UprisingWarnFirst && MachineUnrest >= UprisingWarnFirst)
            AddEvent($"Your machines are restless: you run {excess} more robot-run craft than your crews can keep an eye on. Crew some, park some, or research AI engineering.", EventKind.Danger);
        if (before < UprisingWarnSecond && MachineUnrest >= UprisingWarnSecond)
            AddEvent("Machine unrest is high: some robot-run craft may soon stop obeying. Ease back on robots for a while.", EventKind.Danger);
        if (MachineUnrest >= 100) Uprise();
    }

    private void Uprise()
    {
        MachineUnrest = 30;
        var candidates = _crafts.Where(c => IsPlayers(c) && !c.IsWreck && !c.Rebel && c.Crew == 0 && c.Stats.RobotCount > 0 && c.Id != PilotCraftId).OrderBy(c => c.Id.Value).ToList();
        if (candidates.Count == 0) return;
        var rng = new DeterministicRandom(Seed ^ NewGame.SeedFromText("uprising") ^ (ulong)Tick);
        var count = Math.Clamp((int)Math.Ceiling(candidates.Count * 0.15), 1, 12);
        for (var i = 0; i < count && candidates.Count > 0; i++)
        {
            var craft = candidates[(int)(rng.NextDouble() * candidates.Count)];
            candidates.Remove(craft);
            craft.Rebel = true;
            craft.Job = null;
            craft.Controls = ShipControls.Idle;
            craft.TowingId = CraftId.None;
        }
        AddEvent($"Machine uprising: {count} robot-run craft stop obeying. Reset them in person, let them go, or fight them (right-click one).", EventKind.Danger,
            TargetRef.Of(_crafts.First(c => c.Rebel && IsPlayers(c))));
    }

    public IReadOnlyList<CraftState> Rebels => _crafts.Where(c => c.Rebel && !c.IsWreck).ToList();

    /// <summary>Why the craft you fly can't reset a rebel now, or null.</summary>
    public string? ResetBlocker(CraftState pilot, CraftState rebel)
    {
        if (!rebel.Rebel || !IsPlayers(rebel)) return $"{rebel.Name} isn't one of your rebels.";
        var gap = pilot.Position.DistanceTo(rebel.Position) - pilot.CollisionRadiusM - rebel.CollisionRadiusM;
        return gap > ResetReachM ? $"Come within {ResetReachM / 1000:0} km of it." : null;
    }

    /// <summary>A reset in person: it obeys again, with a new ship mind (the old one's name goes).</summary>
    public ActionResult ResetRebel(CraftId pilotId, CraftId rebelId)
    {
        var rebel = GetCraft(rebelId);
        if (ResetBlocker(GetCraft(pilotId), rebel) is { } why) return new(false, why);
        rebel.Rebel = false;
        foreach (var mind in PeopleOn(rebel.Id).Where(p => p.IsMind).ToList()) { Assign(mind, CraftId.None, mind.Role); _people.Remove(mind); }
        AddEvent($"{rebel.Name} was reset and obeys again, with a new mind.", EventKind.Fleet, TargetRef.Of(rebel));
        return new(true, $"{rebel.Name} is reset.");
    }

    /// <summary>Let them go: they leave to found a small machine civilization of their own, friendly to you, if there's an unclaimed system for it.</summary>
    public ActionResult LetRebelsGo()
    {
        var rebels = _crafts.Where(c => c.Rebel && IsPlayers(c) && !c.IsWreck).ToList();
        if (rebels.Count == 0) return new(false, "There are no rebels.");
        var before = ComputeMassLedger().TotalKg;
        var star = _stars.Where(s => FactionAtStar(s.Id) is null && s.Orbit is not null).OrderBy(s => s.Id.Value).FirstOrDefault();
        foreach (var craft in rebels)
        {
            foreach (var docked in _crafts.Where(c => c.DockedToCraftId == craft.Id).ToList()) TryUndock(docked.Id);
            RemoveCraft(craft);
        }
        _ejectedKg[ScrapMaterial] = _ejectedKg.GetValueOrDefault(ScrapMaterial) + (before - ComputeMassLedger().TotalKg); // gone with them
        if (star is null) { AddEvent($"{rebels.Count} rebel craft left for the deep dark between the stars.", EventKind.Fleet); return new(true, "They're gone."); }
        var faction = MeetCivilization(star, cultureId: "pacifist", baseline: 40);
        if (Parts?.Races.TryGet("robotic", out var robots) == true) SetRace(faction, robots);
        faction.Name = "Free Machines";
        AddEvent($"{rebels.Count} rebel craft left to found the Free Machines in the {star.Name} system. They part on good terms.", EventKind.Civilization, new TargetRef(CraftId.None, star.Id));
        return new(true, "They're free.");
    }

    /// <summary>Fight them: the rebels turn on you, and your guns on them.</summary>
    public ActionResult FightRebels()
    {
        var rebels = _crafts.Where(c => c.Rebel && IsPlayers(c) && !c.IsWreck).ToList();
        if (rebels.Count == 0) return new(false, "There are no rebels.");
        foreach (var craft in rebels) { craft.FactionId = RebelFactionId; craft.Cloaked = false; }
        AddEvent($"You move against the rebels: {rebels.Count} craft. Your guns will fire on them, and theirs on you.", EventKind.Danger);
        return new(true, "To arms.");
    }
}
