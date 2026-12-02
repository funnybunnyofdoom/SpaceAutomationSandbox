using System;
using System.Collections.Generic;
using Godot;
using SpaceAutomationSandbox.Simulation;

namespace SpaceAutomationSandbox.UI;

/// <summary>
/// A new discovery card (#178; the creator's choice: a card at the edge that never pauses). It slides up at the bottom middle, clear of the side panels, stays a few
/// seconds and slides out; a click opens it in the Discoveries panel. Several in a row wait their turn.
/// </summary>
public partial class DiscoveryToast : PanelContainer
{
    private const double ShowSeconds = 7, SlideSeconds = 0.35;
    private const float Width = 300;

    private readonly Func<string, Texture2D?> _art;
    private readonly Queue<DiscoveryCard> _waiting = new();
    private readonly TextureRect _picture;
    private readonly Label _title, _lore;
    private DiscoveryCard? _showing;
    private double _age;

    /// <summary>The card was clicked: open it.</summary>
    public event Action<string>? Opened;

    public DiscoveryToast(Func<string, Texture2D?> art)
    {
        _art = art;
        Visible = false;
        MouseFilter = MouseFilterEnum.Stop;
        MouseDefaultCursorShape = CursorShape.PointingHand;
        SetAnchorsPreset(LayoutPreset.BottomRight);
        CustomMinimumSize = new Vector2(Width, 0);
        var back = new StyleBoxFlat { BgColor = new Color(0.03f, 0.05f, 0.1f, 0.94f), BorderColor = new Color(UiTheme.Accent, 0.7f), ContentMarginLeft = 8, ContentMarginRight = 8, ContentMarginTop = 8, ContentMarginBottom = 8 };
        back.SetBorderWidthAll(1);
        back.SetCornerRadiusAll(4);
        AddThemeStyleboxOverride("panel", back);
        var box = new VBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        box.AddThemeConstantOverride("separation", 4);
        AddChild(box);
        box.AddChild(new Label { Text = "DISCOVERY", ThemeTypeVariation = "HudText", Modulate = UiTheme.Accent, MouseFilter = MouseFilterEnum.Ignore });
        _picture = new TextureRect { CustomMinimumSize = new Vector2(Width - 16, (Width - 16) * 0.625f), ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered, TextureFilter = TextureFilterEnum.Nearest, MouseFilter = MouseFilterEnum.Ignore };
        box.AddChild(_picture);
        _title = UiTheme.Header("");
        _title.MouseFilter = MouseFilterEnum.Ignore;
        box.AddChild(_title);
        _lore = new Label { ThemeTypeVariation = "HudText", AutowrapMode = TextServer.AutowrapMode.WordSmart, CustomMinimumSize = new Vector2(Width - 16, 0), Modulate = new Color(1, 1, 1, 0.8f), MouseFilter = MouseFilterEnum.Ignore };
        box.AddChild(_lore);
        box.AddChild(new Label { Text = "Click to see your cards", ThemeTypeVariation = "HudText", Modulate = new Color(1, 1, 1, 0.45f), MouseFilter = MouseFilterEnum.Ignore });
    }

    public void Show(DiscoveryCard card) => _waiting.Enqueue(card);

    /// <summary>Forget what's waiting (another game).</summary>
    public void Clear()
    {
        _waiting.Clear();
        _showing = null;
        Visible = false;
    }

    public override void _GuiInput(InputEvent e)
    {
        if (e is not InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left } || _showing is null) return;
        Opened?.Invoke(_showing.Id);
        _age = Math.Max(_age, ShowSeconds - SlideSeconds); // on its way out
        AcceptEvent();
    }

    public override void _Process(double delta)
    {
        if (_showing is null)
        {
            if (!_waiting.TryDequeue(out var next)) return;
            _showing = next;
            _age = 0;
            _picture.Texture = _art(next.Id);
            _title.Text = next.Title;
            _lore.Text = next.Lore;
            Visible = true;
            GetParent()?.MoveChild(this, -1); // over the panels
        }
        _age += delta;
        if (_age >= ShowSeconds) { _showing = null; Visible = false; return; }
        var size = GetCombinedMinimumSize();
        var slide = Math.Min(Math.Min(_age, ShowSeconds - _age) / SlideSeconds, 1);
        var eased = (float)(1 - Math.Pow(1 - slide, 3));
        Size = size;
        var parent = GetParentAreaSize();
        Position = new Vector2((parent.X - size.X) / 2, parent.Y - (size.Y + 56) * eased);
        Modulate = new Color(1, 1, 1, eased);
    }
}
