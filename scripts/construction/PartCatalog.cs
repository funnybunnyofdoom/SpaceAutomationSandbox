using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace SpaceAutomationSandbox.Construction;

/// <summary>One kind of grid part, loaded from data/parts/parts.json (see data/README.md).</summary>
public sealed record PartDefinition
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public double MassKg { get; init; }
    public string? PlaceholderColor { get; init; }
    public bool IsControlSource { get; init; }
    public double ThrustN { get; init; }
    public double EnergyCapacityKJ { get; init; }
    public double CargoCapacityKg { get; init; }
    public double MiningRateKgPerS { get; init; }

    /// <summary>Lets a landed craft lock itself to the body it's on, and release again (mobile structures).</summary>
    public bool IsAnchorClamp { get; init; }

    /// <summary>Permanently anchors the structure when it lands; it can never be released (fixed structures).</summary>
    public bool IsFoundation { get; init; }

    /// <summary>One berth where a ship can dock; it opens in the direction the part faces.</summary>
    public bool IsDockingPort { get; init; }

    /// <summary>Power drawn while working, kW (thrusters at full throttle, drills, refineries, fabricators, ejectors).</summary>
    public double PowerUseKW { get; init; }

    /// <summary>Power produced, kW (solar panels; constant for now, no day/night).</summary>
    public double PowerGenerationKW { get; init; }

    /// <summary>Slag thrown away per second (slag ejector).</summary>
    public double EjectionRateKgPerS { get; init; }

    /// <summary>Crew this part houses (habitat, #11).</summary>
    public int CrewCapacity { get; init; }

    /// <summary>Research points made per second (research lab, #37), using power and a little electronics.</summary>
    public double ResearchRatePerS { get; init; }

    /// <summary>A warp gate (#22): the station it's on can send craft to its linked gate in another star system.</summary>
    public bool IsWarpGate { get; init; }

    // --- Generators (#75): a part that turns a batch of materials into energy. Data-driven: any fuel, any products. ---

    /// <summary>Most power one generator part gives (kW). It burns only what's needed (#75).</summary>
    public double GeneratorKW { get; init; }

    /// <summary>One batch it burns, whole kg by material (e.g. 1 kg fuel).</summary>
    public Dictionary<string, double>? GeneratorBurnsKg { get; init; }

    /// <summary>What a batch leaves behind in the craft's stock (whole kg); the rest of the batch's mass is exhaust (ejected).</summary>
    public Dictionary<string, double>? GeneratorMakesKg { get; init; }

    /// <summary>Energy from one batch (kJ).</summary>
    public double GeneratorKJPerBatch { get; init; }

    /// <summary>Rock a mass driver throws off the body it's anchored on, kg/s, to move it (#127).</summary>
    public double MassDriverKgPerS { get; init; }

    /// <summary>Power a geothermal tap gives while anchored on a hot surface site or a body close to its star (#77), kW.</summary>
    public double GeothermalKW { get; init; }

    /// <summary>Propellant a drive burns per second at full thrust (#80), kg by material; null for electric thrusters.</summary>
    public Dictionary<string, double>? PropellantKgPerS { get; init; }

    /// <summary>Most power a stellar heat collector gives (#77), kW: nothing below twice Home's sunlight, full at four times.</summary>
    public double StellarHeatKW { get; init; }

    // --- Converters (#78): a part that turns a batch of materials into others using power (e.g. an electrolyser). ---

    /// <summary>Most power one converter part uses (kW); it runs only on spare power (#78).</summary>
    public double ConverterKW { get; init; }

    public Dictionary<string, double>? ConverterInputsKg { get; init; }

    public Dictionary<string, double>? ConverterOutputsKg { get; init; }

    /// <summary>Energy one batch takes (kJ).</summary>
    public double ConverterKJPerBatch { get; init; }

    /// <summary>A gate defense battery (#36): fires at raiders with the Armed gates law.</summary>
    public bool IsGateDefense { get; init; }

    /// <summary>What it fires (#85); null for parts that aren't weapons.</summary>
    public WeaponDefinition? Weapon { get; init; }

    /// <summary>How many ordinary parts' worth of weapon damage it takes (#84); 1 for an ordinary part.</summary>
    public double Toughness { get; init; } = 1;

    /// <summary>Armour (#87): in a fight resolved far away, hits land on it before the parts behind it.</summary>
    public bool IsArmour { get; init; }

    /// <summary>Weapon damage a shield generator's charge takes (#90), in ordinary parts' worth, and how fast it recharges.</summary>
    public double ShieldCapacity { get; init; }
    public double ShieldRechargePerS { get; init; }

    /// <summary>Lets the player close the warp gate it's on (#95).</summary>
    public bool IsGateLock { get; init; }

    /// <summary>Working on a craft of yours, it opens large-ship building in the blueprint editor (#111).</summary>
    public bool OpensLargeDesigns { get; init; }

    /// <summary>Antimatter a containment part holds (#81), kg; it needs its power all the time while there is any.</summary>
    public double AntimatterCapacityKg { get; init; }

    /// <summary>A quantum drive (#82): charges at its power use, then jumps within the star system.</summary>
    public bool IsQuantumDrive { get; init; }

    /// <summary>Repair work nanites do on their own craft (#83), kg per second, rebuilding lost parts too.</summary>
    public double NanoRepairKgPerS { get; init; }

    /// <summary>A replicator (#196): in a swarm, each ship builds copies of its design at this many kg of ship a second, from twice that of what it mines.</summary>
    public double ReplicateKgPerS { get; init; }

    /// <summary>Keeps native animals off the site it's anchored on (#93).</summary>
    public bool IsRepeller { get; init; }

    /// <summary>How fast a ranch takes animals as food (#93), kg per second, and what an animal pen holds (kg).</summary>
    public double RanchRateKgPerS { get; init; }
    public double PenCapacityKg { get; init; }

    /// <summary>How fast a harvester cuts native plants (#92), kg per second.</summary>
    public double HarvestRateKgPerS { get; init; }

    /// <summary>How fast a salvage arm loads and cuts up wrecks (#86), kg per second.</summary>
    public double SalvageRateKgPerS { get; init; }

    /// <summary>Repair work repair drones do away from a shipyard (#86), kg per second.</summary>
    public double RepairRateKgPerS { get; init; }

    /// <summary>A sensor's reach (#172): a craft with it aboard surveys bodies this far from their surface. The best aboard counts.</summary>
    public double SurveyRangeM { get; init; }

    /// <summary>A tractor beam (#193): holds a craft within this reach, up to this mass, using its power while it holds. The best aboard counts.</summary>
    public double TractorRangeM { get; init; }
    public double TractorMaxKg { get; init; }

    /// <summary>A cloaking device (#193): cloaked, the craft is hidden from beyond this distance, using its power. The best aboard counts.</summary>
    public double CloakRevealM { get; init; }

    /// <summary>A colony hub (#190): landed with 20 crew, it founds a colony on its world.</summary>
    public bool IsColonyHub { get; init; }

    /// <summary>Terraforming parts (#190), landed and powered: kelvin an hour a heater warms its world; atm of air a gas plant makes an hour; sites a seeder greens an hour.</summary>
    public double HeatKPerHour { get; init; }
    public double AirAtmPerHour { get; init; }
    public double SeedPerHour { get; init; }

    /// <summary>A sail laser (#201): pushes light-sail craft from its station to another sail laser's, here or in another system.</summary>
    public bool IsSailLaser { get; init; }

    /// <summary>A light sail (#201): a craft with one can be pushed by sail lasers.</summary>
    public bool IsLightSail { get; init; }

    /// <summary>A generation drive (#195): slow, one-way, carries a craft to a new star (<c>SectorState.GenerationDriveKg</c> each).</summary>
    public bool IsGenerationDrive { get; init; }

    /// <summary>A gas scoop (#191): kg of gas it gathers a second while flying in a nebula, into the hold as fuel (and some deuterium).</summary>
    public double ScoopKgPerS { get; init; }

    /// <summary>A teleporter's reach (#174): cargo and crew move to and from your craft this far away (the gap between hulls).</summary>
    public double TeleportRangeM { get; init; }

    /// <summary>A teleporter's cost: kJ for each tonne moved, per km of distance plus half a km.</summary>
    public double TeleportKJPerTonneKm { get; init; }

    /// <summary>Robots this part holds (robot bay, #13): they count as crew for running a craft, using power instead of food.</summary>
    public int RobotCount { get; init; }

    /// <summary>Food grown per second from the same mass of water (farm, #11).</summary>
    public double FoodRateKgPerS { get; init; }

    /// <summary>How many kg of recipe input this part refines per second (refineries).</summary>
    public double RefiningRateKgPerS { get; init; }

    /// <summary>How many kg of finished craft this part assembles per second (shipyards).</summary>
    public double FabricationRateKgPerS { get; init; }

    /// <summary>What one part is built from (kg per material id). Must add up to <see cref="MassKg"/>.</summary>
    public Dictionary<string, double>? MaterialsKg { get; init; }

    public MaterialBill Bill => new(MaterialsKg ?? new Dictionary<string, double>());
}

