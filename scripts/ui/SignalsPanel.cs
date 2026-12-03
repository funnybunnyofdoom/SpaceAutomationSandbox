using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using SpaceAutomationSandbox.Construction;
using SpaceAutomationSandbox.Core;
using SpaceAutomationSandbox.Simulation;

namespace SpaceAutomationSandbox.UI;

/// <summary>
/// Signals (#187): what's raised now in each star system and by whom, a switch to raise or clear one by hand, and stations' rules. A tab
/// beside Job and Programs.
/// </summary>
public partial class SignalsPanel : PanelContainer
{
    private const double RefreshSeconds = 0.5;

    private static readonly (TestKind Kind, string Name, string Unit)[] RuleTests =
    {
        (TestKind.CargoTonnes, "its stock of", "t"), (TestKind.PowerPercent, "its battery", "%"), (TestKind.FuelTonnes, "its fuel", "t"),
        (TestKind.HealthPercent, "its health", "%"), (TestKind.StationFreePorts, "its free ports", ""),
    };

    private readonly Func<SectorState> _sector;
    private readonly Func<CraftState?> _pilot;
    private readonly MaterialCatalog? _materials;
    private readonly VBoxContainer _now = new(), _rules = new();
    private readonly LineEdit _handName, _ruleName;
    private readonly OptionButton _handStar, _ruleStation, _ruleTest, _ruleMaterial, _ruleBelow;
    private readonly SpinBox _ruleValue;
    private readonly Label _status;
    private readonly List<BodyId> _stars = new();
    private readonly List<uint> _stations = new();
    private readonly List<string> _materialIds = new();
    private string _key = "";
    private double _sinceRefresh;

    public event Action? JobsChosen;
    public event Action? ProgramsChosen;

