using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using SpaceAutomationSandbox.Simulation;
using SpaceAutomationSandbox.UI;

namespace SpaceAutomationSandbox.Core;

/// <summary>
/// Colonies on screen (#190; the creator's choice: a Colonies card like Stations, that folds away, each colony unfolding when clicked),
/// a world's habitability on the target card, and the right-click actions: found a colony, throw an icy world's ice, steer a comet.
/// </summary>
public partial class Main
{
    /// <summary>The colony unfolded on the card, or 0.</summary>
    private int _openColony;

    private HudCardData ColoniesCard()
    {
        var mine = _sector.Colonies.Where(c => c.FactionId == 0).OrderBy(c => c.Id).ToList();
        if (mine.Count == 0) return HudCardData.None;
        var rows = new List<HudRow>();
        foreach (var colony in mine)
        {
            if (_sector.BodyOrNull(colony.BodyId) is not { } body) continue;
            var growth = _sector.GrowthPerHour(colony);
            var open = colony.Id == _openColony;
            var id = colony.Id;
            rows.Add(new HudRow(colony.Machine ? "work" : "crew", $"{(open ? "▾" : "▸")} {_sector.ColonyName(colony)}: {People(colony.Population)}   {Growth(growth)}",
                colony.Short.Length > 0 ? Severity.Warning : growth > 0 ? Severity.Normal : Severity.Muted, colony.Population / Math.Max(1, _sector.CapacityOf(colony)),
                Tip: colony.Short.Length > 0 ? $"Short of {colony.Short}: people are leaving" : "Click for more", Click: () => _openColony = _openColony == id ? 0 : id));
            if (open) rows.AddRange(ColonyRows(colony, body));
        }
        return new HudCardData("Colonies", rows, Icon: "crew");
    }

