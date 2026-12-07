// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 reprinted

using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using Noxel.App.Infrastructure;
using Noxel.App.Services;
using Noxel.Core.Color.Lut;
using Noxel.Core.Safety;
using Windows.Storage.Pickers;

namespace Noxel.App.Views;

/// <summary>
/// Color Studio › LUT Approximation (Beta). Import, accuracy before applying, intensity, a before/after preview from a
/// built-in test image (no screen capture), and the one-time Windows pipeline check.
/// </summary>
public sealed partial class ColorStudioPage
{
    private LutSelection? _lutDraft;
    private LutApproximation? _lutFit;
    private DispatcherQueueTimerHolder? _lutTimer;
    private bool _lutUpdating;

    private sealed class DispatcherQueueTimerHolder { public required Microsoft.UI.Dispatching.DispatcherQueueTimer Timer; }

    private const int PreviewW = 192, PreviewH = 108;
    private static readonly double[] PreviewImage = BuildPreviewImage();

    private void InitLut()
    {
        if (SafetyRegistry.Find(SafetyRegistry.LutApproximation) is { } f) LutSafetyBadge.Content = SafetyDialog.Badge(f);
        _lutDraft = _c.Settings.WorkingLut;
        RefreshLut();
    }

    private LutBackend PlannedBackend => (_lutDraft ?? new LutSelection { Id = "", Name = "" }).BackendFor(_c.Settings.WindowsLutPipelineWorks == true);
    private bool CurvesAvailable => _lutDraft?.ForRecordings != true && (PlannedBackend == LutBackend.WindowsMhc2 || _c.Color.Capabilities.RampAvailable);

    /// <summary>Redraws the card from the draft (imported or current LUT) and the controller's state.</summary>
    private async void RefreshLut()
    {
        var state = _c.Lut;
        bool isCurrent = _lutDraft is not null && state.Selection?.Id == _lutDraft.Id;
        LutPipelineText.Text = _c.Settings.WindowsLutPipelineWorks switch
        {
            true => "Applied through a Windows color profile (MHC2), per display, after Windows composes the screen.",
            false => "The Windows color profile pipeline didn't change the screen on this PC, so NOXEL uses its own color engines (all displays at once).",
            _ => "Windows color profile pipeline: not checked yet. Until it is, NOXEL uses its own color engines.",
        };
        LutDetails.Visibility = _lutDraft is null ? Visibility.Collapsed : Visibility.Visible;
        _lutUpdating = true;
        LutSwitch.Visibility = state.Selection is not null ? Visibility.Visible : Visibility.Collapsed;
        LutSwitch.IsOn = state.Selection?.Enabled == true;
        _lutUpdating = false;
        LutRemoveButton.Visibility = state.Selection is not null ? Visibility.Visible : Visibility.Collapsed;
        LutUseButton.Visibility = _lutDraft is not null && !isCurrent ? Visibility.Visible : Visibility.Collapsed;
        if (_lutDraft is null) return;

        _lutUpdating = true;
        LutIntensity.Value = Math.Round(_lutDraft.Intensity * 100);
        LutIntensityText.Text = $"{LutIntensity.Value:0}%";
        LutRecordSwitch.IsOn = _lutDraft.ForRecordings;
        _lutUpdating = false;
        LutName.Text = _lutDraft.Name;
        var draft = _lutDraft;
        var backend = PlannedBackend;
        bool curves = CurvesAvailable;
        var fit = await Task.Run(() => LutService.Fit(draft, backend, curves));
        if (!ReferenceEquals(draft, _lutDraft)) return;   // a newer request is on its way
        _lutFit = fit;
        if (fit is null)
        {
            LutAccuracyText.Text = "The LUT file is missing from NOXEL's data folder. Import it again.";
            LutUseButton.IsEnabled = false;
            return;
        }
        LutGradeText.Text = fit.Accuracy.Grade switch { LutGrade.Excellent => "Excellent match", LutGrade.Good => "Good match", LutGrade.Approximate => "Approximate", _ => "Can't be reproduced" };
        LutAccuracyText.Text = fit.Accuracy.Describe() + (draft.ForRecordings ? " Color matrix only, so recordings show it."
            : curves ? "" : " Windows blocks gamma ramps here, so only a color matrix can be used.");
        LutBackendText.Text = draft.ForRecordings ? "via NOXEL's color matrix" : backend == LutBackend.WindowsMhc2 ? "via Windows color profile" : "via NOXEL's color engines";
        LutUseButton.IsEnabled = fit.Accuracy.Grade != LutGrade.Rejected;
        LutStatus.Text = isCurrent
            ? state.Active ? "In use. " + (state.Message ?? "") + (draft.ForRecordings
                    ? " Shows in recordings and screen shares."
                    : " Doesn't show in recordings or screen shares; turn on Show in recordings for that (less accurate).")
                           : state.Message ?? "Chosen, but off while color effects are off."
            : fit.Accuracy.Grade == LutGrade.Rejected ? "NOXEL won't apply this LUT."
            : _c.Safety.WhyBlocked(SafetyRegistry.LutApproximation) is { } blocked ? blocked
            : "Not applied yet. Choose Use this LUT.";
        RenderPreview(draft, fit);
    }

