using System;
using System.Collections.Generic;
using System.Linq;
using SpaceAutomationSandbox.Construction;
using SpaceAutomationSandbox.Save;
using Xunit;

namespace SpaceAutomationSandbox.Simulation.Tests;

/// <summary>Moving worlds between parents (#131): a smooth transfer from a circle round one world to a circle round another.</summary>
public sealed class TransferTests
{
    private static readonly PartCatalog Catalog = TestData.Catalog();
    private const int Second = FixedStepClock.TicksPerSecond;

    private static readonly ShipDesign Drivers = new("drivers", "Mass driver base", new[]
    {
        new DesignCell(new GridPos(-1, 0), "mass_driver"), new DesignCell(new GridPos(0, 0), "mass_driver"), new DesignCell(new GridPos(1, 0), "mass_driver"),
        new DesignCell(new GridPos(0, -1), "battery"), new DesignCell(new GridPos(-1, 1), "foundation"), new DesignCell(new GridPos(0, 1), "foundation"), new DesignCell(new GridPos(1, 1), "foundation"),
    });

    /// <summary>
    /// A small system made for the test: a star; worlds A and B, 30 km apart and held still; a 40 m rock round A at 10 km with mass drivers on
    /// it; everything researched. <paramref name="between"/> puts a third world C between A and B.
    /// </summary>
    private static (SectorState Sector, CelestialBodyState Rock, CelestialBodyState A, CelestialBodyState B, CraftState Base) Game(bool between = false)
    {
        var sector = new SectorState(7) { Parts = Catalog };
        sector.DebugUnlockAllResearch();
        CelestialBodyState Add(string name, BodyKind kind, double radius, double density, bool mineable, CircularOrbit? orbit)
        {
            var body = new CelestialBodyState(sector.AllocateBodyId(), name, kind, Math.Round(CelestialBodyState.MassFromRadius(radius, density)), density, mineable, orbit);
            sector.AddBody(body);
            return body;
        }
        var star = Add("Star", BodyKind.Star, 30_000, 1400, false, null);
        var a = Add("A", BodyKind.Planet, 3_000, 5500, false, new CircularOrbit(star.Id, 200_000, 1e18, 0));
        var b = Add("B", BodyKind.Planet, 3_000, 5500, false, new CircularOrbit(star.Id, 230_000, 1e18, 0));
        if (between) Add("C", BodyKind.Planet, 2_000, 5500, false, new CircularOrbit(star.Id, 215_000, 1e18, 0));
        var rock = Add("Rock", BodyKind.Asteroid, 40, 2500, true, new CircularOrbit(a.Id, 10_000, 1_200, Math.PI)); // on A's far side from B
        var station = new CraftState(sector.AllocateCraftId(), "Drivers", Drivers, Drivers.ComputeStats(Catalog), sector.GetPosition(rock.Id), 0);
        sector.AddCraft(station);
        sector.RestoreLanding(station.Id, rock.Id, new Vector2D(0, -(rock.RadiusM + 6)));
        sector.SetAnchoredForTest(station.Id);
        return (sector, rock, a, b, station);
    }

    private static void Powered(SectorState sector, CraftState station, long ticks)
    {
        for (var i = 0; i < ticks; i++) { station.StoredEnergyKJ = station.Stats.EnergyCapacityKJ; sector.Step(); }
    }

    [Fact]
    public void A_transfer_is_a_smooth_path_from_one_world_to_the_other()
    {
        var (sector, rock, a, b, station) = Game();
        var plan = sector.PlanMove(rock.Id, 8_000, b.Id);
        Assert.True(plan.CanStart, string.Join("; ", plan.Problems));
        Assert.True(sector.StartMove(rock.Id, 8_000, b.Id).Done);
        var move = sector.Moves[rock.Id];
        var (start, end) = (move.StartTick * FixedStepClock.TickSeconds, move.EndTick * FixedStepClock.TickSeconds);
        foreach (var t in new[] { start - 0.01, start, start + 0.01, (start + end) / 2, end - 0.01, end, end + 0.01 })
        {
            var gap = (sector.GetPositionAt(rock.Id, t + 0.001) - sector.GetPositionAt(rock.Id, t)).Length;
            Assert.True(gap < 0.5, $"{t}: jumped {gap} m");
            var speed = (sector.GetPositionAt(rock.Id, t + 0.0005) - sector.GetPositionAt(rock.Id, t - 0.0005)) * 1000;
            Assert.True((speed - sector.GetVelocityAt(rock.Id, t)).Length < 0.05, $"{t}: velocity off");
        }
        Assert.Equal(10_000, sector.GetPositionAt(rock.Id, start - 1).DistanceTo(sector.GetPositionAt(a.Id, start - 1)), 3); // on its old circle
        Assert.Equal(8_000, sector.GetPositionAt(rock.Id, end + 1).DistanceTo(sector.GetPositionAt(b.Id, end + 1)), 3); // on its new one
        _ = station;
    }

