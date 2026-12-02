// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 reprinted

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Noxel.App.Views;

/// <summary>Color Studio › HDR bar: "Look in HDR (Beta)" and what it did per HDR display.</summary>
public sealed partial class ColorStudioPage
{
    private bool _hdrUpdating;

    private void OnHdrChanged() => DispatcherQueue.TryEnqueue(RefreshHdr);

    private void RefreshHdr()
    {
        bool anyHdr = _c.AnyHdrDisplay || _c.ColorCaps.HdrActive;
        HdrBar.IsOpen = anyHdr;
        if (!anyHdr) return;
        _hdrUpdating = true;
        HdrSwitch.IsOn = _c.Settings.HdrColor;
        _hdrUpdating = false;
        var results = _c.HdrResults;
        bool ok = _c.Settings.HdrColor && results.Count > 0 && results.All(r => r.Applied);
        HdrBar.Severity = ok ? InfoBarSeverity.Success : _c.Settings.HdrColor ? InfoBarSeverity.Informational : InfoBarSeverity.Warning;
        HdrBar.Message = _c.Settings.HdrColor
            ? "The look is applied to HDR displays through a Windows HDR color profile."
            : "Windows ignores color matrices and gamma ramps for HDR output, so the look doesn't reach HDR displays on its own.";
        string? status = !_c.Settings.HdrColor ? null
            : !_c.ColorEnabled ? "Color effects are off, so nothing is applied."
            : results.Count == 0 ? "A neutral look changes nothing in HDR, so no profile is set."
            : string.Join("\n", results.Select(r => $"{r.Monitor}: {r.Message}"));
        HdrStatus.Text = status ?? "";
        HdrStatus.Visibility = status is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private void OnHdrToggled(object sender, RoutedEventArgs e)
    {
        if (_hdrUpdating) return;
        _c.SetHdrColor(HdrSwitch.IsOn);
        RefreshHdr();
    }
}
