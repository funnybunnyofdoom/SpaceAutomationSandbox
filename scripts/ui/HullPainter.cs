using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Godot;
using SpaceAutomationSandbox.Construction;
using SpaceAutomationSandbox.Core;

namespace SpaceAutomationSandbox.UI;

/// <summary>
/// The hull painter (#152), opened from the blueprint editor's Paint button. One picture over the whole ship, 16 pixels to a cell:
/// brush and eraser (1 to 48 pixels, round or square), line, rectangle and ellipse (outline or filled), flood fill, eyedropper, and
/// swatches: a small picture you draw, stamped once as a unit, or used as ink so brushes, shapes and fills tile it across the hull.
/// Mirroring copies every stroke left to right and front to back about the ship's middle, as in the editor. Paint only goes on parts.
/// Done puts the paint on the design as one undo step; save the design to keep it. A shipyard with a Paint Bay builds and repaints
/// ships with it.
/// </summary>
public partial class HullPainter : Control
{
    public enum Tool { Brush, Eraser, Line, Rectangle, Ellipse, Fill, Stamp, Picker }

    private const int MaxUndo = 60;
    private const int MaxFill = 1_500_000;
    private static string SwatchFolder => ProjectSettings.GlobalizePath("user://paint-swatches");

    public event Action? Closed;

    private BlueprintEditor _model = null!;
    private PaintCanvas _canvas = null!;
    private readonly List<PaintLayer> _undo = new(), _redo = new();
    private Tool _tool = Tool.Brush;
    private int _size = 4;
    private bool _round = true, _filled, _mirrorX, _mirrorY, _swatchInk, _showParts = true;
    private uint _colour = 0xC8342C;
    private readonly List<uint> _recent = new();
    private Swatch _swatch = Swatch.Blank(16, 16);

    private Surface _surface = null!;
    private SwatchEditor _swatchEditor = null!;
    private ColorPickerButton _picker = null!;
    private HFlowContainer _recentRow = null!;
    private Label _status = null!, _sizeLabel = null!;
    private OptionButton _savedSwatches = null!;
    private readonly Dictionary<Tool, Button> _toolButtons = new();
    private readonly List<string> _swatchFiles = new();

    public HullPainter()
    {
        SetAnchorsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Stop;
        Visible = false;
        Build();
    }

    /// <summary>Opens on the editor's design and paint.</summary>
    public void Open(BlueprintEditor model)
    {
        _model = model;
        _model.EndStroke();
        _canvas = new PaintCanvas(model.Paint, p => _model.Cells.ContainsKey(p));
        _undo.Clear();
        _redo.Clear();
        _surface.Forget();
        Visible = true;
        _surface.FitSoon();
        UpdateStatus();
    }

    private void Finish(bool keep)
    {
        if (keep) _model.SetPaint(_canvas.Snapshot());
        Visible = false;
        Closed?.Invoke();
    }

    // --- Layout ---

