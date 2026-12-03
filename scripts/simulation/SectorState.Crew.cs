using System;
using System.Collections.Generic;
using System.Linq;

namespace SpaceAutomationSandbox.Simulation;

/// <summary>What a named person is good at (#176): one of the race traits' rates on their craft.</summary>
public enum CrewSkill { None, Mining, Building, Refining, Research, Power }

/// <summary>A named person's place: a crewed craft's captain or specialist, or a robot-run craft's ship mind.</summary>
public enum CrewRole { Captain, Specialist, Mind }

/// <summary>A trait (#176): a small effect on the person's craft, and the voice of their log lines.</summary>
public sealed record CrewTrait(string Id, string Name, CrewSkill Skill, double Factor, string Effect);

public static class CrewTraits
{
    public static readonly IReadOnlyList<CrewTrait> All = new CrewTrait[]
    {
        new("steady", "Steady hands", CrewSkill.Mining, 1.05, "mines 5% faster"),
        new("tinkerer", "Tinkerer", CrewSkill.Building, 1.05, "builds and repairs 5% faster"),
        new("chemist", "Chemist", CrewSkill.Refining, 1.05, "refines 5% faster"),
        new("curious", "Curious", CrewSkill.Research, 1.05, "researches 5% faster"),
        new("frugal", "Frugal", CrewSkill.Power, 0.95, "machines use 5% less power"),
    };

    public static CrewTrait Get(string id) => All.FirstOrDefault(t => t.Id == id) ?? All[0];
}

/// <summary>A named member of your crews (#176). Saved; refers to its craft by id.</summary>
public sealed class Person
{
    public int Id { get; init; }
    public string Name { get; init; } = "";
    public string TraitId { get; init; } = "";
    public CrewRole Role { get; internal set; }

    /// <summary>Their craft; none: off duty, waiting for a post.</summary>
    public CraftId Craft { get; internal set; }
    public long LastSpokeTick { get; internal set; } = -1;

    public CrewTrait Trait => CrewTraits.Get(TraitId);
    public bool IsMind => Role == CrewRole.Mind;

    /// <summary>"Captain Ada Okafor", "Specialist ...", or a ship mind's designation.</summary>
    public string Title => Role switch { CrewRole.Captain => $"Captain {Name}", CrewRole.Specialist => $"Specialist {Name}", _ => Name };
}

/// <summary>
/// Named crew and the captain's log (#176; the creator's choices: a captain per crewed craft plus up to two specialists, the rest a count;
/// small trait effects; the log speaks at notable moments, at most one line per craft every few minutes; robot-run craft have a named ship
/// mind; a wrecked craft's people escape). Names come from the player's race. Posts are filled once a second: people who lose theirs go
/// off duty and are first in line for the next.
/// </summary>
public sealed partial class SectorState
{
    /// <summary>A craft's people speak at most this often, game time.</summary>
    public const double CrewSpeakS = 300;

    /// <summary>Crew at which a craft gets its first and second specialist.</summary>
    public const int FirstSpecialistCrew = 3, SecondSpecialistCrew = 6;

    private const int MaxOffDuty = 40;

    private readonly List<Person> _people = new();
    private readonly Dictionary<CraftId, List<Person>> _peopleOn = new();
    private int _nextPersonId = 1;
    private bool _speaking;

    public IReadOnlyList<Person> People => _people;

    /// <summary>A craft's named people, captain or mind first.</summary>
    public IReadOnlyList<Person> PeopleOn(CraftId craft) => _peopleOn.TryGetValue(craft, out var list) ? list : Array.Empty<Person>();

    /// <summary>A craft's people's traits at work on one of its rates (#176): each +5% (or -5% power).</summary>
    private double CrewFactor(CraftState craft, CrewSkill skill)
    {
        if (skill == CrewSkill.None || !_peopleOn.TryGetValue(craft.Id, out var people)) return 1;
        var factor = 1.0;
        foreach (var person in people) if (person.Trait.Skill == skill) factor *= person.Trait.Factor;
        return factor;
    }

