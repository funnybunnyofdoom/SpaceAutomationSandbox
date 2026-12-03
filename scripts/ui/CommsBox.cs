using System;
using System.Collections.Generic;
using Godot;

namespace SpaceAutomationSandbox.UI;

/// <summary>
/// A civilization speaking (#177; the creator's choice: a comms box and the log, never pausing). It slides down under the top bar with the
/// speaker's portrait, name and line for a few seconds; several in a row wait their turn.
/// </summary>
public partial class CommsBox : PanelContainer
{
    private const double ShowSeconds = 7, SlideSeconds = 0.3;
    private const float Width = 520;

    private readonly Queue<(Texture2D? Portrait, string Name, Color Color, string Line)> _waiting = new();
    private readonly TextureRect _portrait;
    private readonly Label _name, _line;
    private bool _showing;
    private double _age;

    public CommsBox()
    {
        Visible = false;
        MouseFilter = MouseFilterEnum.Ignore;
        var back = new StyleBoxFlat { BgColor = new Color(0.03f, 0.05f, 0.1f, 0.94f), BorderColor = new Color(UiTheme.Accent, 0.6f), ContentMarginLeft = 8, ContentMarginRight = 10, ContentMarginTop = 8, ContentMarginBottom = 8 };
        back.SetBorderWidthAll(1);
        back.SetCornerRadiusAll(4);
        AddThemeStyleboxOverride("panel", back);
        var row = new HBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        row.AddThemeConstantOverride("separation", 10);
        AddChild(row);
        row.AddChild(_portrait = new TextureRect { CustomMinimumSize = new Vector2(64, 80), ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered, TextureFilter = TextureFilterEnum.Nearest, MouseFilter = MouseFilterEnum.Ignore });
        var text = new VBoxContainer { MouseFilter = MouseFilterEnum.Ignore, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        row.AddChild(text);
        text.AddChild(new Label { Text = "INCOMING", ThemeTypeVariation = "HudText", Modulate = new Color(1, 1, 1, 0.5f), MouseFilter = MouseFilterEnum.Ignore });
        text.AddChild(_name = new Label { ThemeTypeVariation = "SectionHeader", MouseFilter = MouseFilterEnum.Ignore });
        text.AddChild(_line = new Label { ThemeTypeVariation = "HudText", AutowrapMode = TextServer.AutowrapMode.WordSmart, CustomMinimumSize = new Vector2(Width - 100, 0), MouseFilter = MouseFilterEnum.Ignore });
    }

    public void Show(Texture2D? portrait, string name, Color color, string line) => _waiting.Enqueue((portrait, name, color, line));

    public void Clear()
    {
        _waiting.Clear();
        _showing = false;
        Visible = false;
    }

    public override void _Process(double delta)
    {
        if (!_showing)
        {
            if (!_waiting.TryDequeue(out var next)) return;
            (_showing, _age) = (true, 0);
            _portrait.Texture = next.Portrait;
            _portrait.Visible = next.Portrait is not null;
            _name.Text = next.Name;
            _name.Modulate = next.Color;
            _line.Text = next.Line;
            Visible = true;
            GetParent()?.MoveChild(this, -1);
        }
        _age += delta;
        if (_age >= ShowSeconds) { _showing = false; Visible = false; return; }
        var slide = (float)(1 - Math.Pow(1 - Math.Min(Math.Min(_age, ShowSeconds - _age) / SlideSeconds, 1), 3));
        var size = GetCombinedMinimumSize();
        Size = size;
        var parent = GetParentAreaSize();
        Position = new Vector2((parent.X - size.X) / 2, 56 - (size.Y + 56) * (1 - slide));
        Modulate = new Color(1, 1, 1, slide);
    }
}