    private void Build()
    {
        AddChild(new ColorRect { Color = new Color(0.02f, 0.03f, 0.06f, 1f), MouseFilter = MouseFilterEnum.Ignore, AnchorRight = 1, AnchorBottom = 1 });
        var margin = new MarginContainer { AnchorRight = 1, AnchorBottom = 1 };
        foreach (var edge in new[] { "margin_left", "margin_right", "margin_top", "margin_bottom" }) margin.AddThemeConstantOverride(edge, 12);
        AddChild(margin);
        var root = new VBoxContainer();
        root.AddThemeConstantOverride("separation", 8);
        margin.AddChild(root);

        var top = new HBoxContainer();
        top.AddThemeConstantOverride("separation", 6);
        root.AddChild(top);
        top.AddChild(new Label { Text = "HULL PAINTER", ThemeTypeVariation = "SectionHeader" });
        top.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
        top.AddChild(Btn("Undo", Undo, "Undo (Ctrl+Z)"));
        top.AddChild(Btn("Redo", Redo, "Redo (Ctrl+Y)"));
        top.AddChild(Btn("Fit", () => _surface.Fit(), "Show the whole ship"));
        top.AddChild(Btn("Clear all", () => { Push(); foreach (var (cell, _) in _canvas.Cells.ToList()) for (var i = 0; i < PaintLayer.CellArea; i++) _canvas.Set(cell.X * 16 + i % 16, cell.Y * 16 + i / 16, PaintLayer.None); Changed(); }, "Take all the paint off"));
        top.AddChild(Btn("Cancel", () => Finish(false), "Close without keeping changes"));
        top.AddChild(Btn("Done", () => Finish(true), "Keep the paint on the design (Esc). Save the design to keep it."));

        var row = new HBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        row.AddThemeConstantOverride("separation", 10);
        root.AddChild(row);
        var scroll = new ScrollContainer { CustomMinimumSize = new Vector2(250, 0), HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        row.AddChild(scroll);
        var side = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        side.AddThemeConstantOverride("separation", 6);
        scroll.AddChild(side);
        _surface = new Surface { Painter = this };
        row.AddChild(_surface);

        Section(side, "Tool");
        var tools = new GridContainer { Columns = 2 };
        side.AddChild(tools);
        var group = new ButtonGroup();
        foreach (var (tool, text, tip) in new[]
                 {
                     (Tool.Brush, "Brush", "Paint freehand (B)"), (Tool.Eraser, "Eraser", "Take paint off (E)"),
                     (Tool.Line, "Line", "Drag a straight line (L)"), (Tool.Rectangle, "Rectangle", "Drag a rectangle (R)"),
                     (Tool.Ellipse, "Ellipse", "Drag an ellipse or circle (O)"), (Tool.Fill, "Fill", "Fill the area of one colour (F)"),
                     (Tool.Stamp, "Stamp", "Put the swatch down once, as a unit (S)"), (Tool.Picker, "Pick colour", "Take a colour from the ship (I)"),
                 })
        {
            var b = new Button { Text = text, ToggleMode = true, ButtonGroup = group, TooltipText = tip, FocusMode = FocusModeEnum.None, ButtonPressed = tool == _tool, CustomMinimumSize = new Vector2(112, 0) };
            var t = tool;
            b.Pressed += () => { _tool = t; UpdateStatus(); };
            tools.AddChild(b);
            _toolButtons[tool] = b;
        }

        Section(side, "Brush");
        _sizeLabel = new Label();
        side.AddChild(_sizeLabel);
        var size = new HSlider { MinValue = 1, MaxValue = 48, Step = 1, Value = _size, FocusMode = FocusModeEnum.None };
        size.ValueChanged += v => { _size = (int)v; UpdateStatus(); };
        side.AddChild(size);
        var shape = new OptionButton { FocusMode = FocusModeEnum.None, TooltipText = "The brush's tip" };
        shape.AddItem("Round tip");
        shape.AddItem("Square tip");
        shape.ItemSelected += i => _round = i == 0;
        side.AddChild(shape);
        side.AddChild(Check("Filled shapes", false, on => _filled = on, "Rectangles and ellipses filled, or just their outline at the brush's width"));
        side.AddChild(Check("Mirror left to right", false, on => _mirrorX = on, "Every stroke again on the other side of the ship's middle"));
        side.AddChild(Check("Mirror front to back", false, on => _mirrorY = on, "Every stroke again across the ship's middle, front to back"));

        Section(side, "Colour");
        var ink = new OptionButton { FocusMode = FocusModeEnum.None, TooltipText = "What brushes, shapes and fills put down" };
        ink.AddItem("Paint with the colour");
        ink.AddItem("Paint with the swatch, tiled");
        ink.ItemSelected += i => _swatchInk = i == 1;
        side.AddChild(ink);
        _picker = new ColorPickerButton { Color = ToColor(_colour), EditAlpha = false, CustomMinimumSize = new Vector2(0, 32), TooltipText = "The colour" };
        _picker.ColorChanged += c => _colour = FromColor(c);
        side.AddChild(_picker);
        _recentRow = new HFlowContainer();
        side.AddChild(_recentRow);
        Remember(_colour);

        Section(side, "Swatch");
        var swatchSize = new OptionButton { FocusMode = FocusModeEnum.None, TooltipText = "The swatch's size in pixels (16 is one cell)" };
        foreach (var n in new[] { 8, 16, 32 }) swatchSize.AddItem($"{n} × {n}");
        swatchSize.Select(1);
        swatchSize.ItemSelected += i => { var n = new[] { 8, 16, 32 }[i]; _swatch = _swatch.Resized(n, n); _swatchEditor.QueueRedraw(); };
        side.AddChild(swatchSize);
        _swatchEditor = new SwatchEditor { Painter = this };
        side.AddChild(_swatchEditor);
        side.AddChild(new Label { Text = "Left: the colour · Right: clear", Modulate = new Color(1, 1, 1, 0.6f) });
        var swatchButtons = new HFlowContainer();
        side.AddChild(swatchButtons);
        swatchButtons.AddChild(Btn("Clear", () => { _swatch = Swatch.Blank(_swatch.W, _swatch.H); _swatchEditor.QueueRedraw(); }, "An empty swatch"));
        swatchButtons.AddChild(Btn("Fill", () => { _swatch = _swatch.Filled(_colour); _swatchEditor.QueueRedraw(); }, "The whole swatch in the colour"));
        swatchButtons.AddChild(Btn("Save", SaveSwatch, "Keep it for later"));
        _savedSwatches = new OptionButton { FocusMode = FocusModeEnum.None, TooltipText = "Saved swatches" };
        _savedSwatches.ItemSelected += LoadSwatch;
        side.AddChild(_savedSwatches);
        RefreshSwatches();

        Section(side, "View");
        side.AddChild(Check("Show parts under the paint", true, on => { _showParts = on; _surface.QueueRedraw(); }, "Off: the ship as it looks in flight"));

        _status = new Label { AutowrapMode = TextServer.AutowrapMode.WordSmart, Modulate = new Color(1, 1, 1, 0.75f) };
        root.AddChild(_status);
    }

    private static void Section(Container parent, string title)
    {
        var label = new Label { Text = title, Modulate = UiTheme.Cyan };
        parent.AddChild(label);
    }

    private static Button Btn(string text, Action pressed, string tip)
    {
        var b = new Button { Text = text, TooltipText = tip, FocusMode = FocusModeEnum.None };
        b.Pressed += pressed;
        return b;
    }

    private static CheckBox Check(string text, bool on, Action<bool> toggled, string tip)
    {
        var c = new CheckBox { Text = text, ButtonPressed = on, TooltipText = tip, FocusMode = FocusModeEnum.None };
        c.Toggled += v => toggled(v);
        return c;
    }

    private void UpdateStatus()
    {
        if (_sizeLabel is null || _canvas is null && _status is null) return;
        _sizeLabel.Text = $"Size: {_size} px" + (_size >= 16 ? $" ({_size / 16.0:0.#} cells)" : "");
        if (_canvas is null) return;
        var cells = _canvas.Cells.Count;
        _status.Text = $"{_tool}: " + _tool switch
        {
            Tool.Brush or Tool.Eraser => "drag to paint.",
            Tool.Line or Tool.Rectangle or Tool.Ellipse => "drag from corner to corner (Shift: square or circle).",
            Tool.Fill => "click an area of one colour.",
            Tool.Stamp => "click to put the swatch down; drag to put down a row.",
            _ => "click a colour on the ship.",
        } + "   Right or middle drag: move · Wheel: zoom · Ctrl+Z / Ctrl+Y: undo, redo · Esc: done.\n"
          + $"{cells} cells painted: at a shipyard with a Paint Bay, building or repainting costs 1 kg of metal for each cell that changes. Painted parts are hidden in flight.";
    }

    // --- Colour helpers ---

    private static Color ToColor(uint rgb) => Color.Color8((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
    private static uint FromColor(Color c) => (uint)(c.R8 << 16 | c.G8 << 8 | c.B8);

    private void Remember(uint colour)
    {
        _recent.Remove(colour);
        _recent.Insert(0, colour);
        if (_recent.Count > 12) _recent.RemoveAt(_recent.Count - 1);
        foreach (var child in _recentRow.GetChildren()) { _recentRow.RemoveChild(child); child.QueueFree(); }
        foreach (var c in _recent)
        {
            var b = new Button { CustomMinimumSize = new Vector2(20, 20), FocusMode = FocusModeEnum.None, TooltipText = $"#{c:X6}" };
            var box = new StyleBoxFlat { BgColor = ToColor(c) };
            b.AddThemeStyleboxOverride("normal", box);
            b.AddThemeStyleboxOverride("hover", box);
            b.AddThemeStyleboxOverride("pressed", box);
            var pick = c;
            b.Pressed += () => { _colour = pick; _picker.Color = ToColor(pick); };
            _recentRow.AddChild(b);
        }
    }

    // --- Undo ---

    private void Push()
    {
        _undo.Add(_canvas.Snapshot());
        if (_undo.Count > MaxUndo) _undo.RemoveAt(0);
        _redo.Clear();
    }

    private void Undo()
    {
        if (_undo.Count == 0) return;
        _redo.Add(_canvas.Snapshot());
        _canvas.Restore(_undo[^1]);
        _undo.RemoveAt(_undo.Count - 1);
        Changed();
    }

    private void Redo()
    {
        if (_redo.Count == 0) return;
        _undo.Add(_canvas.Snapshot());
        _canvas.Restore(_redo[^1]);
        _redo.RemoveAt(_redo.Count - 1);
        Changed();
    }

    private void Changed()
    {
        _surface.QueueRedraw();
        UpdateStatus();
    }

    // --- Painting (pixel coordinates over the whole ship) ---

    /// <summary>What goes on a pixel: the eraser clears, swatch ink tiles from the grid's origin, else the colour; null: leave it.</summary>
    private uint? InkAt(int px, int py)
    {
        if (_tool == Tool.Eraser) return PaintLayer.None;
        if (!_swatchInk) return _colour;
        var s = _swatch.At(Mod(px, _swatch.W), Mod(py, _swatch.H));
        return s == PaintLayer.None ? null : s;
    }

    private static int Mod(int a, int n) => (a % n + n) % n;

    /// <summary>One pixel, and its mirror images (the mirror gets the same colour as the original).</summary>
    private void Plot(int px, int py, uint? colour)
    {
        if (colour is not { } c) return;
        _canvas.Set(px, py, c);
        if (_mirrorX) _canvas.Set(15 - px, py, c);
        if (_mirrorY) _canvas.Set(px, 15 - py, c);
        if (_mirrorX && _mirrorY) _canvas.Set(15 - px, 15 - py, c);
    }

    private void Dab(int cx, int cy)
    {
        var lo = -(_size - 1) / 2;
        var hi = _size / 2;
        var r = _size / 2.0;
        for (var dy = lo; dy <= hi; dy++)
            for (var dx = lo; dx <= hi; dx++)
            {
                if (_round && _size > 2) // a disc about the tip's middle
                {
                    var fx = dx - (lo + hi) / 2.0;
                    var fy = dy - (lo + hi) / 2.0;
                    if (fx * fx + fy * fy > r * r) continue;
                }
                Plot(cx + dx, cy + dy, InkAt(cx + dx, cy + dy));
            }
    }

    private static IEnumerable<Vector2I> LinePoints(Vector2I a, Vector2I b)
    {
        int x0 = a.X, y0 = a.Y, x1 = b.X, y1 = b.Y;
        int dx = Math.Abs(x1 - x0), dy = -Math.Abs(y1 - y0), sx = x0 < x1 ? 1 : -1, sy = y0 < y1 ? 1 : -1, err = dx + dy;
        while (true)
        {
            yield return new Vector2I(x0, y0);
            if (x0 == x1 && y0 == y1) yield break;
            var e2 = 2 * err;
            if (e2 >= dy) { err += dy; x0 += sx; }
            if (e2 <= dx) { err += dx; y0 += sy; }
        }
    }

    private void StrokeLine(Vector2I a, Vector2I b) { foreach (var p in LinePoints(a, b)) Dab(p.X, p.Y); }

    private void Rectangle(Vector2I a, Vector2I b)
    {
        int x0 = Math.Min(a.X, b.X), x1 = Math.Max(a.X, b.X), y0 = Math.Min(a.Y, b.Y), y1 = Math.Max(a.Y, b.Y);
        if (_filled)
        {
            for (var y = y0; y <= y1; y++) for (var x = x0; x <= x1; x++) Plot(x, y, InkAt(x, y));
            return;
        }
        StrokeLine(new(x0, y0), new(x1, y0));
        StrokeLine(new(x1, y0), new(x1, y1));
        StrokeLine(new(x1, y1), new(x0, y1));
        StrokeLine(new(x0, y1), new(x0, y0));
    }

    private void Ellipse(Vector2I a, Vector2I b)
    {
        double x0 = Math.Min(a.X, b.X), x1 = Math.Max(a.X, b.X), y0 = Math.Min(a.Y, b.Y), y1 = Math.Max(a.Y, b.Y);
        double cx = (x0 + x1) / 2, cy = (y0 + y1) / 2, rx = (x1 - x0) / 2 + 0.5, ry = (y1 - y0) / 2 + 0.5;
        if (_filled)
        {
            for (var y = (int)y0; y <= (int)y1; y++)
                for (var x = (int)x0; x <= (int)x1; x++)
                {
                    var nx = (x - cx) / rx;
                    var ny = (y - cy) / ry;
                    if (nx * nx + ny * ny <= 1) Plot(x, y, InkAt(x, y));
                }
            return;
        }
        var steps = Math.Max(16, (int)(Math.PI * (rx + ry) * 2));
        Vector2I? last = null;
        for (var i = 0; i <= steps; i++)
        {
            var t = 2 * Math.PI * i / steps;
            var p = new Vector2I((int)Math.Round(cx + (rx - 0.5) * Math.Cos(t)), (int)Math.Round(cy + (ry - 0.5) * Math.Sin(t)));
            if (last is { } l) StrokeLine(l, p); else Dab(p.X, p.Y);
            last = p;
        }
    }

    /// <summary>Fills the joined area of one colour (unpainted counts as a colour) over the ship's parts.</summary>
    private void Fill(Vector2I start)
    {
        if (!_canvas.CanPaint(start.X, start.Y)) return;
        var target = _canvas.Get(start.X, start.Y);
        var seen = new HashSet<Vector2I> { start };
        var queue = new Queue<Vector2I>();
        queue.Enqueue(start);
        var area = new List<Vector2I>();
        while (queue.Count > 0 && area.Count < MaxFill)
        {
            var p = queue.Dequeue();
            area.Add(p);
            foreach (var n in new[] { p + Vector2I.Right, p + Vector2I.Left, p + Vector2I.Down, p + Vector2I.Up })
                if (seen.Add(n) && _canvas.CanPaint(n.X, n.Y) && _canvas.Get(n.X, n.Y) == target) queue.Enqueue(n);
        }
        foreach (var p in area) Plot(p.X, p.Y, InkAt(p.X, p.Y));
    }

    /// <summary>Puts the swatch down once, as a unit, centred on the pixel.</summary>
    private void Stamp(Vector2I at)
    {
        var x0 = at.X - _swatch.W / 2;
        var y0 = at.Y - _swatch.H / 2;
        for (var y = 0; y < _swatch.H; y++)
            for (var x = 0; x < _swatch.W; x++)
                if (_swatch.At(x, y) is var c && c != PaintLayer.None) Plot(x0 + x, y0 + y, c);
    }

    /// <summary>Dev (<c>--painter-demo</c>): a few strokes with each tool, as if drawn with the mouse.</summary>
    public void Demo()
    {
        void Stroke(Tool tool, Vector2I a, Vector2I b) { _tool = tool; Press(a); Drag(b, false); Release(b, false); }
        _colour = 0x1F2A44;
        _tool = Tool.Fill; Press(new Vector2I(8, -24));            // the hull's middle, dark blue
        _mirrorX = true;
        _colour = 0xF2F2F2; _size = 5;
        Stroke(Tool.Brush, new Vector2I(-14, -30), new Vector2I(-6, 30)); // a stripe, mirrored to the right
        _colour = 0xC8342C; _size = 3;
        Stroke(Tool.Line, new Vector2I(-16, 8), new Vector2I(0, 8));
        _filled = false; _size = 2;
        Stroke(Tool.Ellipse, new Vector2I(-10, -44), new Vector2I(4, -36));
        _swatch = Swatch.Blank(8, 8);
        for (var i = 0; i < 8; i++) { _swatch = _swatch.With(i, i, 0xFFD24A); _swatch = _swatch.With(7 - i, i, 0xFFD24A); }
        _tool = Tool.Stamp; Press(new Vector2I(-8, 24)); Release(new Vector2I(-8, 24), false);
        _swatchInk = true; _mirrorX = false;
        _tool = Tool.Fill; Press(new Vector2I(20, 40));             // the right thruster: tiled with the swatch
        _swatchInk = false;
        Changed();
    }

    // --- Input from the surface ---

    private Vector2I _from, _lastPoint;
    private bool _dragging;

    private void Press(Vector2I p)
    {
        switch (_tool)
        {
            case Tool.Picker:
                var c = _canvas.Get(p.X, p.Y);
                if (c == PaintLayer.None) c = PaintLayer.Primer;
                _colour = c;
                _picker.Color = ToColor(c);
                Remember(c);
                _tool = Tool.Brush;
                _toolButtons[Tool.Brush].ButtonPressed = true;
                UpdateStatus();
                return;
            case Tool.Fill:
                Push();
                Fill(p);
                if (!_swatchInk) Remember(_colour);
                Changed();
                return;
        }
        Push();
        _dragging = true;
        _from = _lastPoint = p;
        if (_tool is Tool.Brush or Tool.Eraser) Dab(p.X, p.Y);
        if (_tool == Tool.Stamp) Stamp(p);
        if (_tool != Tool.Eraser && !_swatchInk && _tool != Tool.Stamp) Remember(_colour);
        Changed();
    }

    private void Drag(Vector2I p, bool shift)
    {
        if (!_dragging) return;
        if (_tool is Tool.Brush or Tool.Eraser) { StrokeLine(_lastPoint, p); Changed(); }
        if (_tool == Tool.Stamp && (p - _lastPoint).Length() >= Math.Max(_swatch.W, _swatch.H)) { Stamp(p); Changed(); }
        else if (_tool == Tool.Stamp) return;
        _lastPoint = Shape(p, shift);
        _surface.QueueRedraw();
    }

    private void Release(Vector2I p, bool shift)
    {
        if (!_dragging) return;
        _dragging = false;
        var end = Shape(p, shift);
        switch (_tool)
        {
            case Tool.Line: StrokeLine(_from, end); break;
            case Tool.Rectangle: Rectangle(_from, end); break;
            case Tool.Ellipse: Ellipse(_from, end); break;
        }
        Changed();
    }

    /// <summary>With Shift, rectangles and ellipses are square and lines snap to 45 degrees.</summary>
    private Vector2I Shape(Vector2I p, bool shift)
    {
        if (!shift || _tool is Tool.Brush or Tool.Eraser or Tool.Stamp) return p;
        var d = p - _from;
        if (_tool == Tool.Line)
        {
            if (Math.Abs(d.X) > 2 * Math.Abs(d.Y)) return new Vector2I(p.X, _from.Y);
            if (Math.Abs(d.Y) > 2 * Math.Abs(d.X)) return new Vector2I(_from.X, p.Y);
        }
        var m = Math.Max(Math.Abs(d.X), Math.Abs(d.Y));
        return _from + new Vector2I(Math.Sign(d.X == 0 ? 1 : d.X) * m, Math.Sign(d.Y == 0 ? 1 : d.Y) * m);
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (!Visible) return;
        if (e is InputEventKey { Pressed: true } key)
        {
            var ctrl = key.CtrlPressed || key.MetaPressed;
            if (ctrl && key.Keycode == Key.Z) { if (key.ShiftPressed) Redo(); else Undo(); }
            else if (ctrl && key.Keycode == Key.Y) Redo();
            else if (key.Keycode == Key.Escape) Finish(true);
            else if (!ctrl && !key.Echo && key.Keycode switch { Key.B => Tool.Brush, Key.E => Tool.Eraser, Key.L => Tool.Line, Key.R => Tool.Rectangle, Key.O => Tool.Ellipse, Key.F => Tool.Fill, Key.S => Tool.Stamp, Key.I => Tool.Picker, _ => (Tool?)null } is { } tool)
            {
                _tool = tool;
                _toolButtons[tool].ButtonPressed = true;
                UpdateStatus();
            }
        }
        if (e is InputEventKey or InputEventJoypadButton) GetViewport().SetInputAsHandled(); // the editor underneath doesn't see keys while painting
    }

    // --- Swatches ---

    /// <summary>A small picture to stamp or tile: RGB pixels, or none.</summary>
    private sealed record Swatch(int W, int H, uint[] Pixels)
    {
        public static Swatch Blank(int w, int h) { var p = new uint[w * h]; Array.Fill(p, PaintLayer.None); return new(w, h, p); }
        public uint At(int x, int y) => Pixels[y * W + x];
        public Swatch With(int x, int y, uint c) { var p = (uint[])Pixels.Clone(); p[y * W + x] = c; return this with { Pixels = p }; }
        public Swatch Filled(uint c) { var p = new uint[W * H]; Array.Fill(p, c); return this with { Pixels = p }; }

        /// <summary>The same picture on a bigger or smaller canvas, repeated to fill a bigger one.</summary>
        public Swatch Resized(int w, int h)
        {
            var p = new uint[w * h];
            for (var y = 0; y < h; y++) for (var x = 0; x < w; x++) p[y * w + x] = Pixels[y % H * W + x % W];
            return new(w, h, p);
        }

        public string ToJson() => JsonSerializer.Serialize(new { w = W, h = H, pixels = Pixels.Select(c => c == PaintLayer.None ? "" : c.ToString("X6")).ToArray() });

        public static Swatch FromJson(string json)
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            int w = root.GetProperty("w").GetInt32(), h = root.GetProperty("h").GetInt32();
            if (w is < 1 or > 64 || h is < 1 or > 64) throw new FormatException("bad size");
            var px = root.GetProperty("pixels").EnumerateArray().Select(e => e.GetString() is { Length: 6 } s ? Convert.ToUInt32(s, 16) : PaintLayer.None).ToArray();
            if (px.Length != w * h) throw new FormatException("bad pixels");
            return new(w, h, px);
        }
    }

    private void RefreshSwatches()
    {
        _savedSwatches.Clear();
        _savedSwatches.AddItem("Saved swatches…");
        _swatchFiles.Clear();
        if (!Directory.Exists(SwatchFolder)) return;
        foreach (var path in Directory.GetFiles(SwatchFolder, "*.json").OrderBy(p => p, StringComparer.Ordinal))
        {
            _swatchFiles.Add(path);
            _savedSwatches.AddItem(Path.GetFileNameWithoutExtension(path));
        }
    }

    private void SaveSwatch()
    {
        try
        {
            Directory.CreateDirectory(SwatchFolder);
            var n = 1;
            string path;
            do path = Path.Combine(SwatchFolder, $"Swatch {n++:D3}.json"); while (File.Exists(path));
            File.WriteAllText(path, _swatch.ToJson());
            RefreshSwatches();
            _savedSwatches.Select(_swatchFiles.IndexOf(path) + 1);
            _status.Text = $"Saved as {Path.GetFileNameWithoutExtension(path)}.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { _status.Text = $"Couldn't save the swatch: {ex.Message}"; }
    }

    private void LoadSwatch(long index)
    {
        if (index <= 0 || index > _swatchFiles.Count) return;
        try
        {
            _swatch = Swatch.FromJson(File.ReadAllText(_swatchFiles[(int)index - 1]));
            _swatchEditor.QueueRedraw();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException or JsonException or InvalidOperationException or KeyNotFoundException)
        { _status.Text = "That swatch couldn't be read."; }
    }

    /// <summary>The swatch, drawn big: left click paints the colour, right click clears a pixel. A tiled preview beside it.</summary>
    private sealed partial class SwatchEditor : Control
    {
        public HullPainter Painter = null!;
        public SwatchEditor() { CustomMinimumSize = new Vector2(224, 160); }

        public override void _Draw()
        {
            var s = Painter._swatch;
            var step = 144f / Math.Max(s.W, s.H);
            DrawRect(new Rect2(0, 0, s.W * step, s.H * step), new Color(0.12f, 0.13f, 0.16f));
            for (var y = 0; y < s.H; y++)
                for (var x = 0; x < s.W; x++)
                {
                    var c = s.At(x, y);
                    var r = new Rect2(x * step, y * step, step, step);
                    if (c == PaintLayer.None) { if ((x + y) % 2 == 0) DrawRect(r, new Color(0.18f, 0.19f, 0.23f)); }
                    else DrawRect(r, ToColor(c));
                }
            DrawRect(new Rect2(0, 0, s.W * step, s.H * step), new Color(1, 1, 1, 0.3f), false);
            // Tiled preview: three by three, small.
            var t = 72f / (3 * Math.Max(s.W, s.H));
            var ox = 152f;
            for (var y = 0; y < 3 * s.H; y++)
                for (var x = 0; x < 3 * s.W; x++)
                    if (s.At(x % s.W, y % s.H) is var c && c != PaintLayer.None) DrawRect(new Rect2(ox + x * t, y * t, t, t), ToColor(c));
            DrawRect(new Rect2(ox, 0, 3 * s.W * t, 3 * s.H * t), new Color(1, 1, 1, 0.3f), false);
        }

        public override void _GuiInput(InputEvent e)
        {
            var left = e is InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true } || e is InputEventMouseMotion { ButtonMask: MouseButtonMask.Left };
            var right = e is InputEventMouseButton { ButtonIndex: MouseButton.Right, Pressed: true } || e is InputEventMouseMotion { ButtonMask: MouseButtonMask.Right };
            if (!left && !right) return;
            var s = Painter._swatch;
            var step = 144f / Math.Max(s.W, s.H);
            var p = ((InputEventMouse)e).Position / step;
            int x = (int)p.X, y = (int)p.Y;
            if (x < 0 || y < 0 || x >= s.W || y >= s.H) return;
            Painter._swatch = s.With(x, y, left ? Painter._colour : PaintLayer.None);
            QueueRedraw();
            AcceptEvent();
        }
    }

    // --- The ship ---

    private sealed partial class Surface : Control
    {
        public HullPainter Painter = null!;
        private Vector2 _origin;
        private float _scale = 2; // screen pixels a paint pixel
        private Vector2? _pan;
        private Vector2 _mouse;
        private readonly Dictionary<GridPos, ImageTexture> _textures = new();

        public Surface()
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill;
            SizeFlagsVertical = SizeFlags.ExpandFill;
            ClipContents = true;
            TextureFilter = TextureFilterEnum.Nearest;
            MouseFilter = MouseFilterEnum.Stop;
        }

        private bool _fitDue;

        public void Forget()
        {
            _textures.Clear();
        }

        /// <summary>Fits the ship in view once the surface has its size (just after opening it hasn't).</summary>
        public void FitSoon()
        {
            _fitDue = true;
            QueueRedraw();
        }

        public override void _Process(double delta)
        {
            if (_fitDue && IsVisibleInTree() && Size.X > 50 && Size.Y > 50) { _fitDue = false; Fit(); }
        }

        public void Fit()
        {
            var cells = Painter._model.Cells.Keys.ToList();
            if (cells.Count == 0) { _origin = Size / 2; QueueRedraw(); return; }
            var min = new Vector2(cells.Min(p => p.X), cells.Min(p => p.Y)) * 16;
            var max = new Vector2(cells.Max(p => p.X) + 1, cells.Max(p => p.Y) + 1) * 16;
            _scale = Mathf.Clamp(Mathf.Min((Size.X - 40) / (max.X - min.X), (Size.Y - 40) / (max.Y - min.Y)), 0.25f, 24);
            _origin = (Size - (min + max) * _scale) / 2;
            QueueRedraw();
        }

        private Vector2I PixelAt(Vector2 screen)
        {
            var p = (screen - _origin) / _scale;
            return new Vector2I(Mathf.FloorToInt(p.X), Mathf.FloorToInt(p.Y));
        }

        public override void _Draw()
        {
            DrawRect(new Rect2(Vector2.Zero, Size), new Color(0.06f, 0.07f, 0.1f));
            var model = Painter._model;
            var canvas = Painter._canvas;
            foreach (var changed in canvas.TakeChanged()) _textures.Remove(changed);
            var cellPx = 16 * _scale;
            var view = new Rect2(Vector2.Zero, Size);
            var design = model.ToDesign();
            foreach (var cell in model.Cells.Values)
            {
                var rect = new Rect2(_origin + new Vector2(cell.Pos.X, cell.Pos.Y) * cellPx, new Vector2(cellPx, cellPx));
                if (!rect.Intersects(view)) continue;
                if (canvas.Cells.TryGetValue(cell.Pos, out var pixels))
                {
                    if (!_textures.TryGetValue(cell.Pos, out var tex))
                    {
                        var rgba = new byte[16 * 16 * 4];
                        HullFinishTexture.Write(pixels, Painter._showParts ? 0 : HullFinishTexture.Edges(design, cell.Pos), rgba, 16, 0, 0);
                        if (Painter._showParts) // unpainted pixels see through to the part, so it's clear what's under them
                            for (var i = 0; i < 256; i++) if (pixels[i] == PaintLayer.None) rgba[i * 4 + 3] = 0;
                        _textures[cell.Pos] = tex = ImageTexture.CreateFromImage(Image.CreateFromData(16, 16, false, Image.Format.Rgba8, rgba));
                    }
                    if (Painter._showParts) DrawPart(cell, rect, 0.35f);
                    DrawTextureRect(tex, rect, false);
                }
                else if (Painter._showParts) DrawPart(cell, rect, 1f);
                else DrawRect(rect, new Color(0.2f, 0.22f, 0.27f));
            }
            if (cellPx >= 20 && Painter._showParts)
                foreach (var cell in model.Cells.Keys)
                {
                    var rect = new Rect2(_origin + new Vector2(cell.X, cell.Y) * cellPx, new Vector2(cellPx, cellPx));
                    if (rect.Intersects(view)) DrawRect(rect, new Color(1, 1, 1, 0.08f), false);
                }
            // Mirror lines.
            var mid = _origin + new Vector2(8, 8) * _scale;
            if (Painter._mirrorX) DrawLine(new Vector2(mid.X, 0), new Vector2(mid.X, Size.Y), new Color(UiTheme.Cyan, 0.5f), 1);
            if (Painter._mirrorY) DrawLine(new Vector2(0, mid.Y), new Vector2(Size.X, mid.Y), new Color(UiTheme.Cyan, 0.5f), 1);
            DrawPreview();
        }

        private void DrawPart(DesignCell cell, Rect2 rect, float alpha)
        {
            if (PartSprites.Icon(cell.PartId) is { } sprite)
            {
                DrawSetTransform(rect.GetCenter(), cell.Rotation * Mathf.Pi / 2);
                DrawTextureRect(sprite, new Rect2(-rect.Size / 2, rect.Size), false, new Color(1, 1, 1, alpha));
                DrawSetTransform(Vector2.Zero);
            }
            else DrawRect(rect, new Color(0.4f, 0.4f, 0.45f, alpha));
        }

        /// <summary>Where the tool would paint: the brush's tip, the shape being dragged, or the swatch to stamp.</summary>
        private void DrawPreview()
        {
            var p = Painter;
            var at = PixelAt(_mouse);
            var outline = new Color(1, 1, 1, 0.8f);
            Rect2 Px(Vector2I a, Vector2I b) => new(_origin + new Vector2(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y)) * _scale, (new Vector2(Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y)) + Vector2.One) * _scale);
            if (p._dragging && p._tool is Tool.Line or Tool.Rectangle or Tool.Ellipse)
            {
                var end = p._lastPoint;
                var r = Px(p._from, end);
                switch (p._tool)
                {
                    case Tool.Line: DrawLine(_origin + ((Vector2)p._from + new Vector2(0.5f, 0.5f)) * _scale, _origin + ((Vector2)end + new Vector2(0.5f, 0.5f)) * _scale, outline, Math.Max(1, p._size * _scale)); break;
                    case Tool.Rectangle: DrawRect(r, outline, p._filled, p._filled ? -1 : Math.Max(1, p._size * _scale)); break;
                    default:
                        var pts = new Vector2[49];
                        for (var i = 0; i < pts.Length; i++)
                        {
                            var t = Mathf.Tau * i / (pts.Length - 1);
                            pts[i] = r.GetCenter() + new Vector2(Mathf.Cos(t) * r.Size.X / 2, Mathf.Sin(t) * r.Size.Y / 2);
                        }
                        DrawPolyline(pts, outline, Math.Max(1, p._size * _scale));
                        break;
                }
                return;
            }
            if (p._tool == Tool.Stamp)
            {
                var s = p._swatch;
                var x0 = at.X - s.W / 2;
                var y0 = at.Y - s.H / 2;
                for (var y = 0; y < s.H; y++)
                    for (var x = 0; x < s.W; x++)
                        if (s.At(x, y) is var c && c != PaintLayer.None)
                            DrawRect(new Rect2(_origin + new Vector2(x0 + x, y0 + y) * _scale, Vector2.One * _scale), new Color(ToColor(c), 0.6f));
                DrawRect(new Rect2(_origin + new Vector2(x0, y0) * _scale, new Vector2(s.W, s.H) * _scale), outline, false);
                return;
            }
            if (p._tool is Tool.Brush or Tool.Eraser or Tool.Line or Tool.Rectangle or Tool.Ellipse)
            {
                var lo = -(p._size - 1) / 2;
                var tip = new Rect2(_origin + new Vector2(at.X + lo, at.Y + lo) * _scale, Vector2.One * p._size * _scale);
                if (p._round && p._size > 2) DrawArc(tip.GetCenter(), tip.Size.X / 2, 0, Mathf.Tau, 32, outline, 1);
                else DrawRect(tip, outline, false);
            }
        }

