using System;
using System.Collections.Generic;
using System.Linq;

namespace SpaceAutomationSandbox.Simulation;

/// <summary>Who raised a signal (#187).</summary>
public enum SignalSource { Rule, Program, Player }

/// <summary>A signal raised in a star system: on while anyone raises it there. <see cref="Sender"/> is the craft that raised it (none for the player).</summary>
public sealed record RaisedSignal(string Name, BodyId Star, CraftId Sender, SignalSource Source);

/// <summary>A station's rule (#187): while its test holds at the station, the station raises the signal in its system.</summary>
public sealed record SignalRule
{
    public int Id { get; init; }
    public uint StationId { get; init; }
    public string Name { get; init; } = "";

    /// <summary>Measured at the station itself: material aboard, battery, fuel, health or free ports.</summary>
    public ProgramTest Test { get; init; } = new();
}

/// <summary>
/// Signals (#187; the creator's choices: named and on or off; heard across a star system; raised by station rules, program steps and the
/// player; programs test them, wait for them and go where they're raised). A Factorio-like circuit, made of words: a station says "low on
/// ice" while its ice is below 20 t, and the ships whose programs listen go and fetch some.
/// </summary>
public sealed partial class SectorState
{
    public const int MaxSignalName = 32, MaxSignalRules = 200;

    private readonly List<RaisedSignal> _signals = new();
    private readonly List<SignalRule> _signalRules = new();
    private int _nextSignalRuleId = 1;

    /// <summary>Every signal raised, by anyone, anywhere.</summary>
    public IReadOnlyList<RaisedSignal> Signals => _signals;

    public IReadOnlyList<SignalRule> SignalRules => _signalRules;

