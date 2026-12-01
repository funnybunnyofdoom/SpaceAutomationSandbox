using System;
using System.Collections.Generic;
using System.Linq;

namespace SpaceAutomationSandbox.Construction;

/// <summary>
/// A design's hull paint (#152): one picture over the whole craft, <see cref="CellPixels"/> pixels to a cell, aligned with the design
/// grid. Pixel (px, py) lies in cell (floor(px / 16), floor(py / 16)). A painted cell hides its part when the craft flies; its unpainted
/// pixels show as <see cref="Primer"/>. Only painted cells are kept, so an unpainted craft costs nothing. Immutable: edit with
/// <see cref="PaintCanvas"/>.
/// </summary>
public sealed class PaintLayer
{
    public const int CellPixels = 16;
    public const int CellArea = CellPixels * CellPixels;

    /// <summary>A pixel with no paint.</summary>
    public const uint None = 0xFFFFFFFF;

    /// <summary>What an unpainted pixel of a painted cell shows: grey-blue primer.</summary>
    public const uint Primer = 0x62788F;

    public static readonly PaintLayer Empty = new(new Dictionary<GridPos, uint[]>());

    private readonly Dictionary<GridPos, uint[]> _cells;

    /// <summary>Takes the arrays as they are: nobody may change them afterwards (<see cref="PaintCanvas"/> copies before writing).</summary>
    internal PaintLayer(Dictionary<GridPos, uint[]> cells) => _cells = cells;

    /// <summary>Painted cells and their 256 pixels (row by row, RGB or <see cref="None"/>).</summary>
    public IReadOnlyDictionary<GridPos, uint[]> Cells => _cells;

    public bool IsEmpty => _cells.Count == 0;

    public bool Painted(GridPos cell) => _cells.ContainsKey(cell);

    /// <summary>The pixel's colour, or <see cref="None"/>.</summary>
    public uint At(int px, int py)
    {
        var (cell, index) = Locate(px, py);
        return _cells.TryGetValue(cell, out var pixels) ? pixels[index] : None;
    }

    /// <summary>The cell a pixel lies in, and its index inside the cell.</summary>
    public static (GridPos Cell, int Index) Locate(int px, int py)
    {
        var cx = (int)Math.Floor(px / (double)CellPixels);
        var cy = (int)Math.Floor(py / (double)CellPixels);
        return (new GridPos(cx, cy), (py - cy * CellPixels) * CellPixels + (px - cx * CellPixels));
    }

    /// <summary>Only the cells <paramref name="keep"/> allows.</summary>
    public PaintLayer Keep(Func<GridPos, bool> keep)
    {
        if (_cells.Keys.All(keep)) return this;
        return new PaintLayer(_cells.Where(kv => keep(kv.Key)).ToDictionary(kv => kv.Key, kv => kv.Value));
    }

    /// <summary>The cell looks the same in both (painted alike, or unpainted in both).</summary>
    public bool SameCell(PaintLayer other, GridPos cell)
    {
        var a = _cells.TryGetValue(cell, out var x);
        var b = other._cells.TryGetValue(cell, out var y);
        return a == b && (!a || ReferenceEquals(x, y) || x!.AsSpan().SequenceEqual(y));
    }

    /// <summary>Cells painted here that look different in <paramref name="before"/>: what a repaint charges for.</summary>
    public int ChangedCells(PaintLayer before) => _cells.Keys.Count(c => !SameCell(before, c));

    public bool SameAs(PaintLayer other) => _cells.Count == other._cells.Count && _cells.Keys.All(c => SameCell(other, c));

    // --- Files: a palette, and each painted cell as one palette index (all one colour) or its 256 indices ---

    public PaintDto? ToDto()
    {
        if (IsEmpty) return null;
        var palette = new List<uint>();
        var index = new Dictionary<uint, int>();
        int Of(uint colour)
        {
            if (colour == None) return 0;
            if (!index.TryGetValue(colour, out var i)) { palette.Add(colour); index[colour] = i = palette.Count; }
            return i;
        }
        var cells = new List<PaintCellDto>();
        foreach (var (pos, pixels) in _cells.OrderBy(kv => kv.Key.Y).ThenBy(kv => kv.Key.X))
        {
            var bytes = new byte[CellArea * 2];
            var uniform = true;
            for (var i = 0; i < CellArea; i++)
            {
                var v = Of(pixels[i]);
                bytes[2 * i] = (byte)(v >> 8);
                bytes[2 * i + 1] = (byte)v;
                uniform &= pixels[i] == pixels[0];
            }
            cells.Add(new PaintCellDto { X = pos.X, Y = pos.Y, P = uniform ? (bytes[0] << 8 | bytes[1]).ToString(System.Globalization.CultureInfo.InvariantCulture) : Convert.ToBase64String(bytes) });
        }
        return new PaintDto { Palette = palette.Select(c => c.ToString("X6")).ToList(), Cells = cells };
    }

