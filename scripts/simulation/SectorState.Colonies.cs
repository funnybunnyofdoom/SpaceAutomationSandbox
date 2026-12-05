using System;
using System.Collections.Generic;
using System.Linq;

namespace SpaceAutomationSandbox.Simulation;

/// <summary>A colony (#190): people living on a world, yours or a civilization's. Saved.</summary>
public sealed class Colony
{
    public int Id { get; init; }
    public BodyId BodyId { get; init; }

    /// <summary>Its station (the landed colony hub), or none: Home's and civilizations' colonies are the world itself.</summary>
    public CraftId StationId { get; internal set; } = CraftId.None;

    /// <summary>0: yours; else the civilization's.</summary>
    public int FactionId { get; init; }

    public double Population { get; internal set; }

    /// <summary>A machine colony (a robot race's): no food, water or air; power, and metal and electronics to grow.</summary>
    public bool Machine { get; init; }

    /// <summary>Home's: it feeds itself, whatever its world.</summary>
    public bool SelfSustaining { get; init; }

    public bool Evacuating { get; internal set; }

    /// <summary>An O'Neill cylinder's colony (#204): the megastructure it lives in (its station is the hub); 0 for a world's.</summary>
    public int MegaId { get; init; }

    /// <summary>Fractions of a kg owed, by material (food, water, oxygen; or metal, electronics).</summary>
    public SortedDictionary<string, double> OwedKg { get; } = new(StringComparer.Ordinal);

    /// <summary>What it lacked in the last second (not saved: worked out again within a second).</summary>
    public string Short { get; internal set; } = "";
}

/// <summary>
/// Colonies (#190; the creator's choices: a founded settlement, a colony hub landed with 20 crew who become its first people, a station that
/// freight supplies; thousands to millions of people; food, water, air and power, needed less as the world grows kinder (Home's colony feeds
/// itself from the start); free crew, research, a workforce for stations on its world, and civilizations' goodwill; unmet needs stop growth
/// and people leave, never a sudden death; machine colonies for robot races; evacuation into docked ships' habitats, settling where they go;
/// civilizations have colonies, terraform slowly and send immigrants).
/// </summary>
public sealed partial class SectorState
{
    public const int FoundingPeople = 20;

    /// <summary>Kg a thousand people need delivered an hour where their world gives them nothing (domes recycle most of it).</summary>
    public const double ColonyFoodKgPerK = 30, ColonyWaterKgPerK = 60, ColonyOxygenKgPerK = 20;

    /// <summary>Power for a thousand people (kW), and a machine colony's growth: kg for each thousand more.</summary>
    public const double ColonyKWPerK = 20, MachineKWPerK = 30, MachineMetalPerK = 100, MachineElectronicsPerK = 50;

    /// <summary>Domes hold this many on any world; a garden world holds up to this many more.</summary>
    public const double DomesHold = 50_000, GardenHolds = 10_000_000, MachineHolds = 2_000_000;

    /// <summary>Research a million people do a second, and the most all your colonies do; a colony smaller than this has no researchers to spare.</summary>
    public const double ColonyResearchPerMillionS = 0.3, ColonyResearchMaxS = 1, ColonyResearchFrom = 10_000;

    public const double ColonySiteM = 3_000;

    private readonly List<Colony> _colonies = new();
    private int _nextColonyId = 1;

    public IReadOnlyList<Colony> Colonies => _colonies;

    /// <summary>Home's colony and civilizations' are made once (old games too). Saved.</summary>
    public bool ColoniesStarted { get; internal set; }

    public Colony? ColonyOn(BodyId body, int factionId = 0) => _colonies.FirstOrDefault(c => c.BodyId == body && c.FactionId == factionId && c.MegaId == 0);

    /// <summary>A colony's name: its world's, or its O'Neill cylinder's (#204).</summary>
    public string ColonyName(Colony colony) =>
        colony.MegaId != 0 && _megas.FirstOrDefault(m => m.Id == colony.MegaId) is { } mega ? mega.Name : _byId.TryGetValue(colony.BodyId, out var body) ? body.Name : "A lost world";

    /// <summary>A colony's world for its people (#205: a civilization's by its own race); a cylinder's colony lives in ideal conditions (#204): it grows as on the kindest world.</summary>
    public double HabitabilityFor(Colony colony) =>
        colony.MegaId != 0 ? 100 : !_byId.TryGetValue(colony.BodyId, out var b) ? 0 : colony.FactionId == 0 ? HabitabilityOf(b) : HabitabilityOf(b, ClimateOf(FactionById(colony.FactionId)));

