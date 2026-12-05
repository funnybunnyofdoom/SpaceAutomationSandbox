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
            // #185: pixel pieces, more with each stage; the stage at work as scaffolding. Far out, lines.
            var piece = Mathf.Max(12 * ui, 160 * _pixelsPerMetre);
            var pieces = PartSprites.Atlas is not null && radius > 3 * piece;
            var stage = project.Working && project.Stages < kind.Stages.Count ? 1f / kind.Stages.Count : 0f; // the stage at work
            switch (kind.Place)
            {
                case MegaPlace.RockyPlanet: // a cable from the ground straight up to the hub
                {
                    var foot = centre + (hub - centre).Normalized() * (float)body.RadiusM * _pixelsPerMetre;
                    var top = foot.Lerp(hub, built);
                    if (pieces)
                    {
                        PieceRun(foot, top, "mega_cable", piece, colour.A);
                        PieceRun(top, foot.Lerp(hub, built + stage), "mega_scaffold", piece, 1, sparks: true, body);
                        for (var i = 0; i < 3 && built > 0; i++) // climbers riding up and down
                        {
                            var t = Mathf.PosMod((float)(renderTimeS / 240 + i / 3.0), 2f);
                            Piece(foot.Lerp(top, t < 1 ? t : 2 - t), piece * 0.8f, (top - foot).Angle(), "mega_climber", 1);
                        }
                        FlushBatch();
                    }
                    else DrawLine(foot, top, colour, width);
                    if (built < 1) DashedLine(top, hub, new Color(MegaColor, 0.3f), Mathf.Max(1f, width / 2));
                    break;
                }
                case MegaPlace.Star: // collectors on a circle, more with each stage
                {
                    if (radius > 6) DashedArc(centre, radius, new Color(MegaColor, 0.15f), 1);
                    var engine = kind.Effect.PushesStar; // #200: a mirror over half the star, facing its hub
                    var shell = kind.Effect.DarkensStar; // #204: a Dyson sphere, its collectors packed into a shell that grows round from the hub
                    var count = (int)((engine ? 120 : shell ? 720 : 240) * built);
                    var collector = Mathf.Max(8 * ui, 400 * _pixelsPerMetre);
                    if (kind.Effect.StarliftKgPerHour > 0 && _sector.Share(project) > 0 && !body.IsBurnedOut) // #199: gas streaming up off the star into the funnels
                        for (var i = 0; i < 8; i++)
                        {
                            var angle = Mathf.Tau * i / 8 + (float)(renderTimeS * 0.0005);
                            var rim = centre + Vector2.FromAngle(angle) * (float)body.RadiusM * _pixelsPerMetre;
                            var flicker = 0.25f + 0.15f * Mathf.Sin((float)(renderTimeS * 2 + i));
                            DrawLine(rim, centre + Vector2.FromAngle(angle) * radius, new Color(1f, 0.75f, 0.4f, flicker), Mathf.Max(1.5f, 120 * _pixelsPerMetre));
                        }
                    for (var i = 0; i < count; i++)
                    {
                        var angle = engine ? start - Mathf.Pi / 2 + Mathf.Pi * i / 120 : shell ? start + Mathf.Tau * i / 720 : Mathf.Tau * i / 240 + (float)(renderTimeS * 0.0005);
                        var at = centre + Vector2.FromAngle(angle) * radius;
                        if (pieces && collector >= 8) Piece(at, collector, angle, "mega_collector", colour.A);
                        else DrawRect(new Rect2(at - Vector2.One * 1.5f * ui, Vector2.One * 3 * ui), colour);
                    }
                    if (shell && built > 0 && radius > 6) // the shell's inner face, and the next band going up as scaffolding
                    {
                        DrawArc(centre, radius - collector * 0.6f, start, start + Mathf.Tau * built, Mathf.Clamp((int)(radius / 4), 32, 720), new Color(0.12f, 0.1f, 0.08f, 0.8f), Mathf.Max(2f, collector * 0.5f));
                        if (stage > 0 && pieces) PieceArc(centre, radius, start + Mathf.Tau * built, start + Mathf.Tau * (built + stage), "mega_scaffold", collector, 1, sparks: true, body);
                    }
                    if (pieces) FlushBatch();
                    break;
                }
                default:
                    if (kind.Effect.ColonyHolds > 0) // #204: an O'Neill cylinder beside its hub, a section a stage, along its orbit
                        Cylinder(hub, start + Mathf.Pi / 2, built, stage, colour.A, ui, pieces, body);
                    else if (kind.HubBuilds) // a frame round the hub, an edge a stage
                    {
                        var size = Mathf.Max(24 * ui, 400 * _pixelsPerMetre);
                        var corners = new[] { new Vector2(-1, -1), new Vector2(1, -1), new Vector2(1, 1), new Vector2(-1, 1) };
                        var edges = Mathf.CeilToInt(built * 4);
                        var working = stage > 0 ? Mathf.CeilToInt((built + stage) * 4) : edges;
                        for (var i = 0; i < 4; i++)
                        {
                            var (from, to) = (hub + corners[i] * size, hub + corners[(i + 1) % 4] * size);
                            if (i < edges)
                                if (pieces && size >= 24) PieceRun(from, to, "mega_girder", Mathf.Max(12 * ui, size / 4), colour.A);
                                else DrawLine(from, to, colour, Mathf.Max(2f, 30 * _pixelsPerMetre));
                            else if (i < working && pieces) PieceRun(from, to, "mega_scaffold", Mathf.Max(12 * ui, size / 4), 1, sparks: true, body);
                            else DashedLine(from, to, new Color(MegaColor, 0.3f), 1);
                        }
                        if (pieces) FlushBatch();
                    }
                    else // a ring growing round from the hub (a warp engine's of coils)
                    {
                        if (radius < 3) break;
                        if (pieces)
                        {
                            PieceArc(centre, radius, start, start + Mathf.Tau * built, kind.Effect.WarpsWorld ? "mega_coil" : "mega_ring", piece, colour.A);
                            if (stage > 0) PieceArc(centre, radius, start + Mathf.Tau * built, start + Mathf.Tau * (built + stage), "mega_scaffold", piece, 1, sparks: true, body);
                            FlushBatch();
                        }
                        else if (built > 0) DrawArc(centre, radius, start, start + Mathf.Tau * built, Mathf.Clamp((int)(radius / 4), 16, 512), colour, width);
                        if (built < 1) DashedArc(centre, radius, new Color(MegaColor, 0.25f), 1);
                    }
                    break;
            }
            if (_mapMode && _settings.Shows("map.megas")) MapIcon("mega", hub + new Vector2(0, -16) * ui, 16 * ui);
        }
    }

    /// <summary>An O'Neill cylinder (#204): a hull in sections along <paramref name="angle"/>, strips of land and window down it, mirrors once it's done.</summary>
    private void Cylinder(Vector2 hub, float angle, float built, float stage, float alpha, float ui, bool pieces, CelestialBodyState body)
    {
        var length = Mathf.Max(64 * ui, 6400 * _pixelsPerMetre);
        var half = length / 8; // a quarter as wide as long
        var along = Vector2.FromAngle(angle);
        var across = along.Orthogonal();
        var from = hub + across * half * 2.5f - along * length / 2;
        const int sections = 4;
        Vector2[] Quad(float a, float b, float w0, float w1) => new[] { from + along * a + across * w0, from + along * b + across * w0, from + along * b + across * w1, from + along * a + across * w1 };
        for (var i = 0; i < sections; i++)
        {
            var (a, b) = (length * i / sections, length * (i + 1) / sections);
            if (i < Mathf.RoundToInt(built * sections))
            {
                DrawColoredPolygon(Quad(a, b, -half, half), new Color(0.55f, 0.62f, 0.7f, alpha));
                DrawColoredPolygon(Quad(a, b, -half * 0.55f, -half * 0.15f), new Color(0.3f, 0.6f, 0.3f, alpha)); // land
                DrawColoredPolygon(Quad(a, b, half * 0.15f, half * 0.55f), new Color(0.75f, 0.9f, 1f, alpha * 0.9f)); // window
                DrawLine(from + along * a + across * -half, from + along * a + across * half, new Color(0.3f, 0.35f, 0.4f, alpha), Mathf.Max(1f, half / 10));
            }
            else if (i < Mathf.RoundToInt((built + stage) * sections) && pieces)
            {
                PieceRun(from + along * a + across * -half, from + along * b + across * -half, "mega_scaffold", Mathf.Max(12 * ui, half / 2), 1, sparks: true, body);
                PieceRun(from + along * a + across * half, from + along * b + across * half, "mega_scaffold", Mathf.Max(12 * ui, half / 2), 1);
            }
            else DashedLine(from + along * a + across * half, from + along * b + across * half, new Color(MegaColor, 0.3f), 1);
        }
        if (pieces) FlushBatch();
        if (built < 1) return;
        foreach (var side in new[] { -1f, 1f }) // the mirrors, opened out to the light
            DrawLine(from + along * length + across * side * half, from + along * length * 1.35f + across * side * half * 3, new Color(0.85f, 0.95f, 1f, alpha), Mathf.Max(1.5f, half / 6));
    }

    /// <summary>One piece, its length along <paramref name="angle"/>.</summary>
    private void Piece(Vector2 at, float size, float angle, string sprite, float alpha)
    {
        if (!PartSprites.TryCorners($"fx:{sprite}", 0, out var a, out var b, out var c, out var d)) return;
        Sprite(at, size, angle, (a, b, c, d), new Color(1, 1, 1, alpha));
    }

    /// <summary>Pieces end to end along a straight run, those on screen; scaffolding throws a welding spark now and then.</summary>
    private void PieceRun(Vector2 from, Vector2 to, string sprite, float size, float alpha, bool sparks = false, CelestialBodyState? body = null)
    {
        var length = from.DistanceTo(to);
        if (length < 1) return;
        var count = Mathf.Min(20_000, Mathf.CeilToInt(length / size));
        var view = new Rect2(-GetViewportRect().Size / 2, GetViewportRect().Size).Grow(size);
        var angle = (to - from).Angle();
        for (var i = 0; i < count; i++)
        {
            var at = from.Lerp(to, (i + 0.5f) / count);
            if (!view.HasPoint(at)) continue;
            Piece(at, size, angle, sprite, alpha);
            if (sparks) Weld(at, size, body);
        }
    }

    private void PieceArc(Vector2 centre, float radius, float from, float to, string sprite, float size, float alpha, bool sparks = false, CelestialBodyState? body = null)
    {
        var count = Mathf.Min(20_000, Mathf.CeilToInt(Mathf.Abs(to - from) * radius / size));
        var view = new Rect2(-GetViewportRect().Size / 2, GetViewportRect().Size).Grow(size);
        for (var i = 0; i < count; i++)
        {
            var angle = Mathf.Lerp(from, to, (i + 0.5f) / count);
            var at = centre + Vector2.FromAngle(angle) * radius;
            if (!view.HasPoint(at)) continue;
            Piece(at, size, angle + Mathf.Pi / 2, sprite, alpha);
            if (sparks) Weld(at, size, body);
        }
    }

    /// <summary>A welding spark on scaffolding (effects at full).</summary>
    private void Weld(Vector2 at, float size, CelestialBodyState? body)
    {
        if (!FullEffects || _fxRandom.NextDouble() > 0.02) return;
        var world = _viewCentre + new Vector2D((at.X + (_fxRandom.NextSingle() - 0.5f) * size) / _pixelsPerMetre, (at.Y + (_fxRandom.NextSingle() - 0.5f) * size) / _pixelsPerMetre);
        Spawn("spark", 3, world, 0.35, 6, new Color(1f, 0.85f, 0.45f), body is null ? default : _sector.GetVelocityAt(body.Id, _sector.TimeS), fades: false, minPx: 6);
    }

    /// <summary>Moving worlds (#127): the new orbit of a body being moved, or planned in the panel, as a dashed circle.</summary>
    private void DrawMoves(double renderTimeS)
    {
        if (_mapMode && !_settings.Shows("map.moves")) return; // #203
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
            project.Working = true; // the next stage at work: scaffolding (#185)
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
        if (OS.GetCmdlineUserArgs().Contains("--demo-dyson")) // dev (#204): Home's star in a Dyson sphere 4 stages of 6 built (on a finished swarm), and an O'Neill cylinder at Home with 3 of 4
        {
            var sun = _sector.Stars[0];
            if (_sector.FoundMega("solar_swarm", sun.Id).Done) _sector.DebugBuildMega(_sector.Megas.Last().Id, 10);
            if (_sector.FoundMega("dyson_sphere", sun.Id).Done) { _sector.DebugBuildMega(_sector.Megas.Last().Id, 4); _sector.Megas.Last().Working = true; }
            if (_sector.FoundMega("oneill_cylinder", home.Id).Done) { _sector.DebugBuildMega(_sector.Megas.Last().Id, 3); _sector.Megas.Last().Working = true; }
            _sector.SetTarget(_player.Id, sun.Id);
            _devViewBody ??= sun;
            _megaPanel?.Open();
            return;
        }
        if (OS.GetCmdlineUserArgs().Contains("--demo-stars")) // dev (#199, #200): Home's star lifted to 80% of its mass; a second system's engine pushing it into Home's
        {
            var sun = _sector.Stars[0];
            if (_sector.FoundMega("star_lifter", sun.Id).Done) _sector.DebugBuildMega(_sector.Megas.Last().Id, 3);
            sun.TakeBulk((long)(sun.MassKg * 0.2));
            if (_sector.Stars.Count < 2) SectorGenerator.GenerateSystem(_sector, 1);
            var other = _sector.Stars[1];
            if (_sector.FoundMega("stellar_engine", other.Id).Done) _sector.DebugBuildMega(_sector.Megas.Last().Id, 3);
            ShowStatus(_sector.StartStarPush(_sector.Megas.Last().Id, sun.Id).Message);
            _sector.SetTarget(_player.Id, sun.Id);
            _devViewBody = sun;
            return;
        }
        _sector.SetTarget(_player.Id, rock.Id);
        _megaPanel?.Open();
        if (OS.GetCmdlineUserArgs().FirstOrDefault(a => a.StartsWith("--mega-round=")) is { } round) _megaPanel?.PickRound(round["--mega-round=".Length..]); // dev (#131)
    }
}
