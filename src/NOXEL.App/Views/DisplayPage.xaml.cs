// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 reprinted

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Noxel.App.Infrastructure;
using Noxel.App.Services;
using Noxel.App.ViewModels;
using Noxel.Core.Display;
using Noxel.Core.Hotkeys;
using Noxel.Core.Infrastructure;
using Noxel.Core.Settings;

namespace Noxel.App.Views;

public sealed partial class DisplayPage : Page
{
    private readonly NoxelController _c = App.Controller!;
    private List<MonitorInfo> _monitors = new();
    private MonitorInfo? _m;
    private List<ResolutionItem> _all = new();
    private ResolutionGroup? _selected;
    private int _wantedHz;
    private bool _updating, _applying;

    public DisplayPage()
    {
        InitializeComponent();
        NavigationCacheMode = Microsoft.UI.Xaml.Navigation.NavigationCacheMode.Enabled;
        Responsive.Attach(this);
        SmoothScroll.Attach(PageScroll);
        Loaded += (_, _) => { _c.MonitorsChanged += Refresh; Refresh(); };
        Unloaded += (_, _) => _c.MonitorsChanged -= Refresh;
    }

    private void Refresh()
    {
        _updating = true;
        try
        {
            _monitors = _c.Monitors.Where(m => m.IsActive).ToList();
            MonitorBox.ItemsSource = _monitors.Select(m => m.DisplayLabel).ToList();
            _m = _c.SelectedMonitor;
            MonitorBox.SelectedIndex = _m is null ? -1 : _monitors.FindIndex(x => x.StableId == _m.StableId);

            var inactive = _c.Monitors.Where(m => !m.IsActive).ToList();
            InactiveCard.Visibility = inactive.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            InactiveList.Text = string.Join("\n", inactive.Select(m => $"{m.FriendlyName} · {m.Connection}"));

            if (_m is null)
            {
                CurText.Text = CurHzText.Text = NativeText.Text = OrientText.Text = ConnText.Text = RoleText.Text = "—";
                IdText.Text = "No active monitor detected.";
                ResGrid.ItemsSource = null;
                return;
            }
            _ = LoadSavedCustomAsync();
            CurText.Text = $"{_m.Current.Width}×{_m.Current.Height}";
            CurHzText.Text = _m.CurrentRefreshText;
            NativeText.Text = _m.HasPreferred ? $"{_m.PreferredWidth}×{_m.PreferredHeight}" : "Unknown";
            OrientText.Text = _m.Orientation switch
            {
                DisplayOrientation.Portrait => "Portrait",
                DisplayOrientation.LandscapeFlipped => "Landscape (flipped)",
                DisplayOrientation.PortraitFlipped => "Portrait (flipped)",
                _ => "Landscape",
            };
            ConnText.Text = _m.Connection;
            RoleText.Text = _m.IsPrimary ? "Primary" : "Secondary";
            IdText.Text = $"{_m.StableId} · {_m.DeviceName} · {_m.AdapterName}";
            ScalingNote.Text = "Current scaling: " + ScalingName(_m.CurrentScaling) + ".";

            var favs = App.Settings.FavoriteResolutions.ToHashSet();
            _all = _m.Resolutions
                .Select(g => new ResolutionItem
                {
                    Group = g,
                    IsNative = _m.IsNative(g.Width, g.Height),
                    IsCurrent = g.Width == _m.Current.Width && g.Height == _m.Current.Height,
                    IsFavorite = favs.Contains(AppSettings.ResolutionKey(_m.StableId, g.Width, g.Height)),
                })
                .OrderByDescending(i => i.IsFavorite)
                .ToList();
            ApplyFilter();
            RefreshNativeStretched();
        }
        finally { _updating = false; }
        if (_selected is null && _m is not null) SelectResolution(_m.Current.Width, _m.Current.Height);
        else if (_selected is not null) SelectResolution(_selected.Width, _selected.Height);
    }

