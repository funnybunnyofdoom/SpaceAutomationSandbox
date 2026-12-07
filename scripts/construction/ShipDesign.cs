using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SpaceAutomationSandbox.Construction;

/// <summary>Integer cell on a design grid. Forward is −Y.</summary>
public readonly record struct GridPos(int X, int Y);

/// <summary>
/// One occupied cell of a design. <paramref name="Rotation"/> is quarter turns clockwise (0–3).
/// A part's facing at rotation 0 is the design's forward (−Y): a thruster at rotation 0 pushes the
/// craft forward, and a docking port at rotation 0 opens forward.
/// </summary>
public readonly record struct DesignCell(GridPos Pos, string PartId, int Rotation = 0)
{
    /// <summary>Unit direction (design grid axes) a part with <paramref name="rotation"/> faces.</summary>
    public static (int X, int Y) Facing(int rotation) => (rotation & 3) switch
    {
        0 => (0, -1),
        1 => (1, 0),
        2 => (0, 1),
        _ => (-1, 0),
    };
}

/// <summary>A docking port: one berth. Position is the port cell; facing is where it opens.</summary>
public readonly record struct DockingPortInfo(GridPos Pos, int Rotation);

/// <summary>
/// All propellant drives of one part type facing one way (#80): direction 0 forward, 1 right, 2 backward, 3 left;
/// their thrust and propellant per second at full thrust, both scaled by health.
/// </summary>
public sealed record PropellantDrive(string PartId, int Direction, double ThrustN, IReadOnlyDictionary<string, double> KgPerS)
{
    /// <param name="units">How many of the part face this way, health included (two half-broken count as one).</param>
    public static PropellantDrive From(PartDefinition part, int direction, double units) =>
        new(part.Id, direction, part.ThrustN * units, part.PropellantKgPerS!.ToDictionary(kv => kv.Key, kv => kv.Value * units));
}

/// <summary>All converters of one part type on a craft (#78): their total power use (kW) and one batch, whole kg in and out (same mass).</summary>
public sealed record ConverterStats(string PartId, double KW, IReadOnlyDictionary<string, long> InputsKg,
    IReadOnlyDictionary<string, long> OutputsKg, double KJPerBatch)
{
    public static ConverterStats From(PartDefinition part, double kw) => new(part.Id, kw,
        part.ConverterInputsKg!.ToDictionary(kv => kv.Key, kv => (long)kv.Value),
        part.ConverterOutputsKg!.ToDictionary(kv => kv.Key, kv => (long)kv.Value), part.ConverterKJPerBatch);
}

/// <summary>
/// All generators of one part type on a craft (#75): their total power (kW, health included), and the batch they
/// burn: whole kg in, whole kg left in stock, kJ out. The rest of a batch's mass leaves as exhaust (ejected mass).
/// </summary>
public sealed record GeneratorStats(string PartId, double KW, IReadOnlyDictionary<string, long> BurnsKg,
    IReadOnlyDictionary<string, long> MakesKg, double KJPerBatch)
{
    public static GeneratorStats From(PartDefinition part, double kw) => new(part.Id, kw,
        (part.GeneratorBurnsKg ?? new Dictionary<string, double>()).ToDictionary(kv => kv.Key, kv => (long)kv.Value),
        (part.GeneratorMakesKg ?? new Dictionary<string, double>()).ToDictionary(kv => kv.Key, kv => (long)kv.Value),
        part.GeneratorKJPerBatch);

    /// <summary>Kg of exhaust per batch: what's burned and not left behind.</summary>
    public long ExhaustKg => BurnsKg.Values.Sum() - MakesKg.Values.Sum();
}

/// <summary>
/// What a design is meant to be. All roles use the same grid and data; only validation differs.
/// Ship: flyable (one cockpit, forward thrust, no foundation). Station: hosts facilities
/// (a fabricator, docking port or cargo bay); may have a foundation (fixed structure).
/// </summary>
public enum DesignRole
{
    Ship,
    Station,
}

