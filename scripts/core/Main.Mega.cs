using System.Linq;
using Godot;
using SpaceAutomationSandbox.Construction;
using SpaceAutomationSandbox.Simulation;
using SpaceAutomationSandbox.UI;

namespace SpaceAutomationSandbox.Core;

/// <summary>Megastructures (#126) in the world and on the map: drawn as lines and arcs, so cheap at any zoom.</summary>
public partial class Main
{
    private static readonly Color MegaColor = new(0.7f, 0.85f, 1f);

    private MegaPanel? _megaPanel;

    private void DrawMegas(double renderTimeS)
    {
        if (_sector.Megas.Count == 0) return;
        var ui = _uiRoot.Scale.X;
        foreach (var project in _sector.Megas)
        {
            if (_sector.KindOf(project) is not { } kind || !_sector.Exists(new TargetRef(CraftId.None, project.BodyId))) continue;
            var body = _sector.GetBody(project.BodyId);
            var centre = ToPixels(_sector.GetPositionAt(body.Id, renderTimeS));
            var radius = (float)(body.RadiusM + kind.AltitudeM) * _pixelsPerMetre;
            var built = (float)project.Stages / kind.Stages.Count;
            var colour = new Color(MegaColor, _sector.Share(project) > 0 || project.Stages == 0 ? 0.85f : 0.35f);
            var width = Mathf.Max(2f, 60 * _pixelsPerMetre);
            var hub = _sector.Exists(new TargetRef(project.HubId, BodyId.None)) ? ToPixels(InterpolatedPosition(_sector.GetCraft(project.HubId))) : centre;
            var start = Mathf.Atan2(hub.Y - centre.Y, hub.X - centre.X);
            switch (kind.Place)
            {
                case MegaPlace.RockyPlanet: // a cable from the ground straight up to the hub
                    var foot = centre + (hub - centre).Normalized() * (float)body.RadiusM * _pixelsPerMetre;
                    var top = foot.Lerp(hub, built);
                    DrawLine(foot, top, colour, width);
                    if (built < 1) DashedLine(top, hub, new Color(MegaColor, 0.3f), Mathf.Max(1f, width / 2));
                    break;
                case MegaPlace.Star: // collectors on a circle, more with each stage
                    if (radius > 6) DashedArc(centre, radius, new Color(MegaColor, 0.15f), 1);
                    var count = (int)(240 * built);
                    for (var i = 0; i < count; i++)
                    {
                        var angle = Mathf.Tau * i / 240 + (float)(renderTimeS * 0.0005);
                        DrawRect(new Rect2(centre + Vector2.FromAngle(angle) * radius - Vector2.One * 1.5f * ui, Vector2.One * 3 * ui), colour);
                    }
                    break;
                default:
                    if (kind.HubBuilds) // a frame round the hub, an edge a stage
                    {
                        var size = Mathf.Max(24 * ui, 400 * _pixelsPerMetre);
                        var corners = new[] { new Vector2(-1, -1), new Vector2(1, -1), new Vector2(1, 1), new Vector2(-1, 1) };
                        for (var i = 0; i < 4; i++)
                            if (i < Mathf.CeilToInt(built * 4)) DrawLine(hub + corners[i] * size, hub + corners[(i + 1) % 4] * size, colour, Mathf.Max(2f, 30 * _pixelsPerMetre));
                            else DashedLine(hub + corners[i] * size, hub + corners[(i + 1) % 4] * size, new Color(MegaColor, 0.3f), 1);
                    }
                    else // a ring growing round from the hub
                    {
                        if (radius < 3) break;
                        if (built > 0) DrawArc(centre, radius, start, start + Mathf.Tau * built, Mathf.Clamp((int)(radius / 4), 16, 512), colour, width);
                        if (built < 1) DashedArc(centre, radius, new Color(MegaColor, 0.25f), 1);
                    }
                    break;
            }
            if (_mapMode) MapIcon("mega", hub + new Vector2(0, -16) * ui, 16 * ui);
        }
    }

