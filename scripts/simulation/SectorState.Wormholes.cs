using System;
using System.Collections.Generic;
using System.Linq;
using SpaceAutomationSandbox.Construction;

namespace SpaceAutomationSandbox.Simulation;

/// <summary>A wormhole (#192): two mouths, each a small body round its star, open from one tick to another unless anchored.</summary>
public sealed class Wormhole
{
    public int Id { get; init; }
    public BodyId MouthA { get; init; }
    public BodyId MouthB { get; init; }
    public long OpenTick { get; init; }
    public long CloseTick { get; init; }
    public bool Warned { get; internal set; }

    /// <summary>A finished wormhole anchor keeps it open for good.</summary>
    public bool Anchored { get; internal set; }

    public BodyId Other(BodyId mouth) => mouth == MouthA ? MouthB : MouthA;
}

/// <summary>
/// Wormholes (#192; the creator's choices: an advanced option; any ship that fits goes through, and jobs route through them while they're
/// open; a late megastructure, the wormhole anchor, keeps one open for good). At normal one opens about every 3 hours in a system where you
/// have craft, to another system, or to a new one it opens; it lasts 3 to 6 hours, with a warning 10 minutes before it closes. A craft that
/// fits (60 m across at most) and comes within <see cref="TransitM"/> of a mouth comes out of the other, with its speed relative to the mouth.
/// </summary>
public sealed partial class SectorState
{
    /// <summary>Wormhole mouths' bodies have ids from here (after comets' and rogue worlds').</summary>
    public const uint WormholeBodyIdBase = 3_000_000;

    public const double MouthRadiusM = 60, TransitM = 160, MaxWormholeCraftRadiusM = 60;
    private const long WormholeWarnTicks = 10 * 60 * FixedStepClock.TicksPerSecond;

    private readonly List<Wormhole> _wormholes = new();
    private int _nextWormholeId = 1;

    public IReadOnlyList<Wormhole> Wormholes => _wormholes;

    /// <summary>When the next one opens (0: not drawn yet). Saved.</summary>
    public long WormholeNextTick { get; internal set; }
    public int NextWormholeId => _nextWormholeId;

    public static bool IsWormholeMouth(CelestialBodyState body) => body.Id.Value >= WormholeBodyIdBase;

    public Wormhole? WormholeAt(BodyId mouth) => _wormholes.FirstOrDefault(w => w.MouthA == mouth || w.MouthB == mouth);

    public static double WormholeMeanHours(WorldAmount amount) => amount switch { WorldAmount.Rare => 8, WorldAmount.Often => 1, _ => 3 };

    private void StepWormholes()
    {
        StepTransits();
        if (Tick % FixedStepClock.TicksPerSecond != 0) return;
        var amount = Options[WorldOptions.Wormholes];
        if (amount == WorldAmount.Off) WormholeNextTick = 0;
        else
        {
            var mean = WormholeMeanHours(amount) * 3600 * FixedStepClock.TicksPerSecond;
            var rng = new DeterministicRandom(Seed ^ NewGame.SeedFromText("wormholes") ^ ((ulong)Tick * 0x2545F4914F6CDD1DUL));
            if (WormholeNextTick == 0 || WormholeNextTick - Tick > 1.5 * mean + 1) WormholeNextTick = Tick + (long)(mean * rng.Range(0.5, 1.5));
            else if (Tick >= WormholeNextTick)
            {
                WormholeNextTick = Tick + (long)(mean * rng.Range(0.5, 1.5));
                OpenWormhole(rng);
            }
        }
        for (var i = _wormholes.Count - 1; i >= 0; i--)
        {
            var hole = _wormholes[i];
            if (!_byId.ContainsKey(hole.MouthA) || !_byId.ContainsKey(hole.MouthB)) { Close(hole); continue; }
            if (!hole.Anchored && _megas.Any(m => (m.BodyId == hole.MouthA || m.BodyId == hole.MouthB) && KindOf(m) is { Effect.AnchorsWormhole: true } k && m.Stages >= k.Stages.Count))
            {
                hole.Anchored = true;
                AddEvent($"The wormhole between the {StarOf(hole.MouthA)?.Name} and {StarOf(hole.MouthB)?.Name} systems is anchored: it stays open for good.", EventKind.Milestone, new TargetRef(CraftId.None, hole.MouthA));
            }
            if (hole.Anchored) continue;
            if (!hole.Warned && Tick >= hole.CloseTick - WormholeWarnTicks)
            {
                hole.Warned = true;
                if (ConcernsWormhole(hole)) AddEvent($"{GetBody(hole.MouthA).Name} closes in 10 minutes.", EventKind.Danger, new TargetRef(CraftId.None, hole.MouthA));
            }
            if (Tick >= hole.CloseTick) Close(hole);
        }
    }

