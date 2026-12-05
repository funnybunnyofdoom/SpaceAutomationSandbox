using System;
using System.Collections.Generic;
using System.Linq;
using SpaceAutomationSandbox.Construction;

namespace SpaceAutomationSandbox.Simulation;

/// <summary>
/// Ways back from catastrophe (#202; the creator's choices): there's no losing, and a disaster shouldn't be a dead end either.
/// Help comes by itself, free, but each kind only now and then, so setbacks stay costly:
/// <list type="bullet">
/// <item>A <b>lifeboat</b>: when the ship you fly is destroyed you get away in a small pod beside its wreck and fly on from it,
/// with what fuel it could take from the wreck.</item>
/// <item>An <b>emergency kit from Home</b>: with no working shipyard of yours anywhere, Home sends a shipyard into orbit with a little
/// stock and a crew, and a starter ship beside it; again only after <see cref="KitWaitHours"/> hours.</item>
/// <item><b>Aid from civilizations</b>: while you're in trouble (no shipyard, or flying a lifeboat), the friendliest friendly
/// civilization you've met sends materials to your shipyard, or else to the craft you fly; again only after <see cref="AidWaitHours"/> hours.</item>
/// </list>
/// What arrives comes from outside, so it counts as found in the mass ledger.
/// </summary>
public sealed partial class SectorState
{
    public const double KitWaitHours = 6, AidWaitHours = 4;

    /// <summary>Fuel a lifeboat takes from its wreck, at most.</summary>
    public const long LifeboatFuelKg = 200;

    public const string LifeboatDesignId = "lifeboat";

    /// <summary>A pod: something to steer, a thruster, a panel and a small hold. No crew needed.</summary>
    public static readonly ShipDesign LifeboatDesign = new(LifeboatDesignId, "Lifeboat", new[]
    {
        new DesignCell(new GridPos(0, 0), "cockpit"), new DesignCell(new GridPos(0, 1), "thruster"),
        new DesignCell(new GridPos(-1, 0), "solar_panel"), new DesignCell(new GridPos(1, 0), "cargo"),
    });

    /// <summary>What the emergency shipyard brings: about a third of a new game's.</summary>
    public static readonly IReadOnlyDictionary<string, long> KitStockKg = new SortedDictionary<string, long>(StringComparer.Ordinal)
    {
        ["metal"] = 10_000, ["electronics"] = 2_000, ["composites"] = 2_000, ["slag"] = 2_000, ["fuel"] = 2_000,
    };

    /// <summary>What a civilization sends.</summary>
    public static readonly IReadOnlyDictionary<string, long> AidKg = new SortedDictionary<string, long>(StringComparer.Ordinal)
    {
        ["metal"] = 15_000, ["electronics"] = 4_000, ["composites"] = 3_000, ["fuel"] = 2_000, ["food"] = 1_000, ["water"] = 1_000,
    };

    /// <summary>The ship and shipyard Home sends (the game's starter designs). Not saved: set when a game starts or loads.</summary>
    public ShipDesign? RescueShip { get; set; }
    public ShipDesign? RescueShipyard { get; set; }

    /// <summary>When Home and the civilizations can next help (saved; 0: now).</summary>
    public long NextKitTick { get; private set; }
    public long NextAidTick { get; private set; }

    public void RestoreRescue(long nextKitTick, long nextAidTick) => (NextKitTick, NextAidTick) = (Math.Max(0, nextKitTick), Math.Max(0, nextAidTick));

    private static long HoursInTicks(double hours) => (long)(hours * 3600 * FixedStepClock.TicksPerSecond);

    private bool HasWorkingShipyard() => _crafts.Any(c => c.IsShipyard && IsPlayers(c) && !c.IsWreck && !c.Rebel);

    /// <summary>In trouble: no working shipyard, or flying a lifeboat.</summary>
    public bool InTrouble => !HasWorkingShipyard() || (_craftsById.TryGetValue(PilotCraftId, out var pilot) && pilot.Design.Id == LifeboatDesignId && !pilot.IsWreck);

