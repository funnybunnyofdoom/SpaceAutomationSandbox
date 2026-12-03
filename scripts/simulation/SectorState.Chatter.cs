using System;
using System.Collections.Generic;
using System.Linq;

namespace SpaceAutomationSandbox.Simulation;

/// <summary>What a civilization reacts to (#177).</summary>
public enum CivMoment { FirstContact, Warm, Cool, Neutral, Hostile, Warning, Peace, Deed }

/// <summary>A line a civilization said: for the comms box (not saved; the log keeps the words).</summary>
public sealed record ChatterLine(long Number, long Tick, int FactionId, string Text, CivMoment Moment);

/// <summary>
/// Radio chatter (#177; the creator's choices: a comms box and the log; at first contact, when their mood changes, and at your big deeds
/// near them; what they say by their culture, how they say it by their race; each at most every 10 game minutes, but for first contact and
/// warnings). Deterministic: a line is picked by the tick and the civilization.
/// </summary>
public sealed partial class SectorState
{
    /// <summary>A civilization speaks at most this often, game time (first contact and warnings excepted).</summary>
    public const double ChatterGapS = 600;

    /// <summary>A wary civilization warns you once while its attitude is this close to hostile and falling.</summary>
    public const double WarningMargin = 8;

    private readonly List<ChatterLine> _chatter = new();
    private readonly Dictionary<int, long> _lastChatter = new();
    private readonly HashSet<int> _chatterWarned = new();
    private long _chatterNumber;

    /// <summary>The last lines said, oldest first.</summary>
    public IReadOnlyList<ChatterLine> Chatter => _chatter;

    /// <summary>When each civilization last spoke, and which have warned you (saved: what they say next depends on it).</summary>
    public IReadOnlyDictionary<int, long> LastChatterTicks => _lastChatter;
    public IReadOnlyCollection<int> ChatterWarned => _chatterWarned;

    internal void RestoreChatter(IReadOnlyDictionary<int, long> last, IEnumerable<int> warned)
    {
        foreach (var (id, tick) in last) _lastChatter[id] = tick;
        _chatterWarned.UnionWith(warned);
    }

    private void Chat(Faction faction, CivMoment moment)
    {
        var urgent = moment is CivMoment.FirstContact or CivMoment.Warning or CivMoment.Hostile;
        if (!urgent && _lastChatter.TryGetValue(faction.Id, out var last) && (Tick - last) * FixedStepClock.TickSeconds < ChatterGapS) return;
        _lastChatter[faction.Id] = Tick;
        var line = CivLines.Say(moment, faction.Culture.Id, faction.RaceId, (ulong)Tick ^ ((ulong)faction.Id * 0x9E3779B97F4A7C15UL));
        _chatter.Add(new ChatterLine(++_chatterNumber, Tick, faction.Id, line, moment));
        if (_chatter.Count > 20) _chatter.RemoveAt(0);
        AddEvent($"The {faction.Name}: \"{line}\"", EventKind.Civilization, new TargetRef(CraftId.None, faction.HomeStarId));
    }

    /// <summary>Its mood changed: a word about it.</summary>
    private void ChatMood(Faction faction, Disposition before, Disposition now)
    {
        if (before == Disposition.Hostile && now != Disposition.Hostile) Chat(faction, CivMoment.Peace);
        else Chat(faction, now switch { Disposition.Hostile => CivMoment.Hostile, Disposition.Friendly => CivMoment.Warm, Disposition.Wary => CivMoment.Cool, _ => CivMoment.Neutral });
    }

    /// <summary>Once a second, per civilization: a warning when a wary one is close to turning hostile and still falling.</summary>
    private void ChatWarning(Faction faction)
    {
        var close = faction.Disposition == Disposition.Wary && faction.Attitude < Faction.HostileBelow + WarningMargin && faction.TargetAttitude(_laws) < faction.Attitude;
        if (!close) { if (faction.Attitude > Faction.HostileBelow + 2 * WarningMargin) _chatterWarned.Remove(faction.Id); return; }
        if (_chatterWarned.Add(faction.Id)) Chat(faction, CivMoment.Warning);
    }
}

