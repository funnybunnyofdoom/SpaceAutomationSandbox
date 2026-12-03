using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using SpaceAutomationSandbox.Core;

namespace SpaceAutomationSandbox.UI;

/// <summary>
/// Settings (F2): window mode, windowed size and interface scale (#52), and sound (#64): a volume and
/// mute for each bus, and muting while the window is in the background. Changes apply at once and are
/// saved to <see cref="GameSettings.FilePath"/> (not the game save).
/// </summary>
public partial class SettingsPanel : PanelContainer
{
    private readonly GameSettings _settings;
    private readonly Action _changed;
    private OptionButton _mode = null!, _size = null!, _scale = null!;
    private Label _info = null!;
    private readonly Dictionary<string, (HSlider Slider, CheckBox Mute, Label Value)> _audio = new();
    private CheckBox _captions = null!;
    private OptionButton _effects = null!;
    private CheckBox _muteUnfocused = null!;
    private CheckBox _recap = null!;
    private OptionButton _autosave = null!;
    private OptionButton _textSize = null!;
    private CheckBox _colorblind = null!;
    private CheckBox _menuBar = null!, _nextEnemy = null!;
    private readonly Dictionary<string, CheckBox> _shows = new(); // #203
    private TabContainer _tabs = null!;

    /// <summary>Opens on a tab: 0 general, then the game screen, system map and galaxy view.</summary>
    public void ShowTab(int tab) => _tabs.CurrentTab = Math.Clamp(tab, 0, _tabs.GetTabCount() - 1);
    private List<Vector2I> _sizes = new();
    private bool _updating;

    public SettingsPanel(GameSettings settings, Action changed)
    {
        _settings = settings;
        _changed = changed;
        Build();
    }

    public SettingsPanel() : this(new GameSettings(), () => { }) { }

