using System;

namespace SpaceAutomationSandbox.Simulation;

/// <summary>
/// On-rails circular orbit around a parent body. PLACEHOLDER approved for Phase 1
/// (docs/06): position is a pure function of simulation time, with no integration,
/// so it can't drift and is identical at any tick rate. Real orbital mechanics are an
/// open question; the period is set directly rather than derived from gravity.
/// </summary>
/// <summary>A move from one circular orbit to another round the same parent (#127), between two times; smooth in radius and speed.</summary>
public sealed record OrbitMove(double StartS, double EndS, double FromRadiusM, double FromPeriodS, double FromPhaseRad)
{
    public double Seconds => EndS - StartS;

    /// <summary>A move to another parent (#131): the parent of the old circle; none for a move round the same parent.</summary>
    public BodyId FromParent { get; init; }

    public bool IsTransfer => !FromParent.IsNone;

    /// <summary>How far through, smoothly: 0 before the start, 1 after the end, and its rate of change.</summary>
    public (double Share, double Rate) Smooth(double timeS)
    {
        if (timeS <= StartS) return (0, 0);
        if (timeS >= EndS) return (1, 0);
        var u = (timeS - StartS) / Seconds;
        return (u * u * (3 - 2 * u), 6 * u * (1 - u) / Seconds);
    }
}

public sealed record CircularOrbit(BodyId Parent, double RadiusM, double PeriodS, double PhaseAtZeroRad)
{
    /// <summary>A move to this orbit under way (#127): before its start the old orbit, during it a smooth blend, after it this one.</summary>
    public OrbitMove? Move { get; init; }

    /// <summary>
    /// A move from <paramref name="from"/> to a circle of <paramref name="radiusM"/>, between two times: its period by Kepler's third law from the
    /// old one, and its phase so that the angle carries on without a jump. Pure function of time.
    /// </summary>
    public static CircularOrbit Moving(CircularOrbit from, double startS, double endS, double radiusM)
    {
        var period = from.PeriodS * Math.Pow(radiusM / from.RadiusM, 1.5);
        var move = new OrbitMove(startS, endS, from.RadiusM, from.PeriodS, from.PhaseAtZeroRad);
        var (w0, w1) = (2 * Math.PI / from.PeriodS, 2 * Math.PI / period);
        var endAngle = from.PhaseAtZeroRad + w0 * endS + (w1 - w0) * move.Seconds * 0.5;
        return new CircularOrbit(from.Parent, radiusM, period, endAngle - w1 * endS) { Move = move };
    }

    /// <summary>
    /// A move to a circle round another parent (#131), between two times, arriving at <paramref name="arriveAngleRad"/> from the new parent. During it
    /// the body eases from its old circle (round the old parent) to the new one: this orbit's offset is the blend of the two circles' offsets, and
    /// the sector adds the old parent's offset from the new one, fading as the move goes (<see cref="FromParentWeight"/>). A pure function of time.
    /// </summary>
    public static CircularOrbit Transfer(CircularOrbit from, double startS, double endS, BodyId toParent, double radiusM, double periodS, double arriveAngleRad)
    {
        var move = new OrbitMove(startS, endS, from.RadiusM, from.PeriodS, from.PhaseAtZeroRad) { FromParent = from.Parent };
        return new CircularOrbit(toParent, radiusM, periodS, arriveAngleRad - 2 * Math.PI * endS / periodS) { Move = move };
    }

    /// <summary>For a move to another parent: how much of the old parent's offset from the new one to add (1 before, 0 after), and its rate.</summary>
    public (double Weight, double Rate) FromParentWeight(double timeS)
    {
        if (Move is not { IsTransfer: true } m) return (0, 0);
        var (share, rate) = m.Smooth(timeS);
        return (1 - share, -rate);
    }

    private Vector2D OldOffset(double timeS)
    {
        var a = Move!.FromPhaseRad + 2.0 * Math.PI * (timeS / Move.FromPeriodS);
        return new Vector2D(Math.Cos(a) * Move.FromRadiusM, Math.Sin(a) * Move.FromRadiusM);
    }

    private Vector2D OldVelocity(double timeS)
    {
        var w = 2.0 * Math.PI / Move!.FromPeriodS;
        var a = Move.FromPhaseRad + w * timeS;
        return new Vector2D(-Math.Sin(a) * Move.FromRadiusM * w, Math.Cos(a) * Move.FromRadiusM * w);
    }

    private Vector2D NewOffset(double timeS)
    {
        var a = PhaseAtZeroRad + 2.0 * Math.PI * (timeS / PeriodS);
        return new Vector2D(Math.Cos(a) * RadiusM, Math.Sin(a) * RadiusM);
    }

    private Vector2D NewVelocity(double timeS)
    {
        var w = 2.0 * Math.PI / PeriodS;
        var a = PhaseAtZeroRad + w * timeS;
        return new Vector2D(-Math.Sin(a) * RadiusM * w, Math.Cos(a) * RadiusM * w);
    }

    /// <summary>The move done: just the new circle.</summary>
    public CircularOrbit Settled() => this with { Move = null };

    /// <summary>The move stopped at a time: a circle where it was then, its period by Kepler's law.</summary>
    public CircularOrbit StoppedAt(double timeS)
    {
        if (Move is null) return this;
        var (radius, angle, _, _) = Blend(timeS);
        var period = Move.FromPeriodS * Math.Pow(radius / Move.FromRadiusM, 1.5);
        return new CircularOrbit(Parent, radius, period, angle - 2 * Math.PI * timeS / period);
    }

