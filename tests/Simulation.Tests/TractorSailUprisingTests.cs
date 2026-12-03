using System.Linq;
using SpaceAutomationSandbox.Construction;
using SpaceAutomationSandbox.Save;
using Xunit;

namespace SpaceAutomationSandbox.Simulation.Tests;

/// <summary>Tractor beams and cloaking (#193), light sails (#201), a machine uprising (#197).</summary>
public sealed class TractorSailUprisingTests
{
    private static readonly PartCatalog Catalog = TestData.Catalog();

    private static void Seconds(SectorState sector, double seconds)
    {
        for (var i = 0; i < seconds * FixedStepClock.TicksPerSecond; i++) sector.Step();
    }

    private static CraftState Add(SectorState sector, string name, Vector2D at, params string[] extra)
    {
        var cells = TestData.StarterShip().Cells.ToList();
        var y = cells.Max(c => c.Pos.Y) + 1;
        for (var i = 0; i < extra.Length; i++) cells.Add(new DesignCell(new GridPos(i - extra.Length / 2, y), extra[i]));
        var design = new ShipDesign(name.ToLowerInvariant(), name, cells);
        var craft = new CraftState(sector.AllocateCraftId(), name, design, design.ComputeStats(Catalog), at, 0);
        sector.AddCraft(craft);
        craft.StoredEnergyKJ = craft.Stats.EnergyCapacityKJ;
        return craft;
    }

    [Fact]
    public void A_tractor_beam_tows_a_craft_and_drags_it_along()
    {
        var (sector, player, _) = TestData.NewGame();
        sector.DebugUnlockAllResearch();
        var home = sector.GetCraft(player).Position + new Vector2D(0, -30_000);
        var tug = Add(sector, "Tug", home, "tractor_beam_mk2", "battery", "battery");
        var pod = Add(sector, "Pod", home + new Vector2D(0, 200));
        pod.Velocity = tug.Velocity;
        var towed = sector.StartTow(tug.Id, pod.Id);
        Assert.True(towed.Done, towed.Message);
        var (podStart, drift) = (pod.Position, pod.Velocity);
        tug.Velocity += new Vector2D(50, 0); // the tug pulls away
        Seconds(sector, 15);
        Assert.Equal(pod.Id, tug.TowingId);
        Assert.True(pod.Position.DistanceTo(tug.Position) < tug.Stats.TractorRangeM * SectorState.TowLeashShare + tug.CollisionRadiusM + pod.CollisionRadiusM + 1);
        Assert.True((pod.Position - podStart - drift * 15).X > 150, $"{(pod.Position - podStart - drift * 15).X:0} m"); // dragged along after it
        var json = SaveGameSerializer.ToJson(sector, player);
        Assert.Equal(json, SaveGameSerializer.ToJson(SaveGameSerializer.FromJson(json, Catalog).Sector, player));
        Assert.True(sector.StopTow(tug.Id).Done);
        Assert.Contains("holds", sector.TowBlocker(tug, Add(sector, "Big", home + new Vector2D(300, 0), Enumerable.Repeat("storage_silo", 30).ToArray())) ?? "holds");
    }

    [Fact]
    public void A_cloaked_craft_is_hidden_until_close_and_firing_shows_it()
    {
        var (sector, player, _) = TestData.NewGame();
        sector.DebugUnlockAllResearch();
        var me = sector.GetCraft(player);
        var ghost = Add(sector, "Ghost", me.Position + new Vector2D(3_000, 0), "cloak", "battery", "battery");
        ghost.FactionId = 99;
        ghost.Cloaked = true;
        Assert.True(sector.IsHidden(ghost, me));
        Assert.True(sector.HiddenFromYou(ghost));
        ghost.Position = me.Position + new Vector2D(500, 0);
        Assert.False(sector.IsHidden(ghost, me));
        // Your own: costs power, and the cloak goes without it.
        var mine = Add(sector, "Shade", me.Position + new Vector2D(0, 5_000), "cloak");
        Assert.True(sector.SetCloak(mine.Id, true).Done);
        mine.StoredEnergyKJ = 0;
        Seconds(sector, 1);
        Assert.False(mine.Cloaked);
        // About one civilization in six cloaks.
        var cloaking = Enumerable.Range(1, 120).Count(id => sector.Cloaks(new Faction(id, $"F{id}", "pacifist", BodyId.None, 0)));
        Assert.InRange(cloaking, 8, 35);
    }

