using System;
using System.Collections.Generic;

namespace SpaceAutomationSandbox.Simulation;

/// <summary>
/// Moving materials between a docked ship and its station. Whole kg, all-or-nothing, and only
/// across a dock. Ship cargo is limited by its cargo bays; stations have no limit yet (storage
/// parts come later). Nothing is created or lost: what leaves one inventory arrives in the other.
/// </summary>
public sealed partial class SectorState
{
    /// <summary>Moves <paramref name="kg"/> of a material from one craft to another, if they are docked together (or, with
    /// <paramref name="teleport"/>, a teleporter on either reaches the other, #174).</summary>
    public ActionResult TryTransfer(CraftId fromId, CraftId toId, string materialId, long kg, bool teleport = false)
    {
        var from = GetCraft(fromId);
        var to = GetCraft(toId);
        if (kg <= 0) return new(false, "Nothing to move.");
        var docked = from.DockedToCraftId == to.Id || to.DockedToCraftId == from.Id;
        if (!docked && !teleport)
            return new(false, $"{from.Name} and {to.Name} must be docked together to move cargo.");
        if (!docked && Teleport(from, to).Blocker is { } far) return new(false, far);
        if (materialId == AntimatterMaterial && AntimatterRoomKg(to) < kg) return new(false, $"{to.Name} can contain only {AntimatterRoomKg(to)} kg more antimatter.");
        if (from.Rebel || to.Rebel) return new(false, $"{(from.Rebel ? from : to).Name} refuses."); // #197
        if (from.FactionId != to.FactionId) return new(false, $"{(IsPlayers(from) ? to : from).Name} isn't yours: trade instead.");
        if (from.Inventory[materialId] < kg)
            return new(false, $"{from.Name} has only {from.Inventory[materialId]} kg of {materialId}.");
        if (to.FreeCargoKg < kg)
            return new(false, $"{to.Name} has room for only {to.FreeCargoKg} kg more.");

        if (!docked && PayTeleport(from, to, kg) is { } cant) return new(false, cant);

        if (docked) MakeCargo(from, to); // crates between them (#182)
        else { Make("teleport", from.Position, velocity: from.Velocity); Make("teleport", to.Position, velocity: to.Velocity); } // a shimmer at both ends (#182)
        using (Inventory.Move()) // between your own craft: not made or used (#186)
        {
            from.Inventory.TryRemove(new Dictionary<string, long> { [materialId] = kg });
            to.Inventory.Add(materialId, kg);
        }
        return new(true, $"{(docked ? "Moved" : "Teleported")} {kg} kg of {materialId} from {from.Name} to {to.Name}.");
    }

    /// <summary>The most of a material that can move right now (stock on one side, room on the other).</summary>
    public long MaxTransferKg(CraftId fromId, CraftId toId, string materialId) =>
        GetCraft(fromId).FactionId != GetCraft(toId).FactionId ? 0
            : Math.Min(GetCraft(fromId).Inventory[materialId], materialId == AntimatterMaterial ? Math.Min(AntimatterRoomKg(GetCraft(toId)), GetCraft(toId).FreeCargoKg) : GetCraft(toId).FreeCargoKg);
}