    private void Assign(Person person, CraftId craft, CrewRole role)
    {
        if (!person.Craft.IsNone && _peopleOn.TryGetValue(person.Craft, out var old)) old.Remove(person);
        person.Craft = craft;
        person.Role = role;
        if (craft.IsNone) return;
        if (!_peopleOn.TryGetValue(craft, out var list)) _peopleOn[craft] = list = new List<Person>();
        list.Add(person);
        list.Sort((a, b) => a.Role != b.Role ? a.Role.CompareTo(b.Role) : a.Id.CompareTo(b.Id));
    }

    /// <summary>Once a second: posts filled and emptied; long hauls noted.</summary>
    private void StepCrew()
    {
        if (Tick % FixedStepClock.TicksPerSecond != 3) return; // a different tick from the other once-a-second checks
        foreach (var (id, list) in _peopleOn.ToList())
            if (!_craftsById.TryGetValue(id, out var gone) || gone.IsWreck || !IsPlayers(gone))
                foreach (var person in list.ToList()) Assign(person, CraftId.None, person.Role);
        foreach (var craft in _crafts)
        {
            if (!IsPlayers(craft) || craft.IsWreck || craft.Transit is not null) continue;
            var wanted = craft.Crew > 0
                ? new List<CrewRole> { CrewRole.Captain }.Concat(Enumerable.Repeat(CrewRole.Specialist, craft.Crew >= SecondSpecialistCrew ? 2 : craft.Crew >= FirstSpecialistCrew ? 1 : 0)).ToList()
                : craft.Stats.RobotCount > 0 ? new List<CrewRole> { CrewRole.Mind } : new List<CrewRole>();
            var aboard = PeopleOn(craft.Id).ToList();
            foreach (var person in aboard) // those without a post here go off duty
                if (!wanted.Remove(person.Role)) Assign(person, CraftId.None, person.Role);
            foreach (var role in wanted) Assign(OffDuty(role == CrewRole.Mind) ?? NewPerson(role == CrewRole.Mind), craft.Id, role);
        }
        var idle = _people.Where(p => p.Craft.IsNone).ToList();
        foreach (var person in idle.Take(Math.Max(0, idle.Count - MaxOffDuty))) _people.Remove(person); // retired
    }

    /// <summary>A job's round is done: counted, and a long haul noted in the log (#176).</summary>
    private void CycleDone(CraftState craft, ShipJob job)
    {
        job.CompletedCycles++;
        if (job.CompletedCycles is 10 or 50 or 100 or 500 && IsPlayers(craft)) Speak(craft, CrewMoment.Haul, $"{job.CompletedCycles}");
    }

    private Person? OffDuty(bool mind) => _people.FirstOrDefault(p => p.Craft.IsNone && p.IsMind == mind);

    private Person NewPerson(bool mind)
    {
        var rng = new DeterministicRandom(Seed ^ NewGame.SeedFromText("crew") ^ (0x9E3779B97F4A7C15UL * (ulong)_nextPersonId));
        var person = new Person
        {
            Id = _nextPersonId++, Name = mind ? CrewNames.Mind(rng) : CrewNames.Person(Race.Id, rng), TraitId = CrewTraits.All[(int)(rng.NextDouble() * CrewTraits.All.Count)].Id,
            Role = mind ? CrewRole.Mind : CrewRole.Captain,
        };
        _people.Add(person);
        return person;
    }

    internal void RestorePerson(Person person)
    {
        _people.Add(person);
        _nextPersonId = Math.Max(_nextPersonId, person.Id + 1);
        var craft = person.Craft;
        person.Craft = CraftId.None;
        if (!craft.IsNone) Assign(person, craft, person.Role);
    }

    // --- The captain's log ---

    private enum CrewMoment { Danger, Wreck, Discovery, Milestone, Haul, Built, Hazard, Arrived }

    /// <summary>Every event about one of your craft may get a line from its captain or mind (at most every few minutes).</summary>
    private void CrewHear(string text, EventKind kind, TargetRef target)
    {
        if (_speaking || target.Craft.IsNone || !_craftsById.TryGetValue(target.Craft, out var craft) || !IsPlayers(craft)) return;
        var lower = text.ToLowerInvariant();
        CrewMoment? moment = kind switch
        {
            EventKind.Danger when lower.Contains("flare") || lower.Contains("meteor") || lower.Contains("shelter") => CrewMoment.Hazard,
            EventKind.Danger => CrewMoment.Danger,
            EventKind.Discovery => CrewMoment.Discovery,
            EventKind.Milestone => CrewMoment.Milestone,
            EventKind.Fleet when lower.Contains("built") || lower.Contains("refit") => CrewMoment.Built,
            EventKind.Fleet when lower.Contains("jump") || lower.Contains("arrived") => CrewMoment.Arrived,
            _ => null,
        };
        if (moment is { } m) Speak(craft, m, "");
    }

