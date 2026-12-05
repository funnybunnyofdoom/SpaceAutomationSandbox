using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace SpaceAutomationSandbox.Construction;

/// <summary>How a civilization that wants, or opposes, a law sees a race: points on its starting and lasting attitude.</summary>
public sealed record RaceLeaning
{
    public double Wants { get; init; }
    public double Opposes { get; init; }
}

/// <summary>A trait a race may have (#116): what it changes, and the words for more and less of it.</summary>
public sealed record RaceTrait(string Id, string Name, string More, string Less);

/// <summary>The traits there are. Each is a percentage from −<see cref="Limit"/> to +<see cref="Limit"/>; the simulation applies them.</summary>
public static class RaceTraits
{
    public const int Limit = 50;

    public const string Mining = "mining", Building = "building", Refining = "refining", Research = "research",
        Power = "power", CrewSupplies = "crewSupplies", CrewGrowth = "crewGrowth", RecruitCost = "recruitCost";

    public static readonly IReadOnlyList<RaceTrait> All = new[]
    {
        new RaceTrait(Mining, "Mining speed", "Mines {0}% faster", "Mines {0}% slower"),
        new RaceTrait(Building, "Building speed", "Builds, refits and repairs {0}% faster", "Builds, refits and repairs {0}% slower"),
        new RaceTrait(Refining, "Refining speed", "Refines {0}% faster", "Refines {0}% slower"),
        new RaceTrait(Research, "Research speed", "Researches {0}% faster", "Researches {0}% slower"),
        new RaceTrait(Power, "Machines' power use", "Machines use {0}% more power", "Machines use {0}% less power"),
        new RaceTrait(CrewSupplies, "Crew food and water", "Crew need {0}% more food and water", "Crew need {0}% less food and water"),
        new RaceTrait(CrewGrowth, "Crew growth", "Crew grow {0}% faster", "Crew grow {0}% slower"),
        new RaceTrait(RecruitCost, "Recruiting cost", "Recruiting costs {0}% more", "Recruiting costs {0}% less"),
    };
}

/// <summary>How a civilization of a race behaves (#125): each a percentage from −<see cref="RaceTraits.Limit"/> to +<see cref="RaceTraits.Limit"/>.</summary>
public static class CivilizationTraits
{
    public const string PatrolShips = "patrolShips", PatrolRebuild = "patrolRebuild", RaidSize = "raidSize", RaidRate = "raidRate", TradeMargin = "tradeMargin", TradeStock = "tradeStock";

    public const int MaxFavours = 4;

    /// <summary>How much more a civilization pays for a good it favours.</summary>
    public const double FavourFactor = 1.5;

    public static readonly IReadOnlyList<RaceTrait> All = new[]
    {
        new RaceTrait(PatrolShips, "Patrol size", "Keeps {0}% more patrol ships", "Keeps {0}% fewer patrol ships"),
        new RaceTrait(PatrolRebuild, "Patrol rebuilding", "Replaces lost patrol ships {0}% faster", "Replaces lost patrol ships {0}% slower"),
        new RaceTrait(RaidSize, "Raid size", "Raids with {0}% more ships", "Raids with {0}% fewer ships"),
        new RaceTrait(RaidRate, "Raids", "Raids {0}% more often when hostile", "Raids {0}% less often when hostile"),
        new RaceTrait(TradeMargin, "Trade margin", "Takes a {0}% bigger margin in trade", "Takes a {0}% smaller margin in trade"),
        new RaceTrait(TradeStock, "Trade stock", "Stocks {0}% more of what it sells", "Stocks {0}% less of what it sells"),
    };
}

/// <summary>
/// The world a race thrives on (#205): its ideal temperature, air and water, which habitability measures worlds against and its colonies
/// terraform toward. Air or water of 0: it doesn't need any (machines). Costs no points: it only makes other worlds suit it.
/// </summary>
public sealed record RaceClimate
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.Never)]
    public double TempK { get; init; } = 288;

    /// <summary>Atmospheres.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.Never)]
    public double Air { get; init; } = 1;

    /// <summary>Share of the surface.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.Never)]
    public double Water { get; init; } = 0.6;

    public const double MinTempK = 180, MaxTempK = 380, MaxAir = 3;

    /// <summary>Earth's: Human's, and any race's that doesn't say.</summary>
    public static readonly RaceClimate Usual = new();

    /// <summary>"15 °C, 1 atm of air, 60% water".</summary>
    public string Words => $"{TempK - 273:0} °C, " + (Air > 0 ? $"{Air:0.#} atm of air" : "no air needed") + ", " + (Water > 0 ? $"{Water * 100:0}% water" : "no water needed");
}

