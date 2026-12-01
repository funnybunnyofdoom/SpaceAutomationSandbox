using System;
using System.Collections.Generic;
using Godot;
using SpaceAutomationSandbox.Simulation;

namespace SpaceAutomationSandbox.UI;

/// <summary>The world's options (#119): a button that says what differs from usual and opens them, closed at first, and a reset.</summary>
public partial class WorldOptionsBox : VBoxContainer
{
    private static readonly string[] Amounts = { "Off", "Rare", "Normal", "Often" };

    private readonly Button _header = new() { Alignment = HorizontalAlignment.Left, ToggleMode = true, ClipText = true, TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis };
    private readonly VBoxContainer _rows = new() { Visible = false };
    private readonly Button _reset = new() { Text = "Reset", TooltipText = "Back to the usual" };
    private readonly List<(WorldOption Option, OptionButton Choice)> _choices = new();
    private WorldOptions _options = WorldOptions.Usual();
    private SpinBox? _yearMin, _yearMax; // only on the New Game screen (#155)
    private OptionButton? _homeStock; // only on the New Game screen (#173)

    /// <summary>An option was changed.</summary>
    public event Action? Changed;

    public WorldOptionsBox() : this(true) { }

    /// <param name="beside">The descriptions stand beside the choices, not under them.</param>
    /// <param name="newGame">On the New Game screen: also what's only chosen when a world is made, the year's range (#155).</param>
    public WorldOptionsBox(bool beside, bool newGame = false)
    {
        AddThemeConstantOverride("separation", 6);
        _header.Toggled += open => { _rows.Visible = open; Show_(); };
        var top = new HBoxContainer();
        _header.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        top.AddChild(_header);
        top.AddChild(_reset);
        AddChild(top);
        AddChild(_rows);
        foreach (var option in WorldOptions.All)
        {
            var row = new HBoxContainer();
            row.AddThemeConstantOverride("separation", 10);
            _rows.AddChild(row);
            row.AddChild(new Label { Text = option.Name, CustomMinimumSize = new Vector2(150, 0) });
            var choice = new OptionButton { TooltipText = option.Description, CustomMinimumSize = new Vector2(110, 0), SizeFlagsVertical = SizeFlags.ShrinkBegin };
            foreach (var amount in Amounts) choice.AddItem(amount);
            choice.ItemSelected += i => { _options[option.Id] = (WorldAmount)(int)i; Show_(); Changed?.Invoke(); };
            row.AddChild(choice);
            (beside ? row : (Container)_rows).AddChild(new Label
            {
                Text = option.Description, ThemeTypeVariation = "HudText", AutowrapMode = TextServer.AutowrapMode.WordSmart, CustomMinimumSize = new Vector2(280, 0), SizeFlagsHorizontal = SizeFlags.ExpandFill, Modulate = new Color(1, 1, 1, 0.7f),
            });
            _choices.Add((option, choice));
        }
        if (newGame) // #155
        {
            var row = new HBoxContainer();
            row.AddThemeConstantOverride("separation", 10);
            _rows.AddChild(row);
            row.AddChild(new Label { Text = "Length of a year", CustomMinimumSize = new Vector2(150, 0) });
            SpinBox Hours(double value, string tip, Action<double> set)
            {
                var box = new SpinBox { MinValue = WorldOptions.YearHoursLowest, MaxValue = WorldOptions.YearHoursHighest, Step = 1, Value = value, Suffix = "h", TooltipText = tip, CustomMinimumSize = new Vector2(96, 0), SizeFlagsVertical = SizeFlags.ShrinkBegin };
                box.ValueChanged += v => { set(v); Show_(); Changed?.Invoke(); };
                return box;
            }
            row.AddChild(_yearMin = Hours(_options.YearMinHours, "The shortest year a seed can give", v => _options.YearMinHours = v));
            row.AddChild(new Label { Text = "to", SizeFlagsVertical = SizeFlags.ShrinkBegin });
            row.AddChild(_yearMax = Hours(_options.YearMaxHours, "The longest year a seed can give", v => _options.YearMaxHours = v));
            (beside ? row : (Container)_rows).AddChild(new Label
            {
                Text = "Hours of game time for Home to go once round its star; the seed picks a year in this range, and the stardate counts years. "
                       + "A shorter year means the home system's planets move faster, so neighbours drift apart and come back sooner; a longer one is calmer. "
                       + "Usual: 20 to 120 hours. Only chosen when the world is made.",
                ThemeTypeVariation = "HudText", AutowrapMode = TextServer.AutowrapMode.WordSmart, CustomMinimumSize = new Vector2(280, 0), SizeFlagsHorizontal = SizeFlags.ExpandFill, Modulate = new Color(1, 1, 1, 0.7f),
            });
        }
        if (newGame) // #173
        {
            var row = new HBoxContainer();
            row.AddThemeConstantOverride("separation", 10);
            _rows.AddChild(row);
            row.AddChild(new Label { Text = "Home's ore", CustomMinimumSize = new Vector2(150, 0) });
            _homeStock = new OptionButton { TooltipText = "Ore to mine on Home itself", CustomMinimumSize = new Vector2(110, 0), SizeFlagsVertical = SizeFlags.ShrinkBegin };
            foreach (var stock in Enum.GetNames<HomeStock>()) _homeStock.AddItem(stock);
            _homeStock.ItemSelected += i => { _options.HomeResources = (HomeStock)(int)i; Show_(); Changed?.Invoke(); };
            row.AddChild(_homeStock);
            var normal = SectorGenerator.HomeDepositsKg;
            (beside ? row : (Container)_rows).AddChild(new Label
            {
                Text = $"Deposits on Home to start with: iron ore, silicate, copper ore and ice (usual: {normal["iron_ore"] / 1000:0} t, {normal["silicate"] / 1000:0} t, {normal["copper_ore"] / 1000:0} t and {normal["ice"] / 1000:0} t). "
                       + "Small has half, Rich twice as much. Only the deposits can be mined: Home itself can't be dug away. Only chosen when the world is made.",
                ThemeTypeVariation = "HudText", AutowrapMode = TextServer.AutowrapMode.WordSmart, CustomMinimumSize = new Vector2(280, 0), SizeFlagsHorizontal = SizeFlags.ExpandFill, Modulate = new Color(1, 1, 1, 0.7f),
            });
        }
        _reset.Pressed += () =>
        {
            _options.ResetYear();
            foreach (var option in WorldOptions.All) _options[option.Id] = WorldAmount.Normal;
            Show_();
            Changed?.Invoke();
        };
    }

    /// <summary>Shows (and changes) these; closed again.</summary>
    public void Set(WorldOptions options)
    {
        _options = options;
        _header.SetPressedNoSignal(false);
        _rows.Visible = false;
        Show_();
    }

    /// <summary>Opens it (dev, and where there's nothing else to see).</summary>
    public void Expand()
    {
        _header.SetPressedNoSignal(true);
        _rows.Visible = true;
        Show_();
    }

    private void Show_()
    {
        _header.Text = $"{(_rows.Visible ? "▾" : "▸")}  Advanced: {_options.Summary()}";
        _reset.Disabled = _options.IsUsual;
        foreach (var (option, choice) in _choices) choice.Select((int)_options[option.Id]);
        _yearMin?.SetValueNoSignal(_options.YearMinHours);
        _yearMax?.SetValueNoSignal(_options.YearMaxHours);
        _homeStock?.Select((int)_options.HomeResources);
    }
}
