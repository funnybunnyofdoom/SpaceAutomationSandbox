using System.Linq;
using Godot;
using SpaceAutomationSandbox.Simulation;

namespace SpaceAutomationSandbox.Core;

/// <summary>
/// The deep background (#181; the creator's choices: the tint by the star's type, soft dithered clouds, three layers). Behind the stars:
/// distant galaxies, then nebula clouds in the tint of the star system in view, then the stars, each moving more than the one behind as
/// the view moves. A tint eases into the next over a second or two. View only; nothing is saved.
/// </summary>
public partial class Main
{
    private const string BackdropShaderPath = "res://assets/shaders/backdrop.gdshader";

    /// <summary>Screen pixels each layer moves per metre the view moves.</summary>
    private const double FarParallax = 0.0004, MidParallax = 0.0015, NearParallax = 0.004;

    /// <summary>Whole periods of the shader's noise, so wrapping the offsets never shows.</summary>
    private const double FarPeriod = 131072, MidPeriod = 131072;

    private Node2D? _nebula;
    private ShaderMaterial? _nebulaMaterial;
    private Color _skyTint = new(0.25f, 0.35f, 0.6f), _skyTint2 = new(0.45f, 0.25f, 0.55f);
    private float _skySeed = -1;
    private BodyId _skyStar = BodyId.None;
    private float _skyStrength = 1;

    private void SetUpNebula()
    {
        if (!ResourceLoader.Exists(BackdropShaderPath)) return;
        _nebulaMaterial = new ShaderMaterial { Shader = GD.Load<Shader>(BackdropShaderPath) };
        _nebula = new Node2D { Name = "Nebula", ShowBehindParent = true, Material = _nebulaMaterial };
        _nebula.Draw += () => _nebula.DrawRect(new Rect2(-GetViewportRect().Size / 2 - Vector2.One * 2, GetViewportRect().Size + Vector2.One * 4), Colors.White);
        AddChild(_nebula);
    }

    /// <summary>Each frame: which system's sky, and how far each layer has moved.</summary>
    private void UpdateNebula(double delta)
    {
        if (_nebula is null || _nebulaMaterial is null) return;
        var shows = !(InMenu && !ShowsMenuScene) && !(_mapMode && _galaxyView) && (InMenu || _settings.Shows("screen.backdrop"));
        _nebula.Visible = shows;
        if (!shows) return;
        if (SkyStar() is { } star)
        {
            var (a, b) = SkyTints(star);
            if (_skyStar != star.Id && _skySeed < 0) (_skyTint, _skyTint2) = (a, b); // the first sky: no fade
            _skyStar = star.Id;
            var t = (float)System.Math.Min(1, delta * 1.5);
            (_skyTint, _skyTint2) = (_skyTint.Lerp(a, t), _skyTint2.Lerp(b, t));
            _skySeed = (float)(star.Id.Value % 97);
        }
        _nebulaMaterial.SetShaderParameter("tint", new Vector3(_skyTint.R, _skyTint.G, _skyTint.B));
        _nebulaMaterial.SetShaderParameter("tint2", new Vector3(_skyTint2.R, _skyTint2.G, _skyTint2.B));
        _nebulaMaterial.SetShaderParameter("seed", System.Math.Max(0, _skySeed));
        var strength = SkyStar() is { Nebula: true } ? 2.6f : 1f; // in a nebula, the sky is thick with it (#191)
        _skyStrength += (strength - _skyStrength) * (float)System.Math.Min(1, delta * 1.5);
        _nebulaMaterial.SetShaderParameter("strength", _skyStrength);
        _nebulaMaterial.SetShaderParameter("offset_far", Wrapped(FarParallax, FarPeriod));
        _nebulaMaterial.SetShaderParameter("offset_mid", Wrapped(MidParallax, MidPeriod));
        _nebula.QueueRedraw();
    }

    /// <summary>The view's place times a layer's parallax, wrapped to a period and snapped to the 2-pixel blocks.</summary>
    private Vector2 Wrapped(double parallax, double period)
    {
        double Wrap(double v) { var w = v * parallax % period; if (w < 0) w += period; return System.Math.Floor(w / 2) * 2; }
        return new Vector2((float)Wrap(_viewCentre.X), (float)Wrap(_viewCentre.Y));
    }

    /// <summary>How far the stars have moved, wrapped to the window: they're drawn in up to four copies.</summary>
    private Vector2 StarOffset(Vector2 size)
    {
        double Wrap(double v, double period) { var w = -v * NearParallax % period; if (w < 0) w += period; return System.Math.Floor(w); }
        return new Vector2((float)Wrap(_viewCentre.X, size.X), (float)Wrap(_viewCentre.Y, size.Y));
    }

    /// <summary>The system in view: the map's, else the star nearest the view.</summary>
    private CelestialBodyState? SkyStar()
    {
        if (_mapMode && MapStar() is { } shown) return shown;
        return _sector.Stars.OrderBy(s => _sector.GetPosition(s.Id).DistanceTo(_viewCentre)).ThenBy(s => s.Id.Value).FirstOrDefault();
    }

    /// <summary>A sky by the star's type, varied a little by the star, so two of a kind still differ.</summary>
    private static (Color, Color) SkyTints(CelestialBodyState star)
    {
        var (hue, sat) = star.StarClass switch { StarClass.Red => (0.97f, 0.7f), StarClass.Blue => (0.6f, 0.65f), StarClass.BlackHole => (0.78f, 0.6f), StarClass.Pulsar => (0.52f, 0.6f), _ => (0.1f, 0.6f) };
        hue += (BodyVariation(star.Id, 9) - 0.5f) * 0.14f;
        var second = hue + (BodyVariation(star.Id, 10) < 0.5f ? 0.11f : -0.11f);
        return (Color.FromHsv(hue - Mathf.Floor(hue), sat, 0.62f), Color.FromHsv(second - Mathf.Floor(second), sat * 0.85f, 0.55f));
    }
}
