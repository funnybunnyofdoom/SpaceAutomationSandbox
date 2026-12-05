using System;
using System.IO;
using System.Linq;
using SpaceAutomationSandbox.Save;
using Xunit;

namespace SpaceAutomationSandbox.Simulation.Tests;

/// <summary>Achievements (#189).</summary>
public sealed class AchievementTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "starjux-achievements-" + Guid.NewGuid().ToString("N"));
    private string FilePath => Path.Combine(_folder, "achievements.json");

    public void Dispose()
    {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
    }

    [Fact]
    public void Achievements_are_earned_once_and_kept_across_games()
    {
        var store = AchievementStore.Load(FilePath);
        Assert.Empty(store.Earned);
        Assert.Equal(new[] { "colony", "dyson" }, store.Earn(new[] { "colony", "dyson", "colony" }, 1000));
        Assert.Empty(store.Earn(new[] { "dyson" }, 2000)); // already earned: nothing new, its time kept
        Assert.Equal(new[] { "lifeboat" }, store.Earn(new[] { "dyson", "lifeboat" }, 3000));
        var again = AchievementStore.Load(FilePath);
        Assert.Equal(new[] { "colony", "dyson", "lifeboat" }, again.Earned.Keys);
        Assert.Equal(1000, again.Earned["dyson"]);
        Assert.True(again.Has("lifeboat"));
    }

    [Fact]
    public void A_store_for_a_dev_run_writes_nothing()
    {
        var store = AchievementStore.InMemory();
        Assert.Single(store.Earn(new[] { "colony" }, 1));
        Assert.True(store.Has("colony"));
        Assert.False(Directory.Exists(_folder));
    }

    [Fact]
    public void A_broken_file_is_kept_aside_and_the_store_starts_again()
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(FilePath, "{ not json");
        var store = AchievementStore.Load(FilePath);
        Assert.Empty(store.Earned);
        Assert.Equal("{ not json", File.ReadAllText(FilePath + ".broken"));
        store.Earn(new[] { "colony" }, 5);
        Assert.True(AchievementStore.Load(FilePath).Has("colony"));
    }

    [Fact]
    public void Every_milestone_is_an_achievement_with_badges_and_a_Steam_row()
    {
        var doc = TestData.Read("docs/13_ACHIEVEMENTS.md");
        Assert.Equal(Milestones.All.Count, Milestones.All.Select(m => m.Id).Distinct().Count());
        foreach (var milestone in Milestones.All)
        {
            Assert.Matches("^[a-z0-9_]+$", milestone.Id);
            Assert.Contains($"`{AchievementStore.SteamName(milestone.Id)}`", doc);
            Assert.True(TestData.Exists($"assets/art/achievements/{milestone.Id}.png"), $"{milestone.Id} has no badge");
            Assert.True(TestData.Exists($"assets/art/achievements/{milestone.Id}_locked.png"), $"{milestone.Id} has no locked badge");
            Assert.True(TestData.Exists($"art_source/pixelorama/achievements/{milestone.Id}.pxo"), $"{milestone.Id} has no badge source");
        }
        Assert.Equal("ACH_MOVED_STAR", AchievementStore.SteamName("moved_star"));
    }

    [Fact]
    public void The_later_feats_are_milestones_reached_from_the_game()
    {
        var sector = TestData.NewGame().Sector;
        sector.DebugUnlockAllResearch();
        var (entry, error) = sector.AddNanoBlock(1, new[] { "cargo", "cargo" }, "Twin hold");
        Assert.True(entry is not null, error);
        for (var i = 0; i < 2 * FixedStepClock.TicksPerSecond; i++) sector.Step();
        Assert.Contains("nano_block", sector.MilestonesReached.Keys);
        Assert.DoesNotContain("dyson", sector.MilestonesReached.Keys);
    }
}
