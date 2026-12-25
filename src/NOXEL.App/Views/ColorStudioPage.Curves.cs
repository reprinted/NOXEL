// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 reprinted

using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Noxel.App.Infrastructure;
using Noxel.App.Services;
using Noxel.Core.Color;
using Noxel.Core.Safety;
using Windows.System;
using Windows.UI.Core;
using Point = Windows.Foundation.Point;

namespace Noxel.App.Views;

/// <summary>
/// Color Studio › RGB curves: a master curve and one per channel, drawn and edited on a canvas. The curves go into
/// the gamma ramp (see <see cref="ColorMath.BuildRamp"/>). Sensitive: asks on first use, off under Gaming Safety Mode.
/// </summary>
public sealed partial class ColorStudioPage
{
    private const double CurveHitRadius = 11, CurveMinGap = 2 / 255.0, CurvePad = 10;
    private static readonly string[] CurveChannelNames = { "Master", "Red", "Green", "Blue" };
    private static readonly global::Windows.UI.Color[] CurveColors =
    {
        default, global::Windows.UI.Color.FromArgb(255, 255, 104, 104), global::Windows.UI.Color.FromArgb(255, 88, 214, 136), global::Windows.UI.Color.FromArgb(255, 92, 154, 255),
    };

    private int _curveCh;
    private List<CurvePoint> _curvePts = new(Curve.Identity.Points);
    private int _curveSel = -1;
    private bool _curveDragging, _curveAsking, _curveFocused;

    private void InitCurves()
    {
        if (SafetyRegistry.Find(SafetyRegistry.RgbCurves) is { } f) CurveSafetyBadge.Content = SafetyDialog.Badge(f);
        CurveMaster.IsChecked = true;
    }

    private static Curve ChannelCurve(ToneCurves t, int ch) => ch switch { 0 => t.Master, 1 => t.Red, 2 => t.Green, _ => t.Blue };

    /// <summary>The curves a reset goes back to: the active preset's, or straight lines when it has none.</summary>
    private ToneCurves ResetCurves => Noxel.Core.Presets.PresetReset.Target(_c.ActivePreset).Curves ?? ToneCurves.Identity;
    private static bool SameCurve(Curve a, Curve b) => a.Points.SequenceEqual(b.Points);
    private static bool SameCurves(ToneCurves a, ToneCurves b) =>
        SameCurve(a.Master, b.Master) && SameCurve(a.Red, b.Red) && SameCurve(a.Green, b.Green) && SameCurve(a.Blue, b.Blue);
    private static ToneCurves WithChannel(ToneCurves t, int ch, Curve c) => ch switch
    {
        0 => t with { Master = c }, 1 => t with { Red = c }, 2 => t with { Green = c }, _ => t with { Blue = c },
    };

    /// <summary>Called from Refresh: reloads the visible channel from the working look (unless a drag is in progress).</summary>
    private void RefreshCurves()
    {
        if (!_curveDragging)
        {
            _curvePts = ChannelCurve(_pending.Curves, _curveCh).Points.ToList();
            if (_curveSel >= _curvePts.Count) _curveSel = _curvePts.Count - 1;
        }
        bool usable = CurveBlockedReason() is null;
        CurveFocus.IsEnabled = usable;
        CurveFrame.Opacity = usable ? 1 : 0.6;
        CurveResetChannel.IsEnabled = usable && !SameCurve(ChannelCurve(_pending.Curves, _curveCh), ChannelCurve(ResetCurves, _curveCh));
        CurveResetAll.IsEnabled = usable && !SameCurves(_pending.Curves, ResetCurves);
        foreach (var (rb, ch) in new[] { (CurveMaster, 0), (CurveRed, 1), (CurveGreen, 2), (CurveBlue, 3) })
            rb.Content = ChannelCurve(_pending.Curves, ch).IsIdentity ? CurveChannelNames[ch] : CurveChannelNames[ch] + " •";
        UpdateCurveInfo();
        DrawCurves();
    }

    /// <summary>Why the editor can't be used right now (Gaming Safety Mode, no gamma ramp), or null.</summary>
    private string? CurveBlockedReason()
    {
        if (_c.Safety.WhyBlocked(SafetyRegistry.RgbCurves) is { } why) return why;
        var caps = _c.ColorCaps;
        return caps.RampAvailable ? null : caps.RampReason;
    }