    private bool ConcernsWormhole(Wormhole hole) =>
        _crafts.Any(c => IsPlayers(c) && !c.IsWreck && (StarAt(c.Position)?.Id == StarOf(hole.MouthA)?.Id || StarAt(c.Position)?.Id == StarOf(hole.MouthB)?.Id));

    /// <summary>Opens one in a system where you have craft, to another system or a new one.</summary>
    private Wormhole? OpenWormhole(DeterministicRandom rng)
    {
        var yours = _stars.Where(s => _crafts.Any(c => IsPlayers(c) && !c.IsWreck && StarAt(c.Position)?.Id == s.Id)).OrderBy(s => s.Id.Value).ToList();
        if (yours.Count == 0) return null;
        var from = yours[(int)(rng.NextDouble() * yours.Count)];
        var others = _stars.Where(s => s != from).OrderBy(s => s.Id.Value).ToList();
        var to = others.Count > 0 && rng.NextDouble() < 0.7 ? others[(int)(rng.NextDouble() * others.Count)] : OpenSystemByWormhole();
        if (to is null) return null;
        return MakeWormhole(from, to, (long)(rng.Range(3, 6) * 3600 * FixedStepClock.TicksPerSecond), rng);
    }

    /// <summary>A new system, opened from the far side of a wormhole: as a gate's first jump opens one, without the gate.</summary>
    private CelestialBodyState? OpenSystemByWormhole()
    {
        var index = _stars.Count;
        var before = ComputeMassLedger().DepositsKg;
        var (star, _) = SectorGenerator.GenerateSystem(this, index);
        DiscoveredKg += ComputeMassLedger().DepositsKg - before;
        PlacePoints(star, index);
        MaybeMeetCivilization(star, index);
        return star;
    }

    private Wormhole MakeWormhole(CelestialBodyState from, CelestialBodyState to, long lifeTicks, DeterministicRandom rng)
    {
        var id = _nextWormholeId++;
        var a = Mouth(from, to, WormholeBodyIdBase + (uint)id * 2, rng);
        var b = Mouth(to, from, WormholeBodyIdBase + (uint)id * 2 + 1, rng);
        var hole = new Wormhole { Id = id, MouthA = a.Id, MouthB = b.Id, OpenTick = Tick, CloseTick = Tick + lifeTicks };
        _wormholes.Add(hole);
        if (ConcernsWormhole(hole))
            AddEvent($"A wormhole opened in the {from.Name} system, to the {to.Name} system, for about {lifeTicks / (3600.0 * FixedStepClock.TicksPerSecond):0} hours. Ships up to {2 * MaxWormholeCraftRadiusM:0} m across fit.", EventKind.Discovery, TargetRef.Of(a));
        return hole;
    }

    /// <summary>A mouth: a small body on a circle round its star, clear of the other orbits there.</summary>
    private CelestialBodyState Mouth(CelestialBodyState star, CelestialBodyState to, uint id, DeterministicRandom rng)
    {
        var radius = 900_000.0;
        for (var attempt = 0; attempt < 40; attempt++)
        {
            var r = rng.Range(600_000, 1_600_000);
            if (_bodies.All(b => b.Orbit is not { } o || o.Parent != star.Id || Math.Abs(o.RadiusM - r) > 40_000)) { radius = r; break; }
        }
        var orbit = new CircularOrbit(star.Id, radius, WarpPeriodS(star, radius), rng.Range(0, 2 * Math.PI));
        var body = new CelestialBodyState(new BodyId(id), $"Wormhole to {to.Name}", BodyKind.Asteroid, Math.Round(CelestialBodyState.MassFromRadius(MouthRadiusM, 1000)), 1000, false, orbit);
        AddBody(body);
        return body;
    }