    public static PaintLayer FromDto(PaintDto? dto)
    {
        if (dto is null) return Empty;
        var palette = (dto.Palette ?? new List<string>()).Select(h => h.Length == 6 ? Convert.ToUInt32(h, 16) : throw new FormatException($"Paint colour '{h}' isn't RRGGBB.")).ToList();
        uint Colour(int i) => i == 0 ? None : i <= palette.Count ? palette[i - 1] : throw new FormatException($"Paint index {i} isn't in the palette.");
        var cells = new Dictionary<GridPos, uint[]>();
        foreach (var c in dto.Cells ?? new List<PaintCellDto>())
        {
            var pixels = new uint[CellArea];
            var text = c.P ?? throw new FormatException("A painted cell has no pixels.");
            if (int.TryParse(text, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var one))
                Array.Fill(pixels, Colour(one));
            else
            {
                var bytes = Convert.FromBase64String(text);
                if (bytes.Length != CellArea * 2) throw new FormatException("A painted cell needs 256 pixels.");
                for (var i = 0; i < CellArea; i++) pixels[i] = Colour(bytes[2 * i] << 8 | bytes[2 * i + 1]);
            }
            if (pixels.All(p => p == None)) continue;
            if (!cells.TryAdd(new GridPos(c.X, c.Y), pixels)) throw new FormatException($"Paint for ({c.X},{c.Y}) is there twice.");
        }
        return new PaintLayer(cells);
    }
}

/// <summary>A paint layer in a file: palette colours as RRGGBB, then cells (<c>p</c>: one palette index, or base64 of 256 big-endian 16-bit indices; 0 = no paint).</summary>
public sealed class PaintDto
{
    public List<string>? Palette { get; set; }
    public List<PaintCellDto>? Cells { get; set; }
}

public sealed class PaintCellDto
{
    public int X { get; set; }
    public int Y { get; set; }
    public string? P { get; set; }
}

/// <summary>
/// Paint being edited: set pixels, then take a <see cref="Snapshot"/> (cheap: cells not touched since are shared, never copied).
/// Only pixels over the design's cells can take paint.
/// </summary>
public sealed class PaintCanvas
{
    private readonly Dictionary<GridPos, uint[]> _cells;
    private readonly HashSet<GridPos> _owned = new();
    private readonly Func<GridPos, bool> _hasPart;

    public PaintCanvas(PaintLayer from, Func<GridPos, bool> hasPart)
    {
        _cells = new Dictionary<GridPos, uint[]>(from.Cells.ToDictionary(kv => kv.Key, kv => kv.Value));
        _hasPart = hasPart;
    }

    /// <summary>Cells changed since the last time <see cref="TakeChanged"/> was asked (for redrawing).</summary>
    private readonly HashSet<GridPos> _changed = new();

    public uint Get(int px, int py)
    {
        var (cell, index) = PaintLayer.Locate(px, py);
        return _cells.TryGetValue(cell, out var pixels) ? pixels[index] : PaintLayer.None;
    }

    public bool CanPaint(int px, int py) => _hasPart(PaintLayer.Locate(px, py).Cell);

    /// <summary>Paints one pixel (<see cref="PaintLayer.None"/> clears it); false if nothing changed or there's no part there.</summary>
    public bool Set(int px, int py, uint colour)
    {
        var (cell, index) = PaintLayer.Locate(px, py);
        if (!_hasPart(cell)) return false;
        if (!_cells.TryGetValue(cell, out var pixels))
        {
            if (colour == PaintLayer.None) return false;
            pixels = new uint[PaintLayer.CellArea];
            Array.Fill(pixels, PaintLayer.None);
            _cells[cell] = pixels;
            _owned.Add(cell);
        }
        if (pixels[index] == colour) return false;
        if (_owned.Add(cell)) _cells[cell] = pixels = (uint[])pixels.Clone(); // shared with a snapshot: copy first
        pixels[index] = colour;
        if (colour == PaintLayer.None && Array.TrueForAll(pixels, p => p == PaintLayer.None)) _cells.Remove(cell);
        _changed.Add(cell);
        return true;
    }

    /// <summary>The paint as it is now, for undo or saving.</summary>
    public PaintLayer Snapshot()
    {
        _owned.Clear();
        return new PaintLayer(new Dictionary<GridPos, uint[]>(_cells));
    }

    /// <summary>Back to an earlier snapshot.</summary>
    public void Restore(PaintLayer layer)
    {
        _changed.UnionWith(_cells.Keys);
        _cells.Clear();
        foreach (var (cell, pixels) in layer.Cells) _cells[cell] = pixels;
        _changed.UnionWith(_cells.Keys);
        _owned.Clear();
    }

    public IReadOnlyDictionary<GridPos, uint[]> Cells => _cells;

    public IReadOnlyCollection<GridPos> TakeChanged()
    {
        var changed = _changed.ToList();
        _changed.Clear();
        return changed;
    }
}