    [Fact]
    public void The_plan_costs_its_speeds_and_names_what_stands_in_the_way()
    {
        var (sector, rock, a, b, _) = Game();
        var plan = sector.PlanMove(rock.Id, 8_000, b.Id);
        var expected = SectorState.SpiralFactor * (rock.Orbit!.SpeedMps + 2 * Math.PI * 8_000 / SectorState.TransferPeriodS(b, 8_000));
        Assert.Equal(expected, plan.DeltaVMps, 6); // the worlds are still: no difference in their speeds
        Assert.Equal(new[] { b.Id }, sector.TransferTargets(rock.Id).Select(t => t.Id));
        Assert.Contains(sector.PlanMove(rock.Id, 3_500, b.Id).Problems, p => p.Contains("Too close"));
        Assert.Contains(sector.PlanMove(rock.Id, 40_000, b.Id).Problems, p => p.Contains("Too far"));
        Assert.Contains(sector.PlanMove(a.Id, 8_000, b.Id).Problems, p => p.Contains("Only moons and rocks"));
        Assert.Contains(sector.PlanMove(rock.Id, 8_000, sector.Bodies[0].Id).Problems, p => p.Contains("another planet or gas giant"));

        var (s2, rock2, _, b2, _) = Game(between: true);
        Assert.Contains(s2.PlanMove(rock2.Id, 8_000, b2.Id).Problems, p => p.Contains("pass near A") || p.Contains("pass near C"));
    }

    [Fact]
    public void It_arrives_with_what_is_on_it_throws_exactly_its_rock_and_saves_mid_move()
    {
        var (sector, rock, _, b, station) = Game();
        var plan = sector.PlanMove(rock.Id, 8_000, b.Id);
        var total = sector.ComputeMassLedger().TotalKg;
        var mass = rock.WholeMassKg;
        Assert.True(sector.StartMove(rock.Id, 8_000, b.Id).Done);
        var move = sector.Moves[rock.Id];
        Powered(sector, station, (move.EndTick - sector.Tick) / 2);
        var json = SaveGameSerializer.ToJson(sector, CraftId.None);
        Assert.Contains("fromParentId", json);
        Assert.Equal(json, SaveGameSerializer.ToJson(SaveGameSerializer.FromJson(json, Catalog).Sector, CraftId.None));
        Powered(sector, station, move.EndTick - sector.Tick + 5);
        Assert.Empty(sector.Moves);
        Assert.Equal(b.Id, rock.Orbit!.Parent);
        Assert.Equal(8_000, rock.Orbit.RadiusM, 3);
        Assert.Null(rock.Orbit.Move);
        Assert.Equal(mass - plan.ReactionKg, rock.WholeMassKg);
        Assert.Equal(total, sector.ComputeMassLedger().TotalKg);
        Assert.Equal(rock.Id, station.LandedOnBodyId); // it came along
        Assert.True(station.Position.DistanceTo(sector.GetPosition(rock.Id)) < rock.RadiusM + 50);
        Assert.Contains(sector.Events, e => e.Text.Contains("round B"));
    }

    [Fact]
    public void Without_power_it_stays_round_the_nearer_world()
    {
        var (sector, rock, a, b, station) = Game();
        Assert.True(sector.StartMove(rock.Id, 8_000, b.Id).Done);
        var move = sector.Moves[rock.Id];
        Powered(sector, station, (move.EndTick - sector.Tick) * 3 / 4);
        var at = sector.GetPosition(rock.Id);
        station.StoredEnergyKJ = 0;
        for (var i = 0; i < 3 && sector.Moves.Count > 0; i++) sector.Step();
        Assert.Empty(sector.Moves);
        Assert.Null(rock.Orbit!.Move);
        var nearer = sector.GetPosition(a.Id).DistanceTo(at) < sector.GetPosition(b.Id).DistanceTo(at) ? a : b;
        Assert.Equal(nearer.Id, rock.Orbit.Parent);
        Assert.True(sector.GetPosition(rock.Id).DistanceTo(at) < 50); // where it was
    }
}