/// <summary>
/// All known parts by stable ID. Immutable after loading. Every part's materials must be known
/// and add up exactly to its mass: building a part neither creates nor destroys mass (docs/02).
/// </summary>
public sealed class PartCatalog
{
    /// <summary>v2 added the required <c>materialsKg</c>.</summary>
    public const int SchemaVersion = 2;

    /// <summary>Allowed rounding gap between a part's mass and the sum of its materials, relative to mass.</summary>
    private const double MassBalanceTolerance = 1e-9;

    internal static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    private readonly Dictionary<string, PartDefinition> _parts;
    private readonly List<PartDefinition> _ordered = new();

    public PartCatalog(IEnumerable<PartDefinition> parts, MaterialCatalog materials, RecipeCatalog? recipes = null)
    {
        Materials = materials;
        Recipes = recipes ?? RecipeCatalog.Empty;
        _parts = new Dictionary<string, PartDefinition>(StringComparer.Ordinal);
        foreach (var part in parts)
        {
            if (string.IsNullOrWhiteSpace(part.Id)) throw new FormatException("Part with empty id.");
            if (!(part.MassKg > 0)) throw new FormatException($"Part '{part.Id}' needs massKg > 0.");
            if (part.ThrustN < 0 || part.CargoCapacityKg < 0 || part.EnergyCapacityKJ < 0 || part.MiningRateKgPerS < 0
                || part.FabricationRateKgPerS < 0 || part.RefiningRateKgPerS < 0
                || part.PowerUseKW < 0 || part.PowerGenerationKW < 0 || part.EjectionRateKgPerS < 0
                || part.CrewCapacity < 0 || part.FoodRateKgPerS < 0 || part.RobotCount < 0 || part.SalvageRateKgPerS < 0 || part.ShieldCapacity < 0 || part.HarvestRateKgPerS < 0 || part.RanchRateKgPerS < 0 || part.PenCapacityKg < 0 || part.AntimatterCapacityKg < 0 || part.NanoRepairKgPerS < 0 || part.ReplicateKgPerS < 0 || part.ShieldRechargePerS < 0 || part.RepairRateKgPerS < 0 || part.ResearchRatePerS < 0 || part.SurveyRangeM < 0 || part.TeleportRangeM < 0 || part.TeleportKJPerTonneKm < 0)
                throw new FormatException($"Part '{part.Id}' has a negative stat.");
            ValidateMaterials(part, materials);
            ValidateGenerator(part, materials);
            part.Weapon?.Validate(part.Id, materials);
            if (!(part.Toughness >= 1)) throw new FormatException($"Part '{part.Id}' needs toughness of at least 1.");
            ValidateConverter(part, materials);
            foreach (var (id, kg) in part.PropellantKgPerS ?? new Dictionary<string, double>()) // #80
            {
                if (!materials.Contains(id)) throw new FormatException($"Drive '{part.Id}' burns unknown material '{id}'.");
                if (!(kg > 0) || double.IsInfinity(kg)) throw new FormatException($"Drive '{part.Id}' needs a positive propellant rate for '{id}'.");
                if (!(part.ThrustN > 0)) throw new FormatException($"Part '{part.Id}' burns propellant but gives no thrust.");
            }
            if (!_parts.TryAdd(part.Id, part)) throw new FormatException($"Duplicate part id '{part.Id}'.");
            _ordered.Add(part);
        }
    }

