// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 reprinted

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Noxel.Core.Color;

namespace Noxel.App.Views;

/// <summary>Color Studio › Night warmth (automatic blue-light filter).</summary>
public sealed partial class ColorStudioPage
{
    private bool _nightUpdating;
    /// <summary>Set after the first RefreshNight: events raised while the XAML loads (sliders clamping to their minimum) are ignored.</summary>
    private bool _nightReady;

    private void RefreshNight()
    {
        var s = _c.Settings.NightWarmth;
        _nightUpdating = true;
        NightSwitch.IsOn = s.Enabled;
        NightFixed.IsChecked = !s.FollowSun;
        NightSun.IsChecked = s.FollowSun;
        NightStart.Time = s.Start;
        NightEnd.Time = s.End;
        NightLat.Value = s.Latitude ?? double.NaN;
        NightLon.Value = s.Longitude ?? double.NaN;
        NightWarmthSlider.Value = Math.Max(5, s.Warmth);
        NightFadeSlider.Value = s.FadeMinutes;
        NightWarmthText.Text = $"{NightWarmthSlider.Value:0}";
        NightFadeText.Text = $"{NightFadeSlider.Value:0} min";
        NightTimes.Visibility = s.FollowSun ? Visibility.Collapsed : Visibility.Visible;
        NightLocation.Visibility = s.FollowSun ? Visibility.Visible : Visibility.Collapsed;
        NightDetails.Opacity = s.Enabled ? 1 : 0.6;
        NightStatus.Text = _c.NightWarmthStatus;
        _nightUpdating = false;
        _nightReady = true;
    }

    private void CommitNight()
    {
        if (_nightUpdating || !_nightReady) return;
        _c.SetNightWarmth(new NightWarmthSettings
        {
            Enabled = NightSwitch.IsOn,
            FollowSun = NightSun.IsChecked == true,
            Start = NightStart.Time,
            End = NightEnd.Time,
            Latitude = double.IsNaN(NightLat.Value) ? null : NightLat.Value,
            Longitude = double.IsNaN(NightLon.Value) ? null : NightLon.Value,
            Warmth = NightWarmthSlider.Value,
            FadeMinutes = (int)NightFadeSlider.Value,
        });
        RefreshNight();
    }

    private void OnNightWarmthChanged() => DispatcherQueue.TryEnqueue(() => { if (!_nightUpdating) NightStatus.Text = _c.NightWarmthStatus; });

    private void OnNightChanged(object sender, RoutedEventArgs e) => CommitNight();
    private void OnNightTimeChanged(object sender, TimePickerValueChangedEventArgs e) => CommitNight();
    private void OnNightNumberChanged(NumberBox sender, NumberBoxValueChangedEventArgs e) => CommitNight();

    private DispatcherQueueTimerBox? _nightDebounce;
    private sealed class DispatcherQueueTimerBox { public required Microsoft.UI.Dispatching.DispatcherQueueTimer Timer; }

    /// <summary>Sliders: update the numbers at once, apply after a short pause.</summary>
    private void OnNightSlider(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
    {
        if (_nightUpdating || !_nightReady) return;
        NightWarmthText.Text = $"{NightWarmthSlider.Value:0}";
        NightFadeText.Text = $"{NightFadeSlider.Value:0} min";
        if (_nightDebounce is null)
        {
            var t = DispatcherQueue.CreateTimer();
            t.Interval = TimeSpan.FromMilliseconds(250);
            t.IsRepeating = false;
            t.Tick += (_, _) => CommitNight();
            _nightDebounce = new DispatcherQueueTimerBox { Timer = t };
        }
        _nightDebounce.Timer.Stop();
        _nightDebounce.Timer.Start();
    }
}
