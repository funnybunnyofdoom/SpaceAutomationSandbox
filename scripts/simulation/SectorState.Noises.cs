using System.Collections.Generic;
using System.Linq;
namespace SpaceAutomationSandbox.Simulation;

/// <summary>How things are going, for the music (#129).</summary>
public enum MusicMood { Calm, Tension, Combat }

/// <summary>Something that makes a sound (#129) or is seen (#182): what, where (and where to, for cargo moving), and when. Not saved; nothing depends on it.</summary>
public readonly record struct Noise(long Tick, string Kind, Vector2D At, Vector2D To = default, Vector2D Velocity = default);

public sealed partial class SectorState
{
    private const int NoiseRing = 256;
    private readonly Noise[] _noises = new Noise[NoiseRing];

    /// <summary>How many noises there have been (the newest is at index NoiseCount - 1, the last <see cref="NoiseRing"/> are kept).</summary>
    public long NoiseCount { get; private set; }

    public Noise NoiseAt(long index) => _noises[index % NoiseRing];

    public static int NoisesKept => NoiseRing;

    private void Make(string kind, Vector2D at, Vector2D to = default, Vector2D velocity = default) => _noises[NoiseCount++ % NoiseRing] = new Noise(Tick, kind, at, to, velocity);

    private readonly Dictionary<(uint, uint), long> _cargoSeen = new();

    /// <summary>Cargo moving between two craft (#182), at most once a second per pair, so the ring isn't flooded.</summary>
    private void MakeCargo(CraftState from, CraftState to)
    {
        var pair = (from.Id.Value, to.Id.Value);
        if (_cargoSeen.TryGetValue(pair, out var last) && Tick - last < FixedStepClock.TicksPerSecond) return;
        _cargoSeen[pair] = Tick;
        if (_cargoSeen.Count > 512) _cargoSeen.Clear();
        Make("cargo", from.Position, to.Position, from.Velocity);
    }

    /// <summary>What the music should be now: a fight near you, or danger coming; else calm.</summary>
    public MusicMood MoodFor(CraftState pilot)
    {
        var here = StarAt(pilot.Position)?.Id;
        foreach (var craft in Crafts)
            if (!craft.IsWreck && IsEnemy(craft) && craft.Position.DistanceTo(pilot.Position) < FightRangeM) return MusicMood.Combat;
        foreach (var faction in Factions)
            if (!faction.RaidGateId.IsNone && Crafts.FirstOrDefault(c => c.Id == faction.RaidGateId) is { } gate && StarAt(gate.Position)?.Id == here) return MusicMood.Tension;
        foreach (var hazard in Hazards)
            if (hazard.Kind != HazardKind.Comet && hazard.Star == here) return MusicMood.Tension;
        return MusicMood.Calm;
    }
}