    /// <summary>How many people an O'Neill cylinder holds now: its share of the most, by stages built.</summary>
    private double CylinderHolds(Colony colony) =>
        _megas.FirstOrDefault(m => m.Id == colony.MegaId) is { } mega && KindOf(mega) is { } kind ? kind.Effect.ColonyHolds * mega.Stages / kind.Stages.Count : 0;

    /// <summary>An O'Neill cylinder's first stage done (#204): people from Home move in (up to a thousand), or the founding 20 if Home has none to spare.</summary>
    private void FoundCylinderColony(MegaProject project, CraftState hub)
    {
        var home = ColonyOn(SectorGenerator.HomePlanet(this).Id);
        var moving = home is null ? FoundingPeople : Math.Max(FoundingPeople, Math.Min(1000, Math.Floor(home.Population - FoundingPeople)));
        if (home is not null && home.Population - FoundingPeople >= moving) home.Population -= moving;
        _colonies.Add(new Colony { Id = _nextColonyId++, BodyId = project.BodyId, StationId = hub.Id, Population = moving, Machine = ImmuneToUprising, MegaId = project.Id });
        AddEvent($"{project.Name} takes in its first {moving:N0} {(ImmuneToUprising ? "machines" : "people")}: a colony in space.", EventKind.Milestone, TargetRef.Of(hub));
    }

    /// <summary>How many people a colony's world holds.</summary>
    public double CapacityOf(Colony colony) =>
        colony.MegaId != 0 ? CylinderHolds(colony)
        : colony.Machine ? MachineHolds : _byId.ContainsKey(colony.BodyId) ? DomesHold + Math.Pow(HabitabilityFor(colony) / 100, 2) * GardenHolds : 0;

    /// <summary>How much of each need its world gives (0 to 1).</summary>
    public (double Food, double Water, double Air) SelfSufficiency(Colony colony)
    {
        if (colony.SelfSustaining || colony.FactionId != 0) return (1, 1, 1);
        if (colony.MegaId != 0) return (1, 0.5, 0.5); // #204: its farms feed it; water and air are recycled, half lost
        if (!_byId.TryGetValue(colony.BodyId, out var body)) return (0, 0, 0);
        var c = ConditionsOf(body);
        var water = c.Frozen ? c.Water * 0.3 : Math.Min(1, c.Water / 0.5);
        return (Math.Clamp((c.Habitability - 20) / 60, 0, 1), Math.Clamp(water, 0, 1), c.AirWords == "breathable" ? 1 : 0);
    }

    /// <summary>What a colony needs delivered an hour, kg, by material.</summary>
    public IReadOnlyDictionary<string, double> ColonyNeedsKgPerHour(Colony colony)
    {
        var needs = new SortedDictionary<string, double>(StringComparer.Ordinal);
        if (colony.Machine || colony.SelfSustaining || colony.FactionId != 0) return needs;
        var (food, water, air) = SelfSufficiency(colony);
        var k = colony.Population / 1000;
        if (food < 1) needs[FoodMaterial] = k * ColonyFoodKgPerK * (1 - food);
        if (water < 1) needs[WaterMaterial] = k * ColonyWaterKgPerK * (1 - water);
        if (air < 1) needs[OxygenMaterial] = k * ColonyOxygenKgPerK * (1 - air);
        return needs;
    }

    public const string OxygenMaterial = "oxygen";

    /// <summary>Growth an hour, as a share of the people: kinder worlds grow faster; friendly civilizations send people.</summary>
    public double GrowthPerHour(Colony colony)
    {
        if (colony.Short.Length > 0) return -0.03;
        var capacity = CapacityOf(colony);
        if (capacity <= 0) return 0;
        var kind = colony.Machine ? 0.06 : 0.08 * (0.25 + HabitabilityFor(colony) / 100);
        var immigrants = colony.FactionId == 0 && !colony.Machine ? 1 + 0.1 * _factions.Count(f => f.Disposition == Disposition.Friendly) : 1;
        return kind * immigrants * (1 - colony.Population / capacity);
    }