    private void Build()
    {
        SetAnchorsPreset(LayoutPreset.Center);
        OffsetLeft = -230;
        OffsetRight = 230;
        OffsetTop = -340;
        OffsetBottom = 340;

        var outer = new VBoxContainer();
        outer.AddThemeConstantOverride("separation", 8);
        AddChild(outer);
        var title = new Label();
        InputActions.TitleWithKey(title, "SETTINGS", InputActions.Settings);
        title.AddThemeFontSizeOverride("font_size", 18);
        outer.AddChild(title);

        // A tab for general settings, then one for what each view shows (#203).
        var tabs = _tabs = new TabContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        outer.AddChild(tabs);
        var box = new VBoxContainer { Name = "General" };
        box.AddThemeConstantOverride("separation", 8);
        tabs.AddChild(box);
        foreach (var (id, tabTitle) in DisplayOptions.Tabs) tabs.AddChild(DisplayTab(id, tabTitle));

        var grid = new GridContainer { Columns = 2 };
        box.AddChild(grid);
        grid.AddChild(new Label { Text = "Window" });
        _mode = new OptionButton { FocusMode = FocusModeEnum.None, CustomMinimumSize = new Vector2(250, 0) };
        _mode.AddItem("Windowed");
        _mode.AddItem("Fullscreen (borderless)");
        _mode.AddItem("Fullscreen (exclusive)");
        _mode.ItemSelected += i => Change(() =>
        {
            if (_settings.WindowMode == GameSettings.Mode.Windowed) _settings.CaptureWindow(); // come back to this size later
            _settings.WindowMode = (GameSettings.Mode)(int)i;
        });
        grid.AddChild(_mode);

        grid.AddChild(new Label { Text = "Window size" });
        _size = new OptionButton { FocusMode = FocusModeEnum.None };
        _size.ItemSelected += i => Change(() => _settings.WindowSize = _sizes[(int)i]);
        grid.AddChild(_size);

        grid.AddChild(new Label { Text = "Interface size" });
        _scale = new OptionButton { FocusMode = FocusModeEnum.None };
        foreach (var s in GameSettings.UiScales) _scale.AddItem(s == 0 ? "Automatic" : $"{s * 100:0}%");
        _scale.ItemSelected += i => Change(() => _settings.UiScale = GameSettings.UiScales[i]);
        grid.AddChild(_scale);

        grid.AddChild(new Label { Text = "Autosave" });
        _autosave = new OptionButton { FocusMode = FocusModeEnum.None };
        foreach (var minutes in GameSettings.AutosaveChoices) _autosave.AddItem(minutes == 0 ? "Off" : $"Every {minutes} minutes of play");
        _autosave.ItemSelected += i => Change(() => _settings.AutosaveMinutes = GameSettings.AutosaveChoices[i]);
        grid.AddChild(_autosave);

        grid.AddChild(new Label { Text = "On loading" }); // #146
        _recap = new CheckBox { Text = "Show where you left off", TooltipText = "After a save loads: craft in trouble or waiting, research you can buy, contracts and recent dangers" };
        _recap.Toggled += on => Change(() => _settings.ShowRecap = on);
        grid.AddChild(_recap);

        grid.AddChild(new Label { Text = "Text size" }); // #68
        _textSize = new OptionButton { FocusMode = FocusModeEnum.None };
        foreach (var t in GameSettings.TextScales) _textSize.AddItem(t == 1f ? "Normal" : $"{t * 100:0}%");
        _textSize.ItemSelected += i => Change(() => _settings.TextScale = GameSettings.TextScales[i]);
        grid.AddChild(_textSize);
        grid.AddChild(new Label { Text = "Colours" });
        _colorblind = new CheckBox { Text = "Colourblind-safe", FocusMode = FocusModeEnum.None, TooltipText = "Blue / orange / yellow instead of green / red for placing, problems and warnings" };
        _colorblind.Toggled += on => Change(() => _settings.ColorblindSafe = on);
        grid.AddChild(_colorblind);

        grid.AddChild(new Label { Text = "Menu bar" }); // #106
        _menuBar = new CheckBox { Text = "Shown", FocusMode = FocusModeEnum.None };
        _menuBar.Toggled += on => Change(() => _settings.MenuBar = on);
        grid.AddChild(_menuBar);
        grid.AddChild(new Label { Text = "Targets" }); // #110
        _nextEnemy = new CheckBox { Text = "Next enemy when one is destroyed", FocusMode = FocusModeEnum.None };
        _nextEnemy.Toggled += on => Change(() => _settings.TargetNextEnemy = on);
        grid.AddChild(_nextEnemy);

        _info = new Label { AutowrapMode = TextServer.AutowrapMode.WordSmart, CustomMinimumSize = new Vector2(420, 0), Modulate = new Color(1, 1, 1, 0.65f) };
        box.AddChild(_info);

        // Sound (#64).
        box.AddChild(new Label { Text = "Sound" });
        var audio = new GridContainer { Columns = 4 };
        box.AddChild(audio);
        foreach (var bus in GameSettings.AudioBuses)
        {
            audio.AddChild(new Label { Text = bus, CustomMinimumSize = new Vector2(90, 0) });
            var slider = new HSlider { MinValue = 0, MaxValue = 100, Step = 5, CustomMinimumSize = new Vector2(200, 0), SizeFlagsVertical = SizeFlags.ShrinkCenter };
            var name = bus;
            slider.ValueChanged += v => Change(() => _settings.Volume[name] = (float)(v / 100));
            audio.AddChild(slider);
            var value = new Label { CustomMinimumSize = new Vector2(48, 0) };
            audio.AddChild(value);
            var mute = new CheckBox { Text = "Mute" };
            mute.Toggled += on => Change(() => { if (on) _settings.Muted.Add(name); else _settings.Muted.Remove(name); });
            audio.AddChild(mute);
            _audio[bus] = (slider, mute, value);
        }
        var effectsRow = new HBoxContainer(); // #130
        effectsRow.AddChild(new Label { Text = "Effects", CustomMinimumSize = new Vector2(90, 0) });
        _effects = new OptionButton { TooltipText = "Explosions, flames, sparks, smoke and dust. Reduced keeps flames, flashes and explosions. Nothing flashes more than three times a second." };
        _effects.AddItem("Full");
        _effects.AddItem("Reduced");
        _effects.AddItem("Off");
        _effects.ItemSelected += i => Change(() => _settings.Effects = (int)i);
        effectsRow.AddChild(_effects);
        box.AddChild(effectsRow);
        _muteUnfocused = new CheckBox { Text = "Mute while the game is in the background" };
        _muteUnfocused.Toggled += on => Change(() => _settings.MuteWhenUnfocused = on);
        box.AddChild(_muteUnfocused);
        _captions = new CheckBox { Text = "Captions for important sounds", TooltipText = "Short words for sounds in a corner, such as [laser fire] or [raid alarm]" }; // #129
        _captions.Toggled += on => Change(() => _settings.Captions = on);
        box.AddChild(_captions);

        // A way out that works everywhere, including the title screen (#58), where F2 isn't read.
        var bottom = new HBoxContainer();
        bottom.AddThemeConstantOverride("separation", 8);
        outer.AddChild(bottom);
        var controls = new Button { Text = "Controls…" }; // rebinding (#63)
        controls.Pressed += () => ControlsChosen?.Invoke();
        bottom.AddChild(controls);
        bottom.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
        var close = new Button { Text = "Close" };
        close.Pressed += Close;
        bottom.AddChild(close);
    }

