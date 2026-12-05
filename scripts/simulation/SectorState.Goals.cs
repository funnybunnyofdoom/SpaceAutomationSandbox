using System;
using System.Collections.Generic;
using System.Linq;

namespace SpaceAutomationSandbox.Simulation;

/// <summary>A challenge start (#188), chosen on the New Game screen.</summary>
public enum Scenario { None, NoHome, LoneMachine, Dismantle, TypeOne }

/// <summary>How a timed scenario went (#188).</summary>
public enum ScenarioOutcome { None, Won, TimeUp }

/// <summary>A scenario's words and limit (#188): <see cref="Hours"/> of game time to do it in, 0 for none.</summary>
public sealed record ScenarioInfo(Scenario Id, string Key, string Name, string Description, double Hours, string Goal = "")
{
    public static readonly IReadOnlyList<ScenarioInfo> All = new ScenarioInfo[]
    {
        new(Scenario.None, "", "None: the sandbox", "A normal game: Home, its shipyard, and the galaxy to grow into.", 0),
        new(Scenario.NoHome, "no_home", "No Home", "One ship, a little stock and your shipyard packed as a kit in its hold. No Home colony, and no help from Home: deploy the yard somewhere, move its crew in and build everything from there.", 0),
        new(Scenario.LoneMachine, "lone_machine", "Lone machine", "A robot race's start: one self-repairing ship with your shipyard packed in its hold, and nothing else. The civilizations out there are colder to you than usual.", 0),
        new(Scenario.Dismantle, "dismantle", "Dismantle a planet in 50 hours", "A normal start. Mine a whole planet or moon away within 50 hours of game time. When time is up you're told, and you can carry on.", 50, "Mine a planet or moon away completely"),
        new(Scenario.TypeOne, "type_one", "Type I in 20 hours", "A normal start. Make 100 MW of power (Kardashev Type I) within 20 hours of game time. When time is up you're told, and you can carry on.", 20, "Reach Kardashev Type I: 100 MW"),
    };

    public static ScenarioInfo Of(Scenario id) => All.First(s => s.Id == id);

    public static Scenario FromKey(string? key) => All.FirstOrDefault(s => s.Key == (key ?? ""))?.Id ?? throw new FormatException($"Unknown scenario '{key}'.");
}

/// <summary>
/// Long goals and scenarios (#188; the creator's choices: the Kardashev scale, measured by the power your civilization makes, at 100 MW, 2 GW and
/// 40 GW for Types I, II and III, each 20 times the last, so it reads in between; three goals side by side: Kardashev, uncover the precursors, unite
/// the civilizations; each reached gets a card and an achievement, then you carry on; scenarios: No Home, Lone machine, Dismantle a planet in
/// 50 hours, Type I in 20 hours). There's no losing: a timed scenario's time running out is only said.
/// </summary>
public sealed partial class SectorState
{
    public const double TypeOneKW = 100_000, TypeTwoKW = 2_000_000, TypeThreeKW = 40_000_000;

    /// <summary>Uniting the civilizations takes at least this many met, all friendly at once.</summary>
    public const int UniteAtLeast = 3;

    /// <summary>How much colder civilizations start towards a lone machine (#188).</summary>
    public const double LoneMachineColder = 30;

    /// <summary>The power your civilization makes now, kW: every craft's sunlight, heat and megastructure power, and its generators' rating where it holds what they burn. Worked out once a second; not saved.</summary>
    public double CivilizationKW { get; private set; }

    /// <summary>Where the power puts you on the Kardashev scale: 1, 2, 3 at the levels, 20 times the power a step; 0 below a twentieth of Type I.</summary>
    public static double KardashevOf(double kw) => kw <= 0 ? 0 : Math.Max(0, 1 + Math.Log(kw / TypeOneKW) / Math.Log(TypeTwoKW / TypeOneKW));

    public double Kardashev => KardashevOf(CivilizationKW);

    /// <summary>The power each level needs, Type I first.</summary>
    public static readonly double[] TypeKW = { TypeOneKW, TypeTwoKW, TypeThreeKW };

    public Scenario Scenario { get; internal set; }
    public ScenarioOutcome ScenarioOutcome { get; internal set; }

    /// <summary>The tick a timed scenario's time is up, or 0.</summary>
    public long ScenarioEndTick => ScenarioInfo.Of(Scenario).Hours is > 0 and var hours ? (long)(hours * 3600 * FixedStepClock.TicksPerSecond) : 0;

    /// <summary>A start without Home (#188): no colony there and no emergency kit from it.</summary>
    public bool Homeless => Scenario is Scenario.NoHome or Scenario.LoneMachine;

    /// <summary>The civilizations met, and how many are friendly.</summary>
    public (int Met, int Friendly) Unity => (_factions.Count, _factions.Count(f => f.Disposition == Disposition.Friendly));

    /// <summary>All the civilizations met are friendly, and there are enough of them.</summary>
    public bool United => _factions.Count >= UniteAtLeast && _factions.All(f => f.Disposition == Disposition.Friendly);

    /// <summary>Precursor chapters read, of how many the trail has.</summary>
    public (int Read, int Chapters) PrecursorProgress => (TrailSites.Count(p => p.Done), TrailKind?.Names.Count ?? 0);

    internal void RestoreScenario(Scenario scenario, ScenarioOutcome outcome) => (Scenario, ScenarioOutcome) = (scenario, outcome);

    /// <summary>Once a second: the power made, and a timed scenario won or out of time.</summary>
    private void StepGoals()
    {
        if (Tick % FixedStepClock.TicksPerSecond != 1) return;
        CivilizationKW = PowerMadeKW();
        if (ScenarioOutcome != ScenarioOutcome.None || ScenarioEndTick == 0) return;
        var won = Scenario switch { Scenario.Dismantle => _milestones.ContainsKey("dismantled"), Scenario.TypeOne => Kardashev >= 1, _ => false };
        var info = ScenarioInfo.Of(Scenario);
        if (won)
        {
            ScenarioOutcome = ScenarioOutcome.Won;
            AddEvent($"Scenario won: {info.Name}, with {(ScenarioEndTick - Tick) * FixedStepClock.TickSeconds / 3600:0.0} hours to spare.", EventKind.Milestone);
            ReachMilestone(Scenario == Scenario.Dismantle ? "beat_dismantle" : "beat_type_one");
        }
        else if (Tick >= ScenarioEndTick)
        {
            ScenarioOutcome = ScenarioOutcome.TimeUp;
            AddEvent($"Time is up for the scenario: {info.Name}. Carry on as you like.", EventKind.Milestone);
        }
    }

    private double PowerMadeKW()
    {
        var kw = 0.0;
        foreach (var craft in _crafts)
        {
            if (!IsPlayers(craft) || craft.IsWreck) continue;
            kw += (craft.SolarKJThisTick + craft.GeothermalKJThisTick + craft.StellarHeatKJThisTick) / FixedStepClock.TickSeconds + MegaPowerKW(craft);
            foreach (var generator in craft.Stats.GeneratorList)
                if (generator.BurnsKg.All(b => craft.Inventory[b.Key] > 0)) kw += generator.KW;
        }
        return kw;
    }
}