        public override void _GuiInput(InputEvent e)
        {
            switch (e)
            {
                case InputEventMouseButton { ButtonIndex: MouseButton.WheelUp or MouseButton.WheelDown, Pressed: true } wheel:
                    var zoom = Mathf.Clamp(_scale * (wheel.ButtonIndex == MouseButton.WheelUp ? 1.25f : 0.8f), 0.25f, 48);
                    _origin = wheel.Position - (wheel.Position - _origin) * zoom / _scale;
                    _scale = zoom;
                    break;
                case InputEventMouseButton { ButtonIndex: MouseButton.Right or MouseButton.Middle } pan:
                    _pan = pan.Pressed ? pan.Position : null;
                    break;
                case InputEventMouseButton { ButtonIndex: MouseButton.Left } click:
                    if (click.Pressed) Painter.Press(PixelAt(click.Position));
                    else Painter.Release(PixelAt(click.Position), click.ShiftPressed);
                    break;
                case InputEventMouseMotion motion:
                    _mouse = motion.Position;
                    if (_pan is { } from) { _origin += motion.Position - from; _pan = motion.Position; }
                    else if ((motion.ButtonMask & MouseButtonMask.Left) != 0) Painter.Drag(PixelAt(motion.Position), motion.ShiftPressed);
                    break;
            }
            QueueRedraw();
            AcceptEvent();
        }
    }
}
