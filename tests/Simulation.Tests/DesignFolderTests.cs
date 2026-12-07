using System;
using System.IO;
using System.Linq;
using SpaceAutomationSandbox.Save;
using Xunit;

namespace SpaceAutomationSandbox.Simulation.Tests;

/// <summary>Each game keeps its own ship designs (#206), and can see every game's when asked.</summary>
public sealed class DesignFolderTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "starjux_designs_" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    [Fact]
    public void A_game_sees_its_own_designs_and_every_games_only_when_asked()
    {
        Directory.CreateDirectory(_root);
        File.WriteAllText(Path.Combine(_root, "old_hauler.json"), "{}"); // from before designs had games
        DesignFolders.Save(_root, "aaa111", "The Borg", "miner", "{}");
        DesignFolders.Save(_root, "bbb222", "Second try", "miner", "{\"x\":1}");
        DesignFolders.Save(_root, "bbb222", "Second try", "tug", "{}");

        var mine = DesignFolders.List(_root, "aaa111", all: false);
        Assert.Equal(new[] { "miner" }, mine.Select(d => d.Id));
        Assert.Equal(("aaa111", "The Borg"), (mine[0].GameKey, mine[0].GameName));

        var all = DesignFolders.List(_root, "aaa111", all: true);
        Assert.Equal(new[] { "old_hauler", "miner", "miner", "tug" }, all.Select(d => d.Id));
        Assert.Equal(new[] { "", "aaa111", "bbb222", "bbb222" }, all.Select(d => d.GameKey));
        Assert.Equal("Second try", all[2].GameName);

        Assert.Equal(4, DesignFolders.List(_root, null, all: false).Count); // the title screen sees them all
        Assert.Empty(DesignFolders.List(_root, "ccc333", all: false)); // a new game starts with none of its own
    }

    [Fact]
    public void Saving_writes_into_this_games_folder_and_leaves_the_other_games_copy_alone()
    {
        DesignFolders.Save(_root, "aaa111", "The Borg", "miner", "{\"v\":1}");
        Assert.True(DesignFolders.Exists(_root, "aaa111", "miner"));
        Assert.False(DesignFolders.Exists(_root, "bbb222", "miner"));
        var copy = DesignFolders.Save(_root, "bbb222", "Second try", "miner", "{\"v\":2}"); // opened from the other game, saved here
        Assert.StartsWith(Path.Combine(_root, DesignFolders.GamesDir, "bbb222"), copy);
        Assert.Equal("{\"v\":1}", File.ReadAllText(DesignFolders.List(_root, "aaa111", false)[0].Path));
        Assert.Equal("{\"v\":2}", File.ReadAllText(copy));
        Assert.False(File.Exists(copy + ".tmp"));
    }

    [Fact]
    public void Keys_are_safe_folder_names_and_an_old_games_is_the_same_each_load()
    {
        var key = DesignFolders.NewKey();
        Assert.True(DesignFolders.ValidKey(key));
        Assert.NotEqual(key, DesignFolders.NewKey());
        Assert.Equal(DesignFolders.KeyFor(42, "The Borg"), DesignFolders.KeyFor(42, "The Borg"));
        Assert.NotEqual(DesignFolders.KeyFor(42, "The Borg"), DesignFolders.KeyFor(42, "New game"));
        Assert.True(DesignFolders.ValidKey(DesignFolders.KeyFor(42, "The Borg")));
        Assert.False(DesignFolders.ValidKey("../escape"));
        Assert.Equal(_root, DesignFolders.FolderOf(_root, "../escape")); // never outside the designs folder
    }

    [Fact]
    public void A_save_header_keeps_its_games_key()
    {
        var game = TestData.NewGame();
        var header = new SaveHeader("Slot", "2026-12-06T00:00:00Z", 10, 5, 42, "The Borg", GameKey: "aaa111");
        var json = SaveGameSerializer.ToJson(game.Sector, game.PlayerCraftId, header);
        Assert.Equal("aaa111", SaveGameSerializer.FromJson(json, TestData.Catalog()).Header!.GameKey);
        var old = SaveGameSerializer.ToJson(game.Sector, game.PlayerCraftId, header with { GameKey = "" });
        Assert.Equal("", SaveGameSerializer.FromJson(old, TestData.Catalog()).Header!.GameKey);
    }
}
