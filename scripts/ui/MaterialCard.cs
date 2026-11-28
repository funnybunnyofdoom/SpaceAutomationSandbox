using System.Collections.Generic;
using System.Linq;
using Godot;
using SpaceAutomationSandbox.Simulation;

namespace SpaceAutomationSandbox.UI;

/// <summary>
/// A material's card: click a material in a cargo, build or planner list and a few lines say where it comes from and what it's for
/// (<see cref="SectorState.MaterialSources"/>). It opens beside the pointer; bodies are links. A click elsewhere, Esc or B closes it.
/// </summary>
public partial class MaterialCard : Control
{
    private readonly PanelContainer _panel = new() { CustomMinimumSize = new Vector2(360, 0) };
    private readonly HBoxContainer _title = new();
    private readonly Label _name = new() { ThemeTypeVariation = "SectionHeader" };
    private readonly InfoList _list = new();
    private TextureRect _icon = UiTheme.Icon("");
    private Vector2 _at;

    public MaterialCard()
    {
        SetAnchorsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Stop; // a click outside the card closes it
        Visible = false;
        GuiInput += e => { if (e is InputEventMouseButton { Pressed: true }) { AcceptEvent(); Close(); } };
        var back = new StyleBoxFlat { BgColor = new Color(0.03f, 0.05f, 0.09f, 1f), BorderColor = UiTheme.Accent }; // opaque, like a part card
        back.SetBorderWidthAll(1);
        back.SetCornerRadiusAll(4);
        back.SetContentMarginAll(10);
        back.ShadowColor = new Color(0, 0, 0, 0.6f);
        back.ShadowSize = 8;
        _panel.AddThemeStyleboxOverride("panel", back);
        AddChild(_panel);
        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", 6);
        _panel.AddChild(box);
        _title.AddThemeConstantOverride("separation", 8);
        _title.AddChild(_icon);
        _title.AddChild(_name);
        box.AddChild(_title);
        box.AddChild(_list);
    }

    /// <summary>Shows the card for a material beside the pointer.</summary>
    public void Open(string materialName, string materialId, IReadOnlyList<MaterialLine> lines)
    {
        var icon = UiTheme.Icon("mat_" + materialId, 24);
        _title.RemoveChild(_icon);
        _icon.QueueFree();
        _icon = icon;
        _title.AddChild(_icon);
        _title.MoveChild(_icon, 0);
        _name.Text = materialName;
        _list.Set(lines.Select(l => new HudRow(l.Icon, l.Text,
            Link: l.Target.IsNone ? null : l.Target,
            Click: !l.Target.IsNone ? Close : l.Material is { } next ? () => UiLinks.OpenMaterial(next) : null, // what it's made from: its card
            Tip: l.Material is { } m ? "Click: where that comes from" : "")).ToList());
        if (!Visible) _at = GetLocalMousePosition() + new Vector2(16, 8); // a card opened from this one stays where it is
        Visible = true;
        Place();
    }

    /// <summary>As small as its lines, beside where it was opened, inside the screen (wrapped text settles over a frame or two).</summary>
    private void Place()
    {
        _panel.ResetSize();
        var size = _panel.Size;
        _panel.Position = new Vector2(Mathf.Clamp(_at.X, 8, Mathf.Max(8, Size.X - size.X - 8)), Mathf.Clamp(_at.Y, 8, Mathf.Max(8, Size.Y - size.Y - 8)));
    }

    public override void _Process(double delta)
    {
        if (Visible) Place();
    }

    private void Close() => Visible = false;

    public override void _UnhandledInput(InputEvent e)
    {
        if (!Visible || !e.IsActionPressed("ui_cancel")) return;
        GetViewport().SetInputAsHandled();
        Close();
    }
}