    private IEnumerable<HudRow> ColonyRows(Colony colony, CelestialBodyState body)
    {
        var c = _sector.ConditionsOf(body);
        if (colony.MegaId != 0) // #204: an O'Neill cylinder's conditions are ideal; it holds more as its sections are built
            yield return new HudRow("planet", $"Ideal conditions   holds {People(_sector.CapacityOf(colony))}, more with each section", Severity.Good, 1, Link: TargetRef.Of(body));
        else
        {
            yield return new HudRow("planet", $"Habitability {c.Habitability:0}%   holds {People(_sector.CapacityOf(colony))}", c.Habitability >= 60 ? Severity.Good : Severity.Muted, c.Habitability / 100, Link: TargetRef.Of(body), Tip: ThriveTip);
            yield return new HudRow("star", $"{c.TemperatureK - 273.15:0} °C   air {c.AirWords} ({c.AirAtm:0.##} atm)   water {c.Water * 100:0}%{(c.Frozen ? " ice" : "")}   life {c.Life * 100:0}%", Severity.Muted);
        }
        if (colony.SelfSustaining) yield return new HudRow("ok", "Feeds itself", Severity.Good);
        else
        {
            var needs = _sector.ColonyNeedsKgPerHour(colony);
            if (needs.Count > 0) yield return new HudRow("freight", "Needs " + string.Join(", ", needs.Select(n => $"{n.Value:0} kg {n.Key}")) + " an hour", colony.Short.Length > 0 ? Severity.Warning : Severity.Normal,
                Tip: "Its station asks for a day's worth: serve-requests freighters bring it");
            var kw = colony.Population / 1000 * (colony.Machine ? SectorState.MachineKWPerK : SectorState.ColonyKWPerK);
            yield return new HudRow("power", $"{kw:0} kW" + (colony.Machine ? ", and metal and electronics to grow" : ""), colony.Short == "power" ? Severity.Warning : Severity.Muted);
            if (_sector.CraftOrNull(colony.StationId) is { } station) yield return new HudRow("docked", station.Name, Severity.Muted, Link: TargetRef.Of(station));
            else yield return new HudRow("warn", "Its station is gone: it can't be supplied", Severity.Warning);
        }
        var research = colony.Population >= SectorState.ColonyResearchFrom ? SectorState.ColonyResearchPerMillionS * colony.Population / 1e6 : 0;
        yield return new HudRow("research", $"Gives {(research > 0 ? $"{research:0.###} research/s" : "research from 10,000 people")}{(colony.Machine ? "" : ", free crew to recruit")}, {(colony.MegaId != 0 ? "" : $", {Math.Min(25, 25 * colony.Population / 1e6):0.#}% faster work here")}", Severity.Muted,
            Tip: "All your colonies give at most 1 research a second; the work bonus is for stations landed on its world");
        if (!colony.Machine && !colony.SelfSustaining || colony.Evacuating)
        {
            var id = colony.Id;
            yield return new HudRow(colony.Evacuating ? "warn" : "wait", colony.Evacuating ? "Evacuating: click to stop" : "Evacuate (people board craft here)", colony.Evacuating ? Severity.Warning : Severity.Muted,
                Click: () => { ShowStatus(_sector.SetEvacuating(id, !colony.Evacuating).Message); _changedSinceSave = true; });
        }
    }

    /// <summary>Habitability is for your race (#205).</summary>
    private string ThriveTip => $"For your people, who thrive at {_sector.Race.Habitat.Words}";

    private static string People(double n) => n >= 1e6 ? $"{n / 1e6:0.##}M" : n >= 1e4 ? $"{n / 1e3:0}k" : $"{n:N0}";

    private static string Growth(double perHour) => perHour == 0 ? "steady" : $"{(perHour > 0 ? "+" : "")}{perHour * 100:0.#}%/h";

    /// <summary>A world's habitability and colony, for the target card.</summary>
    private IEnumerable<HudRow> HabitabilityRows(CelestialBodyState body)
    {
        if (!SectorState.CanHostColony(body)) yield break;
        var c = _sector.ConditionsOf(body);
        yield return new HudRow("life", $"Habitability {c.Habitability:0}%   {c.TemperatureK - 273.15:0} °C, air {c.AirWords}, water {c.Water * 100:0}%{(c.Frozen ? " (ice)" : "")}",
            c.Habitability >= 60 ? Severity.Good : Severity.Muted, c.Habitability / 100, Tip: ThriveTip);
        foreach (var colony in _sector.Colonies.Where(k => k.BodyId == body.Id))
            yield return new HudRow("crew", $"{People(colony.Population)} {(colony.Machine ? "machines" : "people")}{(colony.FactionId == 0 ? ": your colony" : $" of {_sector.FactionById(colony.FactionId)?.Name ?? "a civilization"}, {_sector.HabitabilityFor(colony):0}% habitable for them")}", Severity.Muted,
                Tip: colony.FactionId == 0 ? "" : $"They thrive at {SectorState.ClimateOf(_sector.FactionById(colony.FactionId)).Words}, and slowly terraform their world toward it");
        if (!body.IceTarget.IsNone && _sector.BodyOrNull(body.IceTarget) is { } to) yield return new HudRow("mat_ice", $"Throwing its ice at {to.Name}", Severity.Muted, Link: TargetRef.Of(to));
    }

    /// <summary>Right-click: found a colony with a landed hub; throw an icy world's ice; steer a comet into a world.</summary>
    private void AddColonyItems(List<(string, bool, Action)> items, TargetRef target)
    {
        if (!target.Craft.IsNone && _sector.CraftOrNull(target.Craft) is { } station && SectorState.IsPlayers(station) && station.Stats.ColonyHubCount > 0 && _sector.ColonyOn(station.LandedOnBodyId) is null)
        {
            var why = _sector.FoundingBlocker(station);
            items.Add(($"Found a colony{(why is null ? "" : $"   ({why.TrimEnd('.')})")}", why is null, () => { ShowStatus(_sector.FoundColony(station.Id).Message); _changedSinceSave = true; }));
        }
        if (target.Body.IsNone || _sector.BodyOrNull(target.Body) is not { } body || _sector.DriversOn(body).Count == 0 || !_sector.IsTechUnlocked("planetary_terraforming")) return;
        var worlds = _sector.Bodies.Where(b => b != body && SectorState.CanHostColony(b) && _sector.StarOf(b.Id) == _sector.StarOf(body.Id)).OrderBy(b => b.Name, StringComparer.OrdinalIgnoreCase).ToList();
        if (SectorState.IsComet(body))
            items.Add(($"Steer {body.Name} into a world...", worlds.Count > 0, () => ShowPopupDeferred(worlds.Select(w => ($"Into {w.Name}", true, (Action)(() => { ShowStatus(_sector.CrashComet(body.Id, w.Id).Message); _changedSinceSave = true; }))).ToList())));
        else if (body.BulkMaterialId == CelestialBodyState.IceMaterial)
        {
            if (!body.IceTarget.IsNone) items.Add(("Stop throwing its ice", true, () => { ShowStatus(_sector.SetIceTarget(body.Id, BodyId.None).Message); _changedSinceSave = true; }));
            items.Add(($"Throw {body.Name}'s ice at a world...", worlds.Count > 0, () => ShowPopupDeferred(worlds.Select(w => ($"At {w.Name}", true, (Action)(() => { ShowStatus(_sector.SetIceTarget(body.Id, w.Id).Message); _changedSinceSave = true; }))).ToList())));
        }
    }

    /// <summary>Domes along the ground either side of each colony's station, more as it grows (#190); on the map, its people.</summary>
    private void DrawColonies(double renderTimeS)
    {
        if (_sector.Colonies.Count == 0) return;
        var ui = _uiRoot.Scale.X;
        var view = new Rect2(-GetViewportRect().Size / 2, GetViewportRect().Size);
        var haveDome = PartSprites.TryCorners("fx:dome", 0, out var a, out var b, out var c, out var d);
        var labels = new List<Vector2>(); // map labels so far: one near another goes below it
        foreach (var colony in _sector.Colonies)
        {
            if (_sector.BodyOrNull(colony.BodyId) is not { } body) continue;
            var centre = ToPixels(_sector.GetPositionAt(body.Id, renderTimeS));
            var radiusPx = (float)body.RadiusM * _pixelsPerMetre;
            var hovered = _hover.Body == body.Id; // hovering a world shows its people anyway (#203)
            var farOut = !_mapMode && radiusPx < 40;
            if ((_mapMode || farOut) && view.Grow(200).HasPoint(centre) && (hovered || _settings.Shows(_mapMode ? "map.population" : "screen.population"))
                && (_mapMode ? MapStar() : _sector.StarAt(_player?.Position ?? Vector2D.Zero)) is { } star && _sector.StarOf(body.Id) == star)
            {
                var at = centre + new Vector2(Mathf.Max(radiusPx, 8) + 6 * ui, -22 * ui);
                while (labels.Any(l => l.DistanceTo(at) < 16 * ui)) at += new Vector2(0, 18 * ui);
                labels.Add(at);
                MapIcon("crew", at + new Vector2(8, -5) * ui, 16 * ui, colony.FactionId == 0 ? null : CivilizationColor(_sector.FactionById(colony.FactionId)!));
                MapText(at + new Vector2(20, 0) * ui, People(colony.Population), Mathf.RoundToInt(12 * ui * _settings.TextScale), colony.FactionId == 0 ? NameColor : CivilizationColor(_sector.FactionById(colony.FactionId)!));
                continue;
            }
            if (_mapMode || !haveDome || !_settings.Shows("screen.domes") || _sector.CraftOrNull(colony.StationId) is not { } station) continue;
            var domeM = 7f * (1 + Mathf.Min(2f, (float)(colony.Population / 1e6)));
            var domePx = domeM * _pixelsPerMetre;
            if (domePx < 3 || !view.Grow(radiusPx).HasPoint(centre)) continue;
            var count = Mathf.Clamp(1 + (int)(Math.Log10(Math.Max(1, colony.Population / SectorState.FoundingPeople)) * 2.5), 1, 14);
            var from = (ToPixels(InterpolatedPosition(station)) - centre).Angle();
            var gap = (domeM * 1.3f + (float)station.CollisionRadiusM * 0.6f) / (float)body.RadiusM;
            for (var i = 1; i <= count; i++)
            {
                var side = i % 2 == 1 ? 1 : -1;
                var angle = from + side * ((i + 1) / 2) * gap;
                var at = centre + Vector2.FromAngle(angle) * (radiusPx - domePx * 0.15f);
                if (view.Grow(domePx).HasPoint(at)) Sprite(at, domePx, angle + Mathf.Pi / 2, (a, b, c, d), colony.Population < 1 ? new Color(1, 1, 1, 0.4f) : Colors.White);
            }
            FlushBatch();
        }
    }

    /// <summary>Your people in a system, for its galaxy label.</summary>
    private double PeopleAtStar(BodyId star) => _sector.Colonies.Where(c => c.FactionId == 0 && _sector.StarOf(c.BodyId)?.Id == star).Sum(c => c.Population);

    /// <summary>Dev (<c>--demo-colony</c>, #190 check): a colony of 400,000 on Home's first moon, its world made warm, wet and breathable.</summary>
    private void SetUpColonyDemo(string[] args)
    {
        if (System.Array.IndexOf(args, "--demo-colony") < 0 || _sector.Parts is not { } parts) return;
        _sector.DebugUnlockAllResearch();
        var home = SectorGenerator.HomePlanet(_sector);
        var moon = _sector.Bodies.Where(b => b.Kind == BodyKind.Moon && b.Orbit?.Parent == home.Id && SectorState.CanHostColony(b)).OrderByDescending(b => b.RadiusM).First();
        var design = new Construction.ShipDesign("colony_demo", "New Hope", new[]
        {
            new Construction.DesignCell(new Construction.GridPos(0, 0), "colony_hub"), new Construction.DesignCell(new Construction.GridPos(0, -1), "docking_port"),
            new Construction.DesignCell(new Construction.GridPos(-1, 0), "solar_panel"), new Construction.DesignCell(new Construction.GridPos(1, 0), "solar_panel"),
            new Construction.DesignCell(new Construction.GridPos(0, 1), "battery"),
        });
        var hub = new CraftState(_sector.AllocateCraftId(), "New Hope", design, design.ComputeStats(parts), _sector.GetPosition(moon.Id), 0);
        _sector.AddCraft(hub);
        var offset = new Vector2D(0, -(moon.RadiusM + hub.CollisionRadiusM + 1));
        hub.Position = hub.PreviousPosition = _sector.GetPosition(moon.Id) + offset;
        _sector.RestoreLanding(hub.Id, moon.Id, offset);
        hub.Crew = SectorState.FoundingPeople;
        _sector.FoundColony(hub.Id);
        if (_sector.ColonyOn(moon.Id) is { } colony) (colony.Population, _openColony) = (400_000, colony.Id);
        _sector.DebugTerraform(moon.Id, airAtm: 1.0, breathable: 0.8, water: 0.45);
        _sector.DebugTerraform(moon.Id, tempK: 290 - _sector.ConditionsOf(moon).TemperatureK);
        _devViewBody = moon;
        _devViewBearing = -System.Math.PI / 2;
    }

    /// <summary>Dev (<c>--demo-voyage</c>, #195 check): your ship gets a generation drive and a colony hub and sets out for a new star.</summary>
    private void SetUpVoyageDemo(string[] args)
    {
        if (System.Array.IndexOf(args, "--demo-voyage") < 0 || _sector.Parts is not { } parts || _player is not { } p) return;
        var cells = p.Design.Cells.ToList();
        var y = cells.Max(c => c.Pos.Y) + 1;
        cells.Add(new Construction.DesignCell(new Construction.GridPos(0, y), "generation_drive"));
        cells.Add(new Construction.DesignCell(new Construction.GridPos(1, y), "colony_hub"));
        var design = new Construction.ShipDesign("ark_demo", "Ark", cells);
        var ark = new CraftState(_sector.AllocateCraftId(), "Ark", design, design.ComputeStats(parts), p.Position + new Vector2D(400, 0), 0);
        _sector.AddCraft(ark);
        Pilot(ark.Id);
        ShowStatus(_sector.StartVoyage(ark.Id).Message);
    }

    private void ShowPopupDeferred(List<(string, bool, Action)> items) => Godot.Callable.From(() => ShowPopup(items)).CallDeferred();
}