    /// <summary>Each colony station's needs, for its supply requests: worked out at the start of every tick (so a loaded game wants the same).</summary>
    private void RefreshColonyNeeds()
    {
        foreach (var craft in _crafts) craft.ColonyNeeds = null;
        foreach (var colony in _colonies)
            if (!colony.StationId.IsNone && _craftsById.TryGetValue(colony.StationId, out var station)) station.ColonyNeeds = ColonyNeedsKgPerHour(colony);
    }

    // --- Founding ---

    /// <summary>Why a station can't found a colony where it is, or null.</summary>
    public string? FoundingBlocker(CraftState station)
    {
        if (!IsPlayers(station) || station.IsWreck) return "It isn't yours.";
        if (station.Stats.ColonyHubCount == 0) return $"{station.Name} has no colony hub.";
        if (!station.IsLanded || !_byId.TryGetValue(station.LandedOnBodyId, out var body)) return "Land it on a planet or moon first.";
        if (!CanHostColony(body)) return $"{body.Name} can't take a colony: planets and moons of solid ground only.";
        if (ColonyOn(body.Id) is not null) return $"{body.Name} has a colony of yours already.";
        if (!IsTechUnlocked("colonization")) return "Research Colonization first.";
        if (!ImmuneToUprising && station.Crew < FoundingPeople) return $"It needs {FoundingPeople} crew aboard to found a colony ({station.Crew} now).";
        return null;
    }

    public ActionResult FoundColony(CraftId stationId)
    {
        var station = GetCraft(stationId);
        if (FoundingBlocker(station) is { } why) return new(false, why);
        var machine = ImmuneToUprising; // a robot race's colony is of machines
        if (!machine) station.Crew -= FoundingPeople;
        var colony = new Colony { Id = _nextColonyId++, BodyId = station.LandedOnBodyId, StationId = station.Id, Population = FoundingPeople, Machine = machine };
        _colonies.Add(colony);
        var body = GetBody(colony.BodyId);
        AddEvent($"A colony is founded on {body.Name}: {FoundingPeople} {(machine ? "machines" : "people")} at {station.Name}. Habitability {HabitabilityOf(body):0}%.", EventKind.Milestone, TargetRef.Of(station));
        ReachMilestone("colony");
        return new(true, $"{body.Name} has a colony.");
    }

    // --- Each second ---

    private void StepColonies()
    {
        if (Tick % FixedStepClock.TicksPerSecond != 2) return;
        if (!ColoniesStarted) StartColonies();
        foreach (var faction in _factions) // civilizations met since have their worlds' people too
            if (_colonies.All(c => c.FactionId != faction.Id) && CivilizationWorld(faction) is { } world) AddCivilizationColony(faction, world);
        const double hour = 3600;
        double research = 0;
        for (var i = _colonies.Count - 1; i >= 0; i--)
        {
            var colony = _colonies[i];
            if (!_byId.TryGetValue(colony.BodyId, out var body)) { _colonies.RemoveAt(i); continue; }
            var station = colony.StationId.IsNone ? null : _craftsById.GetValueOrDefault(colony.StationId);
            if (!colony.StationId.IsNone && (station is null || station.IsWreck || !IsPlayers(station))) { colony.StationId = CraftId.None; station = null; }
            colony.Short = "";
            if (colony.FactionId == 0 && !colony.SelfSustaining)
            {
                if (station is null) colony.Short = "its station is gone";
                else
                {
                    var kw = colony.Population / 1000 * (colony.Machine ? MachineKWPerK : ColonyKWPerK);
                    if (!station.LegacyFreePower && !TryUsePower(station, kw)) colony.Short = "power";
                    foreach (var (material, perHour) in ColonyNeedsKgPerHour(colony))
                        if (!Supply(colony, station, material, perHour / hour)) colony.Short = colony.Short.Length > 0 ? colony.Short : material;
                }
            }
            var growth = GrowthPerHour(colony);
            var grown = colony.Population * growth / hour;
            if (colony.Machine && grown > 0 && station is not null) // machines are built, not born
            {
                var k = grown / 1000;
                if (!Supply(colony, station, "metal", k * MachineMetalPerK) || !Supply(colony, station, "electronics", k * MachineElectronicsPerK)) grown = 0;
            }
            colony.Population = Math.Max(Math.Min(colony.Population, FoundingPeople), colony.Population + grown); // people leave, but some always stay
            if (colony.FactionId == 0 && colony.Population >= ColonyResearchFrom) research += ColonyResearchPerMillionS * colony.Population / 1e6;
            if (colony.FactionId != 0) TerraformSlowly(body, ClimateOf(FactionById(colony.FactionId)));
            if (colony.FactionId == 0) StepEvacuation(colony, body, station);
        }
        if (research > 0) ResearchPoints += Math.Min(research, ColonyResearchMaxS);
        if (Tick % (60 * FixedStepClock.TicksPerSecond) == 2) StepColonyGoodwill();
        foreach (var craft in _crafts) if (craft.Settlers > 0) Settle(craft);
    }

