using System;
using Godot;
using SpaceAutomationSandbox.Simulation;

namespace SpaceAutomationSandbox.Core;

/// <summary>
/// Warp gate jumps, drawn (#157). While a gate charges for a ship (<see cref="SectorState.GateChargeS"/> of game time) it glows,
/// pulsing faster as it fills, with a beam to the ship; in the last third the ship is drawn sliding into the gate's heart, and goes
/// with a flash. At the far gate it comes out of the gate's heart with a flash and settles into its berth within a second. Only the
/// drawing moves: the simulation has the ship docked throughout. The camera follows the ship you fly through all of it.
/// </summary>
public partial class Main
{
    private const double WarpInS = 0.9, WarpSlideShare = 0.35, WarpInM = 600;

    /// <summary>The way a ship comes in to its berth: from out beyond it, away from the gate.</summary>
    private static Vector2D ArrivalDirection(CraftState craft, CraftState gate, Vector2D at)
    {
        var away = at - gate.Position;
        return away.Length > 1e-6 ? away * (1 / away.Length) : new Vector2D(Math.Sin(gate.HeadingRad), -Math.Cos(gate.HeadingRad));
    }
    private static readonly Color WarpColor = new(0.5f, 0.85f, 1f);

    /// <summary>Where a craft is drawn, off where it is, while it goes into or comes out of a gate.</summary>
    private Vector2D WarpOffset(CraftState craft, Vector2D at)
    {
        if (craft.JumpChargeEndTick > 0 && craft.IsDocked && _sector.CraftOrNull(craft.DockedToCraftId) is { } gate)
        {
            var left = (craft.JumpChargeEndTick - (_sector.Tick + _warp.Alpha)) / SectorState.GateChargeTicks; // 1 at the start, 0 at the jump
            var into = Math.Clamp((WarpSlideShare - left) / WarpSlideShare, 0, 1);
            return (gate.Position - at) * (into * into); // faster and faster into the gate
        }
        if (craft.ArrivedTick >= 0 && _sector.CraftOrNull(craft.ArrivedAt) is { } far)
        {
            var age = (_sector.Tick + _warp.Alpha - craft.ArrivedTick) * FixedStepClock.TickSeconds / WarpInS;
            if (age < 1) return ArrivalDirection(craft, far, at) * (WarpInM * Math.Pow(1 - age, 3)); // in out of warp, braking hard into the berth
        }
        if (craft.ArrivedTick >= 0 && _sector.Tick - craft.ArrivedTick > WarpInS * FixedStepClock.TicksPerSecond + 2) craft.ArrivedTick = -1; // done: no more looking
        return default;
    }

    /// <summary>Gates charging for a ship: a ring that brightens and pulses faster, and a beam to the ship.</summary>
    private void DrawGateCharges()
    {
        if (_mapMode) return;
        var screen = GetViewportRect().Size;
        var view = new Rect2(-screen / 2, screen).Grow(200);
        foreach (var craft in _sector.Crafts)
        {
            if (craft.JumpChargeEndTick <= 0 || !craft.IsDocked || _sector.CraftOrNull(craft.DockedToCraftId) is not { } gate) continue;
            var centre = ToPixels(InterpolatedPosition(gate));
            if (!view.HasPoint(centre)) continue;
            var full = 1 - Math.Clamp((craft.JumpChargeEndTick - (_sector.Tick + _warp.Alpha)) / SectorState.GateChargeTicks, 0, 1); // 0 to 1
            var radius = Mathf.Max(10f, (float)gate.CollisionRadiusM * _pixelsPerMetre) * (1.15f + 0.1f * (float)Math.Sin(_effectClock * (4 + 14 * full)));
            var colour = new Color(WarpColor, 0.25f + 0.6f * (float)full);
            DrawArc(centre, radius, 0, Mathf.Tau, 64, colour, 2 + 3 * (float)full);
            DrawArc(centre, radius * 0.55f * (float)full, 0, Mathf.Tau, 48, new Color(1, 1, 1, 0.5f * (float)full), 2);
            DrawLine(centre, ToPixels(InterpolatedPosition(craft)), new Color(WarpColor, 0.15f + 0.5f * (float)full), 1 + 2 * (float)full);
        }
        // Ships just out of warp: a streak of light behind them as they brake.
        foreach (var craft in _sector.Crafts)
        {
            if (craft.ArrivedTick < 0 || _sector.CraftOrNull(craft.ArrivedAt) is not { } far) continue;
            var age = (_sector.Tick + _warp.Alpha - craft.ArrivedTick) * FixedStepClock.TickSeconds / WarpInS;
            if (age is < 0 or >= 1) continue;
            var drawn = InterpolatedPosition(craft);
            var head = ToPixels(drawn);
            if (!view.HasPoint(head)) continue;
            var back = ArrivalDirection(craft, far, drawn - WarpOffset(craft, drawn));
            var tail = ToPixels(drawn + back * (WarpInM * 1.5 * Math.Pow(1 - age, 2)));
            DrawLine(head, tail, new Color(WarpColor, 0.8f * (float)(1 - age)), Mathf.Max(2f, (float)craft.CollisionRadiusM * _pixelsPerMetre * 0.6f * (float)(1 - age)));
        }
    }

    private double _effectClock; // seconds, for the pulse
}