    public SignalsPanel(Func<SectorState> sector, Func<CraftState?> pilot, MaterialCatalog? materials)
    {
        (_sector, _pilot, _materials) = (sector, pilot, materials);
        SetAnchorsPreset(LayoutPreset.RightWide);
        (OffsetLeft, OffsetRight, OffsetTop, OffsetBottom) = (-560, -12, 12, -12);
        var outer = new VBoxContainer();
        outer.AddThemeConstantOverride("separation", 6);
        AddChild(outer);
        var title = new Label { Text = "SIGNALS", ThemeTypeVariation = "SectionHeader" };
        title.AddThemeFontSizeOverride("font_size", 18);
        outer.AddChild(title);
        outer.AddChild(UiTabs.Row(("job", "Job", () => JobsChosen?.Invoke()), ("edit_program", "Programs", () => ProgramsChosen?.Invoke()), ("signal", "Signals", null)));
        outer.AddChild(Text("A signal is a name, on or off across a star system. Stations raise them by rules; programs raise and clear them, test them, wait for them and go to the station raising one."));
        var scroll = new ScrollContainer { SizeFlagsVertical = SizeFlags.ExpandFill, HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        outer.AddChild(scroll);
        var box = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        box.AddThemeConstantOverride("separation", 6);
        scroll.AddChild(box);

        box.AddChild(UiTheme.Header("On now"));
        box.AddChild(_now);

        box.AddChild(UiTheme.Header("By hand"));
        var hand = new HFlowContainer();
        box.AddChild(hand);
        hand.AddChild(_handName = new LineEdit { PlaceholderText = "signal", MaxLength = SectorState.MaxSignalName, CustomMinimumSize = new Vector2(170, 0) });
        hand.AddChild(new Label { Text = "in" });
        hand.AddChild(_handStar = new OptionButton { FocusMode = FocusModeEnum.None, CustomMinimumSize = new Vector2(150, 0), ClipText = true });
        hand.AddChild(Press("Raise", "Turns it on in that system until something clears it", () => Hand(true)));
        hand.AddChild(Press("Clear", "Turns off what programs and you raised (stations' rules raise theirs again while they hold)", () => Hand(false)));

        box.AddChild(UiTheme.Header("Stations' rules"));
        box.AddChild(_rules);
        var form = new HFlowContainer();
        box.AddChild(form);
        form.AddChild(_ruleStation = new OptionButton { FocusMode = FocusModeEnum.None, CustomMinimumSize = new Vector2(150, 0), ClipText = true });
        form.AddChild(new Label { Text = "raises" });
        form.AddChild(_ruleName = new LineEdit { PlaceholderText = "signal", MaxLength = SectorState.MaxSignalName, CustomMinimumSize = new Vector2(150, 0) });
        form.AddChild(new Label { Text = "while" });
        form.AddChild(_ruleTest = new OptionButton { FocusMode = FocusModeEnum.None });
        foreach (var (_, name, _) in RuleTests) _ruleTest.AddItem(name);
        _ruleTest.ItemSelected += _ => _ruleMaterial!.Visible = _ruleTest!.Selected == 0;
        form.AddChild(_ruleMaterial = new OptionButton { FocusMode = FocusModeEnum.None, CustomMinimumSize = new Vector2(130, 0), ClipText = true });
        foreach (var m in _materials?.Materials ?? Array.Empty<MaterialDefinition>())
        {
            _ruleMaterial.AddIconItem(UiIcons.Material(m.Id), m.Name);
            _materialIds.Add(m.Id);
        }
        form.AddChild(_ruleBelow = new OptionButton { FocusMode = FocusModeEnum.None });
        _ruleBelow.AddItem("is below");
        _ruleBelow.AddItem("is at least");
        form.AddChild(_ruleValue = new SpinBox { MinValue = 0, MaxValue = 1_000_000, Step = 0.5, Value = 20, CustomMinimumSize = new Vector2(100, 0) });
        form.AddChild(Press("Add rule", "The station raises the signal in its system while this holds, checked every second", AddRule));
        box.AddChild(_status = Text(""));
    }

    public SignalsPanel() : this(() => new SectorState(0), () => null, null) { }

    private static Button Press(string text, string tip, Action press)
    {
        var button = new Button { Text = text, TooltipText = tip, FocusMode = FocusModeEnum.None };
        button.Pressed += press;
        return button;
    }

    private static Label Text(string text) => new() { Text = text, ThemeTypeVariation = "HudText", AutowrapMode = TextServer.AutowrapMode.WordSmart, CustomMinimumSize = new Vector2(320, 0), Modulate = new Color(1, 1, 1, 0.8f) };

    public void Open()
    {
        Visible = true;
        var sector = _sector();
        // Systems: where you fly first, then the rest.
        var here = _pilot() is { } p ? sector.StarAt(p.Position)?.Id : null;
        _stars.Clear();
        _handStar.Clear();
        foreach (var star in sector.Stars.OrderBy(s => s.Id == here ? 0 : 1).ThenBy(s => s.Id.Value))
        {
            _handStar.AddItem(star.Name);
            _stars.Add(star.Id);
        }
        _stations.Clear();
        _ruleStation.Clear();
        _ruleStation.AddItem("(station)");
        _stations.Add(0);
        foreach (var c in sector.Crafts.Where(c => SectorState.IsPlayers(c) && !c.IsWreck && c.Stats.DockingPorts.Count > 0).OrderBy(c => c.Stats.TotalThrustN > 0).ThenBy(c => c.Name, StringComparer.OrdinalIgnoreCase))
        {
            _ruleStation.AddItem(c.Name);
            _stations.Add(c.Id.Value);
        }
        _ruleMaterial.Visible = _ruleTest.Selected <= 0;
        _key = "";
        Refresh();
    }

    public override void _Process(double delta)
    {
        if (!Visible) return;
        _sinceRefresh += delta;
        if (_sinceRefresh >= RefreshSeconds) Refresh();
    }

    private void Hand(bool on)
    {
        if (_handStar.Selected < 0) return;
        var result = _sector().SetSignal(_handName.Text, _stars[_handStar.Selected], on);
        Say(result.Message, result.Done);
        _key = "";
        Refresh();
    }

    private void AddRule()
    {
        if (_ruleStation.Selected <= 0) { Say("Choose a station.", false); return; }
        var kind = RuleTests[Math.Max(0, _ruleTest.Selected)].Kind;
        var test = new ProgramTest { Kind = kind, Material = kind == TestKind.CargoTonnes && _ruleMaterial.Selected >= 0 ? _materialIds[_ruleMaterial.Selected] : "", Below = _ruleBelow.Selected == 0, Value = _ruleValue.Value };
        var result = _sector().AddSignalRule(_stations[_ruleStation.Selected], _ruleName.Text, test);
        Say(result.Message, result.Done);
        _key = "";
        Refresh();
    }

    private void Say(string text, bool good)
    {
        _status.Text = text;
        _status.Modulate = good ? Colors.White : Palette.Warning;
    }

    private void Refresh()
    {
        _sinceRefresh = 0;
        var sector = _sector();
        var key = string.Join(";", sector.Signals.Select(s => $"{s.Name},{s.Star.Value},{s.Sender.Value},{s.Source}")) + "|" + string.Join(";", sector.SignalRules.Select(r => r.Id));
        if (key == _key) return;
        _key = key;
        foreach (var child in _now.GetChildren().Concat(_rules.GetChildren())) { child.GetParent().RemoveChild(child); child.QueueFree(); }

        if (sector.Signals.Count == 0) _now.AddChild(Text("No signals are on."));
        foreach (var system in sector.Signals.GroupBy(s => s.Star).OrderBy(g => g.Key.Value))
        {
            var star = sector.Bodies.FirstOrDefault(b => b.Id == system.Key);
            _now.AddChild(new Label { Text = $"{star?.Name ?? "?"} system", ThemeTypeVariation = "HudText", Modulate = UiTheme.Accent });
            foreach (var signal in system.GroupBy(s => s.Name.ToLowerInvariant()))
            {
                var row = new HBoxContainer();
                _now.AddChild(row);
                row.AddChild(UiTheme.Icon("signal"));
                var by = signal.Select(s => s.Source == SignalSource.Player ? "you" : sector.Crafts.FirstOrDefault(c => c.Id == s.Sender)?.Name ?? "?").Distinct();
                row.AddChild(new Label { Text = $"\"{signal.First().Name}\", raised by {string.Join(", ", by)}", ThemeTypeVariation = "HudText", SizeFlagsHorizontal = SizeFlags.ExpandFill, AutowrapMode = TextServer.AutowrapMode.WordSmart });
                if (signal.Any(s => s.Source != SignalSource.Rule))
                {
                    var (name, at) = (signal.First().Name, system.Key);
                    row.AddChild(Press("Clear", "Clears what programs and you raised", () => { var r = sector.SetSignal(name, at, false); Say(r.Message, r.Done); _key = ""; Refresh(); }));
                }
            }
        }

        if (sector.SignalRules.Count == 0) _rules.AddChild(Text("No rules yet. For example: Shipyard raises \"low on ice\" while its stock of ice is below 20 t."));
        foreach (var rule in sector.SignalRules)
        {
            var row = new HBoxContainer();
            _rules.AddChild(row);
            var station = sector.Crafts.FirstOrDefault(c => c.Id.Value == rule.StationId)?.Name ?? "?";
            row.AddChild(new Label { Text = $"{station} raises \"{rule.Name}\" while {sector.DescribeRule(rule)}", ThemeTypeVariation = "HudText", SizeFlagsHorizontal = SizeFlags.ExpandFill, AutowrapMode = TextServer.AutowrapMode.WordSmart });
            var id = rule.Id;
            row.AddChild(Press("×", "Removes this rule", () => { sector.RemoveSignalRule(id); _key = ""; Refresh(); }));
        }
    }
}
