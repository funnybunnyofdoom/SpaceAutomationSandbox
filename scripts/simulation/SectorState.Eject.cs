using System;
using System.Collections.Generic;
using System.Linq;
using SpaceAutomationSandbox.Construction;

namespace SpaceAutomationSandbox.Simulation;

/// <summary>
/// Ejecting cargo (#175): a craft puts its stock (everything but fuel, or one material) into a cargo pod left behind it, a small station
/// with a docking port that any craft can dock with to take the cargo back. A kit aboard with room enough is used for the pod; failing
/// that, the pod is built on the spot from the craft's own stock (no fabricator needed), sized to just hold what's ejected: a docking
/// port and a cargo bay, or storage silos for more. Mass is conserved: the pod is made of materials that were aboard.
/// The pod is placed where it can't hit the craft: beside it on a surface, on a free orbit lane outside it within 20 km of a body (as deployed
/// kits are, at any speed: it can't fall), on its rails behind it, or pushed clear and moving with it in open space.
/// </summary>
public sealed partial class SectorState
{
    /// <summary>The largest pod built on the spot, in silos (20,000 t).</summary>
    public const int MaxPodSilos = 100;

    /// <summary>Pod parts, by id.</summary>
    private const string PodPort = "docking_port", PodBay = "cargo", PodSilo = "storage_silo";

    /// <summary>A pod design: a docking port on top, then a cargo bay (<paramref name="silos"/> 0) or a column of storage silos.</summary>
    public static ShipDesign PodDesign(int silos)
    {
        var cells = new List<DesignCell> { new(new GridPos(0, 0), PodPort, 0) };
        if (silos <= 0) cells.Add(new DesignCell(new GridPos(0, 1), PodBay, 0));
        for (var i = 0; i < silos; i++) cells.Add(new DesignCell(new GridPos(0, 1 + i), PodSilo, 0));
        return new ShipDesign("cargo_pod", "Cargo pod", cells);
    }

    /// <summary>How an ejection would go: the kit used, or the pod design built and its bill; what goes into it; or why it can't.</summary>
    public sealed record EjectPlan(ConstructionKit? Kit, ShipDesign? Design, IReadOnlyDictionary<string, long> BillKg, IReadOnlyDictionary<string, long> LoadKg, string? Blocker)
    {
        public long LoadTotalKg => LoadKg.Values.Sum();
    }