    [Fact]
    public void A_light_sail_carries_a_craft_to_a_laser_in_another_system_in_hours()
    {
        var (sector, player, yard) = TestData.NewGame();
        sector.DebugUnlockAllResearch();
        var (far, planet) = SectorGenerator.GenerateSystem(sector, 1);
        var here = sector.GetCraft(yard);
        var laserHere = Add(sector, "Laser A", here.Position + new Vector2D(0, 3_000), "sail_laser", "docking_port");
        laserHere.LegacyFreePower = true;
        var laserThere = Add(sector, "Laser B", sector.GetPosition(planet.Id) + new Vector2D(0, 20_000), "sail_laser", "docking_port");
        var sailer = Add(sector, "Sailer", laserHere.Position + new Vector2D(300, 0), "light_sail");
        var total = sector.ComputeMassLedger().TotalKg;
        Assert.Null(sector.SailBlocker(sailer, laserThere));
        Assert.True(sector.StartSail(sailer.Id, laserThere.Id).Done);
        Assert.True(sailer.Transit!.Sail);
        var hours = (sailer.Transit.ArriveTick - sector.Tick) * FixedStepClock.TickSeconds / 3600;
        Assert.InRange(hours, 2, 8);
        var json = SaveGameSerializer.ToJson(sector, player);
        Assert.Equal(json, SaveGameSerializer.ToJson(SaveGameSerializer.FromJson(json, Catalog).Sector, player));
        sector.FullDetailEverywhere = true; // a sail's trip runs its course even when watched
        Seconds(sector, hours * 3600 + 2);
        Assert.Null(sailer.Transit);
        Assert.Same(far, sector.StarAt(sailer.Position));
        Assert.True(sailer.Position.DistanceTo(laserThere.Position) < 2_000);
        Assert.Equal(total, sector.ComputeMassLedger().TotalKg);
    }

    [Fact]
    public void Too_many_robots_bring_unrest_warnings_and_an_uprising_that_can_be_settled()
    {
        var (sector, player, yard) = TestData.NewGame();
        sector.Options[WorldOptions.MachineUprising] = WorldAmount.Often;
        var me = sector.GetCraft(player);
        for (var i = 0; i < 30; i++) Add(sector, $"Drone {i}", me.Position + new Vector2D(2_000 + i * 200, 4_000), "robot_bay");
        Assert.True(sector.MachineExcess() > 20);
        sector.MachineUnrest = 99.99;
        Seconds(sector, 2);
        var rebels = sector.Rebels;
        Assert.NotEmpty(rebels);
        Assert.Contains(sector.Events, e => e.Text.StartsWith("Machine uprising"));
        Assert.False(sector.TryTransfer(rebels[0].Id, yard, "metal", 1).Done);
        var json = SaveGameSerializer.ToJson(sector, player);
        Assert.Equal(json, SaveGameSerializer.ToJson(SaveGameSerializer.FromJson(json, Catalog).Sector, player));

        me.Position = rebels[0].Position + new Vector2D(300, 0);
        Assert.True(sector.ResetRebel(player, rebels[0].Id).Done);
        Assert.False(rebels[0].Rebel);
        Assert.True(sector.FightRebels().Done);
        Assert.All(sector.Rebels, r => Assert.True(sector.IsEnemy(r)));

        // AI engineering V: no unrest at all; a robot race is immune.
        sector.DebugUnlockAllResearch();
        Assert.Equal(0, sector.UnrestFactor());
        var robots = Simulation.NewGame.Create(1, Catalog, TestData.StarterShip(), TestData.StarterShipyard(), race: Catalog.Races.Races.First(r => r.Id == "robotic")).Sector;
        Assert.True(robots.ImmuneToUprising);
        Assert.True(robots.IsTechUnlocked("ai_engineering_5"));
    }
}
