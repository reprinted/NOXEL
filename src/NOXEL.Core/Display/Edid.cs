// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 reprinted

using System.Text;

namespace Noxel.Core.Display;

/// <summary>A detailed timing (from the EDID base block, a CTA-861 extension or DisplayID).</summary>
public sealed record EdidTiming(int Width, int Height, double RefreshHz, double PixelClockMHz, bool Interlaced, string Source)
{
    public override string ToString() => $"{Width}×{Height} @ {RefreshFormat.Exact(RefreshHz)}{(Interlaced ? " (interlaced)" : "")}";
}

public sealed record Chromaticity(double Rx, double Ry, double Gx, double Gy, double Bx, double By, double Wx, double Wy);

/// <summary>HDR static metadata from a CTA-861 extension. Luminance in cd/m², 0 when not given.</summary>
public sealed record HdrStaticMetadata(bool Sdr, bool TraditionalHdr, bool Pq, bool Hlg, double MaxLuminance, double MaxFrameAverage, double MinLuminance);

/// <summary>
/// Read-only EDID parse: base block (1.3/1.4), CTA-861 extensions and DisplayID extensions. Never throws on bad data;
/// problems are listed in <see cref="Warnings"/>. Values that a block doesn't contain stay null.
/// </summary>
public sealed class EdidInfo
{
    public string ManufacturerId { get; init; } = "";
    public ushort ProductCode { get; init; }
    public uint SerialNumber { get; init; }
    public int Week { get; init; }
    public int Year { get; init; }
    public bool YearIsModelYear { get; init; }
    public string Version { get; init; } = "";
    public bool Digital { get; init; }
    public int? BitsPerColor { get; init; }
    public string? Interface { get; init; }
    public int WidthCm { get; init; }
    public int HeightCm { get; init; }
    public double? Gamma { get; init; }
    public Chromaticity? Colors { get; init; }
    public string? Name { get; init; }
    public string? SerialText { get; init; }
    public (int MinV, int MaxV, int MinHkHz, int MaxHkHz, int? MaxPixelClockMHz)? Range { get; init; }
    public IReadOnlyList<EdidTiming> Timings { get; init; } = Array.Empty<EdidTiming>();
    public EdidTiming? Preferred { get; init; }
    public int ExtensionCount { get; init; }

    // CTA-861
    public int? CtaRevision { get; init; }
    public bool? YCbCr444 { get; init; }
    public bool? YCbCr422 { get; init; }
    public bool? BasicAudio { get; init; }
    public IReadOnlyList<string> AudioFormats { get; init; } = Array.Empty<string>();
    public IReadOnlyList<int> Vics { get; init; } = Array.Empty<int>();
    public int? HdmiMaxTmdsMHz { get; init; }
    public bool HdmiForum { get; init; }
    public int? HdmiForumMaxTmdsMHz { get; init; }
    public HdrStaticMetadata? Hdr { get; init; }
    public IReadOnlyList<string> Colorimetry { get; init; } = Array.Empty<string>();

    // DisplayID
    public string? DisplayIdVersion { get; init; }

    public IReadOnlyList<string> Warnings { get; init; } = Array.Empty<string>();

    public double DiagonalInches => WidthCm > 0 && HeightCm > 0 ? Math.Sqrt(WidthCm * WidthCm + HeightCm * HeightCm) / 2.54 : 0;

    /// <summary>Highest refresh among the advertised timings (0 if none).</summary>
    public double MaxTimingRefresh => Timings.Count == 0 ? 0 : Timings.Max(t => t.RefreshHz);
}

public static class EdidParser
{
    private static readonly byte[] Header = { 0x00, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0x00 };
    private const int MaxBlocks = 8;

