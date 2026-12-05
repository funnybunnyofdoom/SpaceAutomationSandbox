using System;
using System.Collections.Generic;
using System.Linq;

namespace SpaceAutomationSandbox.Core;

/// <summary>One thing a view can show or hide (#203): its key ("screen.orbits"), name, a line on what it is, and whether it's shown by default.</summary>
public sealed record DisplayOption(string Key, string Name, string Tip, bool OnByDefault = true);

/// <summary>
/// What the game screen, the system map and the galaxy view show (#203; the creator's choices: a settings tab for each, one toggle per display,
/// saved; colony population numbers hidden by default and shown on hover; the map panel's filter buttons flip the same saved switches).
/// Each new information display is checked for a place here.
/// </summary>
public static class DisplayOptions
{
    public const string Screen = "screen", Map = "map", Galaxy = "galaxy";

    /// <summary>The tabs, in order, with their titles.</summary>
    public static readonly (string Id, string Title)[] Tabs = { (Screen, "Game screen"), (Map, "System map"), (Galaxy, "Galaxy view") };

    public static readonly IReadOnlyList<DisplayOption> All = new DisplayOption[]
    {
        // The game screen: flying, zoomed in or out.
        new("screen.orbits", "Orbit lines", "The paths worlds and stations go round on"),
        new("screen.bodyNames", "World names", "Names beside planets, moons and rocks"),
        new("screen.sites", "Surface sites", "Site marks and their ore round a world's rim, close up"),
        new("screen.claims", "Claim flags", "Flags on worlds a civilization claims"),
        new("screen.craftNames", "Craft names", "Names beside ships and stations"),
        new("screen.targetLine", "Line to your target", "A faint line from your ship to what you target (its corner marks stay)"),
        new("screen.arrows", "Edge arrows", "Arrows at the screen's edge to your target, the nearest shipyard and enemies"),
        new("screen.lights", "Running lights", "Craft's red, green and white lights"),
        new("screen.damage", "Damage marks", "Scorch marks and torn plating on damaged parts"),
        new("screen.tractor", "Tractor beams", "The beam between a tug and what it tows"),
        new("screen.air", "Air glow", "The rim of air round worlds"),
        new("screen.backdrop", "Nebulae and galaxies", "Clouds and distant galaxies behind the stars"),
        new("screen.domes", "Colony domes", "Domes round a colony's station"),
        new("screen.points", "Points of interest", "Marks for derelicts, ruins, anomalies and signals"),
        new("screen.achievements", "Achievement banners", "A banner for a few seconds when you earn an achievement (#189)"),
        new("screen.population", "Colony people", "How many people live on a world, when zoomed far out (hover a world to see it anyway)", false),

        // The system map.
        new("map.planet", "Planets", "Planets on the map and in its list"),
        new("map.moon", "Moons", "Moons on the map and in its list"),
        new("map.asteroid", "Asteroids", "Rocks on the map and in its list"),
        new("map.orbit", "Stations", "Stations on the map and in its list"),
        new("map.gate", "Warp gates", "Gates on the map and in its list, with their state"),
        new("map.fleet", "Ships and wrecks", "Ships and wrecks on the map and in its list"),
        new("map.freight", "Routes", "Lines where your ships carry cargo, with how many"),
        new("map.discovery", "Points of interest", "Marks for derelicts, ruins, anomalies and signals"),
        new("map.orbits", "Orbit lines", "The paths worlds go round on"),
        new("map.bodyNames", "World names", "Names beside planets, moons and rocks"),
        new("map.borders", "Civilization borders", "The dashed ring round a civilization's system, with its name"),
        new("map.megas", "Megastructures", "Megastructure marks"),
        new("map.moves", "Moving worlds", "Worlds being moved, and where to"),
        new("map.hazards", "Hazard marks", "Warning rings round flaring stars and meteor showers"),
        new("map.population", "Colony people", "How many people live on each world (hover a world to see it anyway)", false),

        // The galaxy view.
        new("galaxy.names", "System names", "Each star's name and type"),
        new("galaxy.counts", "System contents", "The row under each star: worlds, your ships, exotic ore, life and enemies"),
        new("galaxy.population", "Colony people", "How many of your people live in each system (hover a star to see it anyway)", false),
        new("galaxy.civilizations", "Civilizations", "Borders round claimed systems, and who claims them"),
        new("galaxy.gates", "Gate links", "Lines between linked warp gates: open, closed or broken"),
        new("galaxy.wormholes", "Wormholes", "Lines between a wormhole's mouths, with the time left"),
        new("galaxy.warps", "Worlds warping", "Worlds charging to warp to another star"),
        new("galaxy.clouds", "Nebula clouds", "Glowing gas round each system"),
        new("galaxy.lanes", "Traffic lights", "Moving lights along the lanes your ships and trade use"),
    };

    private static readonly Dictionary<string, DisplayOption> ByKey = All.ToDictionary(o => o.Key, StringComparer.Ordinal);

    public static IEnumerable<DisplayOption> In(string tab) => All.Where(o => o.Key.StartsWith(tab + ".", StringComparison.Ordinal));

    public static bool Known(string key) => ByKey.ContainsKey(key);

    public static bool Default(string key) => !ByKey.TryGetValue(key, out var option) || option.OnByDefault;
}
