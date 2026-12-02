// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 reprinted

namespace Noxel.Core.Display;

/// <summary>Pure desktop-layout arithmetic (positions in desktop pixels; the primary display sits at 0,0).</summary>
/// <summary>A display's rectangle on the desktop (desktop pixels).</summary>
public sealed record LayoutRect(string Id, string Name, int X, int Y, int W, int H);

public static class DisplayLayout
{
    /// <summary>Moves every position by (-dx, -dy): used to make the display at (dx, dy) the new 0,0 (primary).</summary>
    public static IReadOnlyList<(int X, int Y)> Shift(IReadOnlyList<(int X, int Y)> positions, int dx, int dy) =>
        positions.Select(p => (checked(p.X - dx), checked(p.Y - dy))).ToList();

    /// <summary>
    /// Snaps a dragged display to the closest valid spot: touching another display along an edge (at least one pixel
    /// of shared edge), never overlapping any display. Edges within <paramref name="snap"/> pixels of another display's
    /// matching edge are aligned (tops, bottoms, lefts, rights). Returns the original position when nothing fits.
    /// </summary>
    public static (int X, int Y) Snap(IReadOnlyList<LayoutRect> rects, int moved, int desiredX, int desiredY, int snap)
    {
        var m = rects[moved];
        var best = (m.X, m.Y);
        long bestDist = long.MaxValue;
        for (int i = 0; i < rects.Count; i++)
        {
            if (i == moved) continue;
            var o = rects[i];
            int AlignY(int y) => Math.Abs(y - o.Y) <= snap ? o.Y : Math.Abs(y + m.H - (o.Y + o.H)) <= snap ? o.Y + o.H - m.H : y;
            int AlignX(int x) => Math.Abs(x - o.X) <= snap ? o.X : Math.Abs(x + m.W - (o.X + o.W)) <= snap ? o.X + o.W - m.W : x;
            int ClampY(int y) => Math.Clamp(AlignY(y), o.Y - m.H + 1, o.Y + o.H - 1);
            int ClampX(int x) => Math.Clamp(AlignX(x), o.X - m.W + 1, o.X + o.W - 1);
            foreach (var (cx, cy) in new[]
            {
                (o.X - m.W, ClampY(desiredY)), (o.X + o.W, ClampY(desiredY)),
                (ClampX(desiredX), o.Y - m.H), (ClampX(desiredX), o.Y + o.H),
            })
            {
                var c = m with { X = cx, Y = cy };
                bool overlaps = false;
                for (int k = 0; k < rects.Count && !overlaps; k++) overlaps = k != moved && Overlaps(c, rects[k]);
                if (overlaps) continue;
                long dx = cx - desiredX, dy = cy - desiredY, dist = dx * dx + dy * dy;
                if (dist < bestDist) { bestDist = dist; best = (cx, cy); }
            }
        }
        return best;
    }

    public static bool Overlaps(LayoutRect a, LayoutRect b) =>
        a.X < b.X + b.W && b.X < a.X + a.W && a.Y < b.Y + b.H && b.Y < a.Y + a.H;

    /// <summary>True when the two share part of an edge (a corner alone doesn't count, as in Windows).</summary>
    public static bool Touches(LayoutRect a, LayoutRect b)
    {
        bool vOverlap = Math.Min(a.Y + a.H, b.Y + b.H) - Math.Max(a.Y, b.Y) > 0;
        bool hOverlap = Math.Min(a.X + a.W, b.X + b.W) - Math.Max(a.X, b.X) > 0;
        return ((a.X + a.W == b.X || b.X + b.W == a.X) && vOverlap) || ((a.Y + a.H == b.Y || b.Y + b.H == a.Y) && hOverlap);
    }

    /// <summary>Why an arrangement can't be applied (overlap, or a display not attached to the others), or null.</summary>
    public static string? WhyInvalid(IReadOnlyList<LayoutRect> rects)
    {
        for (int i = 0; i < rects.Count; i++)
            for (int j = i + 1; j < rects.Count; j++)
                if (Overlaps(rects[i], rects[j])) return $"{rects[i].Name} and {rects[j].Name} overlap.";
        if (rects.Count < 2) return null;
        var seen = new HashSet<int> { 0 };
        var queue = new Queue<int>(new[] { 0 });
        while (queue.Count > 0)
        {
            int a = queue.Dequeue();
            for (int b = 0; b < rects.Count; b++)
                if (!seen.Contains(b) && Touches(rects[a], rects[b])) { seen.Add(b); queue.Enqueue(b); }
        }
        var loose = rects.Where((_, i) => !seen.Contains(i)).ToList();
        return loose.Count == 0 ? null : $"{loose[0].Name} doesn't touch the other displays. Displays have to share an edge.";
    }

    /// <summary>Shifts everything so the given display (the primary) sits at 0,0 again.</summary>
    public static IReadOnlyList<LayoutRect> Normalize(IReadOnlyList<LayoutRect> rects, int primary)
    {
        int dx = rects[primary].X, dy = rects[primary].Y;
        return rects.Select(r => r with { X = r.X - dx, Y = r.Y - dy }).ToList();
    }

    /// <summary>Why a display can't be made the main display now, or null if it can.</summary>
    public static string? WhyNotPrimary(MonitorInfo display, IReadOnlyList<MonitorInfo> displays)
    {
        if (!display.IsActive) return "Reconnect this display first.";
        if (display.IsPrimary) return null;
        if (displays.Count(d => d.IsActive) < 2) return "There's only one display on the desktop.";
        return null;
    }
}