    private void UpdateCurveInfo()
    {
        if (CurveBlockedReason() is { } why) { CurveInfo.Text = why; return; }
        if (_curveSel >= 0 && _curveSel < _curvePts.Count)
        {
            var p = _curvePts[_curveSel];
            CurveInfo.Text = $"{CurveChannelNames[_curveCh]} · point {_curveSel + 1} of {_curvePts.Count}: input {p.X * 255:0} → output {p.Y * 255:0}";
            return;
        }
        CurveInfo.Text = _pending.Curves.IsIdentity ? "Straight lines: the curves change nothing." : "Applied after the other controls, before gamma.";
    }

    /// <summary>True when editing may change the look; otherwise asks (first use) or explains (blocked) and returns false.</summary>
    private bool CurveEditAllowed()
    {
        if (_c.SensitiveAllowed(SafetyRegistry.RgbCurves)) return true;
        if (_c.Safety.WhyBlocked(SafetyRegistry.RgbCurves) is { } why) { _c.RaiseBlocked(SafetyRegistry.RgbCurves, why); return false; }
        if (!_curveAsking) _ = AskCurvesAsync();
        return false;
    }

    private async Task AskCurvesAsync()
    {
        _curveAsking = true;
        try
        {
            if (await SafetyDialog.ConfirmAsync(XamlRoot, ActualTheme, SafetyRegistry.Find(SafetyRegistry.RgbCurves)!, _c.Safety))
                _c.NotifySafetyChanged();
        }
        finally { _curveAsking = false; }
    }

    /// <summary>Puts the edited points into the working look and applies it like a slider change.</summary>
    private void CommitCurve()
    {
        var curve = new Curve(_curvePts);
        _pending = _pending with { Curves = WithChannel(_pending.Curves, _curveCh, curve) };
        LookSummary.Text = SummaryWithLut(_pending);
        MarkEdited();
        CurveResetChannel.IsEnabled = !SameCurve(curve, ChannelCurve(ResetCurves, _curveCh));
        CurveResetAll.IsEnabled = !SameCurves(_pending.Curves, ResetCurves);
        UpdateCurveInfo();
        DrawCurves();
    }

    // ---------------------------------------------------------------- drawing

    private Brush ThemeBrush(string key) => (Brush)Application.Current.Resources.ThemeDictionariesLookup(key);
    private Brush CurveBrush(int ch) => ch == 0 ? ThemeBrush("NoxelTextPrimary") : new SolidColorBrush(CurveColors[ch]);

    /// <summary>The plot area inside the frame (inset so the end points aren't clipped by the rounded corners).</summary>
    private (double W, double H) CurveSize() => (Math.Max(1, CurveCanvas.ActualWidth - 2 * CurvePad), Math.Max(1, CurveCanvas.ActualHeight - 2 * CurvePad));
    private Point ToScreen(double x, double y) { var (w, h) = CurveSize(); return new Point(CurvePad + x * w, CurvePad + (1 - y) * h); }

    private void OnCurveSize(object sender, SizeChangedEventArgs e) => DrawCurves();

    private void DrawCurves()
    {
        var kids = CurveCanvas.Children;
        kids.Clear();
        var (w, h) = CurveSize();
        if (w < 4 || h < 4) return;
        var grid = ThemeBrush("NoxelDivider");
        for (int i = 0; i <= 4; i++)
        {
            var a = ToScreen(i / 4.0, 0); var b = ToScreen(i / 4.0, 1);
            kids.Add(new Line { X1 = a.X, X2 = b.X, Y1 = a.Y, Y2 = b.Y, Stroke = grid, StrokeThickness = 1 });
            a = ToScreen(0, i / 4.0); b = ToScreen(1, i / 4.0);
            kids.Add(new Line { X1 = a.X, X2 = b.X, Y1 = a.Y, Y2 = b.Y, Stroke = grid, StrokeThickness = 1 });
        }
        kids.Add(new Line { X1 = CurvePad, Y1 = CurvePad + h, X2 = CurvePad + w, Y2 = CurvePad, Stroke = ThemeBrush("NoxelTextTertiary"), StrokeThickness = 1, StrokeDashArray = new DoubleCollection { 3, 4 }, Opacity = 0.7 });

        // The other channels, faint, so the combined effect stays visible.
        for (int ch = 0; ch < 4; ch++)
            if (ch != _curveCh && !ChannelCurve(_pending.Curves, ch).IsIdentity)
                kids.Add(CurveLine(ChannelCurve(_pending.Curves, ch), CurveBrush(ch), 1.5, 0.35));

        var brush = CurveBrush(_curveCh);
        kids.Add(CurveLine(new Curve(_curvePts), brush, 2.25, 1));
        for (int i = 0; i < _curvePts.Count; i++)
        {
            bool sel = i == _curveSel;
            double d = sel ? 14 : 10;
            var pt = ToScreen(_curvePts[i].X, _curvePts[i].Y);
            var dot = new Ellipse
            {
                Width = d, Height = d, Fill = brush,
                Stroke = sel ? ThemeBrush(_curveFocused ? "NoxelAccent" : "NoxelTextPrimary") : ThemeBrush("NoxelDialogBackground"),
                StrokeThickness = sel ? 2.5 : 1.5,
            };
            Canvas.SetLeft(dot, pt.X - d / 2);
            Canvas.SetTop(dot, pt.Y - d / 2);
            kids.Add(dot);
        }
    }