/// <summary>Who the player is (#97, #116), from data/races/&lt;id&gt;/race.json: how the game starts, its traits, and how civilizations see it.</summary>
public sealed record RaceDefinition
{
    public int SchemaVersion { get; init; }
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public string Description { get; init; } = "";

    /// <summary>A race of the player's own (#117): the built-in race whose portrait it has, "plain", or empty for its own picture.</summary>
    public string Picture { get; init; } = "";

    /// <summary>One the player made (#117): its id says so.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsCustom => Id.StartsWith(RaceFiles.CustomPrefix, StringComparison.Ordinal);

    /// <summary>Place in the list; the same: by id. Human is always first.</summary>
    public int Order { get; init; } = 100;

    /// <summary>Anything to say on the New Game screen beyond what its data says by itself.</summary>
    public List<string> Notes { get; init; } = new();

    /// <summary>The interface's accent colour, "#rrggbb"; empty for the usual one.</summary>
    public string Accent { get; init; } = "";

    /// <summary>A light tint for its ships' parts, "#rrggbb" (#130); empty for none.</summary>
    public string HullTint { get; init; } = "";

    /// <summary>By <see cref="RaceTraits"/> id: percent.</summary>
    public Dictionary<string, int> Traits { get; init; } = new();

    /// <summary>People at the starting shipyard.</summary>
    public int Crew { get; init; }

    /// <summary>The starting shipyard has food and water.</summary>
    public bool Supplies { get; init; }

    /// <summary>More (or less) of a material in the starting shipyard, kg.</summary>
    public Dictionary<string, long> StockKg { get; init; } = new();

    /// <summary>Parts of the starting shipyard that are something else, old id to new.</summary>
    public Dictionary<string, string> ShipyardParts { get; init; } = new();

    /// <summary>Tech it starts with.</summary>
    public List<string> Tech { get; init; } = new();

    /// <summary>Laws it can't pass, with the reason.</summary>
    public Dictionary<string, string> BlockedLaws { get; init; } = new();

    /// <summary>By law: what civilizations with a view on it think of this race.</summary>
    public Dictionary<string, RaceLeaning> Leanings { get; init; } = new();

    /// <summary>The civilizations you meet can be of this race (#118); for the player's own, only if they say so.</summary>
    public bool Civilization { get; init; }

    /// <summary>The cultures such a civilization may have; none listed: any.</summary>
    public List<string> Cultures { get; init; } = new();

    /// <summary>How such a civilization sees a player of another race, by race id. Its own it sees <see cref="SharedView"/> warmer.</summary>
    public Dictionary<string, double> Views { get; init; } = new();

    /// <summary>What its civilizations may be called; none: the usual names.</summary>
    public List<string> CivilizationNames { get; init; } = new();

    public const double SharedView = 10, MaxView = 50;

    public double ViewOf(RaceDefinition player) => Views.TryGetValue(player.Id, out var view) ? view : player.Id == Id ? SharedView : 0;

    /// <summary>The world it thrives on (#205); null: Earth's.</summary>
    public RaceClimate? Climate { get; init; }

    [System.Text.Json.Serialization.JsonIgnore]
    public RaceClimate Habitat => Climate ?? RaceClimate.Usual;

    /// <summary>What the first ship and the shipyard are called.</summary>
    public string ShipName { get; init; } = "Player";
    public string ShipyardName { get; init; } = "Shipyard";

    /// <summary>Goal hints that differ, by goal id.</summary>
    public Dictionary<string, string> GoalHints { get; init; } = new();

    /// <summary>As a civilization (#125): by <see cref="CivilizationTraits"/> id, percent.</summary>
    public Dictionary<string, int> CivTraits { get; init; } = new();

    /// <summary>Goods its civilizations pay more for (#125).</summary>
    public List<string> Favours { get; init; } = new();

    /// <summary>A race of the player's own: its starting ship and shipyard as design files (#125); empty for the usual.</summary>
    public string? ShipDesign { get; init; }
    public string? ShipyardDesign { get; init; }

