using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using SpaceAutomationSandbox.Construction;
using SpaceAutomationSandbox.Core;
using SpaceAutomationSandbox.Simulation;

namespace SpaceAutomationSandbox.UI;

/// <summary>
/// Production statistics (#186; the creator's choices: its own panel on the top bar; 10 minutes, 1, 10 and 50 hours of game time; every
/// change). A graph of one material made and used over the chosen span, and every material with its rates, busiest first; a click on a
/// row shows it in the graph.
/// </summary>
public partial class StatisticsPanel : PanelContainer
{
    private const double RefreshSeconds = 0.5;
    private static readonly string[] SpanNames = { "10 min", "1 h", "10 h", "50 h" };

    private readonly Func<SectorState> _sector;
    private readonly MaterialCatalog? _materials;
    private readonly VBoxContainer _rows = new() { SizeFlagsHorizontal = SizeFlags.ExpandFill };
    private readonly Graph _graph = new();
    private readonly Label _graphTitle;
    private int _span = 1;
    private string _chosen = "";
    private string _key = "";
    private double _sinceRefresh;

    public StatisticsPanel(Func<SectorState> sector, MaterialCatalog? materials)
    {
        (_sector, _materials) = (sector, materials);
        SetAnchorsPreset(LayoutPreset.RightWide);
        OffsetLeft = -500;
        OffsetRight = -12;
        OffsetTop = 12;
        OffsetBottom = -12;
        var outer = new VBoxContainer();
        outer.AddThemeConstantOverride("separation", 6);
        AddChild(outer);
        var title = new Label { MouseFilter = MouseFilterEnum.Pass, TooltipText = "What your craft and swarms make and use, from any cause.\nMoving cargo between your own craft isn't counted." };
        InputActions.TitleWithKey(title, "STATISTICS", InputActions.Statistics);
        title.AddThemeFontSizeOverride("font_size", 18);
        outer.AddChild(title);
        var spans = new HBoxContainer();
        outer.AddChild(spans);
        var group = new ButtonGroup();
        for (var i = 0; i < SpanNames.Length; i++)
        {
            var index = i;
            var button = new Button { Text = SpanNames[i], ToggleMode = true, ButtonGroup = group, ButtonPressed = i == _span, FocusMode = FocusModeEnum.None, TooltipText = $"The last {SpanNames[i]} of game time" };
            button.Pressed += () => { _span = index; _key = ""; Refresh(); };
            spans.AddChild(button);
        }
        outer.AddChild(_graphTitle = UiTheme.Header(""));
        outer.AddChild(_graph);
        var scroll = new ScrollContainer { SizeFlagsVertical = SizeFlags.ExpandFill, HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        outer.AddChild(scroll);
        _rows.AddThemeConstantOverride("separation", 2);
        scroll.AddChild(_rows);
    }

    public StatisticsPanel() : this(() => new SectorState(0), null) { }

    public void Open()
    {
        Visible = true;
        _key = "";
        Refresh();
    }

    public override void _Process(double delta)
    {
        if (!Visible) return;
        _sinceRefresh += delta;
        if (_sinceRefresh >= RefreshSeconds) Refresh();
    }

    /// <summary>Per minute for the short spans, per hour for the long ones.</summary>
    private bool PerHour => _span >= 2;

    private void Refresh()
    {
        _sinceRefresh = 0;
        var history = _sector().Stats.Histories[_span];
        var buckets = history.Buckets.ToList();
        var spanMinutes = buckets.Count * history.BucketTicks * FixedStepClock.TickSeconds / 60;
        var per = PerHour ? spanMinutes / 60 : spanMinutes;
        var totals = new SortedDictionary<string, (long Made, long Used)>(StringComparer.Ordinal);
        foreach (var bucket in buckets)
        {
            foreach (var (m, kg) in bucket.MadeKg) totals[m] = (totals.GetValueOrDefault(m).Made + kg, totals.GetValueOrDefault(m).Used);
            foreach (var (m, kg) in bucket.UsedKg) totals[m] = (totals.GetValueOrDefault(m).Made, totals.GetValueOrDefault(m).Used + kg);
        }
        var order = totals.OrderByDescending(t => t.Value.Made + t.Value.Used).ThenBy(t => t.Key, StringComparer.Ordinal).ToList();
        if (!totals.ContainsKey(_chosen)) _chosen = order.FirstOrDefault().Key ?? "";

        // The graph: the chosen material, bucket by bucket.
        var bucketPer = history.BucketTicks * FixedStepClock.TickSeconds / (PerHour ? 3600 : 60);
        _graph.Set(buckets.Select(b => (b.MadeKg.GetValueOrDefault(_chosen) / bucketPer, b.UsedKg.GetValueOrDefault(_chosen) / bucketPer)).ToList(), PerHour ? "/h" : "/min", SpanNames[_span]);
        _graphTitle.Text = _chosen.Length == 0 ? "Nothing made or used yet" : $"{Name(_chosen)}, {(PerHour ? "per hour" : "per minute")}";

        var key = $"{_span}|{_chosen}|" + string.Join(";", order.Select(o => $"{o.Key},{o.Value.Made},{o.Value.Used}"));
        if (key == _key) return;
        _key = key;
        foreach (var child in _rows.GetChildren()) { _rows.RemoveChild(child); child.QueueFree(); }
        if (order.Count == 0)
        {
            _rows.AddChild(new Label { Text = "Nothing made or used in this span. Mining, refining, building, burning fuel, eating and trading all count.", ThemeTypeVariation = "HudText", AutowrapMode = TextServer.AutowrapMode.WordSmart, CustomMinimumSize = new Vector2(300, 0) });
            return;
        }
        var head = Row("", "Material", "made", "used", "net", Colors.White, false);
        head.Modulate = new Color(1, 1, 1, 0.6f);
        _rows.AddChild(head);
        foreach (var (material, (made, used)) in order)
        {
            var net = (made - used) / per;
            var row = Row($"mat_{material}", Name(material), Rate(made / per), Rate(used / per), Math.Abs(net) < 0.005 ? "0" : (net > 0 ? "+" : "−") + Rate(Math.Abs(net)),
                net > 0 ? Palette.Good : net < 0 ? Palette.Warning : Colors.White, material == _chosen);
            var id = material;
            row.MouseFilter = MouseFilterEnum.Stop;
            row.MouseDefaultCursorShape = CursorShape.PointingHand;
            row.TooltipText = "Show it in the graph";
            row.GuiInput += e => { if (e is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left }) { _chosen = id; _key = ""; Refresh(); } };
            _rows.AddChild(row);
        }
    }