    private Polyline CurveLine(Curve c, Brush brush, double thickness, double opacity)
    {
        var line = new Polyline { Stroke = brush, StrokeThickness = thickness, Opacity = opacity, StrokeLineJoin = PenLineJoin.Round };
        const int n = 160;
        for (int i = 0; i <= n; i++) line.Points.Add(ToScreen(i / (double)n, c.Evaluate(i / (double)n)));
        return line;
    }

    // ---------------------------------------------------------------- mouse / pen / touch

    private (double X, double Y) FromScreen(Point p)
    {
        var (w, h) = CurveSize();
        return (Math.Clamp((p.X - CurvePad) / w, 0, 1), Math.Clamp(1 - (p.Y - CurvePad) / h, 0, 1));
    }

    private int HitPoint(Point screen)
    {
        int best = -1;
        double bestD = CurveHitRadius;
        for (int i = 0; i < _curvePts.Count; i++)
        {
            var q = ToScreen(_curvePts[i].X, _curvePts[i].Y);
            double dd = Math.Sqrt((q.X - screen.X) * (q.X - screen.X) + (q.Y - screen.Y) * (q.Y - screen.Y));
            if (dd <= bestD) { bestD = dd; best = i; }
        }
        return best;
    }

    private void OnCurvePressed(object sender, PointerRoutedEventArgs e)
    {
        CurveFocus.Focus(FocusState.Pointer);
        if (!e.GetCurrentPoint(CurveCanvas).Properties.IsLeftButtonPressed) return;
        var pos = e.GetCurrentPoint(CurveCanvas).Position;
        int hit = HitPoint(pos);
        if (hit < 0)
        {
            if (!CurveEditAllowed()) { e.Handled = true; return; }
            if (_curvePts.Count >= Curve.MaxPoints) { CurveInfo.Text = $"A curve can have up to {Curve.MaxPoints} points."; return; }
            var (x, y) = FromScreen(pos);
            if (_curvePts.Any(q => Math.Abs(q.X - x) < CurveMinGap)) return;
            _curvePts.Add(new CurvePoint(x, y));
            _curvePts.Sort((a, b) => a.X.CompareTo(b.X));
            hit = _curvePts.FindIndex(q => q.X == x);
            _curveSel = hit;
            CommitCurve();
        }
        _curveSel = hit;
        _curveDragging = CurveEditAllowed();
        if (_curveDragging) CurveCanvas.CapturePointer(e.Pointer);
        UpdateCurveInfo();
        DrawCurves();
        e.Handled = true;
    }

    private void OnCurveMoved(object sender, PointerRoutedEventArgs e)
    {
        if (!_curveDragging || _curveSel < 0 || _curveSel >= _curvePts.Count) return;
        var (x, y) = FromScreen(e.GetCurrentPoint(CurveCanvas).Position);
        MoveSelected(x, y);
        e.Handled = true;
    }

    private void OnCurveReleased(object sender, PointerRoutedEventArgs e)
    {
        if (!_curveDragging) return;
        _curveDragging = false;
        CurveCanvas.ReleasePointerCapture(e.Pointer);
        RefreshCurves();
    }

