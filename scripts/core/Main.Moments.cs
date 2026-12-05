using System.Collections.Generic;
using System.Linq;
using Godot;
using SpaceAutomationSandbox.Simulation;
using SpaceAutomationSandbox.UI;

namespace SpaceAutomationSandbox.Core;

/// <summary>
/// The long goals' moments (#188): when a Kardashev level, the precursors or a united galaxy is reached, or a timed scenario is won or out of
/// time, the game pauses and a card shows its picture; then you carry on. What a new or loaded game had already reached shows nothing.
/// </summary>
public partial class Main
{
    private static readonly (string Id, string Picture, string Title, string Text)[] Moments =
    {
        ("type_one", "type_one", "Your civilization is Type I", "You make 100 MW: a world's worth of power. The next level is a star's: 2 GW."),
        ("type_two", "type_two", "Your civilization is Type II", "You make 2 GW: a star's worth of power. The last level is a galaxy's: 40 GW."),
        ("type_three", "type_three", "Your civilization is Type III", "You make 40 GW: a galaxy's worth of power. There's no higher level; the galaxy is yours to shape."),
        ("precursors", "precursors", "The precursors uncovered", "You've followed their trail to its end and learned how they built. They moved their star; so can you."),
        ("united", "united", "One galaxy", "Every civilization you've met is your friend at once."),
    };

    private PanelContainer? _moment;
    private bool _pausedForMoment;
    private SectorState? _momentsSector;
    private readonly HashSet<string> _momentsSeen = new();
    private ScenarioOutcome _outcomeSeen;

    private bool MomentOpen => _moment is { Visible: true };

    /// <summary>Each frame: a goal newly reached shows its card (one at a time).</summary>
    private void WatchMoments()
    {
        if (InMenu || MomentOpen) return;
        if (!ReferenceEquals(_momentsSector, _sector))
        {
            _momentsSector = _sector;
            _momentsSeen.Clear();
            _momentsSeen.UnionWith(_sector.MilestonesReached.Keys);
            _outcomeSeen = _sector.ScenarioOutcome;
            return;
        }
        if (_sector.ScenarioOutcome != _outcomeSeen)
        {
            _outcomeSeen = _sector.ScenarioOutcome;
            var info = ScenarioInfo.Of(_sector.Scenario);
            var picture = _sector.Scenario == Scenario.TypeOne ? "type_one" : "type_three";
            if (_outcomeSeen == ScenarioOutcome.Won) ShowMoment(picture, $"Scenario won: {info.Name}", $"{info.Goal} with time to spare. The game goes on: carry on as you like.");
            else ShowMoment(picture, $"Time is up: {info.Name}", $"{info.Goal} wasn't done in {info.Hours:0} hours. There's no losing here: carry on as you like.");
            return;
        }
        foreach (var (id, picture, title, text) in Moments)
            if (_sector.MilestonesReached.ContainsKey(id) && _momentsSeen.Add(id)) { ShowMoment(picture, title, text); return; }
    }

    private void ShowMoment(string picture, string title, string text)
    {
        _pausedForMoment = !_warp.Paused;
        _warp.Paused = true;
        var panel = new PanelContainer { ProcessMode = ProcessModeEnum.Always };
        var style = new StyleBoxFlat { BgColor = new Color(0.03f, 0.06f, 0.11f, 0.96f), ContentMarginLeft = 28, ContentMarginRight = 28, ContentMarginTop = 22, ContentMarginBottom = 20 };
        style.SetBorderWidthAll(2);
        style.BorderColor = new Color(0.91f, 0.72f, 0.29f);
        style.SetCornerRadiusAll(8);
        panel.AddThemeStyleboxOverride("panel", style);
        var box = new VBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        box.AddThemeConstantOverride("separation", 12);
        panel.AddChild(box);
        var image = new GoalPicture(picture, 288) { SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter };
        image.SetFill(1);
        box.AddChild(image);
        var heading = new Label { Text = title, HorizontalAlignment = HorizontalAlignment.Center };
        heading.AddThemeFontSizeOverride("font_size", 28);
        heading.AddThemeColorOverride("font_color", new Color(0.98f, 0.85f, 0.5f));
        box.AddChild(heading);
        box.AddChild(new Label { Text = text, HorizontalAlignment = HorizontalAlignment.Center, AutowrapMode = TextServer.AutowrapMode.WordSmart, CustomMinimumSize = new Vector2(420, 0) });
        var go = new Button { Text = "Carry on", CustomMinimumSize = new Vector2(160, 40), SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter };
        go.Pressed += CloseMoment;
        box.AddChild(go);
        _uiRoot.AddChild(panel);
        _moment = panel;
        CentreMoment();
        go.CallDeferred(Control.MethodName.GrabFocus);
    }

    private void CentreMoment()
    {
        if (_moment is not { } panel) return;
        var view = GetViewportRect().Size / _uiRoot.Scale;
        panel.Position = ((view - panel.Size) / 2).Floor();
    }

    private void CloseMoment()
    {
        if (_moment is null) return;
        _moment.QueueFree();
        _moment = null;
        if (_pausedForMoment) _warp.Paused = false;
    }
}
