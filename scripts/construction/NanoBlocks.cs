using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace SpaceAutomationSandbox.Construction;

/// <summary>
/// Nano blocks (#161): several parts shrunk into one grid cell, each at a share of its size. A Mk1 block holds 2 parts of Mk1
/// at half size, Mk2 holds 3 parts of Mk2 or lower at 34%, Mk3 holds 4 at 26%, Mk4 holds 5 at 21%. Everything about a part scales
/// by the share: what it does, what it holds, its power, its mass and what it's built from. Parts for a crew, and special ones
/// (gates, generators and converters, weapons, docking, drives that burn propellant, anchors), can't be shrunk.
/// <para>A block is its own part id that says what's in it, <c>nano2:drill_mk2+cargo+sensor</c>, so a design that uses one needs
/// nothing else to be read. <see cref="PartCatalog.TryGet"/> makes the block's definition from its parts' (its sums, for cards,
/// damage and the palette), and <see cref="ShipDesign.ComputeStats"/> counts each part inside it separately (<see cref="Pieces"/>),
/// so a drill's power still goes to mining.</para>
/// </summary>
public static class NanoBlocks
{
    public const string Prefix = "nano";
    public const int MaxTier = 4;

    /// <summary>The tech for each tier, Mk1 first (data/research/research.json).</summary>
    public static readonly string[] TierTechs = { "nano_blocks", "nano_blocks_2", "nano_blocks_3", "nano_blocks_4" };

    /// <summary>The teal nano blocks show without art.</summary>
    public const string Color = "#3fb8a8";

    /// <summary>The share of its size each part in a block of this tier keeps.</summary>
    public static double Share(int tier) => tier switch { 1 => 0.50, 2 => 0.34, 3 => 0.26, _ => 0.21 };

    /// <summary>Most parts a block of this tier holds (2 to 5).</summary>
    public static int Slots(int tier) => tier + 1;

    public static bool IsNano(string partId) => partId.StartsWith(Prefix, StringComparison.Ordinal) && partId.Length > 6 && partId[5] == ':';

    public static string IdOf(int tier, IEnumerable<string> partIds) => $"{Prefix}{tier}:{string.Join("+", partIds)}";

    /// <summary>The tier and parts of a nano block id, if it is one (not checked against the catalog).</summary>
    public static bool TryParse(string partId, out int tier, out string[] parts)
    {
        tier = 0;
        parts = Array.Empty<string>();
        if (!IsNano(partId) || partId[4] is < '1' or > '4') return false;
        tier = partId[4] - '0';
        parts = partId[6..].Split('+');
        return parts.Length >= 2 && parts.Length <= Slots(tier) && parts.All(p => p.Length > 0);
    }

    /// <summary>The sprite a block shows (one for each tier).</summary>
    public static string SpriteId(int tier) => $"nano_block_mk{tier}";

    public static IEnumerable<string> SpriteIds => Enumerable.Range(1, MaxTier).Select(SpriteId);

    /// <summary>Why this part can't go in a nano block, or null if it can.</summary>
    public static string? WhyNot(PartDefinition p) =>
        IsNano(p.Id) ? "a nano block can't hold another"
        : p.CrewCapacity > 0 || p.RobotCount > 0 || p.IsColonyHub ? "it's for a crew"
        : p.Weapon is not null || p.IsGateDefense ? "weapons are too big to shrink"
        : p.IsWarpGate || p.IsGateLock || p.IsSailLaser || p.IsLightSail || p.IsGenerationDrive || p.IsQuantumDrive || p.MassDriverKgPerS > 0 ? "it's too special to shrink"
        : p.GeneratorKW > 0 || p.ConverterKW > 0 || p.PropellantKgPerS is { Count: > 0 } || p.AntimatterCapacityKg > 0 ? "it handles fuel or volatile stock"
        : p.IsDockingPort || p.IsAnchorClamp || p.IsFoundation || p.IsRepeller ? "it holds onto ships or the ground"
        : p.CloakRevealM > 0 || p.ReplicateKgPerS > 0 ? "it's too special to shrink"
        : p.OpensLargeDesigns ? "it's too special to shrink"
        : null;

