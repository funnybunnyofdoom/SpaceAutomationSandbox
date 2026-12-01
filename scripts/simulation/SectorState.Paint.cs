using System.Collections.Generic;
using System.Linq;
using SpaceAutomationSandbox.Construction;

namespace SpaceAutomationSandbox.Simulation;

/// <summary>
/// Hull paint (#152, from the creator's design): a shipyard with a working Paint Bay builds ships with their paint, and repaints ships
/// docked at it, for <see cref="PaintKgPerCell"/> of metal for each cell whose paint changes (the metal becomes the coat; the old coat
/// goes to slag, so mass is kept). Without a Paint Bay ships are built unpainted. Refits keep the paint of parts that stay.
/// </summary>
public sealed partial class SectorState
{
    public const string PaintBayPart = "paint_bay";
    public const long PaintKgPerCell = 1;
    private const string PaintMaterial = "metal";

    /// <summary>The yard has a Paint Bay that isn't broken.</summary>
    public static bool HasPaintBay(CraftState yard) => yard.Design.Cells.Any(c => c.PartId == PaintBayPart
        && (!yard.PartHealth.TryGetValue(c.Pos, out var health) || health > 0));

    /// <summary>What building the design at this yard takes: its parts, and its paint if the yard can paint.</summary>
    public static SortedDictionary<string, long> BuildBill(CraftState yard, ShipDesign design, PartCatalog catalog)
    {
        var bill = design.ComputeBillOfMaterials(catalog).ToWholeKg();
        if (Paints(yard, design, catalog))
            bill[PaintMaterial] = bill.GetValueOrDefault(PaintMaterial) + design.Paint.Cells.Count * PaintKgPerCell;
        return bill;
    }

    /// <summary>The yard builds this design with its paint: it has a Paint Bay, and it's a ship (stations come as kits, unpainted).</summary>
    public static bool Paints(CraftState yard, ShipDesign design, PartCatalog catalog) =>
        !design.Paint.IsEmpty && HasPaintBay(yard) && design.SuggestedRole(catalog) == DesignRole.Ship;

    /// <summary>Metal a repaint from one design's paint to another's takes.</summary>
    public static long PaintCost(ShipDesign current, ShipDesign target) => target.Paint.ChangedCells(current.Paint) * PaintKgPerCell;

    /// <summary>A refit keeps the paint of parts that stay as they were; new parts come unpainted (paint them at a Paint Bay).</summary>
    private static ShipDesign CarryFinish(ShipDesign target, ShipDesign current) =>
        target.WithPaint(current.Paint.Keep(p => current.IndexOf(p) is var i and >= 0 && target.IndexOf(p) is var j and >= 0
                                                 && current.Cells[i].PartId == target.Cells[j].PartId && current.Cells[i].Rotation == target.Cells[j].Rotation));

    /// <summary>Repaints a ship docked at the yard to <paramref name="scheme"/>'s paint; the layout must match.</summary>
    public ActionResult PaintDocked(CraftId yardId, CraftId shipId, ShipDesign scheme)
    {
        var yard = GetCraft(yardId);
        var ship = GetCraft(shipId);
        if (!HasPaintBay(yard)) return new(false, $"{yard.Name} needs a Paint Bay to paint.");
        if (YardOrderBlocker(yard, ship) is { } blocker) return new(false, blocker);
        if (ship.DockedToCraftId != yardId) return new(false, $"Dock {ship.Name} at {yard.Name} to paint it.");
        var design = ship.IntactDesign ?? ship.Design;
        var (remove, add) = RefitDiff(design, scheme);
        if (remove.Count + add.Count > 0) return new(false, $"{scheme.Name}'s parts don't match {ship.Name}'s: pick its own design, painted.");
        var updated = design.WithPaint(scheme.Paint);
        if (updated.Paint.SameAs(design.Paint)) return new(false, $"{ship.Name} already looks like that.");
        var cost = PaintCost(design, updated);
        if (cost > 0)
        {
            var take = new Dictionary<string, long> { [PaintMaterial] = cost };
            if (!yard.Inventory.TryRemove(take)) return new(false, $"Painting needs {cost} kg of metal; {yard.Name} has {yard.Inventory[PaintMaterial]} kg.");
            yard.Inventory.Add(ScrapMaterial, cost); // the old coat comes off as slag: the mass stays
        }
        if (ship.IntactDesign is not null) ship.IntactDesign = updated;
        ship.Design = ship.Design.WithPaint(updated.Paint);
        return new(true, $"{ship.Name} is painted" + (cost > 0 ? $", for {cost} kg of metal." : "."));
    }
}