/// <summary>Derived totals for a design. Recomputed from the parts, never stored separately.</summary>
public sealed record ShipStats(
    int CellCount,
    double TotalMassKg,
    double TotalThrustN,
    double CargoCapacityKg,
    double EnergyCapacityKJ,
    double CenterOfMassX,
    double CenterOfMassY,
    double BoundingRadiusM,
    double FabricationRateKgPerS,
    int AnchorClampCount,
    int FoundationCount,
    double NonForwardThrustN,
    IReadOnlyList<DockingPortInfo> DockingPorts,
    double MiningRateKgPerS,
    double RefiningRateKgPerS,
    double PowerGenerationKW = 0,
    double ThrustPowerKW = 0,
    double DrillPowerKW = 0,
    double RefineryPowerKW = 0,
    double FabricatorPowerKW = 0,
    double EjectorPowerKW = 0,
    double EjectionRateKgPerS = 0,
    double ReverseThrustN = 0,
    double LeftThrustN = 0,
    double RightThrustN = 0,
    double ReversePowerKW = 0,
    double LeftPowerKW = 0,
    double RightPowerKW = 0,
    int CrewCapacity = 0,
    double FoodRateKgPerS = 0,
    double HabitatPowerKW = 0,
    double FarmPowerKW = 0,
    int RobotCount = 0,
    double RobotPowerKW = 0,
    int WarpGateCount = 0,
    double ResearchRatePerS = 0,
    double LabPowerKW = 0,
    int GateDefenseCount = 0,
    IReadOnlyList<GeneratorStats>? Generators = null,
    IReadOnlyList<ConverterStats>? Converters = null,
    double GeothermalKW = 0,
    IReadOnlyList<PropellantDrive>? Drives = null,
    double StellarHeatKW = 0,
    IReadOnlyList<WeaponMount>? Weapons = null,
    double SalvageRateKgPerS = 0,
    double SalvagePowerKW = 0,
    double RepairRateKgPerS = 0,
    double RepairPowerKW = 0,
    double ShieldCapacity = 0,
    double ShieldRechargePerS = 0,
    double ShieldPowerKW = 0,
    int ArmourCount = 0,
    double HarvestRateKgPerS = 0,
    double HarvestPowerKW = 0,
    int RepellerCount = 0,
    double RepelPowerKW = 0,
    double RanchRateKgPerS = 0,
    double RanchPowerKW = 0,
    double PenCapacityKg = 0,
    double AntimatterCapacityKg = 0,
    double ContainmentPowerKW = 0,
    double QuantumDriveKW = 0,
    double NanoRepairKgPerS = 0,
    double NanoPowerKW = 0,
    int GateLockCount = 0,
    double SurveyRangeM = 0,
    double TeleportRangeM = 0,
    double TeleportKJPerTonneKm = 0,
    double ScoopKgPerS = 0,
    double TractorRangeM = 0,
    double TractorMaxKg = 0,
    double TractorPowerKW = 0,
    double CloakRevealM = 0,
    double CloakPowerKW = 0,
    int SailLaserCount = 0,
    int LightSailCount = 0,
    int GenerationDriveCount = 0,
    int ColonyHubCount = 0,
    double HeatKPerHour = 0,
    double AirAtmPerHour = 0,
    double SeedPerHour = 0,
    double TerraformPowerKW = 0,
    double ReplicateKgPerS = 0)
{
    /// <summary>Weapons, in cell order (#85); empty if none.</summary>
    public IReadOnlyList<WeaponMount> WeaponList => Weapons ?? Array.Empty<WeaponMount>();

    /// <summary>Drives that burn propellant (#80), by part type and facing; empty if none.</summary>
    public IReadOnlyList<PropellantDrive> DriveList => Drives ?? Array.Empty<PropellantDrive>();

    /// <summary>Converters by part type (#78); empty if none.</summary>
    public IReadOnlyList<ConverterStats> ConverterList => Converters ?? Array.Empty<ConverterStats>();

    /// <summary>Generators by part type (#75); empty if none.</summary>
    public IReadOnlyList<GeneratorStats> GeneratorList => Generators ?? Array.Empty<GeneratorStats>();

    /// <summary>Most power all generators give together (kW), health included.</summary>
    public double GeneratorKW => GeneratorList.Sum(g => g.KW);

    /// <summary>Craft up to this many parts run without crew (#11).</summary>
    public const int UncrewedMaxParts = 15;

    /// <summary>Above that, one crew member per this many parts (rounded up).</summary>
    public const int PartsPerCrew = 10;

    /// <summary>Crew needed aboard to fly or work (#11): none for small craft.</summary>
    public int CrewRequired => CellCount <= UncrewedMaxParts ? 0 : (CellCount + PartsPerCrew - 1) / PartsPerCrew;

    /// <summary>Everything running at once (full throttle, drilling, refining, building, ejecting), kW.</summary>
    public double TotalPowerUseKW => ThrustPowerKW + DrillPowerKW + RefineryPowerKW + FabricatorPowerKW + EjectorPowerKW + HabitatPowerKW + FarmPowerKW + RobotPowerKW + SalvagePowerKW + RepairPowerKW + ShieldPowerKW + HarvestPowerKW + RepelPowerKW + RanchPowerKW + ContainmentPowerKW + QuantumDriveKW + NanoPowerKW + LabPowerKW;

    /// <summary>Can lock onto a body once landed (clamps release again; foundations never do).</summary>
    public bool CanAnchor => AnchorClampCount > 0 || FoundationCount > 0;

    /// <summary>A foundation makes the structure fixed: anchored for good as soon as it lands.</summary>
    public bool IsFixedStructure => FoundationCount > 0;

    /// <summary>
    /// Full-thrust forward acceleration of the empty craft in m/s². A thruster pushes the way it faces
    /// (#40): rotation 0 forward (<see cref="TotalThrustN"/>), 2 backward (<see cref="ReverseThrustN"/>),
    /// 1 right and 3 left (strafe). <see cref="NonForwardThrustN"/> is the sum of the last three.
    /// </summary>
    public double MaxAccelerationMps2 => TotalMassKg > 0 ? TotalThrustN / TotalMassKg : 0;

    /// <summary>The craft's mass with its holds filled to a share of their capacity (#207), kg.</summary>
    public double LoadedMassKg(double load) => TotalMassKg + Math.Clamp(load, 0, 1) * CargoCapacityKg;

    /// <summary>Acceleration from a thrust with the holds filled to a share of their capacity (#207), m/s².</summary>
    public double AccelerationMps2(double thrustN, double load) => LoadedMassKg(load) is var mass and > 0 ? thrustN / mass : 0;
}