    /// <summary>What a civilization trait multiplies by: 1 without it.</summary>
    public double CivFactor(string trait) => CivTraits.TryGetValue(trait, out var percent) ? (100 + percent) / 100.0 : 1;

    /// <summary>Its civilizations' own designs (#125): patrol.json, raider.json and trade_station.json in its folder.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public ShipDesign? Patrol { get; init; }

    [System.Text.Json.Serialization.JsonIgnore]
    public ShipDesign? Raider { get; init; }

    [System.Text.Json.Serialization.JsonIgnore]
    public ShipDesign? TradeStation { get; init; }

    /// <summary>Its own starting designs (ship.json, shipyard.json), if it has any.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public ShipDesign? Ship { get; init; }

    [System.Text.Json.Serialization.JsonIgnore]
    public ShipDesign? Shipyard { get; init; }

    /// <summary>The civilization's lasting view of this race, from its stances on laws.</summary>
    public double Leaning(Func<string, int> stanceOn) =>
        Leanings.Sum(l => stanceOn(l.Key) is var stance && stance > 0 ? l.Value.Wants : stance < 0 ? l.Value.Opposes : 0);

    /// <summary>What a trait multiplies by: 1 without it.</summary>
    public double Factor(string trait) => Traits.TryGetValue(trait, out var percent) ? (100 + percent) / 100.0 : 1;
}

/// <summary>A race's files: its folder's name and what's in it.</summary>
public sealed record RaceSource(string Folder, string? Race, string? Ship = null, string? Shipyard = null, bool Custom = false, string? Patrol = null, string? Raider = null, string? TradeStation = null);

/// <summary>The races, Human first; the default, and what older saves play. A race that can't be used is left out, with the reason.</summary>
public sealed class RaceCatalog
{
    public const int SchemaVersion = 2;
    public const string HumanId = "human";
    public const int MaxName = 40, MaxDescription = 200;

    /// <summary>Human alone, as the game played before races (bare tests, tools, and if its own file can't be used).</summary>
    public static readonly RaceCatalog HumanOnly = new(new[] { new RaceDefinition { SchemaVersion = SchemaVersion, Id = HumanId, Name = "Human", Crew = 4, Supplies = true } }, Array.Empty<string>());

    private readonly List<RaceDefinition> _races;

    private RaceCatalog(IEnumerable<RaceDefinition> races, IReadOnlyList<string> problems)
    {
        _races = races.OrderBy(r => r.Id != HumanId).ThenBy(r => r.IsCustom).ThenBy(r => r.Order).ThenBy(r => r.Id, StringComparer.Ordinal).ToList();
        Problems = problems;
    }

    public IReadOnlyList<RaceDefinition> Races => _races;

    /// <summary>Races that couldn't be used, and why.</summary>
    public IReadOnlyList<string> Problems { get; }

    public RaceDefinition Default => _races[0];

    public bool TryGet(string id, out RaceDefinition race) => (race = _races.FirstOrDefault(r => r.Id == id)!) is not null;

    public static RaceCatalog Load(IEnumerable<RaceSource> sources, PartCatalog catalog, IReadOnlyCollection<string> laws)
    {
        var races = new List<RaceDefinition>();
        var problems = new List<string>();
        foreach (var source in sources.OrderBy(s => s.Folder, StringComparer.Ordinal))
        {
            try { races.Add(Read(source, catalog, laws)); }
            catch (Exception e) when (e is FormatException or JsonException or ArgumentException) { problems.Add($"{source.Folder}: {e.Message}"); }
        }
        if (races.All(r => r.Id != HumanId)) races.Add(HumanOnly.Default);
        return new RaceCatalog(races, problems);
    }

