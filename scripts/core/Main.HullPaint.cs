using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Godot;
using SpaceAutomationSandbox.Construction;
using SpaceAutomationSandbox.Simulation;

namespace SpaceAutomationSandbox.Core;

/// <summary>Hull paint in the world (#152): a painted cell hides its part. Each design's paint becomes a few textures, made once.</summary>
public partial class Main
{
    private sealed record PaintChunk(Vector2 Position, Texture2D Texture);
    private readonly ConditionalWeakTable<ShipDesign, List<PaintChunk>> _paintChunks = new();

    /// <summary>The paint in blocks of up to 16 x 16 cells (256 x 256 pixels a texture, even for big or sparse craft).</summary>
    private static List<PaintChunk> MakePaintChunks(ShipDesign design)
    {
        const int span = 16, n = PaintLayer.CellPixels;
        var result = new List<PaintChunk>();
        foreach (var group in design.Paint.Cells.GroupBy(kv => new Vector2I(Mathf.FloorToInt(kv.Key.X / (float)span), Mathf.FloorToInt(kv.Key.Y / (float)span))))
        {
            int x = group.Min(kv => kv.Key.X), y = group.Min(kv => kv.Key.Y);
            int w = (group.Max(kv => kv.Key.X) - x + 1) * n, h = (group.Max(kv => kv.Key.Y) - y + 1) * n;
            var rgba = new byte[w * h * 4]; // what isn't painted stays clear
            foreach (var (pos, pixels) in group)
                HullFinishTexture.Write(pixels, HullFinishTexture.Edges(design, pos), rgba, w, (pos.X - x) * n, (pos.Y - y) * n);
            result.Add(new PaintChunk(new Vector2(x - 0.5f, y - 0.5f), ImageTexture.CreateFromImage(Image.CreateFromData(w, h, false, Image.Format.Rgba8, rgba))));
        }
        return result;
    }

    /// <summary>Draws a craft's paint over where its painted parts would be.</summary>
    private void DrawFinish(CraftState craft, Vector2 centre, float heading, float cellPx)
    {
        if (craft.Design.Paint.IsEmpty) return;
        var chunks = _paintChunks.GetValue(craft.Design, MakePaintChunks);
        var transform = new Transform2D(heading, centre).ScaledLocal(Vector2.One * cellPx)
            .TranslatedLocal(new Vector2((float)-craft.Stats.CenterOfMassX, (float)-craft.Stats.CenterOfMassY));
        DrawSetTransformMatrix(transform);
        foreach (var chunk in chunks)
            DrawTextureRect(chunk.Texture, new Rect2(chunk.Position, chunk.Texture.GetSize() / PaintLayer.CellPixels), false);
        DrawSetTransformMatrix(Transform2D.Identity);
    }
}