    public MaterialCatalog Materials { get; }

    /// <summary>Refining recipes, carried with the parts so every loader gets the same definitions.</summary>
    public RecipeCatalog Recipes { get; }

    /// <summary>The tech tree (#37), carried with the parts. Empty: nothing is locked.</summary>
    /// <summary>Who the player can be (#97).</summary>
    public RaceCatalog Races { get; private set; } = RaceCatalog.HumanOnly;

    public PartCatalog WithRaces(RaceCatalog races)
    {
        Races = races;
        return this;
    }

    /// <summary>Megastructures there are to build (#126).</summary>
    public MegaCatalog Megastructures { get; private set; } = MegaCatalog.Empty;

    public PartCatalog WithMegastructures(MegaCatalog megastructures)
    {
        Megastructures = megastructures;
        return this;
    }

    /// <summary>What there is to find (#122).</summary>
    public PointCatalog Points { get; private set; } = PointCatalog.Empty;

    public PartCatalog WithPoints(PointCatalog points)
    {
        Points = points;
        return this;
    }

    public ResearchCatalog Research { get; private set; } = ResearchCatalog.Empty;

    /// <summary>Attaches the tech tree (checked against these parts). Returns this catalog.</summary>
    public PartCatalog WithResearch(ResearchCatalog research)
    {
        research.Validate(this);
        Research = research;
        return this;
    }