    /// <summary>The ship you fly was destroyed: you get away in a lifeboat beside it, and fly that.</summary>
    private void LaunchLifeboat(CraftState wreck)
    {
        if (Parts is null || wreck.Transit is not null || wreck.Cruising) return;
        var boat = new CraftState(AllocateCraftId(), "Lifeboat", LifeboatDesign, LifeboatDesign.ComputeStats(Parts), wreck.Position, wreck.HeadingRad);
        var side = new Vector2D(Math.Cos(wreck.HeadingRad), Math.Sin(wreck.HeadingRad));
        var gap = wreck.CollisionRadiusM + boat.CollisionRadiusM + 20;
        boat.Position = boat.PreviousPosition = wreck.Position + side * gap;
        boat.Velocity = wreck.Velocity + side * 2; // drifting clear
        AddCraft(boat);
        DiscoveredKg += (long)Math.Round(boat.Stats.TotalMassKg); // the pod isn't one of the wreck's parts: it comes from outside, like Home's help
        var fuel = Math.Min(Math.Min(LifeboatFuelKg, wreck.Inventory[FuelMaterial]), (long)boat.FreeCargoKg);
        if (fuel > 0)
        {
            wreck.Inventory.TryRemove(new Dictionary<string, long> { [FuelMaterial] = fuel });
            boat.Inventory.Add(FuelMaterial, fuel);
        }
        PilotCraftId = boat.Id;
        AddEvent($"You got away from {wreck.Name} in a lifeboat{(fuel > 0 ? $" with {fuel} kg of fuel" : "")}.", EventKind.Danger, TargetRef.Of(boat));
        ReachMilestone("lifeboat"); // #189
    }

    /// <summary>Once a minute: Home and friendly civilizations help a player in trouble, if they can again.</summary>
    private void StepRescue()
    {
        if (Tick % (60 * FixedStepClock.TicksPerSecond) != 30 || Parts is null || RescueShip is null || RescueShipyard is null) return;
        if (!HasWorkingShipyard() && Tick >= NextKitTick && !Homeless) SendKit(RescueShip, RescueShipyard);
        if (InTrouble && Tick >= NextAidTick) SendAid();
    }

    private void SendKit(ShipDesign shipDesign, ShipDesign yardDesign)
    {
        if (_bodies.FirstOrDefault(b => b.Kind == BodyKind.Planet) is not { } home) return;
        var yard = new CraftState(AllocateCraftId(), "Emergency shipyard", yardDesign, yardDesign.ComputeStats(Parts!), Vector2D.Zero, 0);
        AddCraft(yard);
        var radius = home.RadiusM + NewGame.ShipyardAltitudeM;
        var period = CircularOrbitPeriodS(home, radius, NewGame.ShipyardOrbitPeriodS);
        // Somewhere free on the orbit, a different place each time.
        for (var i = 0; i < 64; i++)
        {
            PutOnRails(yard.Id, new CircularOrbit(home.Id, radius, period, -Math.PI / 2 + i * 0.4 - 2 * Math.PI * TimeS / period));
            if (IsFree(yard.Position, yard)) break;
        }
        foreach (var (material, kg) in KitStockKg) if (Parts!.Materials.Contains(material)) yard.Inventory.Add(material, kg);
        if (Race.Supplies) { yard.Inventory.Add(FoodMaterial, 1_000); yard.Inventory.Add(WaterMaterial, 1_000); }
        RestoreCrew(yard.Id, Race.Crew, 0, 0, 0, 0, legacyNoCrew: false);
        var ship = new CraftState(AllocateCraftId(), "Emergency ship", shipDesign, shipDesign.ComputeStats(Parts!), yard.Position, 0);
        AddCraft(ship);
        PlaceNextTo(yard, ship, TimeS);
        ship.Inventory.Add(FuelMaterial, 150);
        DiscoveredKg += (long)Math.Round(yard.Stats.TotalMassKg) + (long)Math.Round(ship.Stats.TotalMassKg) + yard.Inventory.TotalKg + ship.Inventory.TotalKg; // from outside
        NextKitTick = Tick + HoursInTicks(KitWaitHours);
        AddEvent($"With no shipyard of yours left, {home.Name} sent an emergency shipyard and a ship into orbit. Home can do it again in {KitWaitHours:0} hours if it's needed.",
            EventKind.Fleet, TargetRef.Of(yard));
    }

    private void SendAid()
    {
        var friend = _factions.Where(f => f.Disposition == Disposition.Friendly).OrderByDescending(f => f.Attitude).ThenBy(f => f.Id).FirstOrDefault();
        if (friend is null) return;
        var to = _crafts.Where(c => c.IsShipyard && IsPlayers(c) && !c.IsWreck && !c.Rebel).OrderBy(c => c.Id.Value).FirstOrDefault()
                 ?? (_craftsById.TryGetValue(PilotCraftId, out var pilot) && !pilot.IsWreck ? pilot : null);
        if (to is null) return;
        var sent = new List<string>();
        foreach (var (material, kg) in AidKg)
        {
            if (!Parts!.Materials.Contains(material)) continue;
            var fits = Math.Min(kg, to.FreeCargoKg);
            if (fits <= 0) break;
            to.Inventory.Add(material, fits);
            DiscoveredKg += fits; // from outside
            sent.Add($"{fits / 1000.0:0.#} t {material}");
        }
        if (sent.Count == 0) return;
        NextAidTick = Tick + HoursInTicks(AidWaitHours);
        AddEvent($"The {friend.Name} heard of your troubles and sent aid to {to.Name}: {string.Join(", ", sent)}.", EventKind.Discovery, TargetRef.Of(to));
    }
}
