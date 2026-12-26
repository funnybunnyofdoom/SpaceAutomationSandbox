using System;
using System.Linq;

namespace SpaceAutomationSandbox.Simulation;

/// <summary>
/// Construction kits (#8): moving them across a dock, and deploying one where the station should
/// stand. A kit is deployed by whoever holds it:
/// <list type="bullet">
/// <item>landed on a body: the station goes onto that surface beside it (a foundation anchors);</item>
/// <item>parked in orbit (on rails): the station joins the same orbit, a little behind;</item>
/// <item>flying close to a body and nearly matched to it: the station is put on a circular orbit
/// there (PLACEHOLDER: no gravity yet, so "in orbit" means held on rails, docs/06).</item>
/// </list>
/// Structures with foundations can only be deployed while landed. The kit's materials become the
/// station, so mass is conserved.
/// </summary>
public sealed partial class SectorState
{
    /// <summary>Deploying in flight needs a body surface within this distance.</summary>
    public const double DeployMaxAltitudeM = 20_000;

    /// <summary>…and the carrier nearly matched to that body.</summary>
    public const double DeployMaxRelativeSpeedMps = 20;

    /// <summary>Orbit period for stations deployed in flight outside any body's gravity (inside it, a real circular orbit, #32).</summary>
    public const double DeployOrbitPeriodS = NewGame.ShipyardOrbitPeriodS;

    /// <summary>Moves a kit between two craft docked together, if the receiver has room for it.</summary>
    public ActionResult TryTransferKit(CraftId fromId, CraftId toId, OrderId kitId, bool teleport = false)
    {
        var from = GetCraft(fromId);
        var to = GetCraft(toId);
        var docked = from.DockedToCraftId == to.Id || to.DockedToCraftId == from.Id;
        if (!docked && !teleport)
            return new(false, $"{from.Name} and {to.Name} must be docked together to move a kit.");
        if (from.FactionId != to.FactionId) return new(false, "That craft isn't yours.");
        var kit = from.KitsList.FirstOrDefault(k => k.Id == kitId);
        if (kit is null) return new(false, $"{from.Name} has no such kit.");
        if (to.FreeCargoKg < kit.MassKg)
            return new(false, $"{to.Name} has room for {to.FreeCargoKg / 1000.0:0.0} t; the kit needs {kit.MassKg / 1000.0:0.0} t.");
        if (!docked && PayTeleport(from, to, kit.MassKg) is { } cant) return new(false, cant); // #174
        from.KitsList.Remove(kit);
        to.KitsList.Add(kit);
        return new(true, $"Moved kit '{kit.Name}' from {from.Name} to {to.Name}.");
    }

    /// <summary>Why <paramref name="craftId"/> can't deploy its first kit here, or null if it can.</summary>
    public string? DeployBlocker(CraftId craftId) =>
        GetCraft(craftId).Kits.FirstOrDefault() is { } kit ? DeployBlocker(GetCraft(craftId), kit) : "No kit on board.";

    private string? DeployBlocker(CraftState carrier, ConstructionKit kit)
    {
        if (carrier.IsDocked) return "Undock first.";
        if (carrier.IsLanded)
            return GetBody(carrier.LandedOnBodyId).Kind is BodyKind.GasGiant or BodyKind.Star
                ? $"{GetBody(carrier.LandedOnBodyId).Name} has nothing solid to build on."
                : null;
        if (kit.NeedsSurface) return $"'{kit.Name}' has foundations: land on a body to deploy it.";
        if (carrier.IsOnRails) return null;
        var (body, altitude) = NearestBody(carrier.Position);
        if (altitude > DeployMaxAltitudeM)
            return $"Too far from any body: come within {DeployMaxAltitudeM / 1000:0} km of {body.Name}'s surface (now {altitude / 1000:0.0} km).";
        var relative = (carrier.Velocity - GetVelocityAt(body.Id, TimeS)).Length;
        if (relative > DeployMaxRelativeSpeedMps)
            return $"Match speed with {body.Name} first ({relative:0} m/s; at most {DeployMaxRelativeSpeedMps:0}).";
        return null;
    }

    /// <summary>
    /// Unpacks a kit the craft holds into a new station beside it. Refused, with the reason, if it is
    /// docked, too far from a body, moving too fast, or (for foundations) not landed.
    /// </summary>
    public ActionResult TryDeployKit(CraftId craftId, OrderId kitId)
    {
        var carrier = GetCraft(craftId);
        var kit = carrier.KitsList.FirstOrDefault(k => k.Id == kitId);
        if (kit is null) return new(false, $"{carrier.Name} has no such kit.");
        if (DeployBlocker(carrier, kit) is { } reason) return new(false, reason);

        // A packed station comes back as itself (same id), so jobs and requests that used it resume (#24).
        var id = !kit.OriginalCraftId.IsNone && !_craftsById.ContainsKey(kit.OriginalCraftId) ? kit.OriginalCraftId : AllocateCraftId();
        var station = new CraftState(id, kit.Name, kit.Design, kit.Stats, carrier.Position, carrier.HeadingRad);
        AddCraft(station);
        foreach (var rule in kit.RefineryRules) station.RefineryRules.Add(rule.Key, rule.Value);
        foreach (var (material, kg) in kit.Requests) station.RequestsList[material] = kg;
        carrier.KitsList.Remove(kit);
        if (carrier.IsLanded) PlaceOnSurface(GetBody(carrier.LandedOnBodyId), carrier, station, TimeS);
        else if (carrier.IsOnRails) PlaceNextTo(carrier, station, TimeS);
        else PlaceInOrbitNear(carrier, station);
        return new(true, $"Deployed {station.Name} ({station.Id}).");
    }

    /// <summary>
    /// Puts a station on a circular rail orbit around the nearest body, level with the carrier, in the first free lane outside the
    /// carrier's own distance from the body. The station circles the body while the carrier, matched to the body, hangs still: on the
    /// carrier's circle it would sweep round into it within moments (the creator lost a ship and kit that way). A lane further out
    /// never comes nearer the carrier than the gap between their hulls.
    /// </summary>
    private void PlaceInOrbitNear(CraftState carrier, CraftState station)
    {
        var (body, _) = NearestBody(carrier.Position);
        var offset = carrier.Position - GetPosition(body.Id);
        var phaseNow = Math.Atan2(offset.Y, offset.X);
        for (var lane = 0; lane < 1000; lane++)
        {
            var radius = Math.Max(offset.Length + carrier.CollisionRadiusM + station.CollisionRadiusM + ParkingGapM
                                  + lane * (2 * station.CollisionRadiusM + ParkingGapM),
                body.RadiusM + station.CollisionRadiusM + ParkingGapM);
            var period = CircularOrbitPeriodS(body, radius, DeployOrbitPeriodS);
            var orbit = new CircularOrbit(body.Id, radius, period, phaseNow - 2.0 * Math.PI * (TimeS / period));
            if (!IsFree(RailPositionAt(orbit, TimeS), station)) continue;
            PutOnRails(station.Id, orbit);
            return;
        }
        throw new InvalidOperationException($"No free spot near {carrier.Id}."); // 1000 slots: not reachable in practice
    }

    /// <summary>Restores a saved kit exactly.</summary>
    public void RestoreKit(CraftId craftId, ConstructionKit kit)
    {
        if (OrderIdInUse(kit.Id)) throw new InvalidOperationException($"Duplicate {kit.Id}.");
        GetCraft(craftId).KitsList.Add(kit);
        if (kit.Id.Value >= _nextOrderId) _nextOrderId = kit.Id.Value + 1;
    }
}