    /// <summary>Parses EDID bytes, or returns null when they are not an EDID at all (too short or wrong header).</summary>
    public static EdidInfo? Parse(byte[]? data)
    {
        if (data is null || data.Length < 128) return null;
        for (int i = 0; i < 8; i++) if (data[i] != Header[i]) return null;

        var warnings = new List<string>();
        var timings = new List<EdidTiming>();
        if (!ChecksumOk(data, 0)) warnings.Add("The base EDID block has a bad checksum; values may be wrong.");

        string mfg = DecodePnp((ushort)((data[8] << 8) | data[9]));
        ushort product = (ushort)(data[10] | (data[11] << 8));
        uint serial = (uint)(data[12] | (data[13] << 8) | (data[14] << 16) | (data[15] << 24));
        int week = data[16];
        int year = data[17] + 1990;
        string version = $"{data[18]}.{data[19]}";
        bool v14 = data[18] == 1 && data[19] >= 4;

        bool digital = (data[20] & 0x80) != 0;
        int? bits = null; string? iface = null;
        if (digital && v14)
        {
            bits = ((data[20] >> 4) & 0x7) switch { 1 => 6, 2 => 8, 3 => 10, 4 => 12, 5 => 14, 6 => 16, _ => null };
            iface = (data[20] & 0xF) switch { 1 => "DVI", 2 => "HDMI-a", 3 => "HDMI-b", 4 => "MDDI", 5 => "DisplayPort", _ => null };
        }
        double? gamma = data[23] == 0xFF ? null : (data[23] + 100) / 100.0;
        var colors = ReadChromaticity(data);

        string? name = null, serialText = null;
        (int, int, int, int, int?)? range = null;
        for (int d = 54; d <= 108; d += 18)
        {
            if (data[d] != 0 || data[d + 1] != 0)
            {
                if (ReadDtd(data, d, "EDID") is { } t) timings.Add(t);
                continue;
            }
            switch (data[d + 3])
            {
                case 0xFC: name = Text(data, d + 5); break;
                case 0xFF: serialText = Text(data, d + 5); break;
                case 0xFD:
                    {
                        byte offs = v14 ? data[d + 4] : (byte)0;
                        int minV = data[d + 5] + ((offs & 0x01) != 0 ? 255 : 0);
                        int maxV = data[d + 6] + ((offs & 0x02) != 0 ? 255 : 0);
                        int minH = data[d + 7] + ((offs & 0x04) != 0 ? 255 : 0);
                        int maxH = data[d + 8] + ((offs & 0x08) != 0 ? 255 : 0);
                        int? pclk = data[d + 9] is > 0 and < 0xFF ? data[d + 9] * 10 : null;
                        range = (minV, maxV, minH, maxH, pclk);
                        break;
                    }
            }
        }
        var preferred = timings.FirstOrDefault();

        int ext = data[126];
        int blocks = Math.Min(Math.Min(ext, MaxBlocks - 1), data.Length / 128 - 1);
        if (ext > blocks) warnings.Add($"The EDID announces {ext} extension block(s) but only {blocks} could be read.");

        int? ctaRev = null; bool? y444 = null, y422 = null, audio = null;
        var audioFormats = new List<string>(); var vics = new List<int>(); var colorimetry = new List<string>();
        int? hdmiTmds = null, hfTmds = null; bool hf = false; HdrStaticMetadata? hdr = null; string? didVersion = null;

        for (int b = 1; b <= blocks; b++)
        {
            int o = b * 128;
            if (!ChecksumOk(data, o)) warnings.Add($"Extension block {b} has a bad checksum; it was skipped.");
            else if (data[o] == 0x02) ParseCta(data, o, timings, ref ctaRev, ref y444, ref y422, ref audio, audioFormats, vics, ref hdmiTmds, ref hf, ref hfTmds, ref hdr, colorimetry);
            else if (data[o] == 0x70) didVersion = ParseDisplayId(data, o, timings);
        }

        return new EdidInfo
        {
            ManufacturerId = mfg, ProductCode = product, SerialNumber = serial, Week = week is >= 1 and <= 54 ? week : 0,
            Year = year, YearIsModelYear = week == 0xFF, Version = version, Digital = digital, BitsPerColor = bits, Interface = iface,
            WidthCm = data[21], HeightCm = data[22], Gamma = gamma, Colors = colors, Name = name, SerialText = serialText,
            Range = range, Timings = Dedupe(timings), Preferred = preferred, ExtensionCount = ext,
            CtaRevision = ctaRev, YCbCr444 = y444, YCbCr422 = y422, BasicAudio = audio, AudioFormats = audioFormats, Vics = vics,
            HdmiMaxTmdsMHz = hdmiTmds, HdmiForum = hf, HdmiForumMaxTmdsMHz = hfTmds, Hdr = hdr, Colorimetry = colorimetry,
            DisplayIdVersion = didVersion, Warnings = warnings,
        };
    }

