using System;
using System.Linq;

namespace SpaceAutomationSandbox.Simulation;

/// <summary>
/// Teleporters (#174): cargo, crew and kits move between two of your craft that aren't docked, when one of them has a teleporter
/// that reaches the other (the gap between their hulls; Mk1 1 km to Mk4 50 km, the creator's choice). Each move costs stored energy
/// by mass and distance: <c>tonnes × kJ per tonne-km × (0.5 + km)</c>, paid from the batteries of the craft whose teleporter is used
/// (and those docked with it); a higher tier reaches further but costs more for the same move. Where both have one that reaches, the
/// cheaper is used. Only the player's moves (the cargo panel) teleport; jobs still dock. Mass moves exactly, as across a dock.
/// </summary>
public sealed partial class SectorState
{
    /// <summary>A crew member's mass for teleporting.</summary>
    public const double TeleportCrewKg = 100;

    /// <summary>How a teleport between two craft would go: whose teleporter, how far, the cost of a tonne; or why it can't.</summary>
    public readonly record struct TeleportLink(CraftState? By, double GapM, double KJPerTonne, string? Blocker);

    /// <summary>Whether <paramref name="a"/> and <paramref name="b"/> can teleport to each other now, and at what cost.</summary>
    public TeleportLink Teleport(CraftState a, CraftState b)
    {
        static TeleportLink No(string why) => new(null, 0, 0, why);
        if (a.Stats.TeleportRangeM <= 0 && b.Stats.TeleportRangeM <= 0) return No("Neither has a teleporter.");
        if (a.FactionId != b.FactionId) return No($"{(IsPlayers(a) ? b : a).Name} isn't yours.");
        if (a.Transit is not null || b.Transit is not null) return No("Not while cruising or between systems.");
        var gap = Math.Max(0, a.Position.DistanceTo(b.Position) - a.CollisionRadiusM - b.CollisionRadiusM);
        var by = new[] { a, b }.Where(c => c.Stats.TeleportRangeM >= gap).OrderBy(c => c.Stats.TeleportKJPerTonneKm).ThenBy(c => c.Id.Value).FirstOrDefault();
        if (by is null)
            return No($"Out of teleporter range: {gap / 1000:0.0} km apart; the reach is {Math.Max(a.Stats.TeleportRangeM, b.Stats.TeleportRangeM) / 1000:0.#} km.");
        return new(by, gap, by.Stats.TeleportKJPerTonneKm * (0.5 + gap / 1000), null);
    }

    /// <summary>Energy a craft's network can spend on a teleport now: its batteries and those docked with it.</summary>
    public double TeleportEnergyKJ(CraftState payer) =>
        payer.LegacyFreePower ? double.PositiveInfinity : _crafts.Where(c => ReferenceEquals(c.PowerRoot ?? c, payer.PowerRoot ?? payer)).Sum(c => c.StoredEnergyKJ);

    /// <summary>The most kg a teleport between them can afford now.</summary>
    public long TeleportAffordableKg(CraftState a, CraftState b)
    {
        var link = Teleport(a, b);
        if (link.Blocker is not null || link.By is null) return 0;
        var energy = TeleportEnergyKJ(link.By);
        return double.IsPositiveInfinity(energy) ? long.MaxValue : (long)Math.Floor(energy / link.KJPerTonne * 1000);
    }

    /// <summary>Checks and pays for teleporting <paramref name="kg"/> between them; null when done, else why not.</summary>
    private string? PayTeleport(CraftState a, CraftState b, double kg)
    {
        var link = Teleport(a, b);
        if (link.Blocker is { } why) return why;
        var cost = link.KJPerTonne * kg / 1000;
        var payer = link.By!;
        if (payer.LegacyFreePower) return null;
        if (TeleportEnergyKJ(payer) + 1e-9 < cost) return $"The teleporter needs {cost / 1000:0.##} MJ; {payer.Name} has {TeleportEnergyKJ(payer) / 1000:0.##} MJ stored.";
        foreach (var member in _crafts.Where(c => ReferenceEquals(c.PowerRoot ?? c, payer.PowerRoot ?? payer)).OrderBy(c => c.Id.Value))
        {
            var take = Math.Min(member.StoredEnergyKJ, cost);
            member.StoredEnergyKJ -= take;
            cost -= take;
            if (cost <= 1e-9) break;
        }
        return null;
    }

    /// <summary>Docked together: no teleporter needed.</summary>
    private static bool Docked(CraftState a, CraftState b) => a.DockedToCraftId == b.Id || b.DockedToCraftId == a.Id;

    /// <summary>Whether the cargo panel can move things between them (docked, or by teleporter), or why not.</summary>
    public string? MoveBlocker(CraftState a, CraftState b, bool teleport) =>
        Docked(a, b) ? null : teleport ? Teleport(a, b).Blocker : $"{a.Name} and {b.Name} must be docked together.";
}
