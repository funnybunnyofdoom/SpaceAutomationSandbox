using System.Collections.Generic;
using Godot;
using SpaceAutomationSandbox.Construction;
using SpaceAutomationSandbox.Simulation;

namespace SpaceAutomationSandbox.Core;

/// <summary>
/// Damage you can see (#183; the creator's choices: overlays by health, over paint too, the tint only slight; jagged edges where parts broke
/// off). Pixel overlays from the effect sprites: light scorch below 90% health, heavy scorch below 65%, torn plating with the frame showing
/// below 45% and a big tear below 25%; each cell picks its own variant and turn, so a hull doesn't repeat. View only.
/// </summary>
public partial class Main
{
    private readonly Dictionary<CraftId, (ShipDesign Design, ShipDesign Intact, HashSet<GridPos> Lost)> _lostCells = new();

    private void DamageOverlays(CraftState craft, DesignCell cell, (Vector2 A, Vector2 B, Vector2 C, Vector2 D) corners)
    {
        var seed = (uint)(cell.Pos.X * 73856093) ^ (uint)(cell.Pos.Y * 19349663) ^ craft.Id.Value * 2654435761u;
        if (craft.PartHealth.TryGetValue(cell.Pos, out var health) && health < 0.9)
        {
            var turn = (int)(seed % 4);
            Overlay(health < 0.65 ? $"fx:dmg_scorch_heavy_{seed / 4 % 3}" : $"fx:dmg_scorch_{seed / 4 % 3}", turn, corners);
            if (health < 0.25) Overlay($"fx:dmg_torn_big_{seed / 12 % 2}", (turn + 1) % 4, corners);
            else if (health < 0.45) Overlay($"fx:dmg_torn_{seed / 12 % 3}", (turn + 1) % 4, corners);
        }
        if (craft.PartsLost == 0 || LostAround(craft) is not { Count: > 0 } lost) return;
        // A torn edge on each side where a neighbour broke off: the sprite tears its top edge, turned to face that side.
        if (lost.Contains(new GridPos(cell.Pos.X, cell.Pos.Y - 1))) Overlay("fx:dmg_edge", 0, corners);
        if (lost.Contains(new GridPos(cell.Pos.X + 1, cell.Pos.Y))) Overlay("fx:dmg_edge", 1, corners);
        if (lost.Contains(new GridPos(cell.Pos.X, cell.Pos.Y + 1))) Overlay("fx:dmg_edge", 2, corners);
        if (lost.Contains(new GridPos(cell.Pos.X - 1, cell.Pos.Y))) Overlay("fx:dmg_edge", 3, corners);
    }

    private void Overlay(string sprite, int turn, (Vector2 A, Vector2 B, Vector2 C, Vector2 D) corners)
    {
        if (PartSprites.TryCorners(sprite, turn, out var uv0, out var uv1, out var uv2, out var uv3)) BatchSprite(corners, (uv0, uv1, uv2, uv3), Colors.White);
    }

    /// <summary>Cells the craft was built with and has lost, kept while its design is the same.</summary>
    private HashSet<GridPos>? LostAround(CraftState craft)
    {
        if (craft.IntactDesign is not { } intact) return null;
        if (_lostCells.TryGetValue(craft.Id, out var had) && ReferenceEquals(had.Design, craft.Design) && ReferenceEquals(had.Intact, intact)) return had.Lost;
        var here = new HashSet<GridPos>();
        foreach (var c in craft.Design.Cells) here.Add(c.Pos);
        var lost = new HashSet<GridPos>();
        foreach (var c in intact.Cells) if (!here.Contains(c.Pos)) lost.Add(c.Pos);
        _lostCells[craft.Id] = (craft.Design, intact, lost);
        return lost;
    }
}