/// <summary>Civilizations' lines (#177): what by culture, how by race. Hopeful and grand overall; tense when it should be.</summary>
public static class CivLines
{
    private static readonly Dictionary<(CivMoment, string), string[]> ByCulture = new()
    {
        [(CivMoment.FirstContact, "territorial")] = new[] { "This system is ours. Keep to your side of the gate and we'll get along." },
        [(CivMoment.FirstContact, "conservationist")] = new[] { "Welcome, travellers. Tread lightly here: these worlds are alive, and we mean to keep them so." },
        [(CivMoment.FirstContact, "purist")] = new[] { "You are seen. Send people, not machines, if you want to talk." },
        [(CivMoment.FirstContact, "pacifist")] = new[] { "Peace to you, strangers. We carry no guns and want none of yours." },
        [(CivMoment.FirstContact, "militarist")] = new[] { "Your ships have been counted. Mind your manners and you'll keep them." },
        [(CivMoment.Hostile, "territorial")] = new[] { "You were warned. Our ships are coming." },
        [(CivMoment.Hostile, "conservationist")] = new[] { "You've wounded our worlds. We will stop you." },
        [(CivMoment.Hostile, "purist")] = new[] { "Machines and thieves. We are done with you." },
        [(CivMoment.Hostile, "pacifist")] = new[] { "You leave us no choice but to defend ourselves." },
        [(CivMoment.Hostile, "militarist")] = new[] { "Enough talk. Prepare yourselves." },
        [(CivMoment.Deed, "territorial")] = new[] { "Moving worlds in our sky? Ask first, next time.", "Our sky is not yours to rearrange." },
        [(CivMoment.Deed, "conservationist")] = new[] { "You're tearing worlds apart! Do you know how long they took to form?", "Every world you break was somebody's sky." },
        [(CivMoment.Deed, "purist")] = new[] { "Such arrogance: rearranging the heavens with your machines." },
        [(CivMoment.Deed, "pacifist")] = new[] { "This frightens our people. Please, stop." },
        [(CivMoment.Deed, "militarist")] = new[] { "Impressive. Also unacceptable." },
    };

    private static readonly Dictionary<CivMoment, string[]> Any = new()
    {
        [CivMoment.FirstContact] = new[] { "So there are others out here. Hello." },
        [CivMoment.Warm] = new[] { "You've been good neighbours. Our docks are open to you.", "We're glad you came. Truly." },
        [CivMoment.Cool] = new[] { "We are watching what you do, and we don't like all of it.", "Our patience is not endless." },
        [CivMoment.Neutral] = new[] { "Things between us are... fine. Let's keep them that way.", "We have no quarrel with you. For now." },
        [CivMoment.Hostile] = new[] { "That's the end of our patience." },
        [CivMoment.Warning] = new[] { "One more step and we stop being polite.", "This is your last warning. Change course." },
        [CivMoment.Peace] = new[] { "Let's put the guns away. Nobody wins out here.", "Enough. Let there be peace between us." },
        [CivMoment.Deed] = new[] { "What you've done can be seen from here. We are not pleased." },
    };

    /// <summary>How each race says it.</summary>
    private static string Voice(string race, string line, ulong seed) => race switch
    {
        "robotic" => (seed % 2 == 0 ? "Transmission. " : "Statement: ") + line + " End.",
        "alien" => "The hive speaks. " + line.Replace("We ", "We-many ").Replace(" we ", " we-many ").Replace("Our ", "The hive's ").Replace(" our ", " the hive's "),
        "technophile" => line + (seed % 2 == 0 ? " We trust the precision of our meaning is clear." : " Consider it engineered for clarity."),
        _ => line,
    };

    public static string Say(CivMoment moment, string culture, string race, ulong seed)
    {
        var lines = ByCulture.TryGetValue((moment, culture), out var own) ? own : Any[moment];
        return Voice(race, lines[(int)(seed % (ulong)lines.Length)], seed >> 7);
    }
}