    /// <summary>Why a block of this tier can't hold these parts, or null if it can (research aside).</summary>
    public static string? Blocker(PartCatalog catalog, int tier, IReadOnlyList<string> partIds)
    {
        if (tier is < 1 or > MaxTier) return "Pick a tier from Mk1 to Mk4.";
        if (partIds.Count < 2) return "A nano block needs at least 2 parts.";
        if (partIds.Count > Slots(tier)) return $"A Mk{tier} nano block holds at most {Slots(tier)} parts.";
        foreach (var id in partIds)
        {
            if (!catalog.TryGetListed(id, out var part)) return $"Unknown part '{id}'.";
            if (WhyNot(part) is { } why) return $"{part.Name} can't go in a nano block: {why}.";
            if (PartTiers.Split(id).Tier > tier) return $"{part.Name} is Mk{PartTiers.Split(id).Tier}: a Mk{tier} nano block takes Mk{tier} parts or lower.";
        }
        return null;
    }

    /// <summary>The block's parts, each shrunk to its share (mass shared out so the pieces add up to the block's mass).</summary>
    internal static IReadOnlyList<PartDefinition> MakePieces(PartCatalog catalog, int tier, string[] partIds, double blockMassKg)
    {
        var k = Share(tier);
        var parts = partIds.Select(catalog.GetListed).ToList();
        var massScale = blockMassKg / parts.Sum(p => p.MassKg);
        return parts.Select(p => Scale(p, k) with { MassKg = p.MassKg * massScale }).ToList();
    }

    /// <summary>The block as one part: everything summed (best reach for sensors, tractors and teleporters), its flags combined.</summary>
    internal static PartDefinition Combine(PartCatalog catalog, string id, int tier, string[] partIds)
    {
        var k = Share(tier);
        var parts = partIds.Select(catalog.GetListed).ToList();
        // Whole kilograms of each material (inventories hold whole kg), at least 1 of anything it uses.
        var materials = new SortedDictionary<string, double>(StringComparer.Ordinal);
        foreach (var part in parts)
            foreach (var (material, kg) in part.MaterialsKg ?? new Dictionary<string, double>())
                materials[material] = materials.GetValueOrDefault(material) + kg * k;
        var wholeKg = materials.ToDictionary(m => m.Key, m => Math.Max(1, Math.Round(m.Value)), StringComparer.Ordinal);
        var s = parts.Select(p => Scale(p, k)).ToList();
        var best = (Func<PartDefinition, double> f) => s.Max(f);
        var teleporter = s.Where(p => p.TeleportRangeM > 0).MaxBy(p => p.TeleportRangeM);
        var tractor = s.Where(p => p.TractorRangeM > 0).MaxBy(p => p.TractorRangeM);
        return new PartDefinition
        {
            Id = id,
            Name = $"Nano Mk{tier}: {string.Join(" + ", parts.Select(p => p.Name))}",
            MassKg = wholeKg.Values.Sum(),
            MaterialsKg = wholeKg,
            PlaceholderColor = Color,
            IsControlSource = s.Any(p => p.IsControlSource),
            ThrustN = s.Sum(p => p.ThrustN),
            EnergyCapacityKJ = s.Sum(p => p.EnergyCapacityKJ),
            CargoCapacityKg = s.Sum(p => p.CargoCapacityKg),
            MiningRateKgPerS = s.Sum(p => p.MiningRateKgPerS),
            PowerUseKW = s.Sum(p => p.PowerUseKW),
            PowerGenerationKW = s.Sum(p => p.PowerGenerationKW),
            EjectionRateKgPerS = s.Sum(p => p.EjectionRateKgPerS),
            ResearchRatePerS = s.Sum(p => p.ResearchRatePerS),
            GeothermalKW = s.Sum(p => p.GeothermalKW),
            StellarHeatKW = s.Sum(p => p.StellarHeatKW),
            Toughness = 1 + parts.Sum(p => Math.Max(0, p.Toughness - 1)) * k, // only what armour adds, shrunk
            IsArmour = s.Any(p => p.IsArmour),
            ShieldCapacity = s.Sum(p => p.ShieldCapacity),
            ShieldRechargePerS = s.Sum(p => p.ShieldRechargePerS),
            NanoRepairKgPerS = s.Sum(p => p.NanoRepairKgPerS),
            RanchRateKgPerS = s.Sum(p => p.RanchRateKgPerS),
            PenCapacityKg = s.Sum(p => p.PenCapacityKg),
            HarvestRateKgPerS = s.Sum(p => p.HarvestRateKgPerS),
            SalvageRateKgPerS = s.Sum(p => p.SalvageRateKgPerS),
            RepairRateKgPerS = s.Sum(p => p.RepairRateKgPerS),
            SurveyRangeM = best(p => p.SurveyRangeM),
            TractorRangeM = tractor?.TractorRangeM ?? 0,
            TractorMaxKg = tractor?.TractorMaxKg ?? 0,
            HeatKPerHour = s.Sum(p => p.HeatKPerHour),
            AirAtmPerHour = s.Sum(p => p.AirAtmPerHour),
            SeedPerHour = s.Sum(p => p.SeedPerHour),
            ScoopKgPerS = s.Sum(p => p.ScoopKgPerS),
            TeleportRangeM = teleporter?.TeleportRangeM ?? 0,
            TeleportKJPerTonneKm = teleporter?.TeleportKJPerTonneKm ?? 0,
            FoodRateKgPerS = s.Sum(p => p.FoodRateKgPerS),
            RefiningRateKgPerS = s.Sum(p => p.RefiningRateKgPerS),
            FabricationRateKgPerS = s.Sum(p => p.FabricationRateKgPerS),
        };
    }