    /// <summary>Checks a race wherever it came from; what's left out of it is empty, not missing.</summary>
    /// <exception cref="FormatException">It can't be used; the message says why.</exception>
    public static RaceDefinition Check(RaceDefinition given, PartCatalog catalog, IReadOnlyCollection<string> laws)
    {
        var race = given with
        {
            Name = given.Name ?? "", Description = given.Description ?? "", Accent = given.Accent ?? "", Picture = given.Picture ?? "", Notes = given.Notes ?? new(), Traits = given.Traits ?? new(), StockKg = given.StockKg ?? new(),
            ShipyardParts = given.ShipyardParts ?? new(), Tech = given.Tech ?? new(), BlockedLaws = given.BlockedLaws ?? new(), Leanings = given.Leanings ?? new(), GoalHints = given.GoalHints ?? new(),
            Cultures = given.Cultures ?? new(), Views = given.Views ?? new(), CivilizationNames = given.CivilizationNames ?? new(), ShipName = given.ShipName ?? "", ShipyardName = given.ShipyardName ?? "",
            CivTraits = given.CivTraits ?? new(), Favours = given.Favours ?? new(), HullTint = given.HullTint ?? "", ShipDesign = given.ShipDesign is { Length: > 0 } ship ? ship : null, ShipyardDesign = given.ShipyardDesign is { Length: > 0 } yard ? yard : null,
        };
        if (race.Leanings.Values.Any(l => l is null) || race.Tech.Any(t => t is null) || race.ShipyardParts.Values.Any(p => p is null) || race.Cultures.Any(c => c is null) || race.CivilizationNames.Any(string.IsNullOrWhiteSpace)) throw new FormatException("something in it is empty.");
        if (race.SchemaVersion != SchemaVersion) throw new FormatException($"race.json is schemaVersion {race.SchemaVersion}; this build reads {SchemaVersion}.");
        if (string.IsNullOrWhiteSpace(race.Name)) throw new FormatException("it has no name.");
        if (race.Name.Length > MaxName || race.ShipName.Length > MaxName || race.ShipyardName.Length > MaxName || race.Description.Length > MaxDescription) throw new FormatException($"names have at most {MaxName} characters, descriptions {MaxDescription}.");
        if (race.Crew < 0) throw new FormatException("crew can't be below 0.");
        if (race.Accent.Length > 0 && !System.Text.RegularExpressions.Regex.IsMatch(race.Accent, "^#[0-9a-fA-F]{6}$")) throw new FormatException($"accent '{race.Accent}' isn't #rrggbb.");
        if (race.HullTint.Length > 0 && !System.Text.RegularExpressions.Regex.IsMatch(race.HullTint, "^#[0-9a-fA-F]{6}$")) throw new FormatException($"hullTint '{race.HullTint}' isn't #rrggbb.");
        if (string.IsNullOrWhiteSpace(race.ShipName) || string.IsNullOrWhiteSpace(race.ShipyardName)) throw new FormatException("the ship and the shipyard need names.");
        foreach (var (trait, percent) in race.Traits)
        {
            if (RaceTraits.All.All(t => t.Id != trait)) throw new FormatException($"unknown trait '{trait}'. There are: {string.Join(", ", RaceTraits.All.Select(t => t.Id))}.");
            if (Math.Abs(percent) > RaceTraits.Limit) throw new FormatException($"trait '{trait}' is {percent}%; it must be from -{RaceTraits.Limit} to {RaceTraits.Limit}.");
        }
        foreach (var (trait, percent) in race.CivTraits) // #125
        {
            if (CivilizationTraits.All.All(t => t.Id != trait)) throw new FormatException($"unknown civilization trait '{trait}'. There are: {string.Join(", ", CivilizationTraits.All.Select(t => t.Id))}.");
            if (Math.Abs(percent) > RaceTraits.Limit) throw new FormatException($"civilization trait '{trait}' is {percent}%; it must be from -{RaceTraits.Limit} to {RaceTraits.Limit}.");
        }
        if (race.Favours.Count > CivilizationTraits.MaxFavours || race.Favours.Distinct().Count() != race.Favours.Count) throw new FormatException($"it may favour up to {CivilizationTraits.MaxFavours} different goods.");
        foreach (var good in race.Favours)
            if (!catalog.Materials.Contains(good ?? "")) throw new FormatException($"it favours unknown material '{good}'.");
        if (race.ShipDesign is { } shipJson) race = race with { Ship = CheckDesign(shipJson, "its starting ship", catalog, DesignRole.Ship) };
        if (race.ShipyardDesign is { } yardJson) race = race with { Shipyard = CheckDesign(yardJson, "its starting shipyard", catalog, DesignRole.Station) };
        foreach (var part in race.ShipyardParts.SelectMany(p => new[] { p.Key, p.Value }))
            if (!catalog.TryGet(part, out _)) throw new FormatException($"unknown part '{part}'.");
        foreach (var tech in race.Tech)
            if (!catalog.Research.TryGet(tech, out _)) throw new FormatException($"unknown tech '{tech}'.");
        foreach (var material in race.StockKg.Keys)
            if (!catalog.Materials.Contains(material)) throw new FormatException($"unknown material '{material}'.");
        if (race.Views.Values.Any(v => !(Math.Abs(v) <= RaceDefinition.MaxView))) throw new FormatException($"views of other races are from -{RaceDefinition.MaxView} to {RaceDefinition.MaxView}.");
        if (race.Climate is { } climate && !(climate.TempK is >= RaceClimate.MinTempK and <= RaceClimate.MaxTempK && climate.Air is >= 0 and <= RaceClimate.MaxAir && climate.Water is >= 0 and <= 1))
            throw new FormatException($"its climate is {RaceClimate.MinTempK:0} to {RaceClimate.MaxTempK:0} K, 0 to {RaceClimate.MaxAir:0} atm of air and 0 to 1 water.");
        if (race.CivilizationNames.Any(n => n.Length > MaxName)) throw new FormatException($"civilizations' names have at most {MaxName} characters.");
        foreach (var law in race.BlockedLaws.Keys.Concat(race.Leanings.Keys))
            if (!laws.Contains(law)) throw new FormatException($"unknown law '{law}'.");
        return race;
    }