/// <summary>
/// A square-grid layout of parts: the same data type for ships, stations and fixed structures.
/// Immutable. Structural problems (bad JSON, duplicate cells, bad rotation) throw on load;
/// gameplay problems are reported by <see cref="Validate"/> so the UI can show why.
/// </summary>
public sealed class ShipDesign
{
    /// <summary>v2 added the optional per-cell <c>rot</c>; v1 files (no rotation) still load.</summary>
    public const int SchemaVersion = 2;

    /// <summary>Edge length of one grid cell in metres. Placeholder scale.</summary>
    public const double CellSizeM = 4.0;

    /// <summary>Its hull paint (#152): empty unless painted. Only over its own cells.</summary>
    public PaintLayer Paint { get; private init; } = PaintLayer.Empty;

    public ShipDesign(string id, string name, IEnumerable<DesignCell> cells, PaintLayer? paint = null)
    {
        if (string.IsNullOrWhiteSpace(id)) throw new FormatException("Design needs an id.");
        Id = id;
        Name = name;

        var seen = new HashSet<GridPos>();
        var list = new List<DesignCell>();
        foreach (var cell in cells)
        {
            if (!seen.Add(cell.Pos)) throw new FormatException($"Design '{id}' has two parts at ({cell.Pos.X},{cell.Pos.Y}).");
            if (cell.Rotation is < 0 or > 3) throw new FormatException($"Design '{id}': rotation {cell.Rotation} at ({cell.Pos.X},{cell.Pos.Y}) is not 0–3.");
            list.Add(cell);
        }
        // Deterministic order (row, then column) for stats sums and drawing.
        _cells = InOrder(list) ? list.ToArray() : list.OrderBy(c => c.Pos.Y).ThenBy(c => c.Pos.X).ToArray();
        if (paint is { IsEmpty: false }) Paint = paint.Keep(seen.Contains);
    }

    /// <summary>The same design with other paint.</summary>
    public ShipDesign WithPaint(PaintLayer paint) => new(Id, Name, _cells) { Paint = paint.Keep(p => IndexOf(p) >= 0) };

    /// <summary>Some of another design's cells, already checked and in order (#114).</summary>
    private ShipDesign(string id, string name, DesignCell[] cells)
    {
        Id = id;
        Name = name;
        _cells = cells;
    }

    private static bool InOrder(List<DesignCell> cells)
    {
        for (var i = 1; i < cells.Count; i++)
            if (cells[i - 1].Pos.Y > cells[i].Pos.Y || (cells[i - 1].Pos.Y == cells[i].Pos.Y && cells[i - 1].Pos.X > cells[i].Pos.X)) return false;
        return true;
    }

    // --- Worked out once, when first needed (#114): a design never changes ---

    private readonly DesignCell[] _cells;
    private Dictionary<GridPos, int>? _index;
    private int[]? _edge;
    private IReadOnlyList<GridPos>? _loose;
    private (PartCatalog Catalog, double MassKg)? _mass;

    /// <summary>The cells without the interface in between: for code that runs over all of them often.</summary>
    internal DesignCell[] CellArray => _cells;

