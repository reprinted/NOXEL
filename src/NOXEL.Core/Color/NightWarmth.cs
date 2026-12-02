// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 reprinted

namespace Noxel.Core.Color;

/// <summary>Automatic blue-light filter ("Night warmth"): extra color temperature on a schedule.</summary>
public sealed record NightWarmthSettings
{
    public bool Enabled { get; init; }
    /// <summary>True: from sunset to sunrise at <see cref="Latitude"/>/<see cref="Longitude"/>. False: fixed times.</summary>
    public bool FollowSun { get; init; }
    public TimeSpan Start { get; init; } = new(21, 0, 0);
    public TimeSpan End { get; init; } = new(7, 0, 0);
    public double? Latitude { get; init; }
    public double? Longitude { get; init; }
    /// <summary>Extra warmth at full strength, on the Temperature scale (0..100).</summary>
    public double Warmth { get; init; } = 40;
    /// <summary>Fade in and out over this many minutes (0..120).</summary>
    public int FadeMinutes { get; init; } = 30;

    public NightWarmthSettings Sanitized() => this with
    {
        Start = Wrap(Start), End = Wrap(End),
        Latitude = Latitude is { } la && double.IsFinite(la) ? Math.Clamp(la, -90, 90) : null,
        Longitude = Longitude is { } lo && double.IsFinite(lo) ? Math.Clamp(lo, -180, 180) : null,
        Warmth = double.IsFinite(Warmth) ? Math.Clamp(Warmth, 0, 100) : 40,
        FadeMinutes = Math.Clamp(FadeMinutes, 0, 120),
    };

    private static TimeSpan Wrap(TimeSpan t) => TimeSpan.FromMinutes(((int)Math.Round(t.TotalMinutes) % 1440 + 1440) % 1440);
}

/// <summary>Schedule maths: how strong the warmth is at a given local time, and when it next changes.</summary>
public static class NightWarmth
{
    /// <summary>The night window (start, end) for this local date: fixed times or today's sunset to tomorrow's sunrise.</summary>
    public static (TimeSpan Start, TimeSpan End)? Window(NightWarmthSettings s, DateTime localDate, TimeSpan utcOffset)
    {
        if (!s.FollowSun) return (s.Start, s.End);
        if (s.Latitude is not { } lat || s.Longitude is not { } lon) return null;
        var sunset = SunTime(localDate, lat, lon, utcOffset, rising: false);
        var sunrise = SunTime(localDate.AddDays(1), lat, lon, utcOffset, rising: true);
        if (sunset is null || sunrise is null) return null;   // polar day or night: no sunset
        return (sunset.Value, sunrise.Value);
    }

    /// <summary>0..1: how much of the warmth applies at <paramref name="now"/> (local time), with fades at both ends.</summary>
    public static double Factor(NightWarmthSettings s, DateTime now, TimeSpan utcOffset)
    {
        if (!s.Enabled || s.Warmth <= 0) return 0;
        double best = 0;
        // Check yesterday's and today's windows (a night window crosses midnight).
        foreach (var day in new[] { now.Date.AddDays(-1), now.Date })
        {
            if (Window(s, day, utcOffset) is not { } w) continue;
            var start = day + w.Start;
            var end = (w.End > w.Start ? day : day.AddDays(1)) + w.End;
            if (end <= start) continue;
            double fade = Math.Max(0, s.FadeMinutes);
            double f;
            if (now < start || now >= end + TimeSpan.FromMinutes(0)) f = 0;
            else
            {
                double sinceStart = (now - start).TotalMinutes, toEnd = (end - now).TotalMinutes;
                f = 1;
                if (fade > 0) f = Math.Min(f, Math.Min(sinceStart / fade, toEnd / fade));
            }
            best = Math.Max(best, Math.Clamp(f, 0, 1));
        }
        return best;
    }

    /// <summary>
    /// Sunrise or sunset local time (NOAA general solar position formula, about ±2 minutes), or null when the sun
    /// doesn't rise or set that day.
    /// </summary>
    public static TimeSpan? SunTime(DateTime localDate, double latitude, double longitude, TimeSpan utcOffset, bool rising)
    {
        int n = localDate.DayOfYear;
        double gamma = 2 * Math.PI / (DateTime.IsLeapYear(localDate.Year) ? 366 : 365) * (n - 1);
        double eqTime = 229.18 * (0.000075 + 0.001868 * Math.Cos(gamma) - 0.032077 * Math.Sin(gamma) - 0.014615 * Math.Cos(2 * gamma) - 0.040849 * Math.Sin(2 * gamma));
        double decl = 0.006918 - 0.399912 * Math.Cos(gamma) + 0.070257 * Math.Sin(gamma) - 0.006758 * Math.Cos(2 * gamma)
                      + 0.000907 * Math.Sin(2 * gamma) - 0.002697 * Math.Cos(3 * gamma) + 0.00148 * Math.Sin(3 * gamma);
        double latRad = latitude * Math.PI / 180;
        double cosHa = Math.Cos(90.833 * Math.PI / 180) / (Math.Cos(latRad) * Math.Cos(decl)) - Math.Tan(latRad) * Math.Tan(decl);
        if (cosHa is < -1 or > 1) return null;
        double ha = Math.Acos(cosHa) * 180 / Math.PI;
        double utcMinutes = 720 - 4 * (longitude + (rising ? ha : -ha)) - eqTime;
        double local = utcMinutes + utcOffset.TotalMinutes;
        local = (local % 1440 + 1440) % 1440;
        return TimeSpan.FromMinutes(Math.Round(local));
    }

    /// <summary>When the factor next needs recomputing: during a fade every minute, otherwise at the next edge.</summary>
    public static TimeSpan NextCheck(NightWarmthSettings s, DateTime now, TimeSpan utcOffset)
    {
        double f = Factor(s, now, utcOffset);
        if (f is > 0 and < 1) return TimeSpan.FromMinutes(1);
        // Look ahead in 5-minute steps for the next change (cheap; runs once per change, not continuously).
        for (int m = 5; m <= 26 * 60; m += 5)
            if (Math.Abs(Factor(s, now.AddMinutes(m), utcOffset) - f) > 1e-6) return TimeSpan.FromMinutes(Math.Max(1, m - 5));
        return TimeSpan.FromHours(6);
    }
}