    private static void ValidateConverter(PartDefinition part, MaterialCatalog materials)
    {
        if (part.ConverterKW <= 0) return;
        if (part.ConverterInputsKg is not { Count: > 0 } inputs || part.ConverterOutputsKg is not { Count: > 0 } outputs || !(part.ConverterKJPerBatch > 0))
            throw new FormatException($"Converter '{part.Id}' needs converterInputsKg, converterOutputsKg and converterKJPerBatch.");
        foreach (var (id, kg) in inputs.Concat(outputs))
        {
            if (!materials.Contains(id)) throw new FormatException($"Converter '{part.Id}' uses unknown material '{id}'.");
            if (!(kg > 0) || kg != Math.Floor(kg)) throw new FormatException($"Converter '{part.Id}': '{id}' must be a positive whole number of kg.");
        }
        if (inputs.Values.Sum() != outputs.Values.Sum()) throw new FormatException($"Converter '{part.Id}' must keep mass: inputs and outputs differ.");
    }

    private static void ValidateGenerator(PartDefinition part, MaterialCatalog materials)
    {
        if (part.GeneratorKW <= 0) return;
        if (part.GeneratorBurnsKg is not { Count: > 0 } burns || !(part.GeneratorKJPerBatch > 0))
            throw new FormatException($"Generator '{part.Id}' needs generatorBurnsKg and generatorKJPerBatch.");
        double burned = 0, made = 0;
        foreach (var (id, kg) in burns.Concat(part.GeneratorMakesKg ?? new Dictionary<string, double>()))
        {
            if (!materials.Contains(id)) throw new FormatException($"Generator '{part.Id}' uses unknown material '{id}'.");
            if (!(kg > 0) || kg != Math.Floor(kg)) throw new FormatException($"Generator '{part.Id}': '{id}' must be a positive whole number of kg.");
        }
        foreach (var kg in burns.Values) burned += kg;
        foreach (var kg in (part.GeneratorMakesKg ?? new Dictionary<string, double>()).Values) made += kg;
        if (made > burned) throw new FormatException($"Generator '{part.Id}' makes more mass than it burns.");
    }

