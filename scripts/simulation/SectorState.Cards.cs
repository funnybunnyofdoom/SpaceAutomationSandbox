using System;
using System.Collections.Generic;
using System.Linq;
using SpaceAutomationSandbox.Construction;

namespace SpaceAutomationSandbox.Simulation;

/// <summary>A discovery card (#178): a first find, with a line of lore. <see cref="Art"/> names its picture in assets/art/cards (a race's portrait for civilizations).</summary>
public sealed record DiscoveryCard(string Id, string Group, string Title, string Lore, string Art, Func<SectorState, bool> Found);

/// <summary>
/// Discovery cards (#178; the creator's choices: kinds of body and star, life and exotic ore, points of interest and civilizations; a card
/// in the corner; collected in the Discoveries panel; drawn pixel art). Like milestones, each is found once, from the simulation's state,
/// and kept with the tick it was found; what a game has at its start (or a loaded older game already has) is kept without a card.
/// One voice: hopeful and grand, grounded.
/// </summary>
public static class DiscoveryCards
{
    private static bool AnyBody(SectorState s, Func<CelestialBodyState, bool> what) => s.Bodies.Any(what);

    private static bool AnyPoint(SectorState s, PointType type) => s.Points.Any(p => p.Found && s.KindOf(p)?.Type == type);

    private static bool Met(SectorState s, string race) => s.Factions.Any(f => f.RaceId == race);