    private static bool ChecksumOk(byte[] d, int o)
    {
        int sum = 0;
        for (int i = 0; i < 128; i++) sum += d[o + i];
        return (sum & 0xFF) == 0;
    }

    private static string DecodePnp(ushort v)
    {
        char a = (char)('A' - 1 + ((v >> 10) & 0x1F)), b = (char)('A' - 1 + ((v >> 5) & 0x1F)), c = (char)('A' - 1 + (v & 0x1F));
        return char.IsAsciiLetterUpper(a) && char.IsAsciiLetterUpper(b) && char.IsAsciiLetterUpper(c) ? $"{a}{b}{c}" : "???";
    }

    private static string? Text(byte[] d, int o)
    {
        var sb = new StringBuilder();
        for (int i = 0; i < 13; i++)
        {
            byte c = d[o + i];
            if (c == 0x0A) break;
            sb.Append(c is >= 0x20 and < 0x7F ? (char)c : ' ');
        }
        var s = sb.ToString().Trim();
        return s.Length == 0 ? null : s;
    }

    private static Chromaticity? ReadChromaticity(byte[] d)
    {
        int lo1 = d[25], lo2 = d[26];
        double V(int hi, int lo) => ((hi << 2) | lo) / 1024.0;
        var c = new Chromaticity(
            V(d[27], (lo1 >> 6) & 3), V(d[28], (lo1 >> 4) & 3), V(d[29], (lo1 >> 2) & 3), V(d[30], lo1 & 3),
            V(d[31], (lo2 >> 6) & 3), V(d[32], (lo2 >> 4) & 3), V(d[33], (lo2 >> 2) & 3), V(d[34], lo2 & 3));
        return c.Rx == 0 && c.Gx == 0 && c.Bx == 0 ? null : c;
    }

    /// <summary>An 18-byte detailed timing descriptor.</summary>
    private static EdidTiming? ReadDtd(byte[] d, int o, string source)
    {
        int clk10k = d[o] | (d[o + 1] << 8);
        if (clk10k == 0) return null;
        int hAct = d[o + 2] | ((d[o + 4] & 0xF0) << 4);
        int hBlank = d[o + 3] | ((d[o + 4] & 0x0F) << 8);
        int vAct = d[o + 5] | ((d[o + 7] & 0xF0) << 4);
        int vBlank = d[o + 6] | ((d[o + 7] & 0x0F) << 8);
        bool interlaced = (d[o + 17] & 0x80) != 0;
        if (hAct == 0 || vAct == 0) return null;
        double total = (double)(hAct + hBlank) * (vAct + vBlank);
        double refresh = clk10k * 10_000.0 / total;
        if (interlaced) vAct *= 2;   // field-based height; the rate stays the field rate (e.g. 1080i60)
        return new EdidTiming(hAct, vAct, Math.Round(refresh, 3), clk10k / 100.0, interlaced, source);
    }

