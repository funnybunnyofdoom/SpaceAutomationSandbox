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
    private readonly InfoList _goals = new();
    private readonly List<GoalPicture> _totem = new();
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
        InputActions.TitleWithKey(title, "GOALS AND MILESTONES", InputActions.Milestones);
        title.AddThemeFontSizeOverride("font_size", 18);
        box.AddChild(title);
        // #188: the Kardashev totem, each level filling with colour as you rise, and the long goals.
        var totem = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        totem.AddThemeConstantOverride("separation", 8);
        box.AddChild(totem);
        foreach (var (id, name, kw) in new[] { ("type_one", "Type I", "100 MW"), ("type_two", "Type II", "2 GW"), ("type_three", "Type III", "40 GW") })
        {
            var level = new VBoxContainer();
            level.AddThemeConstantOverride("separation", 2);
            var picture = new GoalPicture(id, 128) { TooltipText = $"Kardashev {name}: your civilization makes {kw} of power" };
            level.AddChild(picture);
            level.AddChild(Text($"{name}  ·  {kw}", 13));
            totem.AddChild(level);
            _totem.Add(picture);
        }
        box.AddChild(_goals);
        box.AddChild(UiTheme.Header("Milestones"));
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

    private void ShowGoals(SectorState s)
    {
        var k = s.Kardashev;
        for (var i = 0; i < _totem.Count; i++) _totem[i].SetFill(k - i);
        var rows = new List<HudRow>();
        var next = SectorState.TypeKW.FirstOrDefault(kw => kw > s.CivilizationKW);
        rows.Add(new HudRow("power", $"You make {Power(s.CivilizationKW)}: Type {k:0.00}{(next > 0 ? $"; Type {(int)Math.Floor(k) + 1} at {Power(next)}" : "")}", k >= 1 ? Severity.Good : Severity.Normal, k < 1 ? s.CivilizationKW / SectorState.TypeOneKW : k - Math.Floor(k),
            Tip: "The Kardashev scale: the power your civilization makes, from sunlight, heat, generators that have fuel, and megastructures. Each type is 20 times the last."));
        var (read, chapters) = s.PrecursorProgress;
        var found = s.MilestonesReached.ContainsKey("precursors");
        rows.Add(new HudRow("ruin", found ? "Uncover the precursors: done" : chapters == 0 || read == 0 && s.TrailSites.Count == 0 ? "Uncover the precursors: no trail yet" : $"Uncover the precursors: {read} of {chapters} chapters read",
            found ? Severity.Good : Severity.Normal, found ? 1 : chapters > 0 ? read / (double)chapters : 0, Tip: "Follow their trail from system to system, reading each site, to learn their engineering"));
        var (met, friendly) = s.Unity;
        var united = s.MilestonesReached.ContainsKey("united");
        rows.Add(new HudRow("laws", united ? "Unite the civilizations: done" : $"Unite the civilizations: {friendly} of {met} friendly{(met < SectorState.UniteAtLeast ? $" (meet at least {SectorState.UniteAtLeast})" : "")}",
            united ? Severity.Good : Severity.Normal, united ? 1 : friendly / (double)Math.Max(SectorState.UniteAtLeast, met), Tip: "Every civilization you've met friendly at once"));
        if (s.Scenario != Scenario.None)
        {
            var info = ScenarioInfo.Of(s.Scenario);
            var left = (s.ScenarioEndTick - s.Tick) * FixedStepClock.TickSeconds / 3600;
            rows.Add(new HudRow("goal", $"Scenario: {info.Name}" + (s.ScenarioEndTick == 0 ? "" : s.ScenarioOutcome switch
            {
                ScenarioOutcome.Won => ": won", ScenarioOutcome.TimeUp => ": time's up", _ => $": {info.Goal.ToLowerInvariant()}; {left:0.0} h left",
            }), s.ScenarioOutcome == ScenarioOutcome.Won ? Severity.Good : s.ScenarioOutcome == ScenarioOutcome.TimeUp ? Severity.Muted : Severity.Normal,
                s.ScenarioEndTick > 0 && s.ScenarioOutcome == ScenarioOutcome.None ? left / ScenarioInfo.Of(s.Scenario).Hours : null, Tip: info.Description));
        }
        _goals.Set(rows);
    }

    private static string Power(double kw) => kw >= 1e6 ? $"{kw / 1e6:0.##} GW" : kw >= 1e3 ? $"{kw / 1e3:0.#} MW" : $"{kw:0} kW";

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
        var s = _sector();
        ShowGoals(s);
        var reached = s.MilestonesReached;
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