    /// <summary>Reads a race's folder.</summary>
    /// <exception cref="FormatException">It can't be used; the message says why.</exception>
    public static RaceDefinition Read(RaceSource source, PartCatalog catalog, IReadOnlyCollection<string> laws)
    {
        if (source.Race is null) throw new FormatException("it has no race.json.");
        var race = JsonSerializer.Deserialize<RaceDefinition>(source.Race, PartCatalog.JsonOptions) ?? throw new FormatException("race.json is empty.");
        if (race.Id != source.Folder) throw new FormatException($"its id is '{race.Id}'; it must be the folder's name.");
        if (race.IsCustom != source.Custom) throw new FormatException(source.Custom ? $"the id of a race of yours starts with '{RaceFiles.CustomPrefix}'." : $"only the player's own races' ids start with '{RaceFiles.CustomPrefix}'.");
        race = Check(race, catalog, laws);
        if (source.Custom && RaceFiles.Problem(race) is { } problem) throw new FormatException(problem);
        return race with
        {
            Ship = source.Ship is { } ship ? CheckDesign(ship, "ship.json", catalog, DesignRole.Ship) : race.Ship,
            Shipyard = source.Shipyard is { } yard ? CheckDesign(yard, "shipyard.json", catalog, DesignRole.Station) : race.Shipyard,
            Patrol = source.Patrol is { } patrol ? CheckFleet(patrol, "patrol.json", catalog, armed: true) : null,
            Raider = source.Raider is { } raider ? CheckFleet(raider, "raider.json", catalog, armed: true) : null,
            TradeStation = source.TradeStation is { } station ? CheckFleet(station, "trade_station.json", catalog, armed: false) : null,
        };
    }

    /// <summary>The most parts a civilization's own design may have (#125): no neighbour is hopeless.</summary>
    public const int MaxFleetParts = 30, MaxFleetWeapons = 4;

    private static ShipDesign CheckDesign(string json, string what, PartCatalog catalog, DesignRole role)
    {
        ShipDesign design;
        try { design = ShipDesign.FromJson(json); }
        catch (Exception e) when (e is JsonException or FormatException or ArgumentException) { throw new FormatException($"{what} can't be read: {e.Message}"); }
        var errors = design.Validate(catalog, role);
        return errors.Count == 0 ? design : throw new FormatException($"{what}: {errors[0]}");
    }

    /// <summary>A civilization's ship or trade station: it works, isn't too big, and is armed (ships) or has a port (stations).</summary>
    private static ShipDesign CheckFleet(string json, string file, PartCatalog catalog, bool armed)
    {
        var design = CheckDesign(json, file, catalog, armed ? DesignRole.Ship : DesignRole.Station);
        var stats = design.ComputeStats(catalog);
        if (design.Cells.Count > MaxFleetParts) throw new FormatException($"{file}: at most {MaxFleetParts} parts.");
        if (armed && stats.WeaponList.Count is 0 or > MaxFleetWeapons) throw new FormatException($"{file}: it needs 1 to {MaxFleetWeapons} weapons.");
        if (!armed && stats.DockingPorts.Count == 0) throw new FormatException($"{file}: it needs a docking port.");
        return design;
    }
}
