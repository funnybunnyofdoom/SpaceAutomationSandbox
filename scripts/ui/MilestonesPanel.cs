using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using SpaceAutomationSandbox.Core;
using SpaceAutomationSandbox.Save;
using SpaceAutomationSandbox.Simulation;

namespace SpaceAutomationSandbox.UI;

/// <summary>Milestones (#38) as badges (#104): what the player has reached, and when, and what's left to try. Each is an achievement too (#189):
/// one earned in another game shows gold-edged, its badge in colour.</summary>
public partial class MilestonesPanel : PanelContainer
{
    private const double RefreshSeconds = 1;

    private readonly Func<SectorState> _sector;
    private readonly Func<AchievementStore> _achievements;
    private readonly List<(Milestone Milestone, PanelContainer Badge, StyleBoxFlat Style, Label When, TextureRect Icon)> _badges = new();
    private readonly InfoList _count = new();
    private double _sinceRefresh;

    public MilestonesPanel(Func<SectorState> sector, Func<AchievementStore> achievements)
    {
        _sector = sector;
        _achievements = achievements;
        SetAnchorsPreset(LayoutPreset.RightWide);
        OffsetLeft = -452;
        OffsetRight = -12;
        OffsetTop = 12;
        OffsetBottom = -12;
        var scroll = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        AddChild(scroll);
        var box = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        box.AddThemeConstantOverride("separation", 6);
        scroll.AddChild(box);
        var title = new Label { MouseFilter = MouseFilterEnum.Pass, TooltipText = "Nothing here ends the game: they're things to try." };
        InputActions.TitleWithKey(title, "MILESTONES", InputActions.Milestones);
        title.AddThemeFontSizeOverride("font_size", 18);
        box.AddChild(title);
        box.AddChild(_count);
        var grid = new GridContainer { Columns = 3 };
        grid.AddThemeConstantOverride("h_separation", 5);
        grid.AddThemeConstantOverride("v_separation", 5);
        box.AddChild(grid);
        foreach (var milestone in Milestones.All)
        {
            var style = new StyleBoxFlat { BgColor = new Color(0, 0, 0, 0.3f), ContentMarginLeft = 5, ContentMarginRight = 5, ContentMarginTop = 6, ContentMarginBottom = 5 };
            style.SetBorderWidthAll(1);
            style.SetCornerRadiusAll(4);
            var badge = new PanelContainer { CustomMinimumSize = new Vector2(132, 128), TooltipText = $"{milestone.Title}\n{milestone.Hint}" };
            badge.AddThemeStyleboxOverride("panel", style);
            var inside = new VBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
            inside.AddThemeConstantOverride("separation", 2);
            badge.AddChild(inside);
            var icon = UiTheme.Icon("milestones", 64);
            icon.SizeFlagsHorizontal = SizeFlags.ShrinkCenter;
            inside.AddChild(icon);
            inside.AddChild(Text(milestone.Title, 14));
            var when = Text("", 12);
            when.Modulate = new Color(1, 1, 1, 0.7f);
            inside.AddChild(when);
            grid.AddChild(badge);
            _badges.Add((milestone, badge, style, when, icon));
        }
    }

    public MilestonesPanel() : this(() => new SectorState(0), AchievementStore.InMemory) { }

    private static Label Text(string text, int size)
    {
        var label = new Label
        {
            Text = text, HorizontalAlignment = HorizontalAlignment.Center, AutowrapMode = TextServer.AutowrapMode.WordSmart, MouseFilter = MouseFilterEnum.Ignore,
            CustomMinimumSize = new Vector2(120, 0),
        };
        label.AddThemeFontSizeOverride("font_size", size);
        return label;
    }

    public void Open()
    {
        Visible = true;
        Refresh();
    }

    public override void _Process(double delta)
    {
        if (!Visible) return;
        _sinceRefresh += delta;
        if (_sinceRefresh >= RefreshSeconds) Refresh();
    }

    private void Refresh()
    {
        _sinceRefresh = 0;
        var reached = _sector().MilestonesReached;
        var count = Milestones.All.Count(m => reached.ContainsKey(m.Id));
        var store = _achievements();
        var earned = Milestones.All.Count(m => store.Has(m.Id));
        _count.Set(new[]
        {
            new HudRow("milestones", $"{count} of {Milestones.All.Count} reached in this game", Severity.Normal, count / (double)Milestones.All.Count),
            new HudRow("favourite", $"{earned} of {Milestones.All.Count} achievements earned, in all your games", Severity.Muted, earned / (double)Milestones.All.Count,
                Tip: "An achievement is earned for good the first time its milestone is reached in any game"),
        });
        foreach (var (milestone, badge, style, when, icon) in _badges)
        {
            var done = reached.TryGetValue(milestone.Id, out var tick);
            var elsewhere = !done && store.Has(milestone.Id);
            var seconds = (long)(tick * FixedStepClock.TickSeconds);
            when.Text = !done ? elsewhere ? $"Earned in another game. {milestone.Hint}" : milestone.Hint
                : tick > 0 ? $"{seconds / 3600}:{seconds / 60 % 60:00}:{seconds % 60:00}" : "reached"; // a word or a time, not only the colour (#68)
            icon.Texture = UiIcons.Achievement(milestone.Id, done || elsewhere) ?? UiIcons.Get("milestones");
            badge.Modulate = new Color(1, 1, 1, done || elsewhere ? 1 : 0.5f);
            style.BorderColor = done ? UiTheme.Accent : elsewhere ? new Color(0.91f, 0.72f, 0.29f, 0.6f) : new Color(1, 1, 1, 0.15f);
            style.BgColor = done ? new Color(0.1f, 0.35f, 0.5f, 0.45f) : new Color(0, 0, 0, 0.3f);
        }
    }
}
