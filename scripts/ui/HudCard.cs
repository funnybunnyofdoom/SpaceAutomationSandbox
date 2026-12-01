using System;
using System.Collections.Generic;
using Godot;
using SpaceAutomationSandbox.Construction;

namespace SpaceAutomationSandbox.UI;

/// <summary>A line of a HUD card: an icon and either text, or (with a fraction) a bar with the text on it.</summary>
public sealed record HudRow(string Icon, string Text, Severity Severity = Severity.Normal, double? Fraction = null, double? Marker = null, string Tip = "", Action? Click = null, Simulation.TargetRef? Link = null);

/// <summary>What a HUD card shows: a heading, a picture (a design or an icon) and its rows, and a note at the heading's right (the
/// stardate, #155). No rows and no heading: hidden.</summary>
public sealed record HudCardData(string Heading, IReadOnlyList<HudRow> Rows, ShipDesign? Design = null, string? Icon = null, string? Note = null, string NoteTip = "")
{
    public static readonly HudCardData None = new("", Array.Empty<HudRow>());
}

/// <summary>One area of the graphical HUD (#101). Clicking its heading folds it away; rows are reused, so showing them is cheap.</summary>
public partial class HudCard : PanelContainer
{
    private readonly string _title;
    private readonly Func<bool> _isCollapsed;
    private readonly VBoxContainer _rows;
    private readonly ScrollContainer _scroll;
    private readonly Button _header;
    private readonly Label _note = new() { ThemeTypeVariation = "HudText", Modulate = new Color(1, 1, 1, 0.8f), MouseFilter = MouseFilterEnum.Pass, SizeFlagsVertical = SizeFlags.ShrinkCenter, Visible = false };
    private readonly DesignPicture _picture = new();
    private readonly TextureRect _icon = UiTheme.Icon("", 32);
    private readonly List<InfoRow> _views = new();
    private HudCardData _data = HudCardData.None;

    public HudCardData Data => _data;

    /// <summary>Only the heading shows: there's no room (#96).</summary>
    public bool Squeezed { get; set; }

    /// <summary>
    /// The most its rows may take, in pixels, or null for all they need (#150): when the column is short the card keeps the room there
    /// is and its rows scroll, rather than closing.
    /// </summary>
    public float? RowsLimit { get; set; }

    public HudCard(string title, Func<bool> isCollapsed, Action toggled)
    {
        _title = title;
        _isCollapsed = isCollapsed;
        MouseFilter = MouseFilterEnum.Stop; // a click on a card isn't one in the world (#108)
        var box = new VBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        box.AddThemeConstantOverride("separation", 3);
        AddChild(box);
        var top = new HBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        box.AddChild(top);
        top.AddChild(_picture);
        top.AddChild(_icon);
        _header = new Button
        {
            Flat = true, FocusMode = FocusModeEnum.None, Alignment = HorizontalAlignment.Left, ThemeTypeVariation = "HudHeader", TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis, ClipText = true,
            SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ShrinkCenter, TooltipText = "Click to fold or unfold",
        };
        _header.Pressed += () => { toggled(); Set(_data); };
        top.AddChild(_header);
        top.AddChild(_note); // at the heading's right: the stardate on Messages (#155)
        _rows = new VBoxContainer { MouseFilter = MouseFilterEnum.Ignore, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _rows.AddThemeConstantOverride("separation", 3);
        _scroll = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, VerticalScrollMode = ScrollContainer.ScrollMode.Disabled, FollowFocus = true };
        _scroll.AddChild(_rows);
        box.AddChild(_scroll);
    }

    public HudCard() : this("", () => false, () => { }) { }

    public void Set(HudCardData data)
    {
        _data = data;
        Visible = data.Rows.Count > 0 || data.Heading.Length > 0;
        if (!Visible) return;
        var folded = _isCollapsed();
        var closed = folded || Squeezed;
        var heading = data.Heading.Length > 0 ? data.Heading : _title;
        var text = (folded ? "+ " : "") + heading;
        if (_header.Text != text) _header.Text = text;
        _note.Visible = data.Note is not null;
        if (data.Note is { } note && _note.Text != note) _note.Text = note;
        if (_note.TooltipText != data.NoteTip) _note.TooltipText = data.NoteTip;
        _picture.Visible = !closed && data.Design is not null;
        _picture.Design = data.Design;
        var icon = data.Icon is null ? null : UiIcons.Get(data.Icon);
        _icon.Visible = !closed && data.Design is null && icon is not null;
        if (_icon.Texture != icon) _icon.Texture = icon;
        _rows.Visible = _scroll.Visible = !closed && data.Rows.Count > 0;
        if (closed) return;
        // All the rows, or as many as the limit allows with a scroll bar for the rest.
        _scroll.VerticalScrollMode = RowsLimit is null ? ScrollContainer.ScrollMode.Disabled : ScrollContainer.ScrollMode.Auto;
        var height = RowsLimit ?? 0;
        if (!Mathf.IsEqualApprox(_scroll.CustomMinimumSize.Y, height)) _scroll.CustomMinimumSize = new Vector2(0, height);
        while (_views.Count < data.Rows.Count)
        {
            var view = new InfoRow();
            _views.Add(view);
            _rows.AddChild(view);
        }
        for (var i = 0; i < _views.Count; i++) _views[i].Set(i < data.Rows.Count ? data.Rows[i] : null);
    }

    /// <summary>The height this card needs at a width, worked out from its text (its layout may not have run yet).</summary>
    public float HeightAt(float width, bool squeezed, float? rowsLimit = null)
    {
        if (!Visible) return 0;
        var headerSize = GetThemeFontSize("font_size", "HudHeader");
        var closed = squeezed || _isCollapsed();
        var font = GetThemeDefaultFont();
        var height = 18 + Mathf.Max(font.GetHeight(headerSize) + 6, !closed && _data.Design is not null ? 40 : !closed && _data.Icon is not null ? 32 : 0);
        if (closed) return height;
        return height + Mathf.Min(RowsHeight(width), rowsLimit ?? float.MaxValue);
    }

    /// <summary>What all its rows need at a width.</summary>
    public float RowsHeight(float width)
    {
        if (!Visible || _isCollapsed()) return 0;
        var font = GetThemeDefaultFont();
        var size = GetThemeFontSize("font_size", "HudText");
        var height = 0f;
        foreach (var row in _data.Rows)
            height += 3 + (row.Fraction is not null ? size + 6 : font.GetMultilineStringSize(row.Text, HorizontalAlignment.Left, width - 44, size).Y + 2);
        return height;
    }
}