    /// <summary>Takes a second's share of a need from the station's stock, whole kg, owing the rest.</summary>
    private bool Supply(Colony colony, CraftState station, string material, double kg)
    {
        var owed = colony.OwedKg.GetValueOrDefault(material) + kg;
        var whole = (long)Math.Floor(owed);
        if (whole > 0)
        {
            if (station.Inventory[material] < whole) { colony.OwedKg[material] = Math.Min(owed, 1); return false; }
            station.Inventory.TryRemove(new Dictionary<string, long> { [material] = whole });
            _ejectedKg[material] = _ejectedKg.GetValueOrDefault(material) + whole; // eaten, drunk, breathed, built in
        }
        colony.OwedKg[material] = owed - whole;
        return true;
    }

    private void StartColonies()
    {
        ColoniesStarted = true;
        var home = SectorGenerator.HomePlanet(this);
        if (ColonyOn(home.Id) is null && !Homeless) // #188: no Home colony without Home
            _colonies.Add(new Colony { Id = _nextColonyId++, BodyId = home.Id, Population = 5_000, Machine = ImmuneToUprising, SelfSustaining = true });
    }

    /// <summary>A civilization's people: on the biggest planet of its home system.</summary>
    private CelestialBodyState? CivilizationWorld(Faction faction) =>
        _bodies.Where(b => b.Kind == BodyKind.Planet && b.Id.Value < PointBodyIdBase && StarOf(b.Id)?.Id == faction.HomeStarId).OrderByDescending(b => b.RadiusM).ThenBy(b => b.Id.Value).FirstOrDefault();

    private void AddCivilizationColony(Faction faction, CelestialBodyState world)
    {
        var rng = new DeterministicRandom(Seed ^ NewGame.SeedFromText("civilization people") ^ ((ulong)faction.Id * 0x9E3779B97F4A7C15UL));
        _colonies.Add(new Colony { Id = _nextColonyId++, BodyId = world.Id, FactionId = faction.Id, Population = Math.Round(rng.Range(1e6, 2e7)), Machine = faction.Race?.Crew == 0, SelfSustaining = true });
    }

    /// <summary>Civilizations terraform their own world, slowly: towards their race's ideal temperature (#205) and clean air, if they breathe.</summary>
    private void TerraformSlowly(CelestialBodyState body, Construction.RaceClimate climate)
    {
        var c = ConditionsOf(body, climate);
        if (Math.Abs(c.TemperatureK - climate.TempK) > 2) Terraform(body, tempK: Math.Sign(climate.TempK - c.TemperatureK) * 0.05 / 3600);
        if (c.Breathable < 1 && climate.Air > 0) Terraform(body, breathable: 0.001 / 3600);
    }

    /// <summary>Once a minute: conservationists and pacifists warm to the worlds you've brought to life.</summary>
    private void StepColonyGoodwill()
    {
        var thriving = _colonies.Count(c => c.FactionId == 0 && HabitabilityFor(c) >= 60 && c.Population > 10_000);
        if (thriving == 0) return;
        foreach (var faction in _factions.Where(f => f.Culture.Id is "conservationist" or "pacifist"))
            faction.Goodwill += Math.Min(2, 0.5 * thriving) / 60;
    }

    // --- Evacuation and settlers ---

    /// <summary>Craft of yours at a colony: docked at its station, or landed on its world within reach of it (or of anything at Home's).</summary>
    private bool AtColony(CraftState craft, Colony colony, CraftState? station)
    {
        if (station is not null && craft.DockedToCraftId == station.Id) return true;
        if (craft.IsLanded && craft.LandedOnBodyId == colony.BodyId) return station is null || craft.Position.DistanceTo(station.Position) < ColonySiteM;
        return station is null && (craft.IsDocked && _craftsById.TryGetValue(craft.DockedToCraftId, out var dock) && (dock.RailOrbit?.Parent == colony.BodyId || dock.LandedOnBodyId == colony.BodyId)
                                   || craft.RailOrbit?.Parent == colony.BodyId);
    }