    private static void ParseCta(byte[] d, int o, List<EdidTiming> timings, ref int? rev, ref bool? y444, ref bool? y422, ref bool? audio,
        List<string> audioFormats, List<int> vics, ref int? hdmiTmds, ref bool hf, ref int? hfTmds, ref HdrStaticMetadata? hdr, List<string> colorimetry)
    {
        rev = d[o + 1];
        int dtdStart = d[o + 2];
        if (rev >= 2)
        {
            audio = (d[o + 3] & 0x40) != 0;
            y444 = (d[o + 3] & 0x20) != 0;
            y422 = (d[o + 3] & 0x10) != 0;
        }
        // Data block collection: bytes 4 .. dtdStart-1.
        if (rev >= 3 && dtdStart is >= 4 and <= 127)
        {
            int p = o + 4, end = o + dtdStart;
            while (p < end)
            {
                int tag = d[p] >> 5, len = d[p] & 0x1F;
                if (p + 1 + len > end) break;
                int q = p + 1;
                switch (tag)
                {
                    case 1: // audio
                        for (int i = 0; i + 3 <= len; i += 3)
                        {
                            int fmt = (d[q + i] >> 3) & 0xF, ch = (d[q + i] & 0x7) + 1;
                            audioFormats.Add($"{AudioName(fmt)} {ch} ch");
                        }
                        break;
                    case 2: // video
                        for (int i = 0; i < len; i++)
                        {
                            int v = d[q + i];
                            int vic = v is >= 129 and <= 192 ? v & 0x7F : v;   // bit 7 = native for VIC 1-64
                            if (vic > 0 && !vics.Contains(vic)) vics.Add(vic);
                        }
                        break;
                    case 3: // vendor specific
                        if (len >= 3)
                        {
                            int oui = d[q] | (d[q + 1] << 8) | (d[q + 2] << 16);
                            if (oui == 0x000C03 && len >= 7 && d[q + 6] > 0) hdmiTmds = d[q + 6] * 5;
                            else if (oui == 0xC45DD8) { hf = true; if (len >= 5 && d[q + 4] > 0) hfTmds = d[q + 4] * 5; }
                        }
                        break;
                    case 7 when len >= 1: // extended tag
                        int ext = d[q];
                        if (ext == 6 && len >= 3) hdr = ReadHdr(d, q, len);
                        else if (ext == 5 && len >= 3) ReadColorimetry(d[q + 1], d[q + 2], colorimetry);
                        break;
                }
                p += 1 + len;
            }
        }
        // Detailed timings after the data blocks.
        if (dtdStart is >= 4 and <= 127)
            for (int t = o + dtdStart; t + 18 <= o + 127; t += 18)
            {
                if (d[t] == 0 && d[t + 1] == 0) break;
                if (ReadDtd(d, t, "CTA-861") is { } timing) timings.Add(timing);
            }
        foreach (var vic in vics)
            if (VicTable.TryGetValue(vic, out var m)) timings.Add(new EdidTiming(m.W, m.H, m.Hz, 0, false, $"CTA-861 VIC {vic}"));
    }

    private static HdrStaticMetadata ReadHdr(byte[] d, int q, int len)
    {
        byte eotf = d[q + 1];
        double maxL = len >= 4 && d[q + 3] > 0 ? 50 * Math.Pow(2, d[q + 3] / 32.0) : 0;
        double maxFall = len >= 5 && d[q + 4] > 0 ? 50 * Math.Pow(2, d[q + 4] / 32.0) : 0;
        double minL = len >= 6 && maxL > 0 ? maxL * Math.Pow(d[q + 5] / 255.0, 2) / 100 : 0;
        return new HdrStaticMetadata((eotf & 1) != 0, (eotf & 2) != 0, (eotf & 4) != 0, (eotf & 8) != 0,
            Math.Round(maxL, 1), Math.Round(maxFall, 1), Math.Round(minL, 4));
    }

    private static void ReadColorimetry(byte a, byte b, List<string> list)
    {
        if ((a & 0x01) != 0) list.Add("xvYCC601");
        if ((a & 0x02) != 0) list.Add("xvYCC709");
        if ((a & 0x04) != 0) list.Add("sYCC601");
        if ((a & 0x08) != 0) list.Add("opYCC601");
        if ((a & 0x10) != 0) list.Add("opRGB");
        if ((a & 0x20) != 0) list.Add("BT.2020 cYCC");
        if ((a & 0x40) != 0) list.Add("BT.2020 YCC");
        if ((a & 0x80) != 0) list.Add("BT.2020 RGB");
        if ((b & 0x80) != 0) list.Add("DCI-P3");
    }

