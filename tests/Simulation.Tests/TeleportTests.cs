using System.Linq;
using SpaceAutomationSandbox.Construction;
using Xunit;

namespace SpaceAutomationSandbox.Simulation.Tests;

/// <summary>Teleporters (#174): cargo, crew and kits move to your craft in reach without docking, for stored energy.</summary>
public class TeleportTests
{
    private static readonly PartCatalog Catalog = TestData.Catalog();

    /// <summary>The starter ship with these parts (comma-separated) added beside it.</summary>
    private static ShipDesign With(string? parts)
    {
        var design = TestData.StarterShip();
        if (parts is null) return design;
        var right = design.Cells.Max(c => c.Pos.X);
        return new ShipDesign("t", "T", design.Cells.Concat(parts.Split(',').Select((p, i) => new DesignCell(new GridPos(right + 1 + i, design.Cells[0].Pos.Y), p, 0))));
    }

    /// <summary>Two craft in open space with this gap between hulls; A has <paramref name="partA"/>, B <paramref name="partB"/>.</summary>
    private static (SectorState Sector, CraftState A, CraftState B) Pair(double gapM, string? partA, string? partB = null)
    {
        var sector = TestData.NewGame().Sector;
        CraftState Make(string name, string? part, Vector2D at)
        {
            var design = With(part);
            var craft = new CraftState(sector.AllocateCraftId(), name, design, design.ComputeStats(Catalog), at, 0);
            sector.AddCraft(craft);
            craft.StoredEnergyKJ = craft.Stats.EnergyCapacityKJ;
            return craft;
        }
        var a = Make("A", partA, new Vector2D(3e6, 3e6));
        var b = Make("B", partB, new Vector2D(3e6, 3e6));
        b.Position = b.PreviousPosition = a.Position + new Vector2D(a.CollisionRadiusM + b.CollisionRadiusM + gapM, 0);
        a.Inventory.Add("metal", 4_000);
        return (sector, a, b);
    }

    [Fact]
    public void A_teleporter_moves_cargo_without_docking_for_energy_by_mass_and_distance()
    {
        var (sector, a, b) = Pair(800, "teleporter");
        Assert.False(sector.TryTransfer(a.Id, b.Id, "metal", 1_000).Done); // only the cargo panel's moves teleport
        var mass = sector.ComputeMassLedger().TotalKg;
        var energy = a.StoredEnergyKJ;
        var moved = sector.TryTransfer(a.Id, b.Id, "metal", 2_000, teleport: true);
        Assert.True(moved.Done, moved.Message);
        Assert.StartsWith("Teleported", moved.Message);
        Assert.Equal(2_000, b.Inventory["metal"]);
        Assert.Equal(2 * 100 * (0.5 + 0.8), energy - a.StoredEnergyKJ, 6); // 2 t × 100 kJ/t·km × (0.5 + 0.8 km)
        Assert.Equal(mass, sector.ComputeMassLedger().TotalKg);
    }

    [Fact]
    public void Either_end_will_do_out_of_reach_it_says_so_and_the_cheaper_is_used()
    {
        var (sector, a, b) = Pair(3_000, "teleporter", null);
        Assert.Contains("Out of teleporter range", sector.TryTransfer(a.Id, b.Id, "metal", 1_000, teleport: true).Message);

        var (s2, a2, b2) = Pair(3_000, null, "teleporter_mk2"); // the receiver's teleporter reaches: it pays
        var before = b2.StoredEnergyKJ;
        Assert.True(s2.TryTransfer(a2.Id, b2.Id, "metal", 1_000, teleport: true).Done);
        Assert.Equal(125 * 3.5, before - b2.StoredEnergyKJ, 6);

        var (s3, a3, b3) = Pair(500, "teleporter_mk4", "teleporter"); // both reach: Mk1 is cheaper
        Assert.Same(b3, s3.Teleport(a3, b3).By);
    }

    [Fact]
    public void Without_the_energy_nothing_moves()
    {
        var (sector, a, b) = Pair(800, "teleporter");
        a.StoredEnergyKJ = 100;
        var result = sector.TryTransfer(a.Id, b.Id, "metal", 4_000, teleport: true);
        Assert.False(result.Done);
        Assert.Contains("MJ", result.Message);
        Assert.Equal(4_000, a.Inventory["metal"]);
        Assert.Equal(100, a.StoredEnergyKJ);
        Assert.Equal(769, sector.TeleportAffordableKg(a, b)); // 100 kJ / 130 kJ a tonne
    }

    [Fact]
    public void Crew_teleport_too()
    {
        var (sector, a, b) = Pair(800, "teleporter,habitat", "habitat");
        a.Crew = 2;
        var energy = a.StoredEnergyKJ;
        var result = sector.TryTransferCrew(a.Id, b.Id, 1, teleport: true);
        Assert.True(result.Done, result.Message);
        Assert.Equal((1, 1), (a.Crew, b.Crew));
        Assert.Equal(0.1 * 100 * 1.3, energy - a.StoredEnergyKJ, 6); // 100 kg a person
    }

    [Fact]
    public void Tiers_reach_further_and_research_like_other_tiers()
    {
        Assert.Equal(new[] { 1_000.0, 5_000, 15_000, 50_000 }, new[] { "teleporter", "teleporter_mk2", "teleporter_mk3", "teleporter_mk4" }.Select(id => Catalog.Get(id).TeleportRangeM));
        Assert.Equal("teleportation", Catalog.Research.TechFor("teleporter")!.Id);
        Assert.Equal("teleportation", Catalog.Research.TechFor("teleporter_mk2")!.Id);
        Assert.Equal("advanced_teleportation", Catalog.Research.TechFor("teleporter_mk3")!.Id);
        Assert.Equal("exotic_teleportation", Catalog.Research.TechFor("teleporter_mk4")!.Id);
        Assert.Equal(50_000, With("teleporter_mk4").ComputeStats(Catalog).TeleportRangeM);
    }
}