    public ActionResult SetEvacuating(int colonyId, bool on)
    {
        if (_colonies.FirstOrDefault(c => c.Id == colonyId && c.FactionId == 0) is not { } colony) return new(false, "No such colony of yours.");
        colony.Evacuating = on;
        var name = ColonyName(colony);
        return new(true, on ? $"{name} is evacuating: its people board the habitats of craft at the colony." : $"{name} has stopped evacuating.");
    }

    private void StepEvacuation(Colony colony, CelestialBodyState body, CraftState? station)
    {
        if (!colony.Evacuating || colony.Machine) return;
        foreach (var craft in _crafts)
        {
            if (!IsPlayers(craft) || craft.IsWreck || craft == station || !AtColony(craft, colony, station)) continue;
            var room = craft.Stats.CrewCapacity - craft.Crew;
            var going = (int)Math.Min(room, Math.Floor(colony.Population));
            if (going <= 0) continue;
            craft.Crew += going;
            craft.Settlers += going;
            craft.SettlersFrom = colony.Id;
            colony.Population -= going;
        }
        if (colony.Population >= 1) return;
        _colonies.Remove(colony);
        AddEvent($"{ColonyName(colony)} is evacuated: its colony is gone.", EventKind.Milestone, TargetRef.Of(body));
    }

    /// <summary>Settlers aboard a craft at another colony of yours move in.</summary>
    private void Settle(CraftState craft)
    {
        foreach (var colony in _colonies)
        {
            if (colony.FactionId != 0 || colony.Id == craft.SettlersFrom || colony.Machine) continue;
            var station = colony.StationId.IsNone ? null : _craftsById.GetValueOrDefault(colony.StationId);
            if (!AtColony(craft, colony, station)) continue;
            var moving = Math.Min(craft.Settlers, craft.Crew);
            craft.Crew -= moving;
            colony.Population += moving;
            AddEvent($"{moving} settlers from {craft.Name} moved into {ColonyName(colony)}'s colony.", EventKind.Fleet, TargetRef.Of(craft));
            craft.Settlers = 0;
            craft.SettlersFrom = 0;
            return;
        }
    }

    // --- What they give ---

    /// <summary>A colony world's people work at your stations there: up to 25% faster, with a million of them.</summary>
    private double ColonyWorkforce(CraftState craft)
    {
        if (!craft.IsLanded || _colonies.Count == 0) return 1;
        foreach (var colony in _colonies)
            if (colony.FactionId == 0 && colony.MegaId == 0 && colony.BodyId == craft.LandedOnBodyId) return 1 + 0.25 * Math.Min(1, colony.Population / 1e6);
        return 1;
    }

    /// <summary>A colony of yours a craft is at, whose people it can recruit for nothing.</summary>
    public Colony? RecruitingColony(CraftState craft) =>
        _colonies.FirstOrDefault(c => c.FactionId == 0 && !c.Machine && c.Population >= FoundingPeople + 1 && AtColony(craft, c, c.StationId.IsNone ? null : _craftsById.GetValueOrDefault(c.StationId))
                                      || c.FactionId == 0 && !c.Machine && c.StationId == craft.Id && c.Population >= FoundingPeople + 1);

    /// <summary>A world with people on it is taken apart: they're gone, and every civilization is outraged.</summary>
    private void ColonyWorldGone(CelestialBodyState body)
    {
        var lived = _colonies.Where(c => c.BodyId == body.Id && c.MegaId == 0).ToList(); // a cylinder's people aren't on it (#204)
        if (lived.Count == 0) return;
        foreach (var colony in lived) _colonies.Remove(colony);
        AddEvent($"{body.Name} is gone, and the {lived.Sum(c => c.Population):N0} people who lived there with it fled.", EventKind.Danger, TargetRef.Of(body));
        foreach (var faction in _factions)
        {
            faction.Grievance = Math.Min(100, faction.Grievance + (lived.Any(c => c.FactionId == faction.Id) ? 100 : 30));
            Chat(faction, CivMoment.Deed);
        }
    }

    internal void RestoreColony(Colony colony)
    {
        _colonies.Add(colony);
        _nextColonyId = Math.Max(_nextColonyId, colony.Id + 1);
    }
}