    private void ApplyFilter()
    {
        var q = (SearchBox.Text ?? "").Trim().ToLowerInvariant().Replace(" ", "").Replace("*", "x").Replace("×", "x");
        var aspect = AspectBox.SelectedItem as string ?? "All";
        var list = _all.Where(i =>
            (q.Length == 0 || $"{i.Width}x{i.Height}".Contains(q)) &&
            (aspect == "All" || AspectRatio.Family(i.Width, i.Height) == aspect)).ToList();
        var keep = _selected;
        bool was = _updating;
        _updating = true;
        ResGrid.ItemsSource = list;
        DispatcherQueue.TryEnqueue(() => FitCards(ResGrid.ActualWidth));
        EmptyText.Visibility = list.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (keep is not null)
        {
            var match = list.FirstOrDefault(i => i.Width == keep.Width && i.Height == keep.Height);
            if (match is not null) ResGrid.SelectedItem = match;
        }
        _updating = was;
    }

    private void SelectResolution(int w, int h)
    {
        if (ResGrid.ItemsSource is not List<ResolutionItem> list) return;
        var item = list.FirstOrDefault(i => i.Width == w && i.Height == h);
        if (item is null) return;
        ResGrid.SelectedItem = item;
        ResGrid.ScrollIntoView(item);
        OnSelected(item.Group);
    }

    private void OnResolutionSelected(object sender, SelectionChangedEventArgs e)
    {
        if (_updating) return;
        if (ResGrid.SelectedItem is ResolutionItem item) OnSelected(item.Group);
    }

    private void OnSelected(ResolutionGroup g)
    {
        if (_m is null) return;
        int previousHz = HzBox.SelectedItem is RefreshItem r ? r.Hz : _wantedHz;
        _selected = g;
        SelText.Text = $"{g.Width} × {g.Height}";
        bool isCurrentRes = g.Width == _m.Current.Width && g.Height == _m.Current.Height;
        var items = g.RefreshRates.Select((hz, i) => new RefreshItem
        {
            Hz = hz,
            Label = $"{hz} Hz" + (i == 0 ? "  · highest" : "") + (isCurrentRes && hz == _m.Current.RefreshHz ? "  · current" : ""),
        }).ToList();
        _updating = true;
        HzBox.ItemsSource = items;
        // Preserve a still-valid selection; otherwise fall back to the current rate, then the highest.
        int want = previousHz > 0 ? previousHz : isCurrentRes ? _m.Current.RefreshHz : g.MaxRefresh;
        var pick = items.FirstOrDefault(i => i.Hz == want);
        if (pick is null && previousHz > 0)
        {
            ModeWarning.Text = $"{previousHz} Hz isn't available at {g.Width}×{g.Height}. Pick one of the supported rates.";
            ModeWarning.Visibility = Visibility.Visible;
        }
        else ModeWarning.Visibility = Visibility.Collapsed;
        pick ??= items.FirstOrDefault(i => isCurrentRes && i.Hz == _m.Current.RefreshHz) ?? items.FirstOrDefault();
        HzBox.SelectedItem = pick;
        _updating = false;
        HzCurrent.Text = _m.CurrentRefreshText + (isCurrentRes ? "" : $" at {_m.Current.Width}×{_m.Current.Height}");
        HzMax.Text = $"{g.MaxRefresh} Hz";
        UpdateSelectedHz();
    }

