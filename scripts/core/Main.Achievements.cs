using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using SpaceAutomationSandbox.Save;
using SpaceAutomationSandbox.Simulation;
using SpaceAutomationSandbox.UI;

namespace SpaceAutomationSandbox.Core;

/// <summary>
/// Achievements (#189): milestones reached in the game being played are earned for good, in <see cref="AchievementStore"/>, and sent on to
/// the platform (Steam, from #169). A banner slides in for each one newly earned. Runs with dev flags keep theirs for the run only, so tests
/// and screenshots never earn the player's.
/// </summary>
public partial class Main
{
    private const string AchievementsPath = "user://achievements.json";
    private const double BannerSeconds = 5;

    private AchievementStore _achievements = AchievementStore.InMemory();

    /// <summary>Steam, once it's hooked up (#169); null until then.</summary>
    private IAchievementPlatform? _platform;

    /// <summary>The game last looked at: a new or loaded one is caught up quietly (what it had already reached earns no banner).</summary>
    private SectorState? _achievementsSector;

    private readonly Queue<string> _bannerQueue = new();
    private PanelContainer? _banner;
    private double _bannerLeft;

    public AchievementStore Achievements => _achievements;

    private void LoadAchievements()
    {
        var dev = OS.GetCmdlineUserArgs().Length > 0;
        _achievements = dev ? AchievementStore.InMemory() : AchievementStore.Load(ProjectSettings.GlobalizePath(AchievementsPath));
        if (OS.GetCmdlineUserArgs().FirstOrDefault(a => a.StartsWith("--earned=")) is { } earned) // dev: these already earned, for screenshots
            _achievements.Earn(earned["--earned=".Length..].Split(','), 0);
    }

    /// <summary>Each frame: milestones reached since are earned; the banner shows each new one in turn.</summary>
    private void WatchAchievements(double delta)
    {
        if (!InMenu)
        {
            var quiet = !ReferenceEquals(_achievementsSector, _sector);
            _achievementsSector = _sector;
            var reached = _sector.MilestonesReached.Keys.Where(id => Milestones.All.Any(m => m.Id == id));
            var fresh = _achievements.Earn(reached, DateTimeOffset.UtcNow.ToUnixTimeSeconds());
            foreach (var id in fresh)
                if (!quiet && _settings.Shows("screen.achievements")) _bannerQueue.Enqueue(id);
            if (_platform is { } platform && (quiet || fresh.Count > 0)) // Steam catches up with anything earned before it was there
                foreach (var id in _achievements.Earned.Keys) platform.Unlock(AchievementStore.SteamName(id));
        }
        if (_banner is { } banner)
        {
            _bannerLeft -= delta;
            banner.Position = new Vector2((GetViewportRect().Size.X / _uiRoot.Scale.X - banner.Size.X) / 2, 80); // centred under the toolbar
            banner.Modulate = new Color(1, 1, 1, (float)Math.Clamp(Math.Min(_bannerLeft, BannerSeconds - _bannerLeft) * 3, 0, 1));
            if (_bannerLeft > 0) return;
            banner.QueueFree();
            _banner = null;
        }
        if (_bannerQueue.Count == 0) return;
        var shown = _bannerQueue.Dequeue();
        if (Milestones.All.FirstOrDefault(m => m.Id == shown) is { } next) ShowBanner(next);
    }

    private void ShowBanner(Milestone milestone)
    {
        var panel = new PanelContainer { MouseFilter = Control.MouseFilterEnum.Ignore, Modulate = new Color(1, 1, 1, 0) };
        var style = new StyleBoxFlat { BgColor = new Color(0.05f, 0.1f, 0.16f, 0.92f), ContentMarginLeft = 10, ContentMarginRight = 16, ContentMarginTop = 8, ContentMarginBottom = 8 };
        style.SetBorderWidthAll(2);
        style.BorderColor = new Color(0.91f, 0.72f, 0.29f);
        style.SetCornerRadiusAll(6);
        panel.AddThemeStyleboxOverride("panel", style);
        var row = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        row.AddThemeConstantOverride("separation", 12);
        panel.AddChild(row);
        row.AddChild(new TextureRect
        {
            Texture = UiIcons.Achievement(milestone.Id, true) ?? UiIcons.Get("milestones"), CustomMinimumSize = new Vector2(64, 64), ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered, TextureFilter = CanvasItem.TextureFilterEnum.Nearest, MouseFilter = Control.MouseFilterEnum.Ignore,
        });
        var text = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore, Alignment = BoxContainer.AlignmentMode.Center };
        row.AddChild(text);
        var heading = new Label { Text = "ACHIEVEMENT EARNED", Modulate = new Color(0.91f, 0.72f, 0.29f) };
        heading.AddThemeFontSizeOverride("font_size", 12);
        text.AddChild(heading);
        var title = new Label { Text = milestone.Title };
        title.AddThemeFontSizeOverride("font_size", 20);
        text.AddChild(title);
        text.AddChild(new Label { Text = milestone.Hint, Modulate = new Color(1, 1, 1, 0.7f) });
        _uiRoot.AddChild(panel);
        _banner = panel;
        _bannerLeft = BannerSeconds;
    }
}
