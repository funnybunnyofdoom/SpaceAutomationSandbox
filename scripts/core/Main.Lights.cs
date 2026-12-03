using System.Collections.Generic;
using System.Linq;
using Godot;
using SpaceAutomationSandbox.Construction;
using SpaceAutomationSandbox.Simulation;

namespace SpaceAutomationSandbox.Core;

/// <summary>
/// Running lights (#182; the creator's choices: stations and ships; they show unless effects are off; never coloured by hull paint): red on
/// the craft's port side, green on starboard, slow and steady; a short white strobe fore and aft. Small craft (four cells or fewer) have
/// only the strobe. A wreck, or a craft without power, is dark. View only.
/// </summary>
public partial class Main
{
    private static readonly Color PortLight = new(1f, 0.25f, 0.2f), StarboardLight = new(0.3f, 1f, 0.45f), StrobeLight = new(1f, 1f, 0.95f);

    private readonly Dictionary<ShipDesign, (Vector2 Port, Vector2 Starboard, Vector2 Fore, Vector2 Aft, bool Small)> _lightPlaces = new();

    private void RunningLights(CraftState craft, float cellPx, System.Func<Vector2, Vector2> world)
    {
        if (_settings.Effects >= 2 || craft.IsWreck || cellPx < 3f || craft.PowerShort && !craft.LegacyFreePower) return;
        if (!_lightPlaces.TryGetValue(craft.Design, out var places))
        {
            if (_lightPlaces.Count > 2048) _lightPlaces.Clear();
            places = LightPlaces(craft);
            _lightPlaces[craft.Design] = places;
        }
        var seconds = Time.GetTicksMsec() / 1000.0 + craft.Id.Value * 0.37;
        var size = Mathf.Max(2f, cellPx * 0.16f);
        void Light(Vector2 local, Color color)
        {
            var at = world(local * cellPx);
            BatchQuad(at + new Vector2(-size, -size) / 2, at + new Vector2(size, -size) / 2, at + new Vector2(size, size) / 2, at + new Vector2(-size, size) / 2, color);
        }
        if (!places.Small && seconds % 2.4 < 1.6)
        {
            Light(places.Port, PortLight);
            Light(places.Starboard, StarboardLight);
        }
        if (seconds % 2.5 < 0.12) { Light(places.Fore, StrobeLight); Light(places.Aft, StrobeLight); }
    }

    /// <summary>Where a design's lights go, in cells from its centre of mass: the outer edge of its outermost cells.</summary>
    private static (Vector2, Vector2, Vector2, Vector2, bool) LightPlaces(CraftState craft)
    {
        var stats = craft.Stats;
        var cells = craft.Design.Cells;
        var left = cells.OrderBy(c => c.Pos.X).ThenBy(c => c.Pos.Y).First().Pos;
        var right = cells.OrderByDescending(c => c.Pos.X).ThenBy(c => c.Pos.Y).First().Pos;
        var top = cells.OrderBy(c => c.Pos.Y).ThenBy(c => c.Pos.X).First().Pos;
        var bottom = cells.OrderByDescending(c => c.Pos.Y).ThenByDescending(c => c.Pos.X).First().Pos;
        Vector2 Place(GridPos cell, Vector2 outward) => new Vector2((float)(cell.X - stats.CenterOfMassX), (float)(cell.Y - stats.CenterOfMassY)) + outward * 0.4f;
        return (Place(left, Vector2.Left), Place(right, Vector2.Right), Place(top, Vector2.Up), Place(bottom, Vector2.Down), craft.Design.Cells.Count <= 4);
    }
}