    private void OnHzChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_updating) return;
        if (HzBox.SelectedItem is RefreshItem r) _wantedHz = r.Hz;
        ModeWarning.Visibility = Visibility.Collapsed;
        UpdateSelectedHz();
    }

    private void UpdateSelectedHz()
    {
        var r = HzBox.SelectedItem as RefreshItem;
        HzSelected.Text = r is null ? "—" : $"{r.Hz} Hz";
        bool same = _m is not null && _selected is not null && r is not null && _m.Current == new DisplayMode(_selected.Width, _selected.Height, r.Hz);
        ApplyButton.IsEnabled = !_applying && r is not null && _selected is not null && (!same || ScalingBox.SelectedIndex > 0);
        ApplyButton.Content = same ? "Already active" : "Apply";
        if (ScalingBox.SelectedIndex > 0) ApplyButton.Content = "Apply";
    }

    private async void OnApply(object sender, RoutedEventArgs e)
    {
        if (_m is null || _selected is null || HzBox.SelectedItem is not RefreshItem r) return;
        _applying = true;
        ApplyButton.IsEnabled = false;
        try
        {
            var scaling = ScalingBox.SelectedIndex switch { 1 => GpuScaling.DriverDefault, 2 => GpuScaling.Stretch, 3 => GpuScaling.Center, 4 => GpuScaling.KeepAspect, _ => GpuScaling.DontChange };
            await _c.ApplyModeAsync(_m, new DisplayMode(_selected.Width, _selected.Height, r.Hz), scaling, forceConfirm: true);
        }
        finally
        {
            _applying = false;
            UpdateSelectedHz();
        }
    }

    private void OnScalingChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_updating && ApplyButton is not null) UpdateSelectedHz();
    }

    private void OnFilterChanged(object sender, object e)
    {
        if (_updating || _m is null) return;
        ApplyFilter();
    }

    private void OnMonitorChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_updating || MonitorBox.SelectedIndex < 0) return;
        _selected = null;
        _wantedHz = 0;
        _c.SelectMonitor(_monitors[MonitorBox.SelectedIndex].StableId);
    }

    private void OnRefresh(object sender, RoutedEventArgs e) => _c.RefreshMonitors();

    private void OnFavoriteClick(object sender, RoutedEventArgs e)
    {
        if (_m is null || (sender as FrameworkElement)?.Tag is not ResolutionItem item) return;
        var key = AppSettings.ResolutionKey(_m.StableId, item.Width, item.Height);
        var favs = App.Settings.FavoriteResolutions;
        if (!favs.Remove(key)) favs.Add(key);
        _c.SaveSoon();
        Refresh();
    }

    // ------------------------------------------------------------ native / stretched

    private void RefreshNativeStretched()
    {
        if (_m is null) return;
        var groups = _m.Resolutions.ToList();
        var s = App.Settings;
        NativeBox.ItemsSource = new[] { _m.HasPreferred ? $"Monitor native ({_m.PreferredWidth}×{_m.PreferredHeight})" : "Monitor native" }
            .Concat(groups.Select(g => $"{g.Text}  ·  {g.AspectLabel}")).ToList();
        NativeBox.SelectedIndex = s.NativeMode is null ? 0 : 1 + groups.FindIndex(g => g.Width == s.NativeMode.Width && g.Height == s.NativeMode.Height);
        if (NativeBox.SelectedIndex < 0) NativeBox.SelectedIndex = 0;

        var stretchedOrder = groups.OrderByDescending(g => AspectRatio.Family(g.Width, g.Height) is "4:3" or "5:4").ToList();
        StretchedBox.Tag = stretchedOrder;
        StretchedBox.ItemsSource = new[] { "Not set" }.Concat(stretchedOrder.Select(g => $"{g.Text}  ·  {g.AspectLabel}")).ToList();
        int si = s.StretchedMode is null ? 0 : 1 + stretchedOrder.FindIndex(g => g.Width == s.StretchedMode.Width && g.Height == s.StretchedMode.Height);
        StretchedBox.SelectedIndex = Math.Max(0, si);
        var sg = si > 0 ? stretchedOrder[si - 1] : null;
        StretchedHzBox.ItemsSource = new[] { "Refresh: highest available" }.Concat((sg?.RefreshRates ?? Array.Empty<int>()).Select(h => $"Refresh: {h} Hz")).ToList();
        StretchedHzBox.SelectedIndex = sg is null || s.StretchedMode is null || s.StretchedMode.RefreshHz == 0 ? 0 : 1 + sg.RefreshRates.ToList().IndexOf(s.StretchedMode.RefreshHz);
        if (StretchedHzBox.SelectedIndex < 0) StretchedHzBox.SelectedIndex = 0;
        StretchedHzBox.IsEnabled = sg is not null;
        StretchedScalingBox.SelectedIndex = s.StretchedScaling switch { GpuScaling.DriverDefault => 1, GpuScaling.Stretch => 2, GpuScaling.Center => 3, GpuScaling.KeepAspect => 4, _ => 0 };
        StretchedScalingBox.IsEnabled = sg is not null;

        var tm = _c.ToggleMonitor;
        ToggleTarget.Text = tm is null ? "" : $"Applies to {tm.FriendlyName}. Change it in Settings ▸ Display, or edit these here to use the monitor selected above.";
        var hk = s.Hotkeys.TryGetValue(HotkeyAction.ToggleNativeStretched, out var b) && b.Enabled && s.HotkeysEnabled ? b.Gesture : null;
        ToggleHotkey.Text = hk ?? "No hotkey";
        ToggleButton.IsEnabled = sg is not null;
    }

    private void OnNativeStretchedChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_updating || _m is null) return;
        var s = App.Settings;
        var groups = _m.Resolutions.ToList();
        s.PreferredMonitorId = _m.StableId;
        s.NativeMode = NativeBox.SelectedIndex <= 0 ? null : new StoredMode { Width = groups[NativeBox.SelectedIndex - 1].Width, Height = groups[NativeBox.SelectedIndex - 1].Height };
        var order = StretchedBox.Tag as List<ResolutionGroup> ?? groups;
        if (StretchedBox.SelectedIndex <= 0) s.StretchedMode = null;
        else
        {
            var g = order[StretchedBox.SelectedIndex - 1];
            int hz = 0;
            if (ReferenceEquals(sender, StretchedHzBox) && StretchedHzBox.SelectedIndex > 0 && StretchedHzBox.SelectedIndex - 1 < g.RefreshRates.Count)
                hz = g.RefreshRates[StretchedHzBox.SelectedIndex - 1];
            else if (!ReferenceEquals(sender, StretchedBox) && s.StretchedMode is { } old && old.Width == g.Width && old.Height == g.Height)
                hz = old.RefreshHz;
            s.StretchedMode = new StoredMode { Width = g.Width, Height = g.Height, RefreshHz = hz };
        }
        s.StretchedScaling = StretchedScalingBox.SelectedIndex switch { 1 => GpuScaling.DriverDefault, 2 => GpuScaling.Stretch, 3 => GpuScaling.Center, 4 => GpuScaling.KeepAspect, _ => GpuScaling.DontChange };
        _c.SaveSoon();
        _c.UpdateTray();
        _updating = true;
        try { RefreshNativeStretched(); } finally { _updating = false; }
    }

    private async void OnToggleNow(object sender, RoutedEventArgs e) => await _c.ToggleNativeStretchedAsync();

    // ------------------------------------------------------------ custom

    private void OnCustomKey(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == global::Windows.System.VirtualKey.Enter) { OnCustomFind(sender, e); e.Handled = true; }
    }

    private bool IsNvidia => _m?.AdapterName.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase) == true;

    /// <summary>
    /// Custom resolution box: a mode the driver offers is applied at once (with Keep/Revert); one it doesn't offer is
    /// created on NVIDIA (within the monitor's declared limits) and tried the same way.
    /// </summary>
    private async void OnCustomFind(object sender, RoutedEventArgs e)
    {
        if (_m is null) return;
        if (!ResolutionParser.TryParse(CustomBox.Text, out int w, out int h, out int hz))
        {
            CustomResult.Text = "Type a resolution like 1440x1080, optionally with @240 for the refresh rate.";
            return;
        }
        var g = _m.FindResolution(w, h);
        if (g is not null && (hz <= 0 || g.RefreshRates.Contains(hz)))
        {
            int rate = hz > 0 ? hz : g.MaxRefresh;
            CustomResult.Text = $"Applying {w}×{h} at {rate} Hz…";
            _updating = true; SearchBox.Text = ""; AspectBox.SelectedIndex = 0; _updating = false;
            ApplyFilter();
            _wantedHz = rate;
            SelectResolution(w, h);
            var outcome = await _c.ApplyModeAsync(_m, new DisplayMode(w, h, rate), GpuScaling.DontChange, forceConfirm: true);
            CustomResult.Text = outcome.Message;
            return;
        }
        if (!IsNvidia)
        {
            var aspect = (double)w / h;
            var near = _m.Resolutions.OrderBy(x => Math.Abs((double)x.Width / x.Height - aspect) * 4 + Math.Abs(x.Width * x.Height - w * h) / (double)(w * h)).Take(3).Select(x => x.Text);
            CustomResult.Text = g is null
                ? $"{w}×{h} isn't offered by the driver for {_m.FriendlyName}. Closest available: {string.Join(", ", near)}."
                : $"{w}×{h} is available, but not at {hz} Hz. Supported: {string.Join(", ", g.RefreshRates)} Hz.";
            return;
        }
        await CreateCustomAsync(w, h, hz);
    }

    private async Task CreateCustomAsync(int w, int h, int hz)
    {
        if (_m is null) return;
        if (_c.Changes.Pending is not null) { CustomResult.Text = "Finish the display change that's waiting for Keep or Revert first."; return; }
        var m = _m;
        var all = _c.Monitors;
        CustomApplyButton.IsEnabled = false;
        CustomResult.Text = $"Creating {w}×{h}…";
        try
        {
            var (plan, why) = await Task.Run(() => CustomResolutionService.Check(m, all, w, h, hz));
            if (plan is null) { CustomResult.Text = why ?? "This mode can't be created."; return; }
            var (result, pending) = await Task.Run(() => CustomResolutionService.Try(plan));
            if (pending is null) { CustomResult.Text = result.Message; return; }
            int left = CustomResolutionService.ConfirmSeconds;
            var how = plan.GpuScaled
                ? $" The monitor gets {plan.Timing.HVisible}×{plan.Timing.VVisible} and the graphics card scales the desktop."
                : "";
            var (content, setSeconds) = Dialogs.CountdownContent(
                $"{m.FriendlyName} is trying {plan.Width}×{plan.Height} at {plan.RefreshHz} Hz ({plan.PixelClockMHz:0.#} MHz, within what it declares).{how} Do nothing to go back.");
            setSeconds(left);
            var d = Dialogs.Create(XamlRoot, ActualTheme, "Keep this custom resolution?", content, "Keep", "Revert");
            var timer = DispatcherQueue.CreateTimer();
            timer.Interval = TimeSpan.FromSeconds(1);
            timer.Tick += (_, _) => { left--; if (left <= 0) { timer.Stop(); d.Hide(); } else setSeconds(left); };
            timer.Start();
            var answer = await d.ShowSafeAsync();
            timer.Stop();
            bool keep = answer == ContentDialogResult.Primary && left > 0;
            var final = await Task.Run(() => keep ? pending.Keep() : pending.Revert());
            ConfigHistory.Shared.Add(new HistoryEntry
            {
                Kind = keep && final.Success ? HistoryKind.DisplayKept : HistoryKind.DisplayReverted, MonitorId = m.StableId, Monitor = m.FriendlyName,
                Summary = keep && final.Success ? $"{m.FriendlyName}: created and kept custom {plan.Width}×{plan.Height} at {plan.RefreshHz} Hz."
                                                : $"{m.FriendlyName}: custom {plan.Width}×{plan.Height} at {plan.RefreshHz} Hz was not kept.",
            });
            CustomResult.Text = final.Message;
            _c.Raise("Custom resolution", final.Message, final.Success ? NoticeKind.Success : NoticeKind.Error);
            _c.RefreshMonitors();
        }
        catch (Exception ex) { Log.Error("Custom resolution", ex); CustomResult.Text = "Something went wrong: " + ex.Message; }
        finally { CustomApplyButton.IsEnabled = true; }
    }

    /// <summary>The custom resolutions saved in the NVIDIA driver for the selected display, each with Remove.</summary>
    private async Task LoadSavedCustomAsync()
    {
        CustomSaved.Children.Clear();
        CustomSaved.Visibility = Visibility.Collapsed;
        if (_m is not { } m || !IsNvidia) return;
        string? err = null;
        var saved = await Task.Run(() => CustomResolutionService.ListSaved(m, out err));
        if (!ReferenceEquals(m, _m) || saved.Count == 0) return;
        var res = Application.Current.Resources;
        CustomSaved.Children.Add(new TextBlock { Text = "SAVED CUSTOM RESOLUTIONS", Style = (Style)res["SectionLabel"] });
        foreach (var item in saved)
        {
            var row = new Grid { ColumnSpacing = 8 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            bool scaled = item.Raw.timing.HVisible != item.Width || item.Raw.timing.VVisible != item.Height;
            row.Children.Add(new TextBlock
            {
                Text = $"{item.Width}×{item.Height} at {item.RefreshHz:0.##} Hz" + (scaled ? $" · scaled from {item.Raw.timing.HVisible}×{item.Raw.timing.VVisible}" : ""),
                Style = (Style)res["BodyText"], VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap,
            });
            var remove = new Button { Content = "Remove" };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(remove, $"Remove {item.Width}×{item.Height} at {item.RefreshHz:0.##} Hz");
            remove.Click += async (_, _) =>
            {
                if (!await Dialogs.ConfirmDestructiveAsync(XamlRoot, ActualTheme, $"Remove {item.Width}×{item.Height} at {item.RefreshHz:0.##} Hz?",
                        "It is deleted from the NVIDIA driver's custom resolutions for this monitor. You can create it again any time.", "Remove"))
                    return;
                var r = await Task.Run(() => CustomResolutionService.Remove(m, item));
                CustomResult.Text = r.Message;
                if (r.Success) ConfigHistory.Shared.Add(new HistoryEntry { Kind = HistoryKind.MonitorControl, MonitorId = m.StableId, Monitor = m.FriendlyName, Summary = $"{m.FriendlyName}: {r.Message}" });
                _c.RefreshMonitors();
            };
            Grid.SetColumn(remove, 1);
            row.Children.Add(remove);
            CustomSaved.Children.Add(row);
        }
        CustomSaved.Visibility = Visibility.Visible;
    }

    private static string ScalingName(GpuScaling s) => s switch
    {
        GpuScaling.Stretch => "stretch to fill",
        GpuScaling.Center => "centered",
        GpuScaling.KeepAspect => "keep aspect ratio",
        _ => "driver / monitor default",
    };

    private void OnResGridSizeChanged(object sender, SizeChangedEventArgs e) => FitCards(e.NewSize.Width);

    /// <summary>As many columns as fit at 176 px or more, then the cards share the row, so there is never an empty strip.</summary>
    private void FitCards(double width)
    {
        if (ResGrid.ItemsPanelRoot is not ItemsWrapGrid panel || width <= 0) return;
        const double min = 176, gap = 10; // gap = the item container's right margin (NoxelGridViewItem)
        int cols = Math.Max(1, (int)((width + gap) / (min + gap)));
        double slot = Math.Floor(width / cols); // each slot includes the card's right margin, so the row never exceeds the width
        if (double.IsNaN(panel.ItemWidth) || Math.Abs(panel.ItemWidth - slot) > 0.5) panel.ItemWidth = slot;
    }
}