    public static readonly IReadOnlyList<DiscoveryCard> All = new DiscoveryCard[]
    {
        new("planet", "Worlds", "A rocky world", "Iron, rock and a thin skin of air: the kind of world everything else is built from.", "planet",
            s => AnyBody(s, b => b.Kind == BodyKind.Planet)),
        new("moon", "Worlds", "A moon", "Small enough to land on gently, big enough to keep. Every great yard began on one.", "moon",
            s => AnyBody(s, b => b.Kind == BodyKind.Moon)),
        new("asteroid", "Worlds", "An asteroid", "A mountain with nowhere to stand. Mined well, a rock like this builds a fleet.", "asteroid",
            s => AnyBody(s, b => b.Kind == BodyKind.Asteroid && !SectorState.IsComet(b))),
        new("ice_body", "Worlds", "An icy world", "Water, frozen since the system was young: fuel, air and drink for anyone patient enough to melt it.", "ice_body",
            s => AnyBody(s, b => b.Kind != BodyKind.Star && b.IsMineable && b.BulkMaterialId == CelestialBodyState.IceMaterial && !SectorState.IsComet(b))),
        new("gas_giant", "Worlds", "A gas giant", "A storm the size of a world, wrapped round a heart no probe has reached. Its moons are the real prize.", "gas_giant",
            s => AnyBody(s, b => b.Kind == BodyKind.GasGiant)),
        new("comet", "Worlds", "A comet", "A visitor from the dark, shedding rare ices as it passes. It won't wait.", "comet",
            s => AnyBody(s, b => SectorState.IsComet(b) && b.Kind != BodyKind.Planet)),
        new("rogue_planet", "Worlds", "A rogue world", "A planet with no sun, wandering the dark between the stars. It passes once; mine it while you can.", "rogue_planet",
            s => AnyBody(s, s.IsRogue)),
        new("wormhole", "Worlds", "A wormhole", "A door in space that leads somewhere else, and won't stay open. Unless someone holds it.", "wormhole",
            s => s.Wormholes.Count > 0),
        new("star_yellow", "Stars", "A yellow star", "Steady, generous light. Most life that looks up at the sky looks up at one of these.", "star_yellow",
            s => s.Stars.Any(b => b.StarClass == StarClass.Yellow)),
        new("star_red", "Stars", "A red dwarf", "Dim and patient, it will still be burning when every yellow star has gone out. Panels work half as hard here.", "star_red",
            s => s.Stars.Any(b => b.StarClass == StarClass.Red)),
        new("star_blue", "Stars", "A blue star", "Fierce, bright and brief. Its light doubles your panels' power, and its worlds are rich in strange things.", "star_blue",
            s => s.Stars.Any(b => b.StarClass == StarClass.Blue)),
        new("black_hole", "Stars", "A black hole", "A star that fell in on itself. Nothing comes back from its edge, but the light of what falls in could power a civilization.", "black_hole",
            s => s.Stars.Any(b => b.StarClass == StarClass.BlackHole)),
        new("pulsar", "Stars", "A pulsar", "A dead star spinning like a lighthouse, sweeping its beam across the system every few minutes. Mind where you stand.", "pulsar",
            s => s.Stars.Any(b => b.StarClass == StarClass.Pulsar)),
        new("nebula", "Stars", "A nebula", "A whole system wrapped in glowing gas: fuel for the taking, and a good place to hide.", "nebula",
            s => s.Stars.Any(b => b.Nebula)),
        new("life_plants", "Life", "Native life", "Something grows here that nobody planted. We are not the only ones who found a way.", "life_plants",
            s => AnyBody(s, b => b.LifeFound)),
        new("life_animals", "Life", "Native animals", "They move, they graze, they flee from our shadows. Whatever we take from this world, we take from them too.", "life_animals",
            s => AnyBody(s, b => b.LifeFound && b.HasAnimals)),
        new("exotic_ore", "Riches", "Exotic ore", "It shouldn't exist, and it hums when you hold it. The engines of the future will be made from this.", "exotic_ore",
            s => AnyBody(s, b => b.SurveyedDeposit("exotic_ore", allowBulk: false) > 0)),
        new("colony", "Colonies", "A new colony", "Twenty people, a dome and a field of seedlings under glass. Every world we call home started like this.", "colony",
            s => s.MilestonesReached.ContainsKey("colony")), // #190
        new("garden", "Colonies", "A garden world", "Seas where there was dust, air where there was none, green where there was rock. We didn't find this world. We made it.", "garden",
            s => s.GardenWorld()),
        new("derelict", "Remains", "A derelict", "A ship nobody came back for. Her logs end mid-sentence; her hold is still full.", "derelict",
            s => AnyPoint(s, PointType.Derelict)),
        new("ruin", "Remains", "A ruin", "Walls older than our species, built by hands that weren't hands. Someone was here first.", "ruin",
            s => AnyPoint(s, PointType.Ruin)),
        new("anomaly", "Remains", "An anomaly", "The instruments disagree with each other, and with physics. Worth a closer look.", "anomaly",
            s => AnyPoint(s, PointType.Anomaly)),
        new("precursor", "Remains", "The precursors", "They moved their star, and left a trail for whoever came next. We are whoever came next.", "precursor",
            s => s.TrailSites.Any(p => p.Found)),
        new("civ_human", "Peoples", "Humans", "Restless, stubborn and endlessly curious, they carry their gardens with them wherever they go.", "civ_human",
            s => Met(s, "human")),
        new("civ_robotic", "Peoples", "Robotic", "Minds of metal and current that need no air and fear no dark. They remember everything.", "civ_robotic",
            s => Met(s, "robotic")),
        new("civ_alien", "Peoples", "Ixari", "A hive of many hands and one purpose. Their worlds hum with work, day and night.", "civ_alien",
            s => Met(s, "alien")),
        new("civ_technophile", "Peoples", "Technophiles", "Pale, patient builders who would rather make a machine than lift a finger. Their tools are works of art.", "civ_technophile",
            s => Met(s, "technophile")),
        new("civ_other", "Peoples", "Strangers", "A people of their own making, unlike any we know. First words are always the hardest.", "civ_other",
            s => s.Factions.Any(f => f.RaceId is not ("human" or "robotic" or "alien" or "technophile"))),
    };

    public static DiscoveryCard? Find(string id) => All.FirstOrDefault(c => c.Id == id);
}

public sealed partial class SectorState
{
    private readonly SortedDictionary<string, long> _cards = new(StringComparer.Ordinal);

    /// <summary>Discovery cards found (#178), and the tick each was found at (0: had from the start, or before the game kept track).</summary>
    public IReadOnlyDictionary<string, long> CardsFound => _cards;

    /// <summary>False until the first look: what a game starts with, or a loaded older game already has, gets no card.</summary>
    public bool CardsStarted { get; internal set; }

    public void RestoreCard(string id, long tick) => _cards[id] = tick;

    private void StepCards()
    {
        if (Tick % FixedStepClock.TicksPerSecond != 0) return;
        foreach (var card in DiscoveryCards.All)
            if (!_cards.ContainsKey(card.Id) && card.Found(this))
            {
                _cards[card.Id] = CardsStarted ? Tick : 0;
                if (CardsStarted) AddEvent($"Discovery: {card.Title}. {card.Lore}", EventKind.Discovery);
            }
        CardsStarted = true;
    }
}