    /// <summary>Moving worlds (#127): the new orbit of a body being moved, or planned in the panel, as a dashed circle.</summary>
    private void DrawMoves(double renderTimeS)
    {
        void Ring(BodyId parent, double radiusM, Color colour)
        {
            if (!_sector.Exists(new TargetRef(CraftId.None, parent))) return;
            var px = (float)radiusM * _pixelsPerMetre;
            if (px is > 4 and < 200_000) DashedArc(ToPixels(_sector.GetPositionAt(parent, renderTimeS)), px, colour, 1.5f * _uiRoot.Scale.X);
        }
        foreach (var (id, move) in _sector.Moves)
        {
            if (!_sector.Exists(new TargetRef(CraftId.None, id)) || _sector.GetBody(id).Orbit is not { } orbit) continue;
            if (!move.IsWarp) { Ring(orbit.Parent, orbit.RadiusM, new Color(MegaColor, 0.8f)); continue; }
            Ring(move.WarpStar, move.WarpRadiusM, new Color(WarpColor, 0.8f)); // where it will arrive (#132)
            // A world charging to warp glows, faster as it fills, as a gate does (#157).
            var body = _sector.GetBody(id);
            var full = System.Math.Clamp((double)(_sector.Tick - move.StartTick) / System.Math.Max(1, move.EndTick - move.StartTick), 0, 1);
            var radius = (float)body.RadiusM * _pixelsPerMetre * (1.25f + 0.08f * (float)System.Math.Sin(_effectClock * (2 + 8 * full)));
            if (radius > 3) DrawArc(ToPixels(_sector.GetPositionAt(id, renderTimeS)), radius, 0, Mathf.Tau, 96, new Color(WarpColor, 0.3f + 0.5f * (float)full), (2 + 4 * (float)full) * _uiRoot.Scale.X);
        }
        if (_megaPanel?.Planned is { } plan && _sector.Exists(new TargetRef(CraftId.None, plan.Body)) && _sector.GetBody(plan.Body).Orbit is not null && !_sector.Moves.ContainsKey(plan.Body))
            Ring(plan.Parent, plan.RadiusM, new Color(Palette.Warning, 0.7f)); // round another world too (#131)
    }

    /// <summary>Dev/test hook <c>--open-mega</c>: everything researched, a ring and an elevator founded at Home's neighbours, partly built, and the panel open.</summary>
    private void DemoMega()
    {
        if (_player is null) return;
        _sector.DebugUnlockAllResearch();
        var home = SectorGenerator.HomePlanet(_sector);
        var moon = _sector.Bodies.First(b => b.Name == "Moon");
        _sector.FoundMega("orbital_ring", home.Id);
        _sector.FoundMega("space_elevator", moon.Id);
        foreach (var project in _sector.Megas)
        {
            if (_sector.KindOf(project) is not { } kind) continue;
            _sector.DebugBuildMega(project.Id, project.KindId == "orbital_ring" ? 2 : 1);
        }
        // Mass drivers on Rock-1, targeted, to plan a move (#127).
        var rock = _sector.Bodies.First(b => b.Name == "Rock-1");
        var drivers = new ShipDesign("demo_drivers", "Mass drivers", new[]
        {
            new DesignCell(new GridPos(-1, 0), "mass_driver"), new DesignCell(new GridPos(0, 0), "mass_driver"), new DesignCell(new GridPos(1, 0), "mass_driver"), new DesignCell(new GridPos(0, -1), "battery"),
            new DesignCell(new GridPos(-1, 1), "foundation"), new DesignCell(new GridPos(0, 1), "foundation"), new DesignCell(new GridPos(1, 1), "foundation"),
        });
        if (_catalog is not null)
        {
            var station = new CraftState(_sector.AllocateCraftId(), "Mass drivers", drivers, drivers.ComputeStats(_catalog), _sector.GetPosition(rock.Id), 0);
            _sector.AddCraft(station);
            _sector.RestoreLanding(station.Id, rock.Id, new Vector2D(0, -(rock.RadiusM + 6)));
            _sector.DebugAnchor(station.Id);
        }
        if (OS.GetCmdlineUserArgs().Contains("--demo-world-warp")) // dev (#132): Rock-1 with a finished warp engine, charging for another system
        {
            if (_sector.Stars.Count < 2) SectorGenerator.GenerateSystem(_sector, 1);
            if (_sector.FoundMega("world_engine", rock.Id).Done) _sector.DebugBuildMega(_sector.Megas.Last().Id, 3);
            ShowStatus(_sector.StartMove(rock.Id, 1_200_000, _sector.Stars.First(s => s != _sector.StarOf(rock.Id)).Id).Message);
        }
        _sector.SetTarget(_player.Id, rock.Id);
        _megaPanel?.Open();
        if (OS.GetCmdlineUserArgs().FirstOrDefault(a => a.StartsWith("--mega-round=")) is { } round) _megaPanel?.PickRound(round["--mega-round=".Length..]); // dev (#131)
    }
}
