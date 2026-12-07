// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 reprinted

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Noxel.App.Infrastructure;
using Noxel.App.Services;
using Noxel.Core.Display;
using Noxel.Core.Infrastructure;
using Noxel.Windows.DeviceApi;
using Noxel.Windows.DisplayApi;

namespace Noxel.App.Views;

/// <summary>
/// Monitor Control: one card per monitor, combining the desktop display (QueryDisplayConfig) with its monitor
/// device (SetupAPI). Display disconnect and device disable are separate actions with separate wording.
/// </summary>
public sealed partial class MonitorControlPage : Page
{
    private readonly NoxelController _c = App.Controller!;
    private IReadOnlyList<MonitorDevice> _devices = Array.Empty<MonitorDevice>();
    private bool _busy;
    /// <summary>All DDC/CI traffic goes through one lane: monitors handle one request at a time.</summary>
    private static readonly SemaphoreSlim DdcLane = new(1, 1);
    private readonly Dictionary<string, Slider> _brightnessSliders = new(StringComparer.OrdinalIgnoreCase);
    private bool _syncingSliders;
    /// <summary>Cards whose Specifications section is open (kept across re-renders), and parsed EDIDs by device.</summary>
    private readonly HashSet<string> _specsOpen = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, EdidInfo?> _edidCache = new(StringComparer.OrdinalIgnoreCase);

    public MonitorControlPage()
    {
        InitializeComponent();
        NavigationCacheMode = Microsoft.UI.Xaml.Navigation.NavigationCacheMode.Enabled;
        Responsive.Attach(this);
        SmoothScroll.Attach(PageScroll);
        Loaded += (_, _) => { _c.MonitorsChanged += OnMonitorsChanged; _ = RescanAsync(); };
        Unloaded += (_, _) => _c.MonitorsChanged -= OnMonitorsChanged;
    }

    private void OnMonitorsChanged() { if (!_busy) _ = RescanAsync(refreshDisplays: false); }
    private void OnRefresh(object sender, RoutedEventArgs e) => _ = RescanAsync();

    /// <summary>Re-reads devices (off the UI thread) and, unless told otherwise, the display layout too.</summary>
    private async Task RescanAsync(bool refreshDisplays = true)
    {
        if (refreshDisplays) _c.RefreshMonitors();
        try { _devices = await Task.Run(MonitorDeviceService.Enumerate); }
        catch (Exception ex) { Log.Warn("Monitor device scan: " + ex.Message); _devices = Array.Empty<MonitorDevice>(); }
        Render();
    }

    private sealed record Row(MonitorInfo? Display, MonitorDevice? Device);

    private void Render()
    {
        var displays = _c.Monitors;
        var rows = new List<Row>();
        var matched = new HashSet<MonitorInfo>();
        foreach (var d in _devices)
        {
            var disp = MonitorControl.MatchDisplay(d, displays);
            if (disp is not null) matched.Add(disp);
            rows.Add(new Row(disp, d));
        }
        rows.AddRange(displays.Where(d => !matched.Contains(d)).Select(d => new Row(d, null)));
        rows = rows.OrderByDescending(r => r.Display?.IsActive ?? false).ThenByDescending(r => r.Display?.IsPrimary ?? false)
                   .ThenBy(r => r.Display?.FriendlyName ?? r.Device?.DeviceName).ToList();

        Rows.Children.Clear();
        _brightnessSliders.Clear();   // the cards are rebuilt; linked brightness must only move the new sliders
        if (BuildArrangementCard(displays) is { } arrangement) Rows.Children.Add(arrangement);
        foreach (var r in rows) Rows.Children.Add(BuildCard(r, displays));
        ScanNote.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        ScanNote.Text = "No monitors found. Check the cables, then choose Refresh.";
    }