    /// <summary>What ejecting <paramref name="material"/> (empty: everything but fuel) from a craft would do now.</summary>
    public EjectPlan PlanEject(CraftState craft, string material = "")
    {
        var none = new Dictionary<string, long>();
        EjectPlan No(string why) => new(null, null, none, none, why);
        if (Parts is not { } parts) return No("No part data.");
        if (craft.IsWreck) return No($"{craft.Name} is a wreck.");
        if (craft.IsDocked) return No("Undock first (or unload into the craft you're docked with).");
        if (craft.Transit is not null) return No("Not while cruising.");
        if (craft.IsLanded && GetBody(craft.LandedOnBodyId).Kind is BodyKind.GasGiant or BodyKind.Star) return No("Nothing solid to set a pod on here.");
        var materials = material.Length > 0 ? new List<string> { material } : craft.Inventory.Kg.Keys.Where(m => m != FuelMaterial).ToList();
        var stock = materials.Sum(m => craft.Inventory[m]);
        if (stock <= 0) return No(material.Length > 0 ? $"No {Word(material)} aboard." : "Nothing to eject (fuel stays aboard).");

        // A kit aboard that can hold it all: the smallest that does.
        var kit = craft.Kits.Where(k => k.Stats.CargoCapacityKg >= stock && k.Stats.DockingPorts.Count > 0 && (!k.NeedsSurface || craft.IsLanded))
            .OrderBy(k => k.Stats.CargoCapacityKg).ThenBy(k => k.Id.Value).FirstOrDefault();
        if (kit is not null) return new(kit, null, none, materials.Where(m => craft.Inventory[m] > 0).ToDictionary(m => m, m => craft.Inventory[m]), null);

        // Otherwise a pod from its own stock: the smallest that holds what's left once the pod's materials are taken.
        string? lacking = null;
        for (var silos = 0; silos <= MaxPodSilos; silos++)
        {
            var design = PodDesign(silos);
            var bill = design.ComputeBillOfMaterials(parts).ToWholeKg();
            var load = new SortedDictionary<string, long>(StringComparer.Ordinal);
            foreach (var m in materials)
                if (craft.Inventory[m] - bill.GetValueOrDefault(m) is var kg and > 0) load[m] = kg;
            if (design.ComputeStats(parts).CargoCapacityKg < load.Values.Sum()) continue;
            var short_ = craft.Inventory.Shortfall(bill);
            if (short_.Count > 0)
            {
                lacking = $"A pod for {load.Values.Sum() / 1000.0:0.#} t needs {string.Join(", ", bill.Select(b => $"{b.Value / 1000.0:0.##} t {Word(b.Key)}"))}; "
                          + $"{craft.Name} is short of {string.Join(", ", short_.Select(s => $"{s.Value / 1000.0:0.##} t {Word(s.Key)}"))}, and has no kit with room enough.";
                break;
            }
            if (load.Count == 0) return No("Nothing would be left to eject once the pod is built.");
            return new(null, design, bill, load, null);
        }
        return No(lacking ?? $"Too much to eject at once: at most {MaxPodSilos * 200} t.");
    }

    /// <summary>Why the craft can't eject now, or null.</summary>
    public string? EjectBlocker(CraftId craftId, string material = "") => PlanEject(GetCraft(craftId), material).Blocker;

    /// <summary>Ejects the craft's cargo (everything but fuel, or one material) in a cargo pod left beside it (#175).</summary>
    public ActionResult TryEjectCargo(CraftId craftId, string material = "")
    {
        var craft = GetCraft(craftId);
        var plan = PlanEject(craft, material);
        if (plan.Blocker is { } why) return new(false, why);

        CraftState pod;
        if (plan.Kit is { } kit)
        {
            var id = !kit.OriginalCraftId.IsNone && !_craftsById.ContainsKey(kit.OriginalCraftId) ? kit.OriginalCraftId : AllocateCraftId();
            pod = new CraftState(id, kit.Name, kit.Design, kit.Stats, craft.Position, craft.HeadingRad);
            craft.KitsList.Remove(kit);
            foreach (var (m, kg) in kit.Requests) pod.RequestsList[m] = kg;
        }
        else
        {
            var design = plan.Design!;
            var count = _crafts.Count(c => c.Name.StartsWith("Cargo pod", StringComparison.Ordinal)) + 1;
            pod = new CraftState(AllocateCraftId(), $"Cargo pod {count}", design, design.ComputeStats(Parts!), craft.Position, craft.HeadingRad);
            if (!craft.Inventory.TryRemove(plan.BillKg)) return new(false, "The pod's materials aren't aboard."); // checked in the plan
        }
        using var moving = Inventory.Move(); // into a pod of your own: moved, not used (#186)
        if (!craft.Inventory.TryRemove(plan.LoadKg)) throw new InvalidOperationException("Ejected cargo wasn't aboard."); // checked in the plan
        AddCraft(pod);
        pod.Inventory.Add(plan.LoadKg);
        moving.Dispose();
        PlacePod(craft, pod);
        AddEvent($"{craft.Name} ejected {plan.LoadTotalKg / 1000.0:0.##} t of cargo in {pod.Name}.", EventKind.Fleet, TargetRef.Of(pod));
        return new(true, $"Ejected {plan.LoadTotalKg / 1000.0:0.##} t in {pod.Name}{(plan.Kit is null ? $", built from {plan.BillKg.Values.Sum() / 1000.0:0.##} t of your stock" : "")}. Dock with it to take the cargo back.");
    }

    /// <summary>Puts a pod where it can't hit the craft that left it.</summary>
    private void PlacePod(CraftState craft, CraftState pod)
    {
        if (craft.IsLanded) { PlaceOnSurface(GetBody(craft.LandedOnBodyId), craft, pod, TimeS); return; }
        if (craft.IsOnRails) { PlaceNextTo(craft, pod, TimeS); return; }
        if (NearestBody(craft.Position).SurfaceDistanceM <= DeployMaxAltitudeM)
        {
            PlaceInOrbitNear(craft, pod); // circles outside the craft, as a deployed kit does: it can't fall, however fast the craft goes
            return;
        }
        // Open space: behind it, clear of its hull, moving with it (so it keeps its distance).
        var back = new Vector2D(-Math.Sin(craft.HeadingRad), Math.Cos(craft.HeadingRad));
        for (var slot = 0; slot < 1000; slot++)
        {
            var position = craft.Position + back * (craft.CollisionRadiusM + pod.CollisionRadiusM + ParkingGapM + slot * (2 * pod.CollisionRadiusM + ParkingGapM));
            if (!IsFree(position, pod)) continue;
            pod.Position = pod.PreviousPosition = position;
            pod.Velocity = craft.Velocity;
            return;
        }
        throw new InvalidOperationException($"No free spot near {craft.Id}.");
    }
}
