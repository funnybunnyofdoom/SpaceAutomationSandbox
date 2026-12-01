using System;
using System.Globalization;

namespace SpaceAutomationSandbox.Simulation;

/// <summary>
/// The stardate (#155; the creator's choices): years since the game began, to three decimals, "Stardate 0.034". A year is one trip of
/// Home round its star as it was when the game began (<see cref="SectorState.YearS"/>: 20 to 120 hours of game time by default, by
/// seed). Time acceleration speeds it up like everything else. The calendar form, "Year 0, day 2, 14:32" (days of 24 hours), is for tooltips.
/// </summary>
public static class Stardate
{
    public const double DayS = 86_400;

    /// <summary>Years since the game began.</summary>
    public static double Years(double timeS, double yearS) => Math.Max(0, timeS) / yearS;

    /// <summary>"Stardate 0.034": never rounded up into the next thousandth before it's reached.</summary>
    public static string Text(double timeS, double yearS) => "Stardate " + (Math.Floor(Years(timeS, yearS) * 1000) / 1000).ToString("0.000", CultureInfo.InvariantCulture);

    /// <summary>"Year 0, day 2, 14:32" (days of 24 hours, counted from 1).</summary>
    public static string Calendar(double timeS, double yearS)
    {
        var t = Math.Max(0, timeS);
        var year = (long)(t / yearS);
        var inYear = t - year * yearS;
        var day = (long)(inYear / DayS) + 1;
        var inDay = inYear - (day - 1) * DayS;
        return string.Create(CultureInfo.InvariantCulture, $"Year {year}, day {day}, {(int)(inDay / 3600):00}:{(int)(inDay / 60) % 60:00}");
    }

    /// <summary>"87 hours (3.6 days)".</summary>
    public static string Length(double yearS) => string.Create(CultureInfo.InvariantCulture, $"{yearS / 3600:0} hours ({yearS / DayS:0.0} days)");
}