    /// <summary>Radius, angle and their rates of change during the move.</summary>
    private (double Radius, double Angle, double RadiusRate, double AngleRate) Blend(double timeS)
    {
        var m = Move!;
        var u = Math.Clamp((timeS - m.StartS) / m.Seconds, 0, 1);
        var smooth = u * u * (3 - 2 * u);
        var (w0, w1) = (2 * Math.PI / m.FromPeriodS, 2 * Math.PI / PeriodS);
        var radius = m.FromRadiusM + (RadiusM - m.FromRadiusM) * smooth;
        var angle = m.FromPhaseRad + w0 * timeS + (w1 - w0) * m.Seconds * (u * u * u - u * u * u * u / 2);
        return (radius, angle, (RadiusM - m.FromRadiusM) * 6 * u * (1 - u) / m.Seconds, w0 + (w1 - w0) * smooth);
    }

    /// <summary>Where a move stands at a time: before, during (with the blend) or after.</summary>
    private int Stage(double timeS) => Move is null ? 2 : timeS < Move.StartS ? 0 : timeS < Move.EndS ? 1 : 2;

    /// <summary>0: a circle. Above, an ellipse with the parent at a focus (comets, #123): <see cref="RadiusM"/> is half its long axis and the phase is the mean anomaly.</summary>
    public double Eccentricity { get; init; }

    /// <summary>Direction from the parent to the ellipse's nearest point.</summary>
    public double PeriapsisRad { get; init; }

    /// <summary>The eccentric anomaly: Kepler's equation, by a fixed number of Newton steps (the same everywhere).</summary>
    private double EccentricAnomaly(double timeS)
    {
        var mean = Math.IEEERemainder(PhaseAtZeroRad + 2.0 * Math.PI * (timeS / PeriodS), 2 * Math.PI);
        var e = mean + Eccentricity * Math.Sin(mean);
        for (var i = 0; i < 12; i++) e -= (e - Eccentricity * Math.Sin(e) - mean) / (1 - Eccentricity * Math.Cos(e));
        return e;
    }

    private Vector2D Turned(double x, double y)
    {
        var (sin, cos) = Math.SinCos(PeriapsisRad);
        return new Vector2D(x * cos - y * sin, x * sin + y * cos);
    }

    /// <summary>A point of its path, by eccentric anomaly (for drawing).</summary>
    public Vector2D PathPoint(double anomaly) => Turned(RadiusM * (Math.Cos(anomaly) - Eccentricity), RadiusM * Math.Sqrt(1 - Eccentricity * Eccentricity) * Math.Sin(anomaly));

    /// <summary>Offset from the parent's centre at <paramref name="timeS"/> seconds of simulation time.</summary>
    public Vector2D OffsetAt(double timeS)
    {
        switch (Stage(timeS))
        {
            case 0:
                var a0 = Move!.FromPhaseRad + 2.0 * Math.PI * (timeS / Move.FromPeriodS);
                return new Vector2D(Math.Cos(a0) * Move.FromRadiusM, Math.Sin(a0) * Move.FromRadiusM);
            case 1 when Move!.IsTransfer:
            {
                var (s, _) = Move.Smooth(timeS);
                return OldOffset(timeS) * (1 - s) + NewOffset(timeS) * s;
            }
            case 1:
                var (r, a, _, _) = Blend(timeS);
                return new Vector2D(Math.Cos(a) * r, Math.Sin(a) * r);
        }
        if (Eccentricity > 0) return PathPoint(EccentricAnomaly(timeS));
        var angle = PhaseAtZeroRad + 2.0 * Math.PI * (timeS / PeriodS);
        return new Vector2D(Math.Cos(angle) * RadiusM, Math.Sin(angle) * RadiusM);
    }

    /// <summary>Velocity relative to the parent at <paramref name="timeS"/> (exact derivative of <see cref="OffsetAt"/>).</summary>
    public Vector2D VelocityAt(double timeS)
    {
        switch (Stage(timeS))
        {
            case 0:
                var w = 2.0 * Math.PI / Move!.FromPeriodS;
                var a0 = Move.FromPhaseRad + w * timeS;
                return new Vector2D(-Math.Sin(a0) * Move.FromRadiusM * w, Math.Cos(a0) * Move.FromRadiusM * w);
            case 1 when Move!.IsTransfer:
            {
                var (s, rate) = Move.Smooth(timeS);
                return OldVelocity(timeS) * (1 - s) + NewVelocity(timeS) * s + (NewOffset(timeS) - OldOffset(timeS)) * rate;
            }
            case 1:
                var (r, a, dr, da) = Blend(timeS);
                var (sin, cos) = Math.SinCos(a);
                return new Vector2D(dr * cos - r * da * sin, dr * sin + r * da * cos);
        }
        if (Eccentricity > 0)
        {
            var e = EccentricAnomaly(timeS);
            var rate = 2.0 * Math.PI / PeriodS / (1 - Eccentricity * Math.Cos(e));
            return Turned(-RadiusM * Math.Sin(e) * rate, RadiusM * Math.Sqrt(1 - Eccentricity * Eccentricity) * Math.Cos(e) * rate);
        }
        var omega = 2.0 * Math.PI / PeriodS;
        var angle = PhaseAtZeroRad + omega * timeS;
        return new Vector2D(-Math.Sin(angle) * RadiusM * omega, Math.Cos(angle) * RadiusM * omega);
    }

    /// <summary>Orbital speed, constant for a circle.</summary>
    public double SpeedMps => 2.0 * Math.PI * RadiusM / PeriodS;
}