    /// <summary>Where a cell is in <see cref="Cells"/>, or -1.</summary>
    public int IndexOf(GridPos pos)
    {
        if (_index is null)
        {
            var index = new Dictionary<GridPos, int>(_cells.Length);
            for (var i = 0; i < _cells.Length; i++) index[_cells[i].Pos] = i;
            _index = index;
        }
        return _index.TryGetValue(pos, out var at) ? at : -1;
    }

    /// <summary>Indices of the cells with a free side, in order: from outside the craft, one of these is always the nearest.</summary>
    internal int[] EdgeCells
    {
        get
        {
            if (_edge is not null) return _edge;
            var edge = new List<int>();
            for (var i = 0; i < _cells.Length; i++)
            {
                var p = _cells[i].Pos;
                if (IndexOf(new GridPos(p.X + 1, p.Y)) < 0 || IndexOf(new GridPos(p.X - 1, p.Y)) < 0 || IndexOf(new GridPos(p.X, p.Y + 1)) < 0 || IndexOf(new GridPos(p.X, p.Y - 1)) < 0)
                    edge.Add(i);
            }
            return _edge = edge.ToArray();
        }
    }

    private (int MinX, int MinY, int MaxX, int MaxY)? _bounds;

    /// <summary>The outermost rows and columns used.</summary>
    internal (int MinX, int MinY, int MaxX, int MaxY) Bounds
    {
        get
        {
            if (_bounds is { } known) return known;
            int x0 = int.MaxValue, y0 = int.MaxValue, x1 = int.MinValue, y1 = int.MinValue;
            foreach (var cell in _cells)
            {
                (x0, x1) = (Math.Min(x0, cell.Pos.X), Math.Max(x1, cell.Pos.X));
                (y0, y1) = (Math.Min(y0, cell.Pos.Y), Math.Max(y1, cell.Pos.Y));
            }
            _bounds = (x0, y0, x1, y1);
            return (x0, y0, x1, y1);
        }
    }

    /// <summary>This design with only some of its cells (same id and name).</summary>
    public ShipDesign Keep(Func<DesignCell, bool> keep)
    {
        var kept = Array.FindAll(_cells, c => keep(c));
        var design = new ShipDesign(Id, Name, kept);
        return Paint.IsEmpty ? design : design.WithPaint(Paint);
    }

    /// <summary>The mass of all its parts, the same sum as in <see cref="ComputeStats"/>.</summary>
    internal double MassKg(PartCatalog catalog)
    {
        if (_mass is { } known && ReferenceEquals(known.Catalog, catalog)) return known.MassKg;
        double mass = 0;
        foreach (var cell in _cells) mass += catalog.Get(cell.PartId).MassKg;
        _mass = (catalog, mass);
        return mass;
    }

    public string Id { get; }
    public string Name { get; }
    public IReadOnlyList<DesignCell> Cells => _cells;

    /// <summary>Ship if it has a cockpit or any thruster (or nothing that makes a station); otherwise Station.</summary>
    public DesignRole SuggestedRole(PartCatalog catalog)
    {
        var parts = Cells.Select(c => catalog.TryGet(c.PartId, out var p) ? p : null).Where(p => p != null).ToList();
        if (parts.Any(p => p!.IsControlSource || p.ThrustN > 0)) return DesignRole.Ship;
        return parts.Any(p => IsStationFacility(p!)) ? DesignRole.Station : DesignRole.Ship;
    }

    private static bool IsStationFacility(PartDefinition p) =>
        p.FabricationRateKgPerS > 0 || p.IsDockingPort || p.CargoCapacityKg > 0 || p.RefiningRateKgPerS > 0
        || p.CrewCapacity > 0 || p.FoodRateKgPerS > 0 || p.IsWarpGate || p.ResearchRatePerS > 0 || p.IsGateDefense || p.GeneratorKW > 0 || p.ConverterKW > 0 || p.GeothermalKW > 0 || p.StellarHeatKW > 0 || p.IsRepeller || p.RanchRateKgPerS > 0 || p.MassDriverKgPerS > 0;