    private UIElement BuildCard(Row r, IReadOnlyList<MonitorInfo> displays)
    {
        var res = Application.Current.Resources;
        var name = r.Display?.FriendlyName ?? DeviceNameOnly(r.Device!);
        var card = new Border { Style = (Style)res["GlassCard"] };
        var grid = new Grid { ColumnSpacing = 16, RowSpacing = 12 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        card.Child = grid;

        var info = new StackPanel { Spacing = 8 };
        info.Children.Add(new TextBlock { Text = r.Display?.IsPrimary == true ? name + " (Primary)" : name, Style = (Style)res["CardTitle"], TextWrapping = TextWrapping.Wrap });

        var chips = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        if (r.Display is { IsActive: true }) chips.Children.Add(Chip("On desktop", accent: true));
        else if (r.Display is not null) chips.Children.Add(Chip("Disconnected from desktop"));
        else chips.Children.Add(Chip("No picture detected"));
        if (r.Device is { } dev)
        {
            if (dev.IsDisabled) chips.Children.Add(Chip("Device disabled"));
            else if (dev.HasProblem) chips.Children.Add(Chip($"Device problem (code {dev.ProblemCode})"));
            else chips.Children.Add(Chip("Device enabled"));
            // No "Restart needed" chip: Windows raises that flag for monitor devices because the Generic Monitor driver
            // can't be unloaded live, but enabling/disabling takes effect at once (checked on the user's PC), so the chip
            // only caused doubt. The flag is still read (MonitorDevice.NeedsRestart) in case it is ever needed.
        }
        else chips.Children.Add(Chip("Device not identified"));
        info.Children.Add(chips);

        if (r.Display is { IsActive: true } a)
            info.Children.Add(new TextBlock { Text = $"{a.Current.Width}×{a.Current.Height} at {a.CurrentRefreshText} · {a.Connection}", Style = (Style)res["BodyText"] });
        else if (r.Display is { } inactive)
            info.Children.Add(new TextBlock { Text = $"Connected by {inactive.Connection}, not part of the desktop.", Style = (Style)res["BodyText"] });
        if (r.Device is { } d2)
            info.Children.Add(new TextBlock { Text = d2.InstanceId, Style = (Style)res["FaintText"], FontFamily = (Microsoft.UI.Xaml.Media.FontFamily)res["NoxelMono"], IsTextSelectionEnabled = true, TextWrapping = TextWrapping.Wrap });
        if (r.Display is { IsActive: true } hw) info.Children.Add(BuildHardwareControls(hw, r.Device));
        grid.Children.Add(info);

        var actions = new StackPanel { Spacing = 8, VerticalAlignment = VerticalAlignment.Center, MinWidth = 200 };
        Grid.SetColumn(actions, 1);
        if (r.Display is { } disp)
        {
            if (disp.IsActive && !disp.IsPrimary)
                actions.Children.Add(ActionButton("Make main display", DisplayLayout.WhyNotPrimary(disp, displays), () => _ = MakePrimaryAsync(disp)));
            if (disp.IsActive && disp.HdrSupported)
                actions.Children.Add(ActionButton(disp.HdrEnabled ? "Turn HDR off" : "Turn HDR on", HdrService.WhyNot(disp), () => _ = SwitchHdrAsync(disp, !disp.HdrEnabled)));
            if (disp.IsActive)
                actions.Children.Add(ActionButton("Disconnect display", MonitorControl.WhyNotDisconnect(disp, displays), () => _ = DisconnectAsync(disp)));
            else
                actions.Children.Add(ActionButton("Reconnect display", null, () => _ = ReconnectAsync(disp)));
        }
        if (r.Device is { } dv)
        {
            if (dv.IsDisabled)
                actions.Children.Add(ActionButton("Enable device", null, () => _ = ChangeDeviceAsync(dv, r.Display, DeviceAction.Enable), admin: true));
            else
                actions.Children.Add(ActionButton("Disable device", MonitorControl.WhyNotDisable(dv, r.Display, displays), () => _ = ChangeDeviceAsync(dv, r.Display, DeviceAction.Disable), admin: true));
        }
        grid.Children.Add(actions);
        // Narrow cards: buttons go below the details so the status chips keep the full width.
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var specs = BuildSpecs(r, name);
        Grid.SetRow(specs, 2);
        Grid.SetColumnSpan(specs, 2);
        grid.Children.Add(specs);
        grid.SizeChanged += (_, e) =>
        {
            bool narrow = e.NewSize.Width < 560;
            Grid.SetColumn(actions, narrow ? 0 : 1);
            Grid.SetRow(actions, narrow ? 1 : 0);
            Grid.SetColumnSpan(info, narrow ? 2 : 1);
            actions.MinWidth = narrow ? 0 : 200;
        };
        AutomationProperties.SetName(card, name);
        return card;
    }

    // ------------------------------------------------------------------ hardware brightness / contrast (DDC/CI)

    /// <summary>
    /// The monitor's own brightness and contrast over DDC/CI (what its buttons change). Read when the card is built;
    /// writes are debounced and go through one lane. Only VCP 0x10 and 0x12 can be sent (see DdcService).
    /// </summary>
    private FrameworkElement BuildHardwareControls(MonitorInfo d, MonitorDevice? device)
    {
        var res = Application.Current.Resources;
        var panel = new StackPanel { Spacing = 6, Margin = new Thickness(0, 6, 0, 0), MaxWidth = 440, HorizontalAlignment = HorizontalAlignment.Left };
        panel.Children.Add(new TextBlock { Text = "MONITOR HARDWARE", Style = (Style)res["SectionLabel"] });
        var status = new TextBlock { Text = "Asking the monitor…", Style = (Style)res["FaintText"], TextWrapping = TextWrapping.Wrap };
        panel.Children.Add(status);
        if (device is { IsDisabled: true })
        {
            status.Text = "Brightness and contrast over DDC/CI need this monitor's device to be enabled (Enable device): Windows only talks to the monitor through it.";
            return panel;
        }
        _ = LoadHardwareAsync(d, panel, status);
        return panel;
    }

    private async Task LoadHardwareAsync(MonitorInfo d, StackPanel panel, TextBlock status)
    {
        DdcValue? b, c, sh;
        await DdcLane.WaitAsync();
        try
        {
            (b, c, sh) = await Task.Run(() => (DdcService.Read(d.DeviceName, DdcService.Brightness), DdcService.Read(d.DeviceName, DdcService.Contrast),
                                                DdcService.Read(d.DeviceName, DdcService.Sharpness)));
        }
        finally { DdcLane.Release(); }
        var res = Application.Current.Resources;
        if (b is null && c is null && sh is null)
        {
            status.Text = "This monitor doesn't answer over DDC/CI. Turn on \"DDC/CI\" in the monitor's own menu if it has that option; some monitors, TVs, docks and adapters don't support it.";
            return;
        }
        panel.Children.Remove(status);
        if (b is { } bv) panel.Children.Add(HardwareSlider(d, "Brightness", DdcService.Brightness, bv, linkable: true));
        if (c is { } cv) panel.Children.Add(HardwareSlider(d, "Contrast", DdcService.Contrast, cv, linkable: false));
        if (sh is { } sv) panel.Children.Add(HardwareSlider(d, "Sharpness", DdcService.Sharpness, sv, linkable: false, sensitive: Noxel.Core.Safety.SafetyRegistry.MonitorSharpness));
        if (b is not null && _c.Monitors.Count(m => m.IsActive) > 1)
        {
            var link = new CheckBox { Content = "Move all monitors' brightness together", IsChecked = _c.Settings.LinkMonitorBrightness };
            link.Click += (_, _) => { _c.Settings.LinkMonitorBrightness = link.IsChecked == true; _c.SaveSoon(); };
            panel.Children.Add(link);
        }
        panel.Children.Add(new TextBlock { Style = (Style)res["FaintText"], TextWrapping = TextWrapping.Wrap,
            Text = "Changes the monitor itself, like its buttons: the monitor keeps the value. It isn't a color effect, so it doesn't show in screenshots or recordings. The numbers are what the monitor reports when this page opens; some monitors always report the same value." });
    }

    private FrameworkElement HardwareSlider(MonitorInfo d, string label, byte code, DdcValue value, bool linkable, string? sensitive = null)
    {
        var res = Application.Current.Resources;
        var row = new Grid { ColumnSpacing = 12 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(80) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(40) });
        var name = new TextBlock { Text = label, Style = (Style)res["MutedText"], VerticalAlignment = VerticalAlignment.Center };
        var slider = new Slider { Minimum = 0, Maximum = value.Max, Value = value.Current, StepFrequency = 1, MinWidth = 160 };
        var shown = new TextBlock { Text = value.Current.ToString(), Style = (Style)res["BodyText"], VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(slider, $"{d.FriendlyName} hardware {label.ToLowerInvariant()}");
        Grid.SetColumn(slider, 1); Grid.SetColumn(shown, 2);
        row.Children.Add(name); row.Children.Add(slider); row.Children.Add(shown);
        if (linkable) _brightnessSliders[d.DeviceName] = slider;

        FrameworkElement result = row;
        if (sensitive is not null && Noxel.Core.Safety.SafetyRegistry.Find(sensitive) is { } feature)
        {
            // Sensitive (monitor sharpness): icon; off in Gaming Safety Mode; asks once before the first change.
            var wrap = new StackPanel { Spacing = 2 };
            var head = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            row.Children.Remove(name);
            head.Children.Add(name);
            head.Children.Add(SafetyDialog.Badge(feature));
            Grid.SetColumn(head, 0);
            row.Children.Insert(0, head);
            wrap.Children.Add(row);
            if (_c.Safety.WhyBlocked(sensitive) is { } why)
            {
                slider.IsEnabled = false;
                wrap.Children.Add(new TextBlock { Style = (Style)res["FaintText"], TextWrapping = TextWrapping.Wrap,
                    Text = why + " The monitor keeps its current sharpness; NOXEL just won't change it." });
            }
            result = wrap;
        }

        double last = value.Current;
        bool reverting = false;
        slider.ValueChanged += async (_, e) =>
        {
            if (reverting) return;
            if (sensitive is not null && !_c.SensitiveAllowed(sensitive))
            {
                // Not acknowledged yet: put the slider back, ask, and only then send the value.
                double wanted = e.NewValue;
                reverting = true; slider.Value = last; reverting = false;
                if (_c.Safety.WhyBlocked(sensitive) is not null || _askingHardware) return;
                _askingHardware = true;
                try
                {
                    if (!await SafetyDialog.ConfirmAsync(XamlRoot, ActualTheme, Noxel.Core.Safety.SafetyRegistry.Find(sensitive)!, _c.Safety)) return;
                    _c.NotifySafetyChanged();
                }
                finally { _askingHardware = false; }
                slider.Value = wanted;
                return;
            }
            shown.Text = ((int)e.NewValue).ToString();
            ScheduleWrite(d.DeviceName, code, (uint)e.NewValue);
            if (linkable && !_syncingSliders && _c.Settings.LinkMonitorBrightness)
            {
                // Linked: the other monitors move by the same amount, each within its own range.
                double delta = e.NewValue - last;
                _syncingSliders = true;
                try
                {
                    foreach (var (dev, other) in _brightnessSliders)
                        if (!string.Equals(dev, d.DeviceName, StringComparison.OrdinalIgnoreCase))
                            other.Value = Math.Clamp(other.Value + delta, other.Minimum, other.Maximum);
                }
                finally { _syncingSliders = false; }
            }
            last = e.NewValue;
        };
        return result;
    }

    private bool _askingHardware;

    private sealed class PendingWrite { public required Microsoft.UI.Dispatching.DispatcherQueueTimer Timer; public uint Value; }
    private readonly Dictionary<(string Device, byte Code), PendingWrite> _ddcWrites = new();

    /// <summary>Sends the latest value once the slider rests for 250 ms: one write per pause, never a flood.</summary>
    private void ScheduleWrite(string device, byte code, uint value)
    {
        if (!_ddcWrites.TryGetValue((device, code), out var w))
        {
            var t = DispatcherQueue.CreateTimer();
            t.Interval = TimeSpan.FromMilliseconds(250);
            t.IsRepeating = false;
            w = new PendingWrite { Timer = t };
            _ddcWrites[(device, code)] = w;
            var entry = w;
            t.Tick += async (_, _) =>
            {
                var v = entry.Value;
                await DdcLane.WaitAsync();
                try
                {
                    var err = await Task.Run(() => DdcService.Write(device, code, v));
                    if (err is not null) Notify("Monitor hardware", err, NoticeKind.Warning);
                }
                finally { DdcLane.Release(); }
            };
        }
        w.Value = value;
        w.Timer.Stop();
        w.Timer.Start();
    }

    // ------------------------------------------------------------------ specifications (read-only)

    /// <summary>
    /// "Specifications": what the monitor reports about itself (EDID) next to what Windows reports. Read-only, and
    /// read only when opened. The EDID comes from this card's own monitor device, never guessed from the model name.
    /// </summary>
    private FrameworkElement BuildSpecs(Row r, string name)
    {
        var res = Application.Current.Resources;
        var key = r.Device?.InstanceId ?? r.Display?.StableId ?? name;
        var panel = new StackPanel { Spacing = 10 };
        var body = new StackPanel { Spacing = 14, Visibility = Visibility.Collapsed };
        var chevron = new FontIcon { Glyph = "", FontSize = 11 };
        var toggle = new Button { Style = (Style)res["SubtleGlassButton"], HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(10, 5, 10, 5) };
        toggle.Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { new TextBlock { Text = "Specifications" }, chevron } };
        AutomationProperties.SetName(toggle, $"Specifications for {name}");
        void SetOpen(bool open)
        {
            body.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
            chevron.Glyph = open ? "" : "";
            AutomationProperties.SetItemStatus(toggle, open ? "Expanded" : "Collapsed");
            if (open) { _specsOpen.Add(key); _ = FillSpecsAsync(body, r, name); } else _specsOpen.Remove(key);
        }
        toggle.Click += (_, _) => SetOpen(body.Visibility != Visibility.Visible);
        panel.Children.Add(toggle);
        panel.Children.Add(body);
        if (_specsOpen.Contains(key)) SetOpen(true);
        return panel;
    }

