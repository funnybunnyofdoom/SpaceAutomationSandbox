using SpaceAutomationSandbox.Construction;

namespace SpaceAutomationSandbox.Core;

/// <summary>A painted cell's pixels as drawn (#152): unpainted pixels show primer, and the craft's outer edges are a shade darker.</summary>
internal static class HullFinishTexture
{
    /// <summary>Which sides of the cell face out of the craft: 1 front, 2 right, 4 back, 8 left. Neighbouring cells share one surface.</summary>
    public static int Edges(ShipDesign design, GridPos p)
    {
        var mask = 0;
        if (design.IndexOf(new GridPos(p.X, p.Y - 1)) < 0) mask |= 1;
        if (design.IndexOf(new GridPos(p.X + 1, p.Y)) < 0) mask |= 2;
        if (design.IndexOf(new GridPos(p.X, p.Y + 1)) < 0) mask |= 4;
        if (design.IndexOf(new GridPos(p.X - 1, p.Y)) < 0) mask |= 8;
        return mask;
    }

    /// <summary>Writes a cell's 16 x 16 RGBA pixels into <paramref name="rgba"/> at (x, y) of an image <paramref name="stride"/> pixels wide.</summary>
    public static void Write(uint[] pixels, int edges, byte[] rgba, int stride, int x, int y)
    {
        const int n = PaintLayer.CellPixels;
        for (var py = 0; py < n; py++)
            for (var px = 0; px < n; px++)
            {
                var colour = pixels[py * n + px];
                if (colour == PaintLayer.None) colour = PaintLayer.Primer;
                var edge = px == 0 && (edges & 8) != 0 || px == n - 1 && (edges & 2) != 0 || py == 0 && (edges & 1) != 0 || py == n - 1 && (edges & 4) != 0;
                var at = ((y + py) * stride + x + px) * 4;
                for (var c = 0; c < 3; c++)
                {
                    var v = (byte)(colour >> (16 - 8 * c));
                    rgba[at + c] = edge ? (byte)(v * 3 / 4) : v;
                }
                rgba[at + 3] = 255;
            }
    }
}
