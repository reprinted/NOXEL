// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 reprinted

using Noxel.Core.Display;
using Xunit;

namespace Noxel.Tests;

/// <summary>Synthetic EDIDs built here (no real monitor data, which would carry serial numbers).</summary>
internal static class EdidBuilder
{
    public static byte[] Base(int extensions = 0, string name = "NOXEL TEST", bool v14 = true)
    {
        var b = new byte[128];
        byte[] header = { 0x00, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0x00 };
        header.CopyTo(b, 0);
        // "NXL": N=14, X=24, L=12 -> 0 01110 11000 01100
        ushort pnp = (ushort)((14 << 10) | (24 << 5) | 12);
        b[8] = (byte)(pnp >> 8); b[9] = (byte)pnp;
        b[10] = 0x34; b[11] = 0x12;                  // product 0x1234
        b[12] = 0x78; b[13] = 0x56; b[14] = 0x34; b[15] = 0x12;
        b[16] = 10; b[17] = 2025 - 1990;
        b[18] = 1; b[19] = (byte)(v14 ? 4 : 3);
        b[20] = (byte)(v14 ? 0x80 | (3 << 4) | 5 : 0x80);   // digital, 10 bpc, DisplayPort
        b[21] = 60; b[22] = 34;                      // cm
        b[23] = 120;                                 // gamma 2.20
        // Chromaticity: red x ≈ 0.640 (655/1024), others non-zero.
        b[27] = 655 >> 2; b[25] = (byte)((655 & 3) << 6); b[28] = 84; b[29] = 75; b[30] = 155; b[31] = 38; b[32] = 15; b[33] = 80; b[34] = 84;
        Dtd(b, 54, 148_500, 1920, 280, 1080, 45);    // 1920x1080 @ 60 Hz
        // Range limits: 48-165 Hz, 30-200 kHz, 600 MHz
        b[72 + 3] = 0xFD; b[72 + 5] = 48; b[72 + 6] = 165; b[72 + 7] = 30; b[72 + 8] = 200; b[72 + 9] = 60;
        // Name
        b[90 + 3] = 0xFC;
        var text = System.Text.Encoding.ASCII.GetBytes(name + "\n");
        for (int i = 0; i < 13; i++) b[90 + 5 + i] = i < text.Length ? text[i] : (byte)0x20;
        // Serial text (must not appear in the report)
        b[108 + 3] = 0xFF;
        var sn = System.Text.Encoding.ASCII.GetBytes("SECRET123\n");
        for (int i = 0; i < 13; i++) b[108 + 5 + i] = i < sn.Length ? sn[i] : (byte)0x20;
        b[126] = (byte)extensions;
        Fix(b, 0);
        return b;
    }

    public static void Dtd(byte[] b, int o, int clockKHz, int hAct, int hBlank, int vAct, int vBlank)
    {
        int c = clockKHz / 10;
        b[o] = (byte)c; b[o + 1] = (byte)(c >> 8);
        b[o + 2] = (byte)hAct; b[o + 3] = (byte)hBlank; b[o + 4] = (byte)(((hAct >> 8) << 4) | (hBlank >> 8));
        b[o + 5] = (byte)vAct; b[o + 6] = (byte)vBlank; b[o + 7] = (byte)(((vAct >> 8) << 4) | (vBlank >> 8));
    }

