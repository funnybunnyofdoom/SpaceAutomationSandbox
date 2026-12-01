using System.Linq;
using SpaceAutomationSandbox.Save;
using Xunit;

namespace SpaceAutomationSandbox.Simulation.Tests;

/// <summary>Home's starter ore (#173): deposits on Home, as much as the new game's options say; Home itself can't be dug away.</summary>
public class HomeOreTests
{
    private static NewGameResult Game(HomeStock stock, ulong seed = 5)
    {
        var options = WorldOptions.Usual();
        options.HomeResources = stock;
        return NewGame.Create(seed, TestData.Catalog(), TestData.StarterShip(), TestData.StarterShipyard(), options: options);
    }

    private static CelestialBodyState Home(SectorState sector) => sector.Bodies.Single(b => b.Name == SectorGenerator.HomeName);

    [Fact]
    public void A_usual_new_game_has_ore_on_Home_but_Home_itself_cant_be_mined()
    {
        var home = Home(Game(HomeStock.Normal).Sector);
        Assert.True(home.IsMineable);
        Assert.True(home.DepositsOnly);
        Assert.False(home.IsDismantlable);
        Assert.Equal(0, home.BulkKg);
        Assert.Equal(new[] { "copper_ore", "ice", "iron_ore", "silicate" }, home.MineableMaterials);
        Assert.Equal(SectorGenerator.HomeDepositsKg, home.DepositsKg);
        Assert.Equal(0, home.Deposit("rock"));
        Assert.NotEmpty(home.Sites);
        Assert.Equal(home.DepositsKg.Values.Sum(), home.Sites.Sum(s => s.Deposits.Values.Sum()));
    }

    [Fact]
    public void The_option_picks_the_amount_and_None_is_as_before()
    {
        Assert.Equal(150_000, Home(Game(HomeStock.Small).Sector).DepositsKg["iron_ore"]);
        Assert.Equal(600_000, Home(Game(HomeStock.Rich).Sector).DepositsKg["iron_ore"]);
        var none = Home(Game(HomeStock.None).Sector);
        Assert.False(none.IsMineable);
        Assert.Empty(none.DepositsKg);
        Assert.Empty(none.Sites);
        // Without options (older games, the title's world) Home has none either.
        Assert.False(Home(TestData.NewGame().Sector).IsMineable);

        var options = WorldOptions.Usual();
        Assert.True(options.IsUsual);
        options.HomeResources = HomeStock.Rich;
        Assert.False(options.IsUsual);
        Assert.Contains("Home's ore: rich", options.Summary());
        Assert.Equal(HomeStock.Rich, options.Copy().HomeResources);
        options.ResetYear();
        Assert.Equal(HomeStock.Normal, options.HomeResources);
    }

    [Fact]
    public void Homes_ore_is_mined_like_any_and_the_mass_balances()
    {
        var game = Game(HomeStock.Normal);
        var sector = game.Sector;
        var home = Home(sector);
        sector.MarkSurveyed(home.Id);
        var design = TestData.StarterShip();
        var ship = new CraftState(sector.AllocateCraftId(), "Miner", design, design.ComputeStats(TestData.Catalog()), Vector2D.Zero, 0);
        sector.AddCraft(ship);
        var before = sector.ComputeMassLedger().TotalKg;
        TestData.LandAt(sector, ship, home);
        for (var i = 0; i < 20; i++) sector.Step();
        Assert.True(sector.TryAnchor(ship.Id).Done);
        sector.PilotCraftId = CraftId.None;
        var yard = sector.Crafts.First(c => c.IsShipyard);
        var started = sector.StartJob(ship.Id, new MiningJob(home.Id, "iron_ore", yard.Id, 1));
        Assert.True(started.Done, started.Message);
        for (var i = 0; i < 120 * FixedStepClock.TicksPerSecond; i++) sector.Step();
        Assert.True(home.DepositsKg["iron_ore"] < SectorGenerator.HomeDepositsKg["iron_ore"]);
        Assert.Equal(before, sector.ComputeMassLedger().TotalKg);
        Assert.Equal(0, sector.MineableSurveyed(home, "rock")); // no digging into Home itself
        Assert.Equal(0, sector.MineableAt(home, "rock", sector.SiteUnder(ship)!.CentreRad));
    }

    [Fact]
    public void It_is_saved()
    {
        var game = Game(HomeStock.Normal);
        var json = SaveGameSerializer.ToJson(game.Sector, game.PlayerCraftId);
        var loaded = SaveGameSerializer.FromJson(json, TestData.Catalog()).Sector;
        Assert.True(Home(loaded).DepositsOnly);
        Assert.False(Home(loaded).IsDismantlable);
        Assert.Equal(json, SaveGameSerializer.ToJson(loaded, game.PlayerCraftId));
    }
}