    private static void ValidateMaterials(PartDefinition part, MaterialCatalog materials)
    {
        if (part.MaterialsKg is not { Count: > 0 } amounts)
            throw new FormatException($"Part '{part.Id}' needs materialsKg.");
        foreach (var (id, kg) in amounts)
        {
            if (!materials.Contains(id)) throw new FormatException($"Part '{part.Id}' uses unknown material '{id}'.");
            if (!(kg > 0) || double.IsInfinity(kg)) throw new FormatException($"Part '{part.Id}' needs a positive amount of '{id}'.");
            // Inventories hold whole kilograms (docs/06), so costs must be whole too.
            if (kg != Math.Floor(kg)) throw new FormatException($"Part '{part.Id}': '{id}' must be a whole number of kg (got {kg}).");
        }
        var sum = amounts.Values.Sum();
        if (Math.Abs(sum - part.MassKg) > part.MassKg * MassBalanceTolerance)
            throw new FormatException($"Part '{part.Id}' weighs {part.MassKg} kg but its materials add up to {sum} kg.");
    }

    /// <summary>All parts in file order (the editor palette uses this order).</summary>
    public IReadOnlyList<PartDefinition> Parts => _ordered;

    /// <summary>A part by id: one from the file, or a nano block (#161) made from them, if it can be.</summary>
    public bool TryGet(string id, out PartDefinition part)
    {
        if (_parts.TryGetValue(id, out part!)) return true;
        if (Nano(id) is { } nano) { part = nano.Part; return true; }
        part = null!;
        return false;
    }

    public PartDefinition Get(string id) =>
        TryGet(id, out var part) ? part : throw new KeyNotFoundException($"Unknown part '{id}'.");

    /// <summary>A part from the file only (not a nano block).</summary>
    public bool TryGetListed(string id, out PartDefinition part) => _parts.TryGetValue(id, out part!);

    internal PartDefinition GetListed(string id) => _parts[id];

    /// <summary>The parts inside a nano block, each at its share (#161), or null if the id isn't a nano block.</summary>
    public IReadOnlyList<PartDefinition>? Pieces(string id) => NanoBlocks.IsNano(id) ? Nano(id)?.Pieces : null;

    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, (PartDefinition Part, IReadOnlyList<PartDefinition> Pieces)?> _nano = new(StringComparer.Ordinal);

    private (PartDefinition Part, IReadOnlyList<PartDefinition> Pieces)? Nano(string id) =>
        !NanoBlocks.IsNano(id) ? null : _nano.GetOrAdd(id, key =>
        {
            if (!NanoBlocks.TryParse(key, out var tier, out var ids) || NanoBlocks.Blocker(this, tier, ids) is not null) return null;
            var part = NanoBlocks.Combine(this, key, tier, ids);
            return (part, NanoBlocks.MakePieces(this, tier, ids, part.MassKg));
        });

    public static PartCatalog FromJson(string json, MaterialCatalog materials, RecipeCatalog? recipes = null)
    {
        var file = JsonSerializer.Deserialize<PartFile>(json, JsonOptions)
                   ?? throw new FormatException("Part file is empty.");
        if (file.SchemaVersion != SchemaVersion)
            throw new FormatException($"Part file schemaVersion {file.SchemaVersion}, expected {SchemaVersion}.");
        return new PartCatalog(file.Parts ?? Enumerable.Empty<PartDefinition>(), materials, recipes);
    }

    private sealed class PartFile
    {
        public int SchemaVersion { get; set; }
        public List<PartDefinition>? Parts { get; set; }
    }
}