    /// <summary>A part at a share of its size: every amount it makes, holds or uses times <paramref name="k"/>. Its cost per tonne-km doesn't change.</summary>
    internal static PartDefinition Scale(PartDefinition p, double k) => p with
    {
        MassKg = p.MassKg * k,
        ThrustN = p.ThrustN * k,
        EnergyCapacityKJ = p.EnergyCapacityKJ * k,
        CargoCapacityKg = p.CargoCapacityKg * k,
        MiningRateKgPerS = p.MiningRateKgPerS * k,
        PowerUseKW = p.PowerUseKW * k,
        PowerGenerationKW = p.PowerGenerationKW * k,
        EjectionRateKgPerS = p.EjectionRateKgPerS * k,
        ResearchRatePerS = p.ResearchRatePerS * k,
        GeothermalKW = p.GeothermalKW * k,
        StellarHeatKW = p.StellarHeatKW * k,
        ShieldCapacity = p.ShieldCapacity * k,
        ShieldRechargePerS = p.ShieldRechargePerS * k,
        NanoRepairKgPerS = p.NanoRepairKgPerS * k,
        RanchRateKgPerS = p.RanchRateKgPerS * k,
        PenCapacityKg = p.PenCapacityKg * k,
        HarvestRateKgPerS = p.HarvestRateKgPerS * k,
        SalvageRateKgPerS = p.SalvageRateKgPerS * k,
        RepairRateKgPerS = p.RepairRateKgPerS * k,
        SurveyRangeM = p.SurveyRangeM * k,
        TractorRangeM = p.TractorRangeM * k,
        TractorMaxKg = p.TractorMaxKg * k,
        HeatKPerHour = p.HeatKPerHour * k,
        AirAtmPerHour = p.AirAtmPerHour * k,
        SeedPerHour = p.SeedPerHour * k,
        ScoopKgPerS = p.ScoopKgPerS * k,
        TeleportRangeM = p.TeleportRangeM * k,
        FoodRateKgPerS = p.FoodRateKgPerS * k,
        RefiningRateKgPerS = p.RefiningRateKgPerS * k,
        FabricationRateKgPerS = p.FabricationRateKgPerS * k,
        MaterialsKg = p.MaterialsKg?.ToDictionary(m => m.Key, m => m.Value * k),
    };

    /// <summary>"2 parts at 50%" and so on, for cards and the builder.</summary>
    public static string Describe(int tier) =>
        $"Mk{tier}: up to {Slots(tier)} parts of Mk{tier} or lower in one block, each at {(Share(tier) * 100).ToString("0", CultureInfo.InvariantCulture)}%";
}