    /// <summary>One tab of show/hide switches for a view (#203), with a reset to its defaults.</summary>
    private Control DisplayTab(string id, string tabTitle)
    {
        var scroll = new ScrollContainer { Name = tabTitle, HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        var list = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        list.AddThemeConstantOverride("separation", 2);
        scroll.AddChild(list);
        list.AddChild(new Label
        {
            Text = id switch
            {
                DisplayOptions.Screen => "What the game screen shows while you fly, close up or zoomed out.",
                DisplayOptions.Map => "What the system map shows. Its filter buttons flip the first switches here too.",
                _ => "What the galaxy view shows. Hovering a star shows its name, contents and people anyway.",
            },
            AutowrapMode = TextServer.AutowrapMode.WordSmart, CustomMinimumSize = new Vector2(400, 0), Modulate = new Color(1, 1, 1, 0.65f),
        });
        foreach (var option in DisplayOptions.In(id))
        {
            var key = option.Key;
            var check = new CheckBox { Text = option.Name, TooltipText = option.Tip };
            check.Toggled += on => Change(() => _settings.SetShown(key, on));
            list.AddChild(check);
            _shows[key] = check;
        }
        var reset = new Button { Text = "Reset to defaults", SizeFlagsHorizontal = SizeFlags.ShrinkBegin };
        reset.Pressed += () => Change(() => { foreach (var option in DisplayOptions.In(id)) _settings.SetShown(option.Key, option.OnByDefault); });
        list.AddChild(new Control { CustomMinimumSize = new Vector2(0, 6) });
        list.AddChild(reset);
        return scroll;
    }

    /// <summary>Shows settings changed elsewhere (the map's filter buttons) while the panel is open.</summary>
    public void Sync()
    {
        if (Visible) Refresh();
    }

    /// <summary>Raised by the Controls… button (#63).</summary>
    public event Action? ControlsChosen;

    /// <summary>Raised when the Close button hides the panel.</summary>
    public event Action? Closed;

    /// <summary>Hides the panel and raises <see cref="Closed"/> (the Close button, or B on a controller).</summary>
    public void Close()
    {
        Visible = false;
        Closed?.Invoke();
    }

    public void Open()
    {
        Visible = true;
        Refresh();
    }

    private void Change(Action apply)
    {
        if (_updating) return;
        apply();
        _changed();
        Refresh();
    }

    private void Refresh()
    {
        _updating = true;
        _menuBar.ButtonPressed = _settings.MenuBar;
        _nextEnemy.ButtonPressed = _settings.TargetNextEnemy;
        _mode.Select((int)_settings.WindowMode);

        var screen = DisplayServer.ScreenGetUsableRect(DisplayServer.WindowGetCurrentScreen()).Size;
        _sizes = GameSettings.WindowSizes.Where(s => s.X <= screen.X && s.Y <= screen.Y).ToList();
        var current = DisplayServer.WindowGetSize();
        if (!_sizes.Contains(current)) _sizes.Insert(0, current);
        _size.Clear();
        foreach (var s in _sizes) _size.AddItem($"{s.X} × {s.Y}" + (s == current ? "  (now)" : ""));
        _size.Select(_sizes.IndexOf(current));
        _size.Disabled = _settings.WindowMode != GameSettings.Mode.Windowed;

        _scale.Select(Math.Max(0, Array.IndexOf(GameSettings.UiScales, _settings.UiScale)));
        foreach (var (bus, (slider, mute, value)) in _audio)
        {
            slider.Value = Math.Round(_settings.Volume[bus] * 100);
            value.Text = $"{slider.Value:0}%";
            mute.ButtonPressed = _settings.Muted.Contains(bus);
        }
        _muteUnfocused.ButtonPressed = _settings.MuteWhenUnfocused;
        _recap.ButtonPressed = _settings.ShowRecap;
        _captions.ButtonPressed = _settings.Captions;
        _effects.Select(_settings.Effects);
        _textSize.Select(Math.Max(0, Array.FindIndex(GameSettings.TextScales, t => Math.Abs(t - _settings.TextScale) < 0.001f)));
        _colorblind.ButtonPressed = _settings.ColorblindSafe;
        foreach (var (key, check) in _shows) check.ButtonPressed = _settings.Shows(key);
        _autosave.Select(Math.Max(0, Array.IndexOf(GameSettings.AutosaveChoices, _settings.AutosaveMinutes)));
        var window = DisplayServer.WindowGetSize();
        _info.Text = $"Interface at {_settings.EffectiveUiScale(window) * 100:0}% for this {window.X} × {window.Y} window. "
                     + "It's capped so every panel still fits. A bigger window shows more of space. F11 toggles fullscreen. "
                     + "You can also drag the window edges.";
        _updating = false;
    }
}
