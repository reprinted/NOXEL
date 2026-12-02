// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 reprinted

using System.Globalization;
using System.Text;

namespace Noxel.Core.Display;

public sealed record SpecRow(string Label, string Value);
public sealed record SpecSection(string Title, IReadOnlyList<SpecRow> Rows);

/// <summary>
/// Turns a parsed EDID (what the monitor says about itself) plus what Windows reports into readable sections.
/// Serial numbers are left out on purpose: they identify one physical unit and add nothing here.
/// </summary>
public static class EdidReport
{
    private static readonly CultureInfo C = CultureInfo.InvariantCulture;

    public static IReadOnlyList<SpecSection> Build(EdidInfo? e, MonitorInfo? windows)
    {
        var list = new List<SpecSection>();

        var id = new List<SpecRow>();
        if (e?.Name is { } n) id.Add(new("Model", n));
        if (e is not null)
        {
            id.Add(new("Manufacturer code", $"{e.ManufacturerId} · product {e.ProductCode:X4}"));
            id.Add(new(e.YearIsModelYear ? "Model year" : "Made", e.Week > 0 && !e.YearIsModelYear ? $"Week {e.Week}, {e.Year}" : e.Year.ToString(C)));
            id.Add(new("EDID version", e.Version + (e.ExtensionCount > 0 ? $" + {Extensions(e)}" : "")));
        }
        if (windows is not null)
        {
            id.Add(new("Connection", windows.Connection));
            if (windows.AdapterName.Length > 0) id.Add(new("Graphics card", windows.AdapterName));
        }
        Add(list, "Identity", id);

        var panel = new List<SpecRow>();
        if (e is not null)
        {
            if (e.WidthCm > 0 && e.HeightCm > 0)
                panel.Add(new("Screen size", $"{e.DiagonalInches.ToString("0.0", C)}\" ({e.WidthCm} × {e.HeightCm} cm)"));
            if (e.BitsPerColor is { } b) panel.Add(new("Color depth", $"{b} bits per color"));
            if (e.Interface is { } i) panel.Add(new("Input type", i));
            if (e.Preferred is { } p) panel.Add(new("Preferred timing", p.ToString()));
            if (e.MaxTimingRefresh > 0) panel.Add(new("Highest advertised refresh", RefreshFormat.Exact(e.MaxTimingRefresh)));
            if (e.Range is { } r)
            {
                panel.Add(new("Refresh range", $"{r.MinV}–{r.MaxV} Hz"));
                if (r.MaxPixelClockMHz is { } pc) panel.Add(new("Max pixel clock", $"{pc} MHz"));
            }
        }
        if (windows is { IsActive: true })
        {
            panel.Add(new("Current mode (Windows)", $"{windows.Current.Width}×{windows.Current.Height} at {windows.CurrentRefreshText}"));
            if (windows.HasPreferred) panel.Add(new("Native resolution (Windows)", $"{windows.PreferredWidth}×{windows.PreferredHeight}"));
            panel.Add(new("Modes offered by the driver", windows.Modes.Count.ToString(C)));
        }
        Add(list, "Panel", panel);

        var color = new List<SpecRow>();
        if (e?.Gamma is { } g) color.Add(new("Gamma", g.ToString("0.00", C)));
        if (e?.Colors is { } c)
        {
            color.Add(new("Red / green / blue (x, y)", $"{XY(c.Rx, c.Ry)} · {XY(c.Gx, c.Gy)} · {XY(c.Bx, c.By)}"));
            color.Add(new("White point (x, y)", XY(c.Wx, c.Wy)));
        }
        if (e is { Colorimetry.Count: > 0 }) color.Add(new("Extra color spaces", string.Join(", ", e.Colorimetry)));
        if (e?.YCbCr444 is { } y4) color.Add(new("YCbCr", y4 && e.YCbCr422 == true ? "4:4:4 and 4:2:2" : y4 ? "4:4:4" : e.YCbCr422 == true ? "4:2:2" : "Not supported"));
        if (e?.Hdr is { } h)
        {
            var eotf = new List<string>();
            if (h.Pq) eotf.Add("HDR10 (PQ)");
            if (h.Hlg) eotf.Add("HLG");
            if (h.TraditionalHdr) eotf.Add("traditional HDR");
            color.Add(new("HDR formats", eotf.Count > 0 ? string.Join(", ", eotf) : "None"));
            if (h.MaxLuminance > 0) color.Add(new("Peak brightness (declared)", $"{h.MaxLuminance.ToString("0", C)} cd/m²"));
            if (h.MaxFrameAverage > 0) color.Add(new("Full-frame brightness (declared)", $"{h.MaxFrameAverage.ToString("0", C)} cd/m²"));
            if (h.MinLuminance > 0) color.Add(new("Black level (declared)", $"{h.MinLuminance.ToString("0.####", C)} cd/m²"));
        }
        if (windows is { IsActive: true })
            color.Add(new("HDR in Windows", !windows.HdrSupported ? "Not supported" : windows.HdrEnabled ? "On" : "Off"));
        if (windows is { IccProfile.Length: > 0 }) color.Add(new("Color profile", windows.IccProfile));
        Add(list, "Color", color);

        var link = new List<SpecRow>();
        if (e?.HdmiMaxTmdsMHz is { } t) link.Add(new("HDMI max TMDS clock", $"{t} MHz"));
        if (e?.HdmiForum == true) link.Add(new("HDMI 2.x (HDMI Forum)", e.HdmiForumMaxTmdsMHz is { } f ? $"Yes, up to {f} MHz" : "Yes"));
        if (e?.BasicAudio is { } a) link.Add(new("Audio", a ? (e.AudioFormats.Count > 0 ? string.Join(", ", e.AudioFormats) : "Yes") : "No"));
        Add(list, "Connection features", link);

        if (e is { Timings.Count: > 0 })
            list.Add(new SpecSection("Advertised timings", new[] { new SpecRow("", string.Join("  ·  ", e.Timings.Select(x => x.ToString()))) }));

        if (e is { Warnings.Count: > 0 }) Add(list, "Notes", e.Warnings.Select(w => new SpecRow("", w)).ToList());
        return list;
    }

    /// <summary>Plain text of the report, for "Copy".</summary>
    public static string ToText(string title, IReadOnlyList<SpecSection> sections)
    {
        var sb = new StringBuilder(title).AppendLine();
        foreach (var s in sections)
        {
            sb.AppendLine().AppendLine(s.Title);
            foreach (var r in s.Rows)
                foreach (var line in r.Value.Split('\n'))
                    sb.AppendLine(r.Label.Length > 0 ? $"  {r.Label}: {line}" : $"  {line}");
        }
        return sb.ToString();
    }

    private static string Extensions(EdidInfo e)
    {
        var parts = new List<string>();
        if (e.CtaRevision is { } r) parts.Add($"CTA-861 rev {r}");
        if (e.DisplayIdVersion is { } d) parts.Add($"DisplayID {d}");
        return parts.Count > 0 ? string.Join(", ", parts) : $"{e.ExtensionCount} extension(s)";
    }

    private static string XY(double x, double y) => $"{x.ToString("0.000", C)}, {y.ToString("0.000", C)}";

    private static void Add(List<SpecSection> list, string title, List<SpecRow> rows)
    {
        if (rows.Count > 0) list.Add(new SpecSection(title, rows));
    }
}