    public static byte[] Cta()
    {
        var x = new byte[128];
        x[0] = 0x02; x[1] = 3; x[3] = 0x70;          // basic audio, 4:4:4, 4:2:2
        int p = 4;
        // Video block: VIC 16 (native) and 63
        x[p++] = (2 << 5) | 2; x[p++] = 0x80 | 16; x[p++] = 63;
        // Audio block: LPCM 2 ch
        x[p++] = (1 << 5) | 3; x[p++] = (1 << 3) | 1; x[p++] = 0x07; x[p++] = 0x07;
        // HDMI 1.4 VSDB with max TMDS 300 MHz
        x[p++] = (3 << 5) | 7; x[p++] = 0x03; x[p++] = 0x0C; x[p++] = 0x00; x[p++] = 0x10; x[p++] = 0x00; x[p++] = 0x00; x[p++] = 60;
        // HDMI Forum VSDB, 600 MHz
        x[p++] = (3 << 5) | 5; x[p++] = 0xD8; x[p++] = 0x5D; x[p++] = 0xC4; x[p++] = 1; x[p++] = 120;
        // HDR static metadata: SDR + PQ + HLG, max 96 (~400 cd/m²), maxFALL 90, min 50
        x[p++] = (7 << 5) | 6; x[p++] = 6; x[p++] = 0x0D; x[p++] = 0x01; x[p++] = 96; x[p++] = 90; x[p++] = 50;
        // Colorimetry: BT.2020 RGB + YCC, DCI-P3
        x[p++] = (7 << 5) | 3; x[p++] = 5; x[p++] = 0xC0; x[p++] = 0x80;
        x[2] = (byte)p;                              // DTDs start here
        Dtd(x, p, 297_000, 1920, 280, 1080, 45);     // 120 Hz
        Fix(x, 0);
        return x;
    }

    public static byte[] DisplayId()
    {
        var x = new byte[128];
        x[0] = 0x70; x[1] = 0x20; x[2] = 23; x[3] = 0; x[4] = 0;
        int p = 5;
        x[p++] = 0x22; x[p++] = 0; x[p++] = 20;      // type VII timing block, 1 descriptor
        int clk = 979_200 - 1;                       // 2560x1440 @ 240 Hz, kHz units
        x[p] = (byte)clk; x[p + 1] = (byte)(clk >> 8); x[p + 2] = (byte)(clk >> 16);
        void W(int off, int v) { x[p + off] = (byte)(v - 1); x[p + off + 1] = (byte)((v - 1) >> 8); }
        W(4, 2560); W(6, 160); W(12, 1440); W(14, 60);
        Fix(x, 0);
        return x;
    }

    public static void Fix(byte[] b, int o)
    {
        int sum = 0;
        for (int i = 0; i < 127; i++) sum += b[o + i];
        b[o + 127] = (byte)((256 - (sum & 0xFF)) & 0xFF);
    }

    public static byte[] Join(params byte[][] blocks) => blocks.SelectMany(x => x).ToArray();
}

public class EdidTests
{
    [Fact]
    public void BaseBlock_IsParsed()
    {
        var e = EdidParser.Parse(EdidBuilder.Base())!;
        Assert.Equal("NXL", e.ManufacturerId);
        Assert.Equal(0x1234, e.ProductCode);
        Assert.Equal("NOXEL TEST", e.Name);
        Assert.Equal("1.4", e.Version);
        Assert.Equal(2025, e.Year);
        Assert.Equal(10, e.Week);
        Assert.True(e.Digital);
        Assert.Equal(10, e.BitsPerColor);
        Assert.Equal("DisplayPort", e.Interface);
        Assert.Equal(2.2, e.Gamma!.Value, 3);
        Assert.Equal(27.2, e.DiagonalInches, 1);
        Assert.Equal(0.640, e.Colors!.Rx, 3);
        Assert.Equal((48, 165, 30, 200, (int?)600), e.Range);
        Assert.Equal(1920, e.Preferred!.Width);
        Assert.Equal(60.0, e.Preferred.RefreshHz, 2);
        Assert.Empty(e.Warnings);
    }

