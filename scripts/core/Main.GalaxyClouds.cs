using System.Collections.Generic;
using System.Linq;
using Godot;
using SpaceAutomationSandbox.Simulation;

namespace SpaceAutomationSandbox.Core;

/// <summary>
/// The galaxy view's pass (#184; the creator's choices: decorative clouds for now, lanes that pulse with your traffic and your trade with
/// civilizations). Nebula clouds are a small pixel picture made once per layout, each cloud in the sky tint of the nearest system (#181),
/// thicker round the systems; lanes carry moving lights, more with more ships. View only; nothing is saved.
/// </summary>
public partial class Main
{
    /// <summary>The clouds' picture is this many screen pixels per pixel.</summary>
    private const int GalaxyCloudPixel = 4;

    private ImageTexture? _galaxyClouds;
    private int _galaxyCloudsKey;

    /// <summary>The clouds behind the galaxy's systems, made again only when the window or the systems' places change.</summary>
    private void DrawGalaxyClouds(IReadOnlyList<(CelestialBodyState Star, Vector2 At)> systems)
    {
        var size = GetViewportRect().Size;
        var key = System.HashCode.Combine(size, systems.Count, systems.Aggregate(17, (h, s) => System.HashCode.Combine(h, s.Star.Id.Value, Mathf.RoundToInt(s.At.X), Mathf.RoundToInt(s.At.Y))));
        if (_galaxyClouds is null || key != _galaxyCloudsKey)
        {
            _galaxyCloudsKey = key;
            _galaxyClouds = ImageTexture.CreateFromImage(CloudImage(size, systems));
        }
        DrawTextureRect(_galaxyClouds, new Rect2(-size / 2, size), false);
    }

    private static Image CloudImage(Vector2 size, IReadOnlyList<(CelestialBodyState Star, Vector2 At)> systems)
    {
        var w = Mathf.CeilToInt(size.X / GalaxyCloudPixel);
        var h = Mathf.CeilToInt(size.Y / GalaxyCloudPixel);
        var image = Image.CreateEmpty(System.Math.Max(1, w), System.Math.Max(1, h), false, Image.Format.Rgba8);
        var tints = systems.Select(s => SkyTints(s.Star)).ToList();
        var neutral = new Color(0.42f, 0.3f, 0.6f);
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
            {
                var px = new Vector2(x * GalaxyCloudPixel, y * GalaxyCloudPixel) - size / 2;
                var n = Noise(px / 220f) * 0.5f + Noise(px / 110f + new Vector2(11, 3)) * 0.3f + Noise(px / 55f + new Vector2(23, 7)) * 0.2f;
                var (near, gap) = (-1, float.MaxValue);
                for (var i = 0; i < systems.Count; i++)
                    if (systems[i].At.DistanceTo(px) is var d && d < gap) (near, gap) = (i, d);
                var round = near < 0 ? 0 : Mathf.Clamp(1 - gap / (systems[near].Star.Nebula ? 420f : 260f), 0, 1) * (systems[near].Star.Nebula ? 1.6f : 1); // thicker round a system, much more in a nebula (#191)
                var c = Mathf.Clamp((n - 0.55f + 0.25f * round) * 3f, 0, 1);
                var band = Mathf.Floor(c * 4 + Bayer(x, y) * 0.9f) / 4f; // dithered steps, like every sky
                if (band <= 0) continue;
                var tint = near < 0 ? neutral : neutral.Lerp(c > 0.6f ? tints[near].Item2 : tints[near].Item1, 0.35f + 0.65f * round);
                image.SetPixel(x, y, new Color(tint, band * 0.22f));
            }
        return image;
    }

    private static float Bayer(int x, int y)
    {
        int cx = x & 3, cy = y & 3;
        var v = (((cx ^ cy) & 1) << 3) | ((cy & 1) << 2) | ((cx ^ cy) & 2) | ((cy & 2) >> 1);
        return (v + 0.5f) / 16f;
    }

    private static float Hash(float x, float y) => Mathf.PosMod(Mathf.Sin(x * 12.9898f + y * 78.233f) * 43758.547f, 1f);

    private static float Noise(Vector2 p)
    {
        var c = p.Floor();
        var f = p - c;
        f = f * f * (Vector2.One * 3 - 2 * f);
        var a = Mathf.Lerp(Hash(c.X, c.Y), Hash(c.X + 1, c.Y), f.X);
        var b = Mathf.Lerp(Hash(c.X, c.Y + 1), Hash(c.X + 1, c.Y + 1), f.X);
        return Mathf.Lerp(a, b, f.Y);
    }

    /// <summary>Lights moving along a lane between two systems, both ways: one per two ships, from 1 to 6.</summary>
    private void DrawLanePulses(Vector2 from, Vector2 to, int ships, Color color, float ui, int salt)
    {
        var count = Mathf.Clamp(1 + ships / 2, 1, 6);
        var length = from.DistanceTo(to);
        if (length < 1) return;
        var seconds = Time.GetTicksMsec() / 1000.0;
        var crossing = 2.5 + length / (160 * ui); // seconds to cross
        for (var i = 0; i < count; i++)
        {
            var t = (float)((seconds / crossing + (double)i / count + salt * 0.13) % 1.0);
            var at = i % 2 == 0 ? from.Lerp(to, t) : to.Lerp(from, t);
            var fade = Mathf.Min(1, Mathf.Min(t, 1 - t) * 8); // in and out at the systems
            var s = Mathf.Round(4 * ui);
            DrawRect(new Rect2((at - new Vector2(s, s) / 2).Round(), new Vector2(s, s)), new Color(color, 0.95f * fade));
            DrawRect(new Rect2((at - new Vector2(s, s) * 1.5f).Round(), new Vector2(s, s) * 3), new Color(color, 0.18f * fade));
        }
    }
}