    private string Name(string material) => _materials?.Contains(material) == true ? _materials.Get(material).Name : material;

    private static string Rate(double kg) => kg >= 10_000 ? $"{kg / 1000:N0} t" : kg >= 1000 ? $"{kg / 1000:0.#} t" : kg >= 10 ? $"{kg:0} kg" : $"{kg:0.##} kg";

    private static PanelContainer Row(string icon, string name, string made, string used, string net, Color netColor, bool chosen)
    {
        var row = new PanelContainer();
        var back = new StyleBoxFlat { BgColor = chosen ? new Color(UiTheme.Accent, 0.16f) : new Color(1, 1, 1, 0.03f), ContentMarginLeft = 6, ContentMarginRight = 6, ContentMarginTop = 2, ContentMarginBottom = 2 };
        row.AddThemeStyleboxOverride("panel", back);
        var box = new HBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        box.AddThemeConstantOverride("separation", 8);
        row.AddChild(box);
        if (icon.Length > 0) box.AddChild(UiTheme.Icon(icon));
        else box.AddChild(new Control { CustomMinimumSize = new Vector2(16, 16), MouseFilter = MouseFilterEnum.Ignore });
        Label Cell(string text, float width, Color color, bool expand = false) => new()
        {
            Text = text, ThemeTypeVariation = "HudText", CustomMinimumSize = new Vector2(width, 0), ClipText = true, Modulate = color, MouseFilter = MouseFilterEnum.Ignore,
            SizeFlagsHorizontal = expand ? SizeFlags.ExpandFill : SizeFlags.ShrinkBegin, HorizontalAlignment = expand ? HorizontalAlignment.Left : HorizontalAlignment.Right,
        };
        box.AddChild(Cell(name, 120, Colors.White, true));
        box.AddChild(Cell(made, 80, Palette.Good));
        box.AddChild(Cell(used, 80, Palette.Warning));
        box.AddChild(Cell(net, 84, netColor));
        return row;
    }

