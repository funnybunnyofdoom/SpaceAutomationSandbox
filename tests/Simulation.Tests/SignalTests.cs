using System.Linq;
using SpaceAutomationSandbox.Save;
using Xunit;

namespace SpaceAutomationSandbox.Simulation.Tests;

/// <summary>Signals between craft and stations (#187).</summary>
public sealed class SignalTests
{
    private static void Seconds(SectorState sector, double seconds, System.Func<bool>? until = null)
    {
        for (var i = 0; i < seconds * FixedStepClock.TicksPerSecond && until?.Invoke() != true; i++) sector.Step();
    }

    private static ProgramStep Stay(int id) => new() { Id = id, Kind = StepKind.Wait, Seconds = 3600 };

    [Fact]
    public void A_stations_rule_raises_a_signal_and_a_program_goes_where_it_is_raised()
    {
        var game = TestData.NewGame();
        var (sector, ship, yard) = (game.Sector, game.Sector.GetCraft(game.PlayerCraftId), game.Sector.GetCraft(game.ShipyardId));
        ship.Inventory.Add("fuel", 150);
        var home = sector.StarOf(SectorGenerator.HomePlanet(sector).Id)!.Id;

        // Dock at whichever station says "need metal"; nobody does yet.
        var saved = sector.SaveProgram(0, "Answer", new[] { new ProgramStep { Id = 1, Kind = StepKind.Dock, SignalStation = "need metal" }, Stay(2) }, out var id);
        Assert.True(saved.Done, saved.Message);
        Assert.True(sector.StartJob(ship.Id, new ProgramJob(id)).Done);
        Seconds(sector, 3);
        Assert.Contains("no station of yours here is raising \"need metal\"", ship.Job!.Status);

        var metal = yard.Inventory["metal"] / 1000.0;
        Assert.True(sector.AddSignalRule(yard.Id.Value, "Need metal", new ProgramTest { Kind = TestKind.CargoTonnes, Material = "metal", Below = true, Value = metal + 1 }).Done);
        Assert.True(sector.IsSignalOn("need metal", home)); // names are the same whatever the case
        Seconds(sector, 400, () => ship.IsDocked);
        Assert.True(ship.IsDocked && ship.DockedToCraftId == yard.Id, ship.Job!.Status);

        yard.Inventory.Add("metal", 2_000);
        Seconds(sector, 1);
        Assert.False(sector.IsSignalOn("need metal", home)); // the rule no longer holds

        var json = SaveGameSerializer.ToJson(sector, ship.Id);
        Assert.Contains("signalRules", json);
        Assert.Equal(json, SaveGameSerializer.ToJson(SaveGameSerializer.FromJson(json, TestData.Catalog()).Sector, ship.Id));
    }

    [Fact]
    public void Programs_and_the_player_raise_and_clear_signals_that_programs_wait_for()
    {
        var game = TestData.NewGame();
        var (sector, ship) = (game.Sector, game.Sector.GetCraft(game.PlayerCraftId));
        var home = sector.StarOf(SectorGenerator.HomePlanet(sector).Id)!.Id;
        var go = new ProgramCondition { Tests = new() { new ProgramTest { Kind = TestKind.Signal, Signal = "go" } } };
        var saved = sector.SaveProgram(0, "Waits", new[]
        {
            new ProgramStep { Id = 1, Kind = StepKind.Wait, Until = go },
            new ProgramStep { Id = 2, Kind = StepKind.Signal, Text = "done" },
            new ProgramStep { Id = 3, Kind = StepKind.Signal, Text = "go", Off = true },
            Stay(4),
        }, out var id);
        Assert.True(saved.Done, saved.Message);
        Assert.True(sector.StartJob(ship.Id, new ProgramJob(id)).Done);
        Seconds(sector, 5);
        Assert.False(sector.IsSignalOn("done", home));

        Assert.True(sector.SetSignal("go", home, true).Done);
        Seconds(sector, 10);
        Assert.True(sector.IsSignalOn("done", home));
        Assert.False(sector.IsSignalOn("go", home)); // the program cleared it
        Assert.Equal(SignalSource.Program, sector.Signals.Single(s => s.Name == "done").Source);
        Assert.Equal("\"go\" is on", sector.Describe(go));

        Assert.True(sector.SetSignal("done", home, false).Done);
        Assert.Empty(sector.Signals);
        Assert.False(sector.SetSignal("", home, true).Done);
    }
}
