using System.Collections.Generic;
using System.Linq;
using SpaceAutomationSandbox.Construction;
using SpaceAutomationSandbox.Save;
using Xunit;

namespace SpaceAutomationSandbox.Simulation.Tests;

/// <summary>Program choices (#154): targets picked when a ship is given a program.</summary>
public sealed class ProgramChoiceTests
{
    private static readonly PartCatalog Catalog = TestData.Catalog();
    private static readonly MaterialCatalog Materials = TestData.Materials();
    private const int Second = FixedStepClock.TicksPerSecond;

    private static readonly ProgramChoice Destination = new() { Id = 1, Name = "Destination", Kind = ChoiceKind.Station };
    private static readonly ProgramChoice Cargo = new() { Id = 2, Name = "Cargo", Kind = ChoiceKind.Material };

    /// <summary>"Dock at [Destination], unload [Cargo] there, wait": one program for any station and any good.</summary>
    private static readonly List<ProgramStep> Deliver = new()
    {
        new() { Id = 1, Kind = StepKind.Dock, StationChoice = 1 },
        new() { Id = 2, Kind = StepKind.Unload, StationChoice = 1, MaterialChoice = 2, UntilDone = true,
                OnlyIf = new() { Tests = new() { new() { Kind = TestKind.CargoTonnes, MaterialChoice = 2, Value = 0.5 } } } },
        new() { Id = 3, Kind = StepKind.Wait, Seconds = 80_000 },
    };

    [Fact]
    public void A_program_checks_its_choices_and_how_steps_use_them()
    {
        Assert.Null(JobProgram.Problem("Deliver", Deliver, Materials, new[] { Destination, Cargo }));
        Assert.Contains("isn't there", JobProgram.Problem("Deliver", Deliver, Materials, new[] { Destination }));
        Assert.Contains("wrong kind", JobProgram.Problem("Deliver", Deliver, Materials, new[] { Destination, Cargo with { Kind = ChoiceKind.Body } }));
        Assert.Contains("same name", JobProgram.Problem("Deliver", Deliver, Materials, new[] { Destination, Cargo with { Name = "destination" } }));
        var five = Enumerable.Range(1, 5).Select(i => new ProgramChoice { Id = i, Name = $"C{i}" }).ToList();
        Assert.Contains("at most 4", JobProgram.Problem("Deliver", new List<ProgramStep> { Deliver[2] }, Materials, five));
    }

    [Fact]
    public void A_ship_must_pick_each_choice_and_its_picks_fill_in_the_steps()
    {
        var game = TestData.NewGame();
        var sector = game.Sector;
        var yard = sector.GetCraft(game.ShipyardId);
        var ship = sector.GetCraft(game.PlayerCraftId);
        Assert.True(sector.SaveProgram(0, "Deliver", Deliver, new[] { Destination, Cargo }, out var id).Done);
        Assert.Equal("Pick Destination.", sector.StartJob(ship.Id, new ProgramJob(id)).Message);
        Assert.Contains("isn't there", sector.StartJob(ship.Id, new ProgramJob(id) { Picks = new() { [1] = "99999", [2] = "metal" } }).Message);

        ship.Inventory.Add("metal", 3_000);
        var mass = sector.ComputeMassLedger().TotalKg;
        var stock = yard.Inventory["metal"];
        var started = sector.StartJob(ship.Id, new ProgramJob(id) { Picks = new() { [1] = yard.Id.Value.ToString(), [2] = "metal" } });
        Assert.True(started.Done, started.Message);
        for (var i = 0; i < 300 * Second && ship.Inventory["metal"] > 0; i++) sector.Step();
        Assert.Equal(yard.Id, ship.DockedToCraftId); // docked at the station picked
        Assert.Equal(0, ship.Inventory["metal"]); // and unloaded the good picked
        Assert.Equal(stock + 3_000, yard.Inventory["metal"]);
        Assert.Equal(mass, sector.ComputeMassLedger().TotalKg);
        Assert.Equal("Dock at [Destination]", sector.Describe(Deliver[0], new[] { Destination, Cargo }));
    }

    [Fact]
    public void Choices_and_picks_survive_saves_and_program_files()
    {
        var game = TestData.NewGame();
        var sector = game.Sector;
        var yard = sector.GetCraft(game.ShipyardId);
        var ship = sector.GetCraft(game.PlayerCraftId);
        Assert.True(sector.SaveProgram(0, "Deliver", Deliver, new[] { Destination, Cargo }, out var id).Done);
        Assert.True(sector.StartJob(ship.Id, new ProgramJob(id) { Picks = new() { [1] = yard.Id.Value.ToString(), [2] = "metal" } }).Done);
        var json = SaveGameSerializer.ToJson(sector, game.PlayerCraftId);
        var loaded = SaveGameSerializer.FromJson(json, Catalog).Sector;
        Assert.Equal(json, SaveGameSerializer.ToJson(loaded, game.PlayerCraftId));
        Assert.Equal(2, loaded.ProgramById(id)!.Choices.Count);
        Assert.Equal("metal", ((ProgramJob)loaded.GetCraft(ship.Id).Job!).Picks[2]);

        var file = sector.ProgramById(id)!.ToFile(_ => "", _ => "");
        var (name, steps, choices) = JobProgram.FromFileWithChoices(file, Materials, _ => 0, _ => 0);
        Assert.Equal("Deliver", name);
        Assert.Equal(new[] { "Destination", "Cargo" }, choices.Select(c => c.Name));
        Assert.Equal(1, steps[0].StationChoice);
    }
}