    private void Close(Wormhole hole)
    {
        _wormholes.Remove(hole);
        var concerns = ConcernsWormhole(hole);
        foreach (var mouth in new[] { hole.MouthA, hole.MouthB })
            if (_byId.TryGetValue(mouth, out var body)) DetachFrom(body);
        if (concerns) AddEvent("A wormhole has closed.", EventKind.Discovery);
    }

    /// <summary>Every tick: craft at a mouth come out of the other.</summary>
    private void StepTransits()
    {
        if (_wormholes.Count == 0) return;
        foreach (var hole in _wormholes)
        {
            if (!_byId.ContainsKey(hole.MouthA) || !_byId.ContainsKey(hole.MouthB)) continue;
            foreach (var (into, outOf) in new[] { (hole.MouthA, hole.MouthB), (hole.MouthB, hole.MouthA) })
            {
                var at = GetPosition(into);
                foreach (var craft in _crafts)
                {
                    if (craft.IsDocked || craft.IsLanded || craft.IsOnRails || craft.Transit is not null || craft.IsWreck) continue;
                    if (craft.Position.DistanceTo(at) > TransitM) continue;
                    if (craft.CollisionRadiusM > MaxWormholeCraftRadiusM)
                    {
                        if (craft.Id == PilotCraftId && craft.PreviousPosition.DistanceTo(at) > TransitM) AddEvent($"{craft.Name} is too big for the wormhole: {2 * MaxWormholeCraftRadiusM:0} m across at most.", EventKind.Danger, TargetRef.Of(craft));
                        continue;
                    }
                    var relative = craft.Velocity - GetVelocityAt(into, TimeS);
                    var outward = relative.Length > 0.1 ? relative * (1 / relative.Length) : new Vector2D(1, 0);
                    var exit = GetPosition(outOf) + outward * (TransitM + craft.CollisionRadiusM + 40);
                    Make("warp", craft.Position);
                    craft.Position = craft.PreviousPosition = exit;
                    craft.Velocity = GetVelocityAt(outOf, TimeS) + relative;
                    Make("warp", exit);
                    if (craft.Id == PilotCraftId) AddEvent($"{craft.Name} came through the wormhole into the {StarOf(outOf)?.Name} system.", EventKind.Fleet, TargetRef.Of(craft));
                }
            }
        }
    }

    /// <summary>The open wormholes a craft fits, as (mouth, from system, to system) both ways, for routing.</summary>
    private IEnumerable<(CelestialBodyState Mouth, BodyId From, BodyId To)> WormholeLinks(CraftState craft)
    {
        if (craft.CollisionRadiusM > MaxWormholeCraftRadiusM) yield break;
        foreach (var hole in _wormholes)
        {
            if (!_byId.TryGetValue(hole.MouthA, out var a) || !_byId.TryGetValue(hole.MouthB, out var b) || StarOf(a.Id) is not { } sa || StarOf(b.Id) is not { } sb) continue;
            yield return (a, SystemStar(sa).Id, SystemStar(sb).Id); // systems pushed together are one (#200)
            yield return (b, SystemStar(sb).Id, SystemStar(sa).Id);
        }
    }

    internal void RestoreNextWormholeId(int next) => _nextWormholeId = Math.Max(_nextWormholeId, next);

    internal void RestoreWormhole(Wormhole hole)
    {
        _wormholes.Add(hole);
        _nextWormholeId = Math.Max(_nextWormholeId, hole.Id + 1);
    }

    /// <summary>DEBUG and tests: a wormhole between two systems, open for this long.</summary>
    public Wormhole DebugWormhole(CelestialBodyState from, CelestialBodyState to, double hours = 4) =>
        MakeWormhole(from, to, (long)(hours * 3600 * FixedStepClock.TicksPerSecond), new DeterministicRandom(Seed ^ (ulong)Tick ^ 0x574F524DUL));
}