    /// <summary>Human-readable problems for the given role; empty means the design is usable in that role.</summary>
    /// <param name="requireConnected">
    /// New designs must be one piece (#35). Craft already built before that rule (in saves) are
    /// loaded with false, so old games keep working.
    /// </param>
    public IReadOnlyList<string> Validate(PartCatalog catalog, DesignRole role = DesignRole.Ship, bool requireConnected = true)
    {
        var errors = new List<string>();
        if (Cells.Count == 0) { errors.Add("Design has no parts."); return errors; }
        if (requireConnected && LooseCells() is { Count: > 0 } loose)
            errors.Add($"{loose.Count} part(s) aren't connected to the rest (cells must touch edge to edge): "
                       + string.Join(", ", loose.Take(5).Select(p => $"({p.X},{p.Y})")) + (loose.Count > 5 ? ", …" : "") + ".");

        int controlSources = 0, foundations = 0, facilities = 0;

        var largeArrays = 0;
        double forwardThrust = 0;
        foreach (var cell in Cells)
        {
            if (!catalog.TryGet(cell.PartId, out var part))
            {
                errors.Add($"Unknown part '{cell.PartId}' at ({cell.Pos.X},{cell.Pos.Y}).");
                continue;
            }
            if (part.IsControlSource) controlSources++;
            if (cell.Rotation == 0) forwardThrust += part.ThrustN;
            if (part.IsFoundation) foundations++;
            if (IsStationFacility(part)) facilities++;
            if (part.Id == "solar_array") largeArrays++;
        }

        switch (role)
        {
            case DesignRole.Ship:
                if (controlSources != 1) errors.Add($"Needs exactly one control source (cockpit); found {controlSources}.");
                if (forwardThrust <= 0) errors.Add("Needs at least one rear-facing thruster (rotation 0) to push it forward.");
                // A foundation would lock the ship down for good the first time it lands.
                if (foundations > 0) errors.Add("Foundations make a fixed structure; a ship can't have one (use an anchor clamp).");
                if (largeArrays > 0) errors.Add("Large solar arrays are too fragile to fly: stations only (use solar panels on ships)."); // #76
                break;
            case DesignRole.Station:
                if (facilities == 0) errors.Add("A station needs a fabricator, docking port or cargo bay (or a refinery).");
                break;
        }
        return errors;
    }

    /// <summary>The cells behind this design's problems in a role, and why, to mark them where they are (#102).</summary>
    public IReadOnlyDictionary<GridPos, string> ProblemCells(PartCatalog catalog, DesignRole role)
    {
        var found = new Dictionary<GridPos, string>();
        foreach (var pos in LooseCells()) found[pos] = "Not connected to the rest: parts must touch edge to edge.";
        var controls = Cells.Where(c => catalog.TryGet(c.PartId, out var p) && p!.IsControlSource).ToList();
        foreach (var cell in Cells)
        {
            if (!catalog.TryGet(cell.PartId, out var part)) { found[cell.Pos] = $"Unknown part '{cell.PartId}'."; continue; }
            if (role != DesignRole.Ship) continue;
            if (part.IsFoundation) found[cell.Pos] = "A ship can't have a foundation: use an anchor clamp.";
            else if (part.Id == "solar_array") found[cell.Pos] = "Large solar arrays are for stations only.";
            else if (part.IsControlSource && controls.Count > 1) found[cell.Pos] = "Only one control source (cockpit) is allowed.";
        }
        return found;
    }

    /// <summary>Advice that doesn't block use. None at the moment (every thruster direction is used since #40).</summary>
    public IReadOnlyList<string> Warnings(PartCatalog catalog) => Array.Empty<string>();

    /// <summary>
    /// Cells not edge-connected to the main piece (#35): the largest group of edge-touching cells
    /// (ties: the one holding the first cell in row order) counts as the craft, everything else is loose.
    /// </summary>
    public IReadOnlyList<GridPos> LooseCells()
    {
        if (_loose is not null) return _loose;
        var seen = new bool[_cells.Length];
        List<int>? main = null;
        for (var start = 0; start < _cells.Length; start++)
        {
            if (seen[start]) continue;
            seen[start] = true;
            var group = new List<int> { start };
            for (var i = 0; i < group.Count; i++)
            {
                var p = _cells[group[i]].Pos;
                Visit(p.X + 1, p.Y);
                Visit(p.X - 1, p.Y);
                Visit(p.X, p.Y + 1);
                Visit(p.X, p.Y - 1);
            }
            if (main is null || group.Count > main.Count) main = group;

            void Visit(int x, int y)
            {
                var at = IndexOf(new GridPos(x, y));
                if (at < 0 || seen[at]) return;
                seen[at] = true;
                group.Add(at);
            }
        }
        var inMain = new bool[_cells.Length];
        foreach (var i in main ?? new List<int>()) inMain[i] = true;
        return _loose = _cells.Where((_, i) => !inMain[i]).Select(c => c.Pos).ToList();
    }