    /// <summary>Made and used over the span, bucket by bucket, with the scale written on it.</summary>
    private sealed partial class Graph : Control
    {
        private List<(double Made, double Used)> _points = new();
        private string _unit = "", _span = "";

        public Graph()
        {
            CustomMinimumSize = new Vector2(0, 130);
            SizeFlagsHorizontal = SizeFlags.ExpandFill;
        }

        public void Set(List<(double Made, double Used)> points, string unit, string span)
        {
            (_points, _unit, _span) = (points, unit, span);
            QueueRedraw();
        }

        public override void _Draw()
        {
            var size = GetThemeFontSize("font_size", "HudText");
            var font = GetThemeDefaultFont();
            DrawRect(new Rect2(Vector2.Zero, Size), new Color(0, 0, 0, 0.45f));
            DrawRect(new Rect2(Vector2.Zero, Size), new Color(UiTheme.Edge, 0.35f), filled: false);
            var top = size + 8f;
            var height = Size.Y - top - size - 8;
            var most = _points.Count == 0 ? 1 : Math.Max(1e-9, _points.Max(p => Math.Max(p.Made, p.Used)));
            Vector2 At(int i, double v) => new(Size.X * i / Math.Max(1, _points.Count - 1f), top + height * (1 - (float)Math.Clamp(v / most, 0, 1)));
            for (var g = 1; g < 4; g++) DrawLine(new Vector2(0, top + height * g / 4), new Vector2(Size.X, top + height * g / 4), new Color(UiTheme.Edge, 0.15f));
            if (_points.Count > 1)
            {
                DrawPolyline(_points.Select((p, i) => At(i, p.Made)).ToArray(), Palette.Good, 2);
                DrawPolyline(_points.Select((p, i) => At(i, p.Used)).ToArray(), Palette.Warning, 2);
            }
            var x = 6f; // named, not only coloured (#68)
            foreach (var (text, color) in new[] { ("made", Palette.Good), ("used", Palette.Warning) })
            {
                DrawRect(new Rect2(x, 6 + size * 0.35f, 12, 3), color);
                DrawString(font, new Vector2(x + 16, 4 + font.GetAscent(size)), text, HorizontalAlignment.Left, -1, size, Colors.White);
                x += 28 + font.GetStringSize(text, HorizontalAlignment.Left, -1, size).X;
            }
            var mostText = most >= 1000 ? $"{most / 1000:0.#} t" : $"{most:0} kg";
            DrawString(font, new Vector2(0, 4 + font.GetAscent(size)), $"top: {mostText}{_unit}", HorizontalAlignment.Right, Size.X - 6, size, UiTheme.Of(Severity.Muted));
            DrawString(font, new Vector2(6, Size.Y - 4), $"{_span} ago", HorizontalAlignment.Left, -1, size, UiTheme.Of(Severity.Muted));
            DrawString(font, new Vector2(0, Size.Y - 4), "now", HorizontalAlignment.Right, Size.X - 6, size, UiTheme.Of(Severity.Muted));
        }
    }
}