    /// <summary>DisplayID extension: version plus type I (1.x) and type VII (2.x) detailed timings.</summary>
    private static string? ParseDisplayId(byte[] d, int o, List<EdidTiming> timings)
    {
        // Byte 0 is the extension tag (0x70); the DisplayID section starts at byte 1.
        int s = o + 1;
        byte ver = d[s];
        int sectionLen = d[s + 1];
        int p = s + 4, end = Math.Min(s + 4 + sectionLen, o + 127);
        while (p + 3 <= end)
        {
            int tag = d[p], blen = d[p + 2];
            if (tag == 0 && blen == 0) break;
            int q = p + 3;
            if ((tag == 0x03 || tag == 0x22) && q + blen <= end)
                for (int i = 0; i + 20 <= blen; i += 20)
                {
                    int a = q + i;
                    int clk = (d[a] | (d[a + 1] << 8) | (d[a + 2] << 16)) + 1;   // 10 kHz (type I) or 1 kHz (type VII)
                    double hz = tag == 0x03 ? clk * 10_000.0 : clk * 1_000.0;
                    int hAct = (d[a + 4] | (d[a + 5] << 8)) + 1, hBlank = (d[a + 6] | (d[a + 7] << 8)) + 1;
                    int vAct = (d[a + 12] | (d[a + 13] << 8)) + 1, vBlank = (d[a + 14] | (d[a + 15] << 8)) + 1;
                    bool interlaced = (d[a + 3] & 0x10) != 0;
                    double refresh = hz / ((double)(hAct + hBlank) * (vAct + vBlank));
                    timings.Add(new EdidTiming(hAct, vAct, Math.Round(refresh, 3), hz / 1e6, interlaced, "DisplayID"));
                }
            p = q + blen;
        }
        return $"{ver >> 4}.{ver & 0xF}";
    }

    private static string AudioName(int f) => f switch
    {
        1 => "LPCM", 2 => "AC-3", 3 => "MPEG-1", 4 => "MP3", 5 => "MPEG-2", 6 => "AAC", 7 => "DTS", 8 => "ATRAC",
        9 => "DSD", 10 => "E-AC-3", 11 => "DTS-HD", 12 => "Dolby TrueHD", 13 => "DST", 14 => "WMA Pro", _ => "Audio",
    };

    private static IReadOnlyList<EdidTiming> Dedupe(List<EdidTiming> list) =>
        list.GroupBy(t => (t.Width, t.Height, Math.Round(t.RefreshHz, 1), t.Interlaced)).Select(g => g.First())
            .OrderByDescending(t => t.Width * t.Height).ThenByDescending(t => t.RefreshHz).ToList();

    /// <summary>Common CTA-861 video identification codes (progressive formats).</summary>
    private static readonly Dictionary<int, (int W, int H, double Hz)> VicTable = new()
    {
        [1] = (640, 480, 60), [2] = (720, 480, 60), [3] = (720, 480, 60), [4] = (1280, 720, 60), [16] = (1920, 1080, 60),
        [17] = (720, 576, 50), [18] = (720, 576, 50), [19] = (1280, 720, 50), [31] = (1920, 1080, 50), [32] = (1920, 1080, 24),
        [33] = (1920, 1080, 25), [34] = (1920, 1080, 30), [47] = (1280, 720, 120), [63] = (1920, 1080, 120), [64] = (1920, 1080, 100),
        [93] = (3840, 2160, 24), [94] = (3840, 2160, 25), [95] = (3840, 2160, 30), [96] = (3840, 2160, 50), [97] = (3840, 2160, 60),
        [98] = (4096, 2160, 24), [99] = (4096, 2160, 25), [100] = (4096, 2160, 30), [101] = (4096, 2160, 50), [102] = (4096, 2160, 60),
        [117] = (3840, 2160, 100), [118] = (3840, 2160, 120),
    };
}