    private void Speak(CraftState craft, CrewMoment moment, string detail)
    {
        if (PeopleOn(craft.Id).FirstOrDefault() is not { } lead) return;
        if (lead.LastSpokeTick >= 0 && (Tick - lead.LastSpokeTick) * FixedStepClock.TickSeconds < CrewSpeakS && moment != CrewMoment.Wreck) return;
        lead.LastSpokeTick = Tick;
        var line = CrewLines.Pick(moment.ToString(), lead, detail, Tick ^ craft.Id.Value);
        _speaking = true;
        AddEvent($"{craft.Name}, {lead.Title}: \"{line}\"", EventKind.Message, TargetRef.Of(craft));
        _speaking = false;
    }

    /// <summary>A craft of yours is wrecked: its people get away in the pods (#176), to the nearest craft of yours in the system with room.</summary>
    private void CrewEscape(CraftState wreck)
    {
        if (!IsPlayers(wreck)) return;
        var people = PeopleOn(wreck.Id).ToList();
        if (wreck.Crew == 0 && people.Count == 0) return;
        var star = StarAt(wreck.Position);
        var refuge = _crafts.Where(c => c != wreck && IsPlayers(c) && !c.IsWreck && c.Transit is null && c.Stats.CrewCapacity - c.Crew >= wreck.Crew && StarAt(c.Position) == star)
            .OrderBy(c => c.Position.DistanceTo(wreck.Position)).ThenBy(c => c.Id.Value).FirstOrDefault();
        var who = people.FirstOrDefault()?.Title ?? "Its crew";
        if (refuge is not null && wreck.Crew > 0)
        {
            refuge.Crew += wreck.Crew;
            AddEvent($"{wreck.Name} is lost, but {who}{(wreck.Crew > 1 ? " and the crew" : "")} got away in the pods and reached {refuge.Name}.", EventKind.Fleet, TargetRef.Of(refuge));
            wreck.Crew = 0;
        }
        else AddEvent($"{wreck.Name} is lost. {who}{(wreck.Crew > 1 ? " and the crew" : "")} got away in the pods{(wreck.Crew > 0 ? " and wait aboard them for a ship with room" : "")}.", EventKind.Fleet, TargetRef.Of(wreck));
        foreach (var person in people) Assign(person, CraftId.None, person.Role);
    }
}

/// <summary>Names for crew (#176), by the player's race; ship minds have designations.</summary>
public static class CrewNames
{
    private static readonly string[] Given = { "Ada", "Kofi", "Mira", "Tomás", "Yuki", "Ravi", "Ines", "Oskar", "Leila", "Dmitri", "Amara", "Chen", "Nadia", "Ezra", "Sol", "Priya", "Jonah", "Ayo", "Freya", "Mateo", "Hana", "Idris", "Zofia", "Kai" };
    private static readonly string[] Family = { "Okafor", "Lindqvist", "Ramos", "Tanaka", "Mensah", "Novak", "Haddad", "Iyer", "Brennan", "Sato", "Abara", "Kowalski", "Reyes", "Nakamura", "Osei", "Varga", "Achebe", "Morales", "Petrov", "Quill", "Adeyemi", "Kahale", "Dubois", "Moreau" };
    private static readonly string[] HiveFront = { "Ka", "Tzi", "Ix", "Vrr", "Ska", "Zhu", "Kli", "Tak" };
    private static readonly string[] HiveBack = { "rith", "'tzar", "kesh", "vael", "rrin", "'ka", "zith", "mara" };
    private static readonly string[] PaleFront = { "Ve", "Itha", "Sor", "Ael", "Ny", "Oru", "Cael", "Ise" };
    private static readonly string[] PaleBack = { "loran", "mere", "thiel", "vaun", "dris", "seth", "wyn", "lune" };
    private static readonly string[] Minds = { "KESTREL", "LANTERN", "ORRERY", "QUIETUS", "MERIDIAN", "SPARROW", "CANTOR", "TALLY", "HALCYON", "ABACUS", "VESPER", "PILGRIM" };