    /// <summary>A name as signals are compared: trimmed, and the same whatever the case.</summary>
    public static bool SameSignal(string a, string b) => string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);

    public bool IsSignalOn(string name, BodyId star) => _signals.Any(s => s.Star == star && SameSignal(s.Name, name));

    /// <summary>Whether a signal is on where a craft is.</summary>
    public bool IsSignalOnAt(string name, CraftState craft) => StarAt(craft.Position) is { } star && IsSignalOn(name, star.Id);

    private void Raise(string name, BodyId star, CraftId sender, SignalSource source)
    {
        name = name.Trim();
        if (name.Length == 0 || _signals.Any(s => s.Star == star && s.Sender == sender && s.Source == source && SameSignal(s.Name, name))) return;
        _signals.Add(new RaisedSignal(name, star, sender, source));
    }

    /// <summary>Clears a signal raised by programs and by hand in a system (stations' rules raise theirs again while their test holds).</summary>
    private void Lower(string name, BodyId star) => _signals.RemoveAll(s => s.Star == star && s.Source != SignalSource.Rule && SameSignal(s.Name, name));

    /// <summary>The player raises or clears a signal in a star system.</summary>
    public ActionResult SetSignal(string name, BodyId star, bool on)
    {
        name = name.Trim();
        if (name.Length is 0 or > MaxSignalName) return new(false, $"A signal's name has 1 to {MaxSignalName} characters.");
        if (!_byId.TryGetValue(star, out var where) || where.Kind != BodyKind.Star) return new(false, "That star system isn't there.");
        if (on) Raise(name, star, CraftId.None, SignalSource.Player);
        else Lower(name, star);
        return new(true, $"\"{name}\" is {(on ? "on" : "off")} in the {where.Name} system{(!on && IsSignalOn(name, star) ? ": a station's rule still raises it" : "")}.");
    }

    // --- Station rules ---

    public ActionResult AddSignalRule(uint stationId, string name, ProgramTest test)
    {
        name = name.Trim();
        if (name.Length is 0 or > MaxSignalName) return new(false, $"A signal's name has 1 to {MaxSignalName} characters.");
        if (!_craftsById.TryGetValue(new CraftId(stationId), out var station) || !IsPlayers(station) || station.IsWreck) return new(false, "Choose a station of yours.");
        if (test.Kind is not (TestKind.CargoTonnes or TestKind.PowerPercent or TestKind.FuelTonnes or TestKind.HealthPercent or TestKind.StationFreePorts)) return new(false, "A rule tests the station's stock, battery, fuel, health or free ports.");
        if (test.Kind == TestKind.CargoTonnes && (Parts is not { } parts || !parts.Materials.Contains(test.Material))) return new(false, "Choose a material.");
        if (!(test.Value is >= 0 and <= 1e9)) return new(false, "The number is out of range.");
        if (_signalRules.Count >= MaxSignalRules) return new(false, $"At most {MaxSignalRules} rules.");
        _signalRules.Add(new SignalRule { Id = _nextSignalRuleId++, StationId = stationId, Name = name, Test = test with { StationId = 0, StationChoice = 0, MaterialChoice = 0 } });
        StepSignalRules();
        return new(true, $"{station.Name} raises \"{name}\" while {DescribeRule(_signalRules[^1])}.");
    }

    public void RemoveSignalRule(int id)
    {
        var rule = _signalRules.FirstOrDefault(r => r.Id == id);
        if (rule is null) return;
        _signalRules.Remove(rule);
        _signals.RemoveAll(s => s.Source == SignalSource.Rule && s.Sender.Value == rule.StationId && SameSignal(s.Name, rule.Name) && !_signalRules.Any(r => r.StationId == rule.StationId && SameSignal(r.Name, rule.Name)));
    }

    /// <summary>What a rule waits for, in words.</summary>
    public string DescribeRule(SignalRule rule) => rule.Test.Kind == TestKind.StationFreePorts
        ? $"its free ports are {(rule.Test.Below ? "below" : "at least")} {rule.Test.Value:0}"
        : Describe(rule.Test).Replace(" aboard is", " in stock is").Replace("the battery", "its battery").Replace("health", "its health").Replace("fuel is", "its fuel is");

    private bool RuleHolds(SignalRule rule, CraftState station)
    {
        var test = rule.Test.Kind == TestKind.StationFreePorts ? rule.Test with { StationId = station.Id.Value } : rule.Test;
        return Holds(test, station, 0);
    }

    /// <summary>Once a second: each rule raises its signal while its test holds, and clears it otherwise; signals of craft that are gone go too.</summary>
    private void StepSignals()
    {
        if (Tick % FixedStepClock.TicksPerSecond != 0) return;
        _signalRules.RemoveAll(r => !_craftsById.TryGetValue(new CraftId(r.StationId), out var s) || !IsPlayers(s));
        _signals.RemoveAll(s => !s.Sender.IsNone && (!_craftsById.TryGetValue(s.Sender, out var c) || c.IsWreck || !IsPlayers(c)));
        StepSignalRules();
    }

    private void StepSignalRules()
    {
        var raised = new List<RaisedSignal>();
        foreach (var rule in _signalRules)
        {
            var station = _craftsById[new CraftId(rule.StationId)];
            if (station.IsWreck || StarAt(station.Position) is not { } star || !RuleHolds(rule, station)) continue;
            if (!raised.Any(s => s.Sender == station.Id && s.Star == star.Id && SameSignal(s.Name, rule.Name))) raised.Add(new RaisedSignal(rule.Name.Trim(), star.Id, station.Id, SignalSource.Rule));
        }
        _signals.RemoveAll(s => s.Source == SignalSource.Rule);
        _signals.InsertRange(0, raised);
    }

    // --- For programs ---

    /// <summary>The nearest station of yours raising a signal where the craft is, other than itself.</summary>
    private CraftState? SignalStation(CraftState craft, string name)
    {
        if (StarAt(craft.Position) is not { } star) return null;
        return _signals.Where(s => s.Star == star.Id && SameSignal(s.Name, name) && !s.Sender.IsNone && s.Sender != craft.Id)
            .Select(s => _craftsById.GetValueOrDefault(s.Sender)).Where(c => c is { IsWreck: false } && IsPlayers(c) && c.Stats.DockingPorts.Count > 0)
            .OrderBy(c => c!.Position.DistanceTo(craft.Position)).ThenBy(c => c!.Id.Value).FirstOrDefault();
    }

    /// <summary>A Signal step: raises or clears the signal in the ship's system.</summary>
    private StepResult DoSignal(CraftState craft, ProgramStep step)
    {
        if (StarAt(craft.Position) is not { } star || step.Text.Trim().Length == 0) return StepResult.Done;
        if (step.Off) Lower(step.Text, star.Id);
        else Raise(step.Text, star.Id, craft.Id, SignalSource.Program);
        return StepResult.Done;
    }

    internal void RestoreSignal(RaisedSignal signal) => _signals.Add(signal);

    internal void RestoreSignalRule(SignalRule rule)
    {
        _signalRules.Add(rule);
        _nextSignalRuleId = Math.Max(_nextSignalRuleId, rule.Id + 1);
    }
}
