using System;
using System.Collections.Generic;
using System.Linq;

namespace SpaceAutomationSandbox.Simulation;

/// <summary>How much of something a world has.</summary>
public enum WorldAmount { Off, Rare, Normal, Often }

/// <summary>How much ore Home starts with (#173).</summary>
public enum HomeStock { None, Small, Normal, Rich }

/// <summary>An option of the New Game screen's Advanced section (#119).</summary>
public sealed record WorldOption(string Id, string Name, string Description);

/// <summary>
/// What a world has more or less of (#119), by option id. It's saved with the game and can be changed at any time, from then on.
/// What isn't listed is off, so a game saved before an option existed plays as it did.
/// </summary>
public sealed class WorldOptions
{
    public const string PointsOfInterest = "points_of_interest", SolarFlares = "solar_flares", MeteorShowers = "meteor_showers", Comets = "comets", Contracts = "contracts", Wormholes = "wormholes", MachineUprising = "machine_uprising";

    /// <summary>The options there are: one is added here and looked at where it counts; the menus and saves follow.</summary>
    public static readonly IReadOnlyList<WorldOption> All = new[]
    {
        new WorldOption(PointsOfInterest, "Points of interest", "Derelicts, ruins and anomalies to find and explore. In a running game, a change counts for star systems opened from then on."),
        new WorldOption(SolarFlares, "Solar flares", "A star stops solar panels and wears parts in the open for some minutes. Forecast; never fatal."),
        new WorldOption(MeteorShowers, "Meteor showers", "Rocks fly at craft near a planet, and leave ore on its moons. Forecast; never fatal."),
        new WorldOption(Comets, "Comets", "A comet of rare ices passes for some hours; now and then a rogue world drifts through instead, rich in metals and ice."),
        new WorldOption(MachineUprising, "Machine uprising", "Very rarely, if you run many more robot-run craft than crews can keep an eye on, some stop obeying. Warned well ahead; AI engineering and the Machine rights law help. Never for robot races."),
        new WorldOption(Wormholes, "Wormholes", "Now and then a wormhole opens in a system you're in, to another (sometimes one not yet opened), for some hours. Ships that fit go through; jobs use it while it lasts."),
        new WorldOption(Contracts, "Contracts", "Civilizations you know offer work: deliveries, surveys and rescues, for goods, goodwill, research or mining rights."),
    };

    private readonly SortedDictionary<string, WorldAmount> _amounts = new(StringComparer.Ordinal);

    /// <summary>The year's range in hours of game time (#155): a new game picks its year in it from its seed. Only used when a world is made.</summary>
    public const double DefaultYearMinHours = 20, DefaultYearMaxHours = 120, YearHoursLowest = 5, YearHoursHighest = 2_000;

    private double _yearMin = DefaultYearMinHours, _yearMax = DefaultYearMaxHours;

    public double YearMinHours { get => _yearMin; set => _yearMin = Math.Clamp(value, YearHoursLowest, YearHoursHighest); }
    public double YearMaxHours { get => _yearMax; set => _yearMax = Math.Clamp(value, YearHoursLowest, YearHoursHighest); }

    /// <summary>Home's starter deposits (#173). Only used when a world is made.</summary>
    public HomeStock HomeResources
    {
        get => _homeStock;
        set => _homeStock = Enum.IsDefined(value) ? value : throw new ArgumentOutOfRangeException(nameof(value));
    }

    private HomeStock _homeStock = HomeStock.Normal;

    /// <summary>What a new game has if nothing is changed.</summary>
    public static WorldOptions Usual() => Every(WorldAmount.Normal);

    public static WorldOptions Every(WorldAmount amount)
    {
        var options = new WorldOptions();
        foreach (var option in All) options[option.Id] = amount;
        return options;
    }

    public WorldAmount this[string id]
    {
        get => _amounts.GetValueOrDefault(id);
        set
        {
            if (!Enum.IsDefined(value)) throw new ArgumentOutOfRangeException(nameof(value));
            if (value == WorldAmount.Off) _amounts.Remove(id); else _amounts[id] = value;
        }
    }

    /// <summary>What isn't off, by id (what's saved). An option this build doesn't have is kept.</summary>
    public IReadOnlyDictionary<string, WorldAmount> Amounts => _amounts;

    public WorldOptions Copy()
    {
        var copy = new WorldOptions();
        foreach (var (id, amount) in _amounts) copy._amounts[id] = amount;
        (copy._yearMin, copy._yearMax, copy._homeStock) = (_yearMin, _yearMax, _homeStock);
        return copy;
    }

    public bool IsUsual => All.All(o => this[o.Id] == WorldAmount.Normal) && YearIsUsual && _homeStock == HomeStock.Normal;

    public bool YearIsUsual => _yearMin == DefaultYearMinHours && _yearMax == DefaultYearMaxHours;

    /// <summary>What's only chosen when a world is made, back to the usual: the year (#155) and Home's ore (#173).</summary>
    public void ResetYear() => (_yearMin, _yearMax, _homeStock) = (DefaultYearMinHours, DefaultYearMaxHours, HomeStock.Normal);

    /// <summary>One line: what differs from usual.</summary>
    public string Summary()
    {
        var changed = All.Where(o => this[o.Id] != WorldAmount.Normal).Select(o => $"{o.Name}: {this[o.Id].ToString().ToLowerInvariant()}").ToList();
        if (_homeStock != HomeStock.Normal) changed.Add($"Home's ore: {_homeStock.ToString().ToLowerInvariant()}");
        if (!YearIsUsual) changed.Add($"year {Math.Min(_yearMin, _yearMax):0}–{Math.Max(_yearMin, _yearMax):0} h");
        return changed.Count == 0 ? "everything as usual" : string.Join(", ", changed);
    }
}