    /// <summary>Totals and centre of mass (in cell units). Call only on a design whose parts are all known.</summary>
    /// <param name="health">
    /// Damaged parts (#34), 0..1 by cell; missing = undamaged. A damaged part's output (thrust, drill,
    /// refinery, fabricator, solar, ejector) scales with its health; mass, storage and power use don't.
    /// </param>
    public ShipStats ComputeStats(PartCatalog catalog, IReadOnlyDictionary<GridPos, double>? health = null)
    {
        double mass = 0, thrust = 0, otherThrust = 0, cargo = 0, energy = 0, fabrication = 0, mining = 0, refining = 0, momentX = 0, momentY = 0;
        double generation = 0, thrustPower = 0, drillPower = 0, refineryPower = 0, fabricatorPower = 0, ejectorPower = 0, ejection = 0;
        double reverse = 0, left = 0, right = 0, reversePower = 0, leftPower = 0, rightPower = 0;
        double food = 0, habitatPower = 0, farmPower = 0, robots = 0, robotPower = 0;
        var gates = 0;
        var defenses = 0;
        List<WeaponMount>? weapons = null;
        double salvage = 0, salvagePower = 0, repair = 0, repairPower = 0;
        double shield = 0, shieldRecharge = 0, shieldPower = 0;
        var armour = 0;
        double harvest = 0, harvestPower = 0, repelPower = 0, ranch = 0, ranchPower = 0, pens = 0;
        var repellers = 0;
        var locks = 0;
        double survey = 0; // #172: the best working sensor's reach
        double scoop = 0; // #191: gas scoops
        double tractor = 0, tractorKg = 0, tractorPower = 0, cloak = 0, cloakPower = 0; // #193: the best working of each
        int sailLasers = 0, sails = 0, generationDrives = 0; // #201, #195
        int hubs = 0; double heat = 0, airMade = 0, seed = 0, terraformPower = 0; // #190
        double teleport = 0, teleportCost = 0; // #174: the furthest-reaching working teleporter, and its cost
        double antimatter = 0, containmentPower = 0, quantum = 0, nano = 0, nanoPower = 0, replicate = 0;
        var generatorKW = new SortedDictionary<string, double>(StringComparer.Ordinal);
        var converterKW = new SortedDictionary<string, double>(StringComparer.Ordinal);
        double geothermal = 0, stellarHeat = 0;
        var drives = new SortedDictionary<(string, int), double>();
        double research = 0, labPower = 0;
        var crew = 0;
        int clamps = 0, foundations = 0;
        var ports = new List<DockingPortInfo>();
        foreach (var cell in _cells)
        {
            var h = health is not null && health.TryGetValue(cell.Pos, out var cellHealth) ? Math.Clamp(cellHealth, 0, 1) : 1;
            // A nano block (#161) counts each part inside it, at its share, as if it had the cell to itself.
            if (catalog.Pieces(cell.PartId) is { } pieces)
                foreach (var piece in pieces) Add(piece, cell, h);
            else Add(catalog.Get(cell.PartId), cell, h);
        }

        void Add(PartDefinition part, DesignCell cell, double h)
        {
            mass += part.MassKg;
            // A thruster pushes the way it faces: 0 forward, 1 right, 2 backward, 3 left.
            switch (cell.Rotation)
            {
                case 0: thrust += part.ThrustN * h; break;
                case 1: right += part.ThrustN * h; break;
                case 2: reverse += part.ThrustN * h; break;
                default: left += part.ThrustN * h; break;
            }
            if (cell.Rotation != 0) otherThrust += part.ThrustN * h;
            if (part.PropellantKgPerS is { Count: > 0 } && part.ThrustN > 0) // #80: grouped by part and facing
                drives[(part.Id, cell.Rotation & 3)] = drives.GetValueOrDefault((part.Id, cell.Rotation & 3)) + h;
            cargo += part.CargoCapacityKg;
            energy += part.EnergyCapacityKJ;
            fabrication += part.FabricationRateKgPerS * h;
            mining += part.MiningRateKgPerS * h;
            refining += part.RefiningRateKgPerS * h;
            generation += part.PowerGenerationKW * h;
            ejection += part.EjectionRateKgPerS * h;
            crew += part.CrewCapacity;
            food += part.FoodRateKgPerS * h;
            robots += part.RobotCount * h; // a damaged bay has fewer working robots
            research += part.ResearchRatePerS * h;
            // Each part's power use goes to the activity it powers; thrusters by the direction they push.
            if (part.ThrustN > 0)
            {
                switch (cell.Rotation)
                {
                    case 0: thrustPower += part.PowerUseKW; break;
                    case 1: rightPower += part.PowerUseKW; break;
                    case 2: reversePower += part.PowerUseKW; break;
                    default: leftPower += part.PowerUseKW; break;
                }
            }
            else if (part.MiningRateKgPerS > 0) drillPower += part.PowerUseKW;
            else if (part.RefiningRateKgPerS > 0) refineryPower += part.PowerUseKW;
            else if (part.FabricationRateKgPerS > 0) fabricatorPower += part.PowerUseKW;
            else if (part.EjectionRateKgPerS > 0) ejectorPower += part.PowerUseKW;
            else if (part.CrewCapacity > 0) habitatPower += part.PowerUseKW;
            else if (part.FoodRateKgPerS > 0) farmPower += part.PowerUseKW;
            else if (part.RobotCount > 0) robotPower += part.PowerUseKW;
            else if (part.ResearchRatePerS > 0) labPower += part.PowerUseKW;
            else if (part.SalvageRateKgPerS > 0) salvagePower += part.PowerUseKW;
            else if (part.RepairRateKgPerS > 0) repairPower += part.PowerUseKW;
            else if (part.ShieldCapacity > 0) shieldPower += part.PowerUseKW;
            else if (part.HarvestRateKgPerS > 0) harvestPower += part.PowerUseKW;
            else if (part.IsRepeller) repelPower += part.PowerUseKW;
            else if (part.RanchRateKgPerS > 0) ranchPower += part.PowerUseKW;
            else if (part.AntimatterCapacityKg > 0) containmentPower += part.PowerUseKW;
            else if (part.IsQuantumDrive) quantum += part.PowerUseKW * h; // #82: charges as fast as it works
            else if (part.NanoRepairKgPerS > 0) nanoPower += part.PowerUseKW;
            antimatter += part.AntimatterCapacityKg; // #81
            nano += part.NanoRepairKgPerS * h; // #83
            replicate += part.ReplicateKgPerS * h; // #196
            if (part.IsGateLock) locks++; // #95
            if (h > 0) survey = Math.Max(survey, part.SurveyRangeM); // #172
            scoop += part.ScoopKgPerS * h; // #191
            if (h > 0 && part.TractorRangeM > tractor) (tractor, tractorKg, tractorPower) = (part.TractorRangeM, part.TractorMaxKg, part.PowerUseKW); // #193
            if (h > 0 && part.IsSailLaser) sailLasers++;
            if (h > 0 && part.IsColonyHub) hubs++;
            heat += part.HeatKPerHour * h; airMade += part.AirAtmPerHour * h; seed += part.SeedPerHour * h; // #190
            if (part.HeatKPerHour + part.AirAtmPerHour + part.SeedPerHour > 0) terraformPower += part.PowerUseKW;
            if (h > 0 && part.IsLightSail) sails++;
            if (h > 0 && part.IsGenerationDrive) generationDrives++;
            if (h > 0 && part.CloakRevealM > 0 && (cloak == 0 || part.CloakRevealM < cloak)) (cloak, cloakPower) = (part.CloakRevealM, part.PowerUseKW);
            if (h > 0 && part.TeleportRangeM > teleport) (teleport, teleportCost) = (part.TeleportRangeM, part.TeleportKJPerTonneKm);
            if (part.IsRepeller) repellers++; // #93
            ranch += part.RanchRateKgPerS * h;
            pens += part.PenCapacityKg;
            harvest += part.HarvestRateKgPerS * h; // #92
            shield += part.ShieldCapacity * h; // #90
            shieldRecharge += part.ShieldRechargePerS * h;
            if (part.IsArmour) armour++; // #87
            salvage += part.SalvageRateKgPerS * h; // #86
            repair += part.RepairRateKgPerS * h;
            if (part.IsWarpGate) gates++;
            if (part.IsGateDefense) defenses++;
            if (part.Weapon is { } weapon) (weapons ??= new()).Add(new WeaponMount(cell.Pos, cell.Rotation, weapon, h)); // #85
            if (part.GeneratorKW > 0) generatorKW[part.Id] = generatorKW.GetValueOrDefault(part.Id) + part.GeneratorKW * h; // #75
            if (part.ConverterKW > 0) converterKW[part.Id] = converterKW.GetValueOrDefault(part.Id) + part.ConverterKW * h; // #78
            geothermal += part.GeothermalKW * h; // #77
            stellarHeat += part.StellarHeatKW * h;
            if (part.IsAnchorClamp) clamps++;
            if (part.IsFoundation) foundations++;
            if (part.IsDockingPort) ports.Add(new DockingPortInfo(cell.Pos, cell.Rotation));
            momentX += part.MassKg * cell.Pos.X;
            momentY += part.MassKg * cell.Pos.Y;
        }
        var comX = mass > 0 ? momentX / mass : 0;
        var comY = mass > 0 ? momentY / mass : 0;

        // Smallest circle around the centre of mass that contains every cell square (its corners).
        // Used as the collision shape for now.
        double radiusCellsSq = 0;
        foreach (var cell in Cells)
        {
            var dx = Math.Abs(cell.Pos.X - comX) + 0.5;
            var dy = Math.Abs(cell.Pos.Y - comY) + 0.5;
            radiusCellsSq = Math.Max(radiusCellsSq, dx * dx + dy * dy);
        }

        return new ShipStats(Cells.Count, mass, thrust, cargo, energy, comX, comY,
            Math.Sqrt(radiusCellsSq) * CellSizeM, fabrication, clamps, foundations, otherThrust, ports, mining, refining,
            generation, thrustPower, drillPower, refineryPower, fabricatorPower, ejectorPower, ejection,
            reverse, left, right, reversePower, leftPower, rightPower, crew, food, habitatPower, farmPower,
            (int)Math.Floor(robots + 1e-9), robotPower, gates, research, labPower, defenses,
            generatorKW.Count == 0 ? null : generatorKW.Select(g => GeneratorStats.From(catalog.Get(g.Key), g.Value)).ToList(),
            converterKW.Count == 0 ? null : converterKW.Select(c => ConverterStats.From(catalog.Get(c.Key), c.Value)).ToList(),
            geothermal,
            drives.Count == 0 ? null : drives.Select(d => PropellantDrive.From(catalog.Get(d.Key.Item1), d.Key.Item2, d.Value)).ToList(),
            stellarHeat, weapons, salvage, salvagePower, repair, repairPower, shield, shieldRecharge, shieldPower, armour, harvest, harvestPower, repellers, repelPower, ranch, ranchPower, pens, antimatter, containmentPower, quantum, nano, nanoPower, locks, survey, teleport, teleportCost, scoop, tractor, tractorKg, tractorPower, cloak, cloakPower, sailLasers, sails, generationDrives, hubs, heat, airMade, seed, terraformPower, replicate);
    }