    [Fact]
    public void Cta861_FeaturesAndTimings()
    {
        var e = EdidParser.Parse(EdidBuilder.Join(EdidBuilder.Base(1), EdidBuilder.Cta()))!;
        Assert.Equal(3, e.CtaRevision);
        Assert.True(e.BasicAudio);
        Assert.True(e.YCbCr444);
        Assert.Equal(new[] { 16, 63 }, e.Vics);
        Assert.Equal(new[] { "LPCM 2 ch" }, e.AudioFormats);
        Assert.Equal(300, e.HdmiMaxTmdsMHz);
        Assert.True(e.HdmiForum);
        Assert.Equal(600, e.HdmiForumMaxTmdsMHz);
        Assert.NotNull(e.Hdr);
        Assert.True(e.Hdr!.Pq && e.Hdr.Hlg && e.Hdr.Sdr && !e.Hdr.TraditionalHdr);
        Assert.Equal(400, e.Hdr.MaxLuminance, 0);
        Assert.Contains("BT.2020 RGB", e.Colorimetry);
        Assert.Contains("DCI-P3", e.Colorimetry);
        Assert.Contains(e.Timings, t => t.Width == 1920 && Math.Abs(t.RefreshHz - 120) < 0.01);
        Assert.Equal(120, e.MaxTimingRefresh, 2);
        Assert.Empty(e.Warnings);
    }

    [Fact]
    public void DisplayId_TypeVii_Timing()
    {
        var e = EdidParser.Parse(EdidBuilder.Join(EdidBuilder.Base(2), EdidBuilder.Cta(), EdidBuilder.DisplayId()))!;
        Assert.Equal("2.0", e.DisplayIdVersion);
        var t = Assert.Single(e.Timings, t => t.Source == "DisplayID");
        Assert.Equal((2560, 1440), (t.Width, t.Height));
        Assert.Equal(240, t.RefreshHz, 2);
        Assert.Equal(240, e.MaxTimingRefresh, 2);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(64)]
    public void NotAnEdid_ReturnsNull(int length)
    {
        Assert.Null(EdidParser.Parse(new byte[length]));
        Assert.Null(EdidParser.Parse(null));
        var wrongHeader = EdidBuilder.Base(); wrongHeader[1] = 0;
        Assert.Null(EdidParser.Parse(wrongHeader));
    }

    [Fact]
    public void BadChecksum_AndTruncation_AreReportedNotThrown()
    {
        var b = EdidBuilder.Base(1); b[127] ^= 0x55;   // bad base checksum, extension announced but missing
        var e = EdidParser.Parse(b)!;
        Assert.Equal(2, e.Warnings.Count);

        var cta = EdidBuilder.Cta(); cta[127] ^= 0x55;
        var e2 = EdidParser.Parse(EdidBuilder.Join(EdidBuilder.Base(1), cta))!;
        Assert.Contains(e2.Warnings, w => w.Contains("Extension block 1"));
        Assert.Null(e2.CtaRevision);                  // skipped, not misread
    }

    [Fact]
    public void RandomGarbage_AfterHeader_NeverThrows()
    {
        var rng = new Random(1234);
        for (int i = 0; i < 500; i++)
        {
            var d = new byte[128 * rng.Next(1, 5)];
            rng.NextBytes(d);
            EdidBuilder.Base().AsSpan(0, 8).CopyTo(d);
            d[126] = (byte)rng.Next(0, 6);
            for (int blk = 0; blk < d.Length / 128; blk++) if (rng.Next(2) == 0) EdidBuilder.Fix(d, blk * 128);
            if (d.Length > 128 && rng.Next(2) == 0) d[128] = rng.Next(2) == 0 ? (byte)0x02 : (byte)0x70;
            if (d.Length > 128) EdidBuilder.Fix(d, 128);
            _ = EdidParser.Parse(d);   // must not throw
        }
    }

    [Fact]
    public void Report_HasSections_AndLeavesOutSerials()
    {
        var e = EdidParser.Parse(EdidBuilder.Join(EdidBuilder.Base(1), EdidBuilder.Cta()))!;
        var sections = EdidReport.Build(e, null);
        Assert.Contains(sections, s => s.Title == "Identity");
        Assert.Contains(sections, s => s.Title == "Color" && s.Rows.Any(r => r.Label == "Peak brightness (declared)" && r.Value == "400 cd/m²"));
        var text = EdidReport.ToText("Test", sections);
        Assert.DoesNotContain("SECRET123", text);
        Assert.DoesNotContain("305419896", text);   // numeric serial 0x12345678
        Assert.Contains("1920×1080 @ 120 Hz", text);
    }
}
