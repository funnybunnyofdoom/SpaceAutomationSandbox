using System.Collections.Generic;
using System.Linq;
using Godot;
using SpaceAutomationSandbox.Simulation;
using SpaceAutomationSandbox.UI;

namespace SpaceAutomationSandbox.Core;

/// <summary>Discovery cards (#178): their pictures, and the card that slides in when one is found.</summary>
public partial class Main
{
    private const string CardArtDir = "res://assets/art/cards";

    private DiscoveryToast? _cardToast;
    private readonly HashSet<string> _cardsSeen = new();
    private SectorState? _cardsOf;
    private readonly Dictionary<string, Texture2D?> _cardArt = new();

    /// <summary>A card's picture: its own from assets/art/cards, or for a people their race's portrait.</summary>
    private Texture2D? CardArt(string id)
    {
        if (DiscoveryCards.Find(id) is not { } card) return null;
        if (card.Art.StartsWith("civ_"))
        {
            var race = card.Art == "civ_other"
                ? _sector.Factions.Select(f => f.Race).FirstOrDefault(r => r is not null && r.Id is not ("human" or "robotic" or "alien" or "technophile"))
                : _catalog?.Races.Races.FirstOrDefault(r => r.Id == card.Art[4..]);
            return race is null ? null : RaceLibrary.Portrait(race);
        }
        if (_cardArt.TryGetValue(card.Art, out var had)) return had;
        var path = $"{CardArtDir}/{card.Art}.png";
        return _cardArt[card.Art] = ResourceLoader.Exists(path) ? GD.Load<Texture2D>(path) : null;
    }

    private void SetUpCards()
    {
        _cardToast = new DiscoveryToast(CardArt);
        _cardToast.Opened += OpenCard;
        _uiRoot.AddChild(_cardToast);
        _comms = new CommsBox(); // #177
        _uiRoot.AddChild(_comms);
    }

    // --- Radio chatter (#177) ---

    private CommsBox? _comms;
    private long _chatterShown = -1;
    private SectorState? _chatterOf;

    /// <summary>Each frame: new lines civilizations said go to the comms box (not at high time warp: the log has them).</summary>
    private void UpdateComms()
    {
        if (_comms is null) return;
        if (_chatterOf != _sector)
        {
            if (_chatterOf is not null) _comms.Clear();
            (_chatterOf, _chatterShown) = (_sector, 0); // lines aren't saved: all a game has are new
        }
        foreach (var line in _sector.Chatter)
        {
            if (line.Number <= _chatterShown) continue;
            _chatterShown = line.Number;
            if (_warp.Speed > 10 || _sector.Factions.FirstOrDefault(f => f.Id == line.FactionId) is not { } faction) continue;
            _comms.Show(faction.Race is { } race ? RaceLibrary.Portrait(race) : null, $"The {faction.Name}", CivilizationColor(faction), line.Text);
        }
    }

    private void OpenCard(string id)
    {
        if (_discoveriesPanel is null) return;
        if (_discoveriesPanel.Visible) _discoveriesPanel.OpenCard(id);
        else Toggle(_discoveriesPanel, () => _discoveriesPanel.OpenCard(id));
    }

    /// <summary>Each frame: a card for each one newly found in this game (not those it had when it was loaded or begun).</summary>
    private void UpdateCards()
    {
        if (_cardToast is null) return;
        if (_cardsOf != _sector)
        {
            if (_cardsOf is not null) _cardToast.Clear(); // another game: what was waiting is the old game's
            _cardsOf = _sector;
            _cardsSeen.Clear();
            _cardsSeen.UnionWith(_sector.CardsFound.Keys);
            return;
        }
        foreach (var (id, tick) in _sector.CardsFound)
            if (_cardsSeen.Add(id) && tick > 0 && DiscoveryCards.Find(id) is { } card) _cardToast.Show(card);
    }

    /// <summary>Dev/test hook <c>--open-signals</c> (#187): a rule at the first shipyard, a signal raised by hand, and the Signals panel open.</summary>
    private void DemoSignals()
    {
        if (_sector.Crafts.FirstOrDefault(c => c.IsShipyard && SectorState.IsPlayers(c)) is { } yard)
            _sector.AddSignalRule(yard.Id.Value, "low on ice", new ProgramTest { Kind = TestKind.CargoTonnes, Material = "ice", Below = true, Value = 20 });
        if (_sector.Stars.FirstOrDefault() is { } star) _sector.SetSignal("all hands", star.Id, true);
        _signalsPanel?.Open();
    }

    /// <summary>Dev/test hook <c>--open-cards</c>: every card found, one sliding in, and the Cards tab open on it.</summary>
    private void DemoCards()
    {
        foreach (var card in DiscoveryCards.All.Where(c => !c.Id.StartsWith("civ_") || _sector.CardsFound.ContainsKey(c.Id)).Take(16)) _sector.RestoreCard(card.Id, 1);
        if (DiscoveryCards.Find("gas_giant") is { } giant) _cardToast?.Show(giant);
        OpenCard("precursor");
    }
}