    private static readonly Dictionary<string, double> NoMaterials = new();

    /// <summary>Total materials to build every part of the design (unknown parts are skipped).</summary>
    public MaterialBill ComputeBillOfMaterials(PartCatalog catalog)
    {
        var total = new Dictionary<string, double>();
        foreach (var cell in _cells)
            if (catalog.TryGet(cell.PartId, out var part))
                foreach (var (material, kg) in part!.MaterialsKg ?? NoMaterials) total[material] = total.GetValueOrDefault(material) + kg;
        return new MaterialBill(total);
    }

    public static ShipDesign FromJson(string json)
    {
        var file = JsonSerializer.Deserialize<DesignFile>(json, PartCatalog.JsonOptions)
                   ?? throw new FormatException("Design file is empty.");
        if (file.SchemaVersion is < 1 or > SchemaVersion)
            throw new FormatException($"Design schemaVersion {file.SchemaVersion}; this build reads 1 to {SchemaVersion}.");
        var cells = (file.Cells ?? new List<CellDto>()).Select(c =>
            new DesignCell(new GridPos(c.X, c.Y), c.Part ?? throw new FormatException("Cell without a part."), c.Rot));
        return new ShipDesign(file.Id ?? "", file.Name ?? file.Id ?? "", cells, PaintLayer.FromDto(file.Paint));
    }

    private static readonly JsonSerializerOptions WriteOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    /// <summary>Same format as data/blueprints. Deterministic: cells in row, then column order; rot omitted when 0.</summary>
    public string ToJson() => JsonSerializer.Serialize(new DesignFile
    {
        SchemaVersion = SchemaVersion,
        Id = Id,
        Name = Name,
        Cells = Cells.Select(c => new CellDto { X = c.Pos.X, Y = c.Pos.Y, Part = c.PartId, Rot = c.Rotation }).ToList(),
        Paint = Paint.ToDto(),
    }, WriteOptions);

    private sealed class DesignFile
    {
        public int SchemaVersion { get; set; }
        public string? Id { get; set; }
        public string? Name { get; set; }
        public List<CellDto>? Cells { get; set; }

        /// <summary>Hull paint (#152), left out when there's none.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public PaintDto? Paint { get; set; }
    }

    private sealed class CellDto
    {
        public int X { get; set; }
        public int Y { get; set; }
        public string? Part { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public int Rot { get; set; }
    }
}