    /// <summary>The controller's LUT state changed (any thread): follow the LUT in use unless a different draft is open.</summary>
    private void OnLutStateChanged() => DispatcherQueue.TryEnqueue(() =>
    {
        if (_lutDraft is null || _c.Lut.Selection?.Id == _lutDraft.Id) _lutDraft = _c.Lut.Selection ?? _lutDraft;
        RefreshLut();
        LookSummary.Text = SummaryWithLut(_pending);
    });

    /// <summary>The look's summary line, naming the LUT while one is applied (the sliders alone said "Neutral").</summary>
    private string SummaryWithLut(Noxel.Core.Color.ColorSettings s)
    {
        var text = s.Summary();
        if (_c.Lut is not { Active: true, Selection: { } lut }) return text;
        var name = $"LUT {lut.Name}";
        return text == "Neutral" ? name : $"{text} · {name}";
    }

    private async void OnLutImport(object sender, RoutedEventArgs e)
    {
        var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary };
        picker.FileTypeFilter.Add(".cube");
        WinRT.Interop.InitializeWithWindow.Initialize(picker, WindowHelper.Hwnd(App.Main!));
        var file = await picker.PickSingleFileAsync();
        if (file is null) return;
        LutImportButton.IsEnabled = false;
        try
        {
            var (sel, err) = await Task.Run(() => LutService.Import(file.Path));
            if (sel is null) { _c.Raise("LUT Approximation", err ?? "This file can't be used.", NoticeKind.Error); return; }
            _lutDraft = sel;
            RefreshLut();
        }
        finally { LutImportButton.IsEnabled = true; }
    }

    private async void OnLutUse(object sender, RoutedEventArgs e)
    {
        if (_lutDraft is not { } sel || _lutFit is not { } fit) return;
        if (fit.Accuracy.Grade == LutGrade.Rejected) return;
        if (_c.Safety.WhyBlocked(SafetyRegistry.LutApproximation) is { } blocked) { _c.RaiseBlocked(SafetyRegistry.LutApproximation, blocked); return; }
        if (_c.Safety.NeedsAcknowledgment(SafetyRegistry.LutApproximation)
            && !await SafetyDialog.ConfirmAsync(XamlRoot, ActualTheme, SafetyRegistry.Find(SafetyRegistry.LutApproximation)!, _c.Safety))
            return;
        if (fit.Accuracy.Grade == LutGrade.Approximate
            && !await Dialogs.ConfirmDestructiveAsync(XamlRoot, ActualTheme, "Use an approximate LUT?",
                   fit.Accuracy.Describe() + " Compare the previews to see where it differs.", "Use it anyway"))
            return;
        _c.SetWorkingLut(sel with { Enabled = true });
        if (!_c.ColorEnabled) _c.SetColorEnabled(true);
        RefreshLut();
    }

    /// <summary>LUT on/off without removing it. On goes through the same checks as "Use this LUT".</summary>
    private async void OnLutToggled(object sender, RoutedEventArgs e)
    {
        if (_lutUpdating || _c.Lut.Selection is not { } current) return;
        bool on = LutSwitch.IsOn;
        if (on)
        {
            string? why = _c.Safety.WhyBlocked(SafetyRegistry.LutApproximation);
            bool ok = why is null && (!_c.Safety.NeedsAcknowledgment(SafetyRegistry.LutApproximation)
                      || await SafetyDialog.ConfirmAsync(XamlRoot, ActualTheme, SafetyRegistry.Find(SafetyRegistry.LutApproximation)!, _c.Safety));
            if (!ok)
            {
                if (why is not null) _c.Raise("LUT Approximation", why, NoticeKind.Info);
                _lutUpdating = true; LutSwitch.IsOn = false; _lutUpdating = false;
                return;
            }
        }
        _c.SetWorkingLut(current with { Enabled = on });
        if (on && !_c.ColorEnabled) _c.SetColorEnabled(true);
        RefreshLut();
    }

    private void OnLutRemove(object sender, RoutedEventArgs e)
    {
        _c.SetWorkingLut(null);
        RefreshLut();
    }

    private void OnLutIntensity(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
    {
        if (_lutUpdating || _lutDraft is null) return;
        LutIntensityText.Text = $"{e.NewValue:0}%";
        _lutTimer ??= new DispatcherQueueTimerHolder { Timer = DispatcherQueue.CreateTimer() };
        var t = _lutTimer.Timer;
        t.Interval = TimeSpan.FromMilliseconds(250);
        t.IsRepeating = false;
        t.Tick -= OnLutIntensitySettled;
        t.Tick += OnLutIntensitySettled;
        t.Stop(); t.Start();
    }

    /// <summary>Show in recordings on/off: re-fits for the color matrix only (or back to matrix + curves) and re-applies.</summary>
    private void OnLutRecordToggled(object sender, RoutedEventArgs e)
    {
        if (_lutUpdating || _lutDraft is null) return;
        _lutDraft = _lutDraft with { ForRecordings = LutRecordSwitch.IsOn };
        if (_c.Lut.Selection is { } current && current.Id == _lutDraft.Id) _c.SetWorkingLut(current with { ForRecordings = _lutDraft.ForRecordings });
        RefreshLut();
    }

    private void OnLutIntensitySettled(Microsoft.UI.Dispatching.DispatcherQueueTimer sender, object args)
    {
        if (_lutDraft is null) return;
        _lutDraft = _lutDraft with { Intensity = LutIntensity.Value / 100.0 };
        // The LUT in use follows the slider; a draft only updates its preview and accuracy.
        if (_c.Lut.Selection is { } current && current.Id == _lutDraft.Id) _c.SetWorkingLut(current with { Intensity = _lutDraft.Intensity });
        RefreshLut();
    }

    /// <summary>
    /// Windows pipeline check: a clearly visible warm tint through an MHC2 profile for a few seconds. Whether it shows
    /// can't be measured from inside Windows (it's applied after any capture), so the user is asked. Always undone.
    /// </summary>
    private async void OnLutPipelineCheck(object sender, RoutedEventArgs e)
    {
        if (!await Dialogs.ConfirmDestructiveAsync(XamlRoot, ActualTheme, "Check the Windows color profile pipeline?",
                "NOXEL sets a temporary Windows color profile that makes the screen clearly warmer (orange) for a few seconds, then asks whether you saw it. It's removed straight away afterwards, and if you don't answer.", "Start check"))
            return;
        LutPipelineButton.IsEnabled = false;
        try
        {
            var warm = new LutApproximation
            {
                Backend = LutBackend.WindowsMhc2,
                Matrix = new double[] { 1, 0, 0, 0, 0.78, 0, 0, 0, 0.5 },
                Curves = new[] { new double[] { 0, 1 }, new double[] { 0, 1 }, new double[] { 0, 1 } },
                Accuracy = new LutAccuracy(0, 0, 0, LutGrade.Excellent),
            };
            var monitors = _c.Monitors;
            var problems = await Task.Run(() => LutService.ApplyMhc2(warm, "pipeline check", monitors));
            int left = 10;
            var (content, setSeconds) = Dialogs.CountdownContent("Did your screen turn clearly warmer (orange) just now? Ignore any display with HDR on." +
                (problems.Count > 0 ? " Windows reported: " + string.Join(" ", problems) : ""));
            setSeconds(left);
            var d = Dialogs.Create(XamlRoot, ActualTheme, "Did the screen change?", content, "Yes, it turned warmer", "No change");
            var timer = DispatcherQueue.CreateTimer();
            timer.Interval = TimeSpan.FromSeconds(1);
            timer.Tick += (_, _) => { left--; if (left <= 0) { timer.Stop(); d.Hide(); } else setSeconds(left); };
            timer.Start();
            var answer = await d.ShowSafeAsync();
            timer.Stop();
            await Task.Run(LutService.RemoveMhc2);
            if (left <= 0) { _c.Raise("Pipeline check", "No answer, so nothing was recorded. The temporary profile was removed.", NoticeKind.Info); }
            else
            {
                bool works = answer == ContentDialogResult.Primary;
                _c.SetWindowsLutPipeline(works);
                Noxel.Core.Infrastructure.ConfigHistory.Shared.Add(new Noxel.Core.Infrastructure.HistoryEntry { Kind = Noxel.Core.Infrastructure.HistoryKind.ColorOn,
                    Summary = works ? "Windows color profile pipeline check: the screen changed (LUTs use Windows profiles)." : "Windows color profile pipeline check: no change (LUTs use NOXEL's engines)." });
                _c.Raise("Pipeline check", works ? "LUT Approximation will use Windows color profiles on this PC." : "LUT Approximation will use NOXEL's own color engines on this PC.", NoticeKind.Success);
            }
        }
        catch (Exception ex) { Noxel.Core.Infrastructure.Log.Error("LUT pipeline check", ex); await Task.Run(LutService.RemoveMhc2); }
        finally { LutPipelineButton.IsEnabled = true; RefreshLut(); }
    }

    // ------------------------------------------------------------------ preview (CPU, built-in test image)

    /// <summary>Hue/saturation sweep on top, a grey ramp and skin-tone patches at the bottom. Encoded RGB, 0..1.</summary>
    private static double[] BuildPreviewImage()
    {
        var img = new double[PreviewW * PreviewH * 3];
        (double, double, double)[] skin = { (0.98, 0.84, 0.72), (0.89, 0.68, 0.53), (0.76, 0.53, 0.39), (0.55, 0.37, 0.27), (0.36, 0.24, 0.18), (0.3, 0.55, 0.25), (0.25, 0.45, 0.7), (0.85, 0.75, 0.3) };
        for (int y = 0; y < PreviewH; y++)
            for (int x = 0; x < PreviewW; x++)
            {
                double r, g, b;
                if (y < PreviewH * 0.62)
                {
                    double h = x / (double)PreviewW * 6, t = y / (PreviewH * 0.62);
                    double s = Math.Min(1, 1.6 * (1 - t) + 0.15), v = 1 - Math.Max(0, t - 0.55) * 1.6;
                    (r, g, b) = Hsv(h, s, v);
                }
                else if (y < PreviewH * 0.78) { r = g = b = x / (double)(PreviewW - 1); }
                else (r, g, b) = skin[Math.Min(skin.Length - 1, x * skin.Length / PreviewW)];
                int i = (y * PreviewW + x) * 3;
                img[i] = r; img[i + 1] = g; img[i + 2] = b;
            }
        return img;

        static (double, double, double) Hsv(double h, double s, double v)
        {
            double c = v * s, xx = c * (1 - Math.Abs(h % 2 - 1)), m = v - c;
            var (r, g, b) = h switch { < 1 => (c, xx, 0.0), < 2 => (xx, c, 0.0), < 3 => (0.0, c, xx), < 4 => (0.0, xx, c), < 5 => (xx, 0.0, c), _ => (c, 0.0, xx) };
            return (r + m, g + m, b + m);
        }
    }

    private void RenderPreview(LutSelection sel, LutApproximation fit)
    {
        var lut = LutService.Load(sel.Id);
        if (lut is null) return;
        double k = sel.Intensity;
        LutPreviewOriginal.Source = Bitmap((r, g, b) => (r, g, b));
        LutPreviewReal.Source = Bitmap((r, g, b) => { var t = lut.Sample(r, g, b); return (r + k * (t.R - r), g + k * (t.G - g), b + k * (t.B - b)); });
        LutPreviewApprox.Source = Bitmap(fit.Apply);
    }

    private static WriteableBitmap Bitmap(Func<double, double, double, (double R, double G, double B)> f)
    {
        var wb = new WriteableBitmap(PreviewW, PreviewH);
        var px = new byte[PreviewW * PreviewH * 4];
        for (int i = 0, j = 0; i < PreviewImage.Length; i += 3, j += 4)
        {
            var (r, g, b) = f(PreviewImage[i], PreviewImage[i + 1], PreviewImage[i + 2]);
            px[j] = (byte)Math.Round(Math.Clamp(b, 0, 1) * 255);
            px[j + 1] = (byte)Math.Round(Math.Clamp(g, 0, 1) * 255);
            px[j + 2] = (byte)Math.Round(Math.Clamp(r, 0, 1) * 255);
            px[j + 3] = 255;
        }
        using (var s = wb.PixelBuffer.AsStream()) s.Write(px, 0, px.Length);
        wb.Invalidate();
        return wb;
    }
}