    private static string Of(string[] list, DeterministicRandom rng) => list[(int)(rng.NextDouble() * list.Length)];

    public static string Person(string race, DeterministicRandom rng) => race switch
    {
        "alien" => $"{Of(HiveFront, rng)}{Of(HiveBack, rng)} of the {new[] { "First", "Second", "Third", "Fourth", "Fifth" }[(int)(rng.NextDouble() * 5)]} Brood",
        "technophile" => $"{Of(PaleFront, rng)}{Of(PaleBack, rng)} {Of(PaleFront, rng)}{Of(PaleBack, rng)}",
        _ => $"{Of(Given, rng)} {Of(Family, rng)}",
    };

    public static string Mind(DeterministicRandom rng) => $"{Of(Minds, rng)}-{2 + (int)(rng.NextDouble() * 97)}";
}

/// <summary>What crews say (#176): a few lines per moment, coloured by trait; ship minds speak in their own register. Hopeful, grounded.</summary>
public static class CrewLines
{
    private static readonly Dictionary<string, string[]> People = new()
    {
        ["Danger"] = new[] { "We're taking hits. Hold together, everyone.", "Damage on three decks. We've had worse; we'll fix it.", "That was close. Patch what you can and keep your heads." },
        ["Wreck"] = new[] { "Abandon ship. Everyone to the pods: nobody stays behind." },
        ["Discovery"] = new[] { "Look at that. Nobody's ever seen this before.", "Log it, all of it. Someone will want to know.", "This is why we came out here." },
        ["Milestone"] = new[] { "Mark the date. We did something today.", "Tell the yard: we're part of history now.", "Not bad for a crew of misfits." },
        ["Haul"] = new[] { "That's run number {0}. The rock doesn't move itself.", "{0} trips. I could fly this route asleep.", "Run {0} done. Somebody owes us a meal." },
        ["Built"] = new[] { "New ship smell. Let's see what she can do.", "Fresh from the yard and ready to work.", "Everything's where it should be. Mostly." },
        ["Hazard"] = new[] { "Rough weather out there. We'll sit tight.", "Shields up and heads down until it passes.", "It'll pass. It always does." },
        ["Arrived"] = new[] { "New sky, new stars. Let's get to work.", "We made it. Mind the gate on the way out.", "Another system. Home gets further every jump." },
    };

    private static readonly Dictionary<string, string[]> MindLines = new()
    {
        ["Danger"] = new[] { "Hull integrity falling. Rerouting repair priority.", "Damage logged. Function continues." },
        ["Wreck"] = new[] { "Core archived. It was a privilege to serve." },
        ["Discovery"] = new[] { "Anomalous data. Fascinating. Archiving at full resolution.", "New entry created. The catalogue grows." },
        ["Milestone"] = new[] { "Milestone recorded. Satisfaction parameter: elevated.", "A notable cycle. Logging with emphasis." },
        ["Haul"] = new[] { "Cycle {0} complete. Efficiency within tolerance.", "{0} cycles. Pattern stable." },
        ["Built"] = new[] { "Systems online. Awaiting instructions.", "Initialisation complete. Hello." },
        ["Hazard"] = new[] { "Environmental hazard detected. Holding position.", "Radiation spike. Shielding subroutines engaged." },
        ["Arrived"] = new[] { "New star system mapped. Updating charts.", "Transit complete. Coordinates confirmed." },
    };

    private static readonly Dictionary<string, string> TraitTags = new()
    {
        ["steady"] = " Steady as she goes.", ["tinkerer"] = " I'll have a look at the wiring later.", ["chemist"] = " Interesting chemistry, too.",
        ["curious"] = " I want to know more.", ["frugal"] = " And mind the power bill.",
    };

    public static string Pick(string moment, Person person, string detail, long seed)
    {
        var lines = (person.IsMind ? MindLines : People)[moment];
        var line = string.Format(lines[(int)((ulong)seed % (ulong)lines.Length)], detail);
        if (!person.IsMind && moment is "Haul" or "Discovery" && (seed >> 3) % 3 == 0) line += TraitTags[person.TraitId];
        return line;
    }
}