    private void OnCurveDoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        int hit = HitPoint(e.GetPosition(CurveCanvas));
        if (hit >= 0) RemovePoint(hit);
        e.Handled = true;
    }

    /// <summary>Moves the selected point, kept between its neighbours so the curve stays a function.</summary>
    private void MoveSelected(double x, double y)
    {
        int i = _curveSel;
        double lo = i > 0 ? _curvePts[i - 1].X + CurveMinGap : 0;
        double hi = i < _curvePts.Count - 1 ? _curvePts[i + 1].X - CurveMinGap : 1;
        var moved = new CurvePoint(Math.Clamp(x, lo, Math.Max(lo, hi)), Math.Clamp(y, 0, 1));
        if (moved == _curvePts[i]) return;
        _curvePts[i] = moved;
        CommitCurve();
    }

    private void RemovePoint(int i)
    {
        if (_curvePts.Count <= 2 || !CurveEditAllowed()) { if (_curvePts.Count <= 2) CurveInfo.Text = "A curve needs at least two points."; return; }
        _curvePts.RemoveAt(i);
        _curveSel = Math.Min(i, _curvePts.Count - 1);
        CommitCurve();
    }

    // ---------------------------------------------------------------- keyboard

    private static bool IsKeyDown(VirtualKey k) => InputKeyboardSource.GetKeyStateForCurrentThread(k).HasFlag(CoreVirtualKeyStates.Down);

    private void OnCurveFocus(object sender, RoutedEventArgs e)
    {
        _curveFocused = CurveFocus.FocusState != FocusState.Unfocused;
        if (_curveFocused && _curveSel < 0 && _curvePts.Count > 0) { _curveSel = 0; UpdateCurveInfo(); }
        DrawCurves();
    }

    private void OnCurveKey(object sender, KeyRoutedEventArgs e)
    {
        bool shift = IsKeyDown(VirtualKey.Shift);
        int n = _curvePts.Count;
        switch (e.Key)
        {
            case VirtualKey.Tab:
                // Cycles the points; at either end Tab moves on to the next control as usual.
                int next = _curveSel + (shift ? -1 : 1);
                if (next < 0 || next >= n) return;
                _curveSel = next;
                break;
            case VirtualKey.Left or VirtualKey.Right or VirtualKey.Up or VirtualKey.Down:
                if (_curveSel < 0 || _curveSel >= n) { _curveSel = 0; break; }
                if (!CurveEditAllowed()) break;
                double step = (shift ? 8 : 1) / 255.0;
                var p = _curvePts[_curveSel];
                MoveSelected(p.X + (e.Key == VirtualKey.Right ? step : e.Key == VirtualKey.Left ? -step : 0),
                             p.Y + (e.Key == VirtualKey.Up ? step : e.Key == VirtualKey.Down ? -step : 0));
                break;
            case VirtualKey.Delete or VirtualKey.Back:
                if (_curveSel >= 0 && _curveSel < n) RemovePoint(_curveSel);
                break;
            case VirtualKey.Insert:
                if (n >= Curve.MaxPoints || !CurveEditAllowed()) break;
                // New point in the middle of the widest gap, on the curve, so nothing changes until it moves.
                int gap = Enumerable.Range(0, n - 1).MaxBy(i => _curvePts[i + 1].X - _curvePts[i].X);
                double gx = (_curvePts[gap].X + _curvePts[gap + 1].X) / 2;
                _curvePts.Insert(gap + 1, new CurvePoint(gx, new Curve(_curvePts).Evaluate(gx)));
                _curveSel = gap + 1;
                CommitCurve();
                break;
            case VirtualKey.Home:
                _curveSel = 0; break;
            case VirtualKey.End:
                _curveSel = n - 1; break;
            default:
                return;
        }
        e.Handled = true;
        UpdateCurveInfo();
        DrawCurves();
    }

    // ---------------------------------------------------------------- buttons

    private void OnCurveChannel(object sender, RoutedEventArgs e)
    {
        if (sender is not RadioButton { Tag: string tag } || !int.TryParse(tag, out var ch)) return;
        _curveCh = ch;
        _curveSel = -1;
        _curveDragging = false;
        if (IsLoaded) RefreshCurves();
    }

    private void OnCurveResetChannel(object sender, RoutedEventArgs e)
    {
        _curvePts = ChannelCurve(ResetCurves, _curveCh).Points.ToList();
        _curveSel = -1;
        CommitCurve();
    }

    private void OnCurveResetAll(object sender, RoutedEventArgs e)
    {
        _pending = _pending with { Curves = ResetCurves };
        _curvePts = ChannelCurve(ResetCurves, _curveCh).Points.ToList();
        _curveSel = -1;
        LookSummary.Text = SummaryWithLut(_pending);
        MarkEdited();
        RefreshCurves();
    }
}
