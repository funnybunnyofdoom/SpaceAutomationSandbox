using System;
using System.Linq;
using SpaceAutomationSandbox.Construction;

namespace SpaceAutomationSandbox.Simulation;

/// <summary>
/// The precursor trail (#198; the creator's choices: a chain of six sites, one story in six chapters placed by the seed in different
/// systems; the precursors moved their star; a unique technology at the end, research points along the way; studied in person, landed
/// beside the site for a few minutes, and sensors find the next one sooner). The trail's kind is a ruin kind marked <c>trail</c> in
/// data/points. Its first site appears in a star system beyond Home once there is one; reading a site's chapter places the next in another
/// system without one, or in the next one opened. Nothing else is saved: the sites are ordinary points of interest, in order.
/// </summary>
public sealed partial class SectorState
{
    /// <summary>The technology at the end of the trail, which can't be researched.</summary>
    public const string PrecursorTech = "precursor_engineering";

    /// <summary>Research points for reading a chapter: this times its number.</summary>
    public const double ChapterResearch = 30;

    private PointKind? TrailKind => PointKinds.Kinds.FirstOrDefault(k => k.Trail);

    /// <summary>The trail's sites so far, in order: the first is chapter 1.</summary>
    public System.Collections.Generic.IReadOnlyList<PointOfInterest> TrailSites =>
        TrailKind is { } kind ? _points.Where(p => p.KindId == kind.Id).ToList() : Array.Empty<PointOfInterest>();

    /// <summary>Which chapter a site holds, from 1.</summary>
    public int ChapterOf(PointOfInterest point) => TrailSites.ToList().IndexOf(point) + 1;

    /// <summary>Once a second: the next site, when the last one's chapter has been read and there's a system for it.</summary>
    private void StepTrail()
    {
        if (Tick % FixedStepClock.TicksPerSecond != 0 || TrailKind is not { } kind || Options[WorldOptions.PointsOfInterest] == WorldAmount.Off) return;
        var sites = TrailSites;
        if (sites.Count >= kind.Names.Count || sites.Count > 0 && !sites[^1].Done) return;
        var star = NextTrailStar(sites.Count);
        if (star is null) return;
        var rng = new DeterministicRandom(Seed ^ NewGame.SeedFromText("precursor trail") ^ (0x9E3779B97F4A7C15UL * (ulong)(sites.Count + 1)));
        var places = TrailPlaces(star);
        var parent = places[(int)(rng.NextDouble() * places.Count)];
        _points.Add(new PointOfInterest(_points.Count + 1, kind.Id, kind.Names[sites.Count], parent.Id, null, rng.Range(-Math.PI, Math.PI), rng.NextUInt64()));
        AddEvent(sites.Count == 0
            ? $"Old signals answer from the {star.Name} system: somebody left a trail. Look on its worlds."
            : $"The precursor trail leads on to the {star.Name} system.", EventKind.Discovery, new TargetRef(CraftId.None, star.Id));
    }

    /// <summary>Worlds a site can be on: planets and moons with ground, in that system.</summary>
    private System.Collections.Generic.List<CelestialBodyState> TrailPlaces(CelestialBodyState star) =>
        _bodies.Where(b => b.Id.Value < PointBodyIdBase && StarOf(b.Id)?.Id == star.Id && b.IsMineable && !b.DepositsOnly && b.Kind is BodyKind.Planet or BodyKind.Moon).OrderBy(b => b.Id.Value).ToList();

    /// <summary>A system beyond Home without a site yet and with somewhere to put one: picked by the seed. Null: none yet.</summary>
    private CelestialBodyState? NextTrailStar(int chapter)
    {
        var home = StarOf(SectorGenerator.HomePlanet(this).Id);
        var used = TrailSites.Select(p => StarOf(p.Parent)?.Id).ToHashSet();
        var free = _stars.Where(s => s != home && !used.Contains(s.Id) && TrailPlaces(s).Count > 0).OrderBy(s => s.Id.Value).ToList();
        if (free.Count == 0) return null;
        var rng = new DeterministicRandom(Seed ^ NewGame.SeedFromText("precursor star") ^ (0xD6E8FEB86659FD93UL * (ulong)(chapter + 1)));
        return free[(int)(rng.NextDouble() * free.Count)];
    }

    private PointChoice TrailChoice(PointOfInterest point, PointKind kind, string? away)
    {
        var chapter = ChapterOf(point);
        var last = chapter == kind.Names.Count;
        var tech = Tech.TryGet(PrecursorTech, out var t) ? t : null;
        return new PointChoice("read", $"Read chapter {chapter}: {point.Name}",
            $"{ChapterResearch * chapter:0} research points" + (last && tech is not null ? $", and {tech.Name}, which can't be learned any other way." : ". It points to the next site."), away);
    }

    private ActionResult ReadChapter(PointOfInterest point, PointKind kind)
    {
        var chapter = ChapterOf(point);
        var lore = kind.Chapters[chapter - 1];
        var gained = ChapterResearch * chapter;
        ResearchPoints += gained;
        Finish(point, $"Chapter {chapter} of {kind.Names.Count}: {lore}");
        AddEvent($"{point.Name}, chapter {chapter} of {kind.Names.Count}: {lore} (+{gained:0} research points)", EventKind.Discovery, TargetOf(point));
        if (chapter < kind.Names.Count)
        {
            if (NextTrailStar(chapter) is null) AddEvent("The precursor trail leads beyond the systems you know: open another gate to follow it.", EventKind.Discovery);
            return new(true, $"Chapter {chapter} read: {gained:0} research points.");
        }
        if (Tech.TryGet(PrecursorTech, out var tech)) _unlockedTech.Add(tech.Id);
        ReachMilestone("precursors");
        AddEvent($"The precursor trail is complete. You learned {tech?.Name ?? "their engineering"}.", EventKind.Milestone, TargetOf(point));
        return new(true, $"The trail is complete: {tech?.Name ?? "their engineering"} is yours.");
    }
}