    private async Task FillSpecsAsync(StackPanel body, Row r, string name)
    {
        var res = Application.Current.Resources;
        EdidInfo? edid = null;
        if (r.Device is { } dev)
        {
            if (!_edidCache.TryGetValue(dev.InstanceId, out edid))
            {
                edid = await Task.Run(() => EdidParser.Parse(EdidReader.Read(dev.InstanceId)));
                _edidCache[dev.InstanceId] = edid;
            }
        }
        var sections = EdidReport.Build(edid, r.Display);
        body.Children.Clear();
        if (edid is null)
            body.Children.Add(new TextBlock
            {
                Style = (Style)res["FaintText"], TextWrapping = TextWrapping.Wrap,
                Text = r.Device is null
                    ? "NOXEL couldn't tell which monitor device this display belongs to, so only what Windows reports is shown."
                    : "Windows hasn't stored this monitor's EDID (its self-description), so only what Windows reports is shown.",
            });
        foreach (var sec in sections)
        {
            var rows = new StackPanel { Spacing = 4 };
            foreach (var item in sec.Rows)
            {
                var value = new TextBlock { Text = item.Value, Style = (Style)res["BodyText"], TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true };
                if (item.Label.Length == 0) { rows.Children.Add(value); continue; }
                AutomationProperties.SetName(value, $"{item.Label}: {item.Value}");
                var label = new TextBlock { Text = item.Label, Style = (Style)res["MutedText"], TextWrapping = TextWrapping.Wrap };
                // Label beside the value on wide cards, above it on narrow ones.
                var line = new Grid { ColumnSpacing = 16 };
                line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(220) });
                line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                line.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                line.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                Grid.SetColumn(value, 1);
                line.Children.Add(label);
                line.Children.Add(value);
                line.SizeChanged += (_, e) =>
                {
                    bool narrow = e.NewSize.Width < 480;
                    line.ColumnDefinitions[0].Width = narrow ? new GridLength(1, GridUnitType.Star) : new GridLength(220);
                    line.ColumnDefinitions[1].Width = narrow ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
                    line.ColumnSpacing = narrow ? 0 : 16;
                    Grid.SetColumn(value, narrow ? 0 : 1);
                    Grid.SetRow(value, narrow ? 1 : 0);
                };
                rows.Children.Add(line);
            }
            var section = new StackPanel { Spacing = 6 };
            section.Children.Add(new TextBlock { Text = sec.Title, Style = (Style)res["SectionLabel"] });
            section.Children.Add(rows);
            body.Children.Add(section);
        }
        var copy = new Button { Content = "Copy specifications", HorizontalAlignment = HorizontalAlignment.Left };
        copy.Click += (_, _) =>
        {
            var dp = new global::Windows.ApplicationModel.DataTransfer.DataPackage();
            dp.SetText(EdidReport.ToText(name, sections));
            global::Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(dp);
            Notify("Specifications", "Copied to the clipboard.", NoticeKind.Success);
        };
        body.Children.Add(copy);
        body.Children.Add(new TextBlock { Style = (Style)res["FaintText"], TextWrapping = TextWrapping.Wrap,
            Text = "Read-only. Values marked \"declared\" are what the monitor reports about itself; NOXEL never changes a monitor's EDID." });
    }

    private static string DeviceNameOnly(MonitorDevice d) =>
        d.DeviceName.StartsWith("Generic Monitor (", StringComparison.OrdinalIgnoreCase) && d.DeviceName.EndsWith(')') ? d.DeviceName[17..^1] : d.DeviceName;

    private static Border Chip(string text, bool accent = false)
    {
        var res = Application.Current.Resources;
        return new Border
        {
            Style = (Style)res[accent ? "AccentBadge" : "Badge"],
            Child = new TextBlock { Text = text, Style = (Style)res[accent ? "AccentBadgeText" : "BadgeText"] },
        };
    }

    private FrameworkElement ActionButton(string text, string? blockedReason, Action run, bool admin = false)
    {
        var b = new Button { HorizontalAlignment = HorizontalAlignment.Stretch, IsEnabled = blockedReason is null && !_busy };
        var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Center };
        if (admin) content.Children.Add(new FontIcon { Glyph = "", FontSize = 13 }); // shield: needs administrator approval
        content.Children.Add(new TextBlock { Text = text });
        b.Content = content;
        AutomationProperties.SetName(b, admin ? text + " (needs administrator approval)" : text);
        b.Click += (_, _) => run();
        if (blockedReason is null) { if (admin) ToolTipService.SetToolTip(b, "Windows will ask for administrator approval."); return b; }
        var panel = new StackPanel { Spacing = 4 };
        panel.Children.Add(b);
        panel.Children.Add(new TextBlock { Text = blockedReason, Style = (Style)Application.Current.Resources["FaintText"], MaxWidth = 260, TextWrapping = TextWrapping.Wrap });
        return panel;
    }

    private ElementTheme Theme => ActualTheme;

    private void SetBusy(bool busy)
    {
        _busy = busy;
        RefreshButton.IsEnabled = !busy;
        foreach (var b in Descendants<Button>(Rows)) b.IsEnabled = !busy && b.IsEnabled;
        if (!busy) Render();
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var c = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChild(root, i);
            if (c is T t) yield return t;
            foreach (var d in Descendants<T>(c)) yield return d;
        }
    }

    // ------------------------------------------------------------------ actions

    /// <summary>
    /// Makes a display the main display (taskbar, new windows, sign-in screen). Not destructive, so there is no
    /// question first; it is applied unsaved and undone automatically unless kept, like every layout change.
    /// </summary>
    private async Task MakePrimaryAsync(MonitorInfo display)
    {
        if (_busy) return;
        _c.RefreshMonitors();
        var current = _c.Monitors.FirstOrDefault(m => m.TargetId == display.TargetId && m.TargetAdapter == display.TargetAdapter);
        if (current is null) { Notify("Monitor Control", "That display is no longer connected.", NoticeKind.Warning); Render(); return; }
        var oldPrimary = _c.Monitors.FirstOrDefault(m => m.IsActive && m.IsPrimary);
        SetBusy(true);
        try
        {
            var (result, pending) = MonitorControlService.SetPrimary(current, _c.Monitors);
            if (pending is null) { Notify(result.Success ? "Main display" : "Main display not changed", result.Message, result.Success ? NoticeKind.Info : NoticeKind.Error); return; }
            _c.RefreshMonitors();
            bool keep = await CountdownAsync($"Keep {current.FriendlyName} as the main display?",
                "The taskbar and new windows now open there. Do nothing to go back.", "Keep", "Go back");
            var final = keep ? pending.Keep() : pending.Revert();
            ConfigHistory.Shared.Add(new HistoryEntry
            {
                Kind = HistoryKind.MonitorControl, MonitorId = current.StableId, Monitor = current.FriendlyName,
                Summary = !final.Success ? $"Changing the main display to {current.FriendlyName} failed: {final.Message}"
                        : keep ? $"{current.FriendlyName} is now the main display" + (oldPrimary is null ? "." : $" (was {oldPrimary.FriendlyName}).")
                        : $"Kept {oldPrimary?.FriendlyName ?? "the previous display"} as the main display.",
            });
            Notify(final.Success ? (keep ? "Main display changed" : "Main display unchanged") : "Main display", final.Success
                ? (keep ? $"{current.FriendlyName} is now the main display." : $"{oldPrimary?.FriendlyName ?? "The previous display"} is still the main display.")
                : final.Message, final.Success ? NoticeKind.Success : NoticeKind.Error);
        }
        finally { _c.RefreshMonitors(); SetBusy(false); _ = RescanAsync(refreshDisplays: false); }
    }

    /// <summary>HDR quick toggle: switched at once, undone automatically unless kept (Windows saves it immediately).</summary>
    private async Task SwitchHdrAsync(MonitorInfo display, bool on)
    {
        if (_busy) return;
        _c.RefreshMonitors();
        var current = _c.Monitors.FirstOrDefault(m => m.TargetId == display.TargetId && m.TargetAdapter == display.TargetAdapter);
        if (current is null) { Notify("Monitor Control", "That display is no longer connected.", NoticeKind.Warning); Render(); return; }
        SetBusy(true);
        try
        {
            var (result, pending) = await Task.Run(() => HdrService.Switch(current, on));
            if (pending is null) { Notify(result.Success ? "HDR" : "HDR not changed", result.Message, result.Success ? NoticeKind.Info : NoticeKind.Error); return; }
            _c.RefreshMonitors();
            bool keep = await CountdownAsync($"Keep HDR {(on ? "on" : "off")} for {current.FriendlyName}?",
                on ? "If the picture looks washed out or wrong, do nothing: it switches back on its own." : "Do nothing to switch HDR back on.",
                on ? "Keep HDR on" : "Keep HDR off", "Switch back");
            var final = keep ? pending.Keep() : await Task.Run(pending.Revert);
            ConfigHistory.Shared.Add(new HistoryEntry
            {
                Kind = HistoryKind.MonitorControl, MonitorId = current.StableId, Monitor = current.FriendlyName,
                Summary = !final.Success ? $"Switching HDR back failed on {current.FriendlyName}: {final.Message}"
                        : keep ? $"HDR turned {(on ? "on" : "off")} for {current.FriendlyName}." : $"HDR change on {current.FriendlyName} undone.",
            });
            Notify(final.Success ? "HDR" : "HDR", final.Message, final.Success ? NoticeKind.Success : NoticeKind.Error);
        }
        finally { _c.RefreshMonitors(); SetBusy(false); _ = RescanAsync(refreshDisplays: false); }
    }

    private async Task DisconnectAsync(MonitorInfo display)
    {
        if (_busy) return;
        _c.RefreshMonitors();
        var current = _c.Monitors.FirstOrDefault(m => m.TargetId == display.TargetId && m.TargetAdapter == display.TargetAdapter);
        if (current is null) { Notify("Monitor Control", "That display is no longer connected.", NoticeKind.Warning); Render(); return; }
        if (MonitorControl.WhyNotDisconnect(current, _c.Monitors) is { } why) { Notify("Can't disconnect", why, NoticeKind.Warning); Render(); return; }
        if (!await Dialogs.ConfirmDestructiveAsync(XamlRoot, Theme, $"Disconnect {current.FriendlyName}?",
                "It will be removed from your desktop and its windows move to your other display. NOXEL puts it back after "
                + $"{MonitorControlService.ConfirmSeconds} seconds unless you choose Keep.", "Disconnect"))
            return;

        SetBusy(true);
        try
        {
            var (result, pending) = MonitorControlService.Disconnect(current, _c.Monitors);
            if (pending is null) { Notify("Display not disconnected", result.Message, NoticeKind.Error); return; }
            _c.RefreshMonitors();
            bool keep = await CountdownAsync($"Keep {current.FriendlyName} disconnected?",
                "If you can't see this on a screen you expect, do nothing: it comes back on its own.", "Keep disconnected", "Put it back");
            var final = keep ? pending.Keep() : pending.Revert();
            Notify(final.Success ? (keep ? "Display disconnected" : "Display restored") : "Display layout", final.Success
                ? (keep ? $"{current.FriendlyName} is off the desktop. Use Reconnect to bring it back." : $"{current.FriendlyName} is back on the desktop.")
                : final.Message, final.Success ? NoticeKind.Success : NoticeKind.Error);
        }
        finally { _c.RefreshMonitors(); SetBusy(false); _ = RescanAsync(refreshDisplays: false); }
    }

    private async Task ReconnectAsync(MonitorInfo display)
    {
        if (_busy) return;
        SetBusy(true);
        try
        {
            var r = await Task.Run(() => MonitorControlService.Reconnect(display));
            Notify(r.Success ? "Display reconnected" : "Display not reconnected", r.Success ? $"{display.FriendlyName} is back on the desktop." : r.Message,
                r.Success ? NoticeKind.Success : NoticeKind.Error);
        }
        finally { _c.RefreshMonitors(); SetBusy(false); _ = RescanAsync(refreshDisplays: false); }
    }

    private async Task ChangeDeviceAsync(MonitorDevice device, MonitorInfo? display, DeviceAction action)
    {
        if (_busy) return;
        // Re-read everything: devices can come and go while the page is open.
        _c.RefreshMonitors();
        var fresh = await Task.Run(() => MonitorDeviceService.Find(device.InstanceId));
        if (fresh is null) { Notify("Monitor Control", "That monitor device is no longer connected.", NoticeKind.Warning); await RescanAsync(false); return; }
        var disp = MonitorControl.MatchDisplay(fresh, _c.Monitors);
        var name = disp?.FriendlyName ?? DeviceNameOnly(fresh);

        if (action == DeviceAction.Disable)
        {
            if (MonitorControl.WhyNotDisable(fresh, disp, _c.Monitors) is { } why) { Notify("Can't disable", why, NoticeKind.Warning); Render(); return; }
            if (!await Dialogs.ConfirmDestructiveAsync(XamlRoot, Theme, $"Disable the {name} monitor device?",
                    "This is the same as Disable device in Device Manager. Windows will ask for administrator approval. "
                    + $"NOXEL turns it back on after {MonitorControlService.ConfirmSeconds} seconds unless you choose Keep, "
                    + "and also if NOXEL closes before you answer.", "Disable device"))
                return;
        }
        else if (!fresh.IsDisabled) { Notify("Monitor Control", "That device is already enabled.", NoticeKind.Info); await RescanAsync(false); return; }

        SetBusy(true);
        try
        {
            // Gamma can't be undone on a display once its monitor device is off, so undo it first.
            if (action == DeviceAction.Disable) _c.PrepareMonitorDisable(disp);
            var (result, pending) = await MonitorControlService.ChangeDeviceAsync(fresh.InstanceId, action);
            if (!result.Success && action == DeviceAction.Disable) _c.MonitorDisableCancelled();
            if (!result.Success) { Notify(action == DeviceAction.Enable ? "Device not enabled" : "Device not disabled", result.Message, NoticeKind.Error); return; }
            if (pending is null)
            {
                Notify("Device enabled", $"{name} is enabled again.", NoticeKind.Success);
                return;
            }
            _c.RefreshMonitors();
            bool keep = await CountdownAsync($"Keep the {name} device disabled?",
                "If a screen went dark and you can't see this, do nothing: it turns back on by itself.", "Keep disabled", "Turn it back on");
            if (keep) pending.Keep(); else pending.Revert();
            var final = await pending.Final;
            Notify(final.Success ? (keep ? "Device disabled" : "Device enabled") : "Monitor device", final.Success
                ? (keep ? $"{name} is disabled. Enable it here or in Device Manager." : final.Message)
                : final.Message, final.Success ? NoticeKind.Success : NoticeKind.Error);
        }
        finally { _c.RefreshMonitors(); SetBusy(false); await RescanAsync(refreshDisplays: false); }
    }


    /// <summary>Asks to keep a change. Close (the safe choice) is focused; no answer within the countdown means undo.</summary>
    private async Task<bool> CountdownAsync(string title, string hint, string keepText, string undoText)
    {
        int left = MonitorControlService.ConfirmSeconds;
        var (panel, setSeconds) = Dialogs.CountdownContent(hint);
        void Show() => setSeconds(left);
        Show();
        var d = Dialogs.Create(XamlRoot, Theme, title, panel, keepText, undoText);
        var timer = DispatcherQueue.CreateTimer();
        timer.Interval = TimeSpan.FromSeconds(1);
        timer.Tick += (_, _) => { left--; if (left <= 0) { timer.Stop(); d.Hide(); } else Show(); };
        timer.Start();
        var answer = await d.ShowSafeAsync();
        timer.Stop();
        return answer == ContentDialogResult.Primary && left > 0;
    }

    private void Notify(string title, string text, NoticeKind kind) => _c.Raise(title, text, kind);
}
