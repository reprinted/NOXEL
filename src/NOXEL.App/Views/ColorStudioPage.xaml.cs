// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 reprinted

using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Noxel.App.Animations;
using Noxel.App.Infrastructure;
using Noxel.App.Services;
using Microsoft.UI.Xaml.Media.Animation;
using Noxel.Core.Color;
using Noxel.Core.Safety;

namespace Noxel.App.Views;

public sealed partial class ColorStudioPage : Page
{
    private readonly NoxelController _c = App.Controller!;
    private readonly Dictionary<ColorControl, Row> _rows = new();
    private DispatcherQueueTimer? _throttle;
    private ColorSettings _pending = ColorSettings.Default;
    private bool _updating, _dirty;

    private sealed class Row
    {
        public required ColorControl Control;
        public required ColorRange Range;
        public required Slider Slider;
        public required NumberBox Number;
        public required Button Reset;
        public required TextBlock Reason;
        public required Grid Container;
    }

    private static readonly (ColorControl C, string Name, string Desc, string Unit)[] Defs =
    {
        (ColorControl.Vibrance, "Digital vibrance", "Driver-level color intensity", ""),
        (ColorControl.Saturation, "Saturation", "Grayscale to vivid", "%"),
        (ColorControl.Brightness, "Brightness", "Lift or lower the image", ""),
        (ColorControl.Contrast, "Contrast", "Separation between light and dark", "%"),
        (ColorControl.Gamma, "Gamma", "Midtone curve", ""),
        (ColorControl.Temperature, "Temperature", "Cooler blue to warmer amber", ""),
        (ColorControl.DarkBoost, "Dark Boost", "Lift shadows without washing out the image", ""),
        (ColorControl.Highlights, "Highlights", "Lower or raise the brightest tones", ""),
    };

    public ColorStudioPage()
    {
        InitializeComponent();
        NavigationCacheMode = Microsoft.UI.Xaml.Navigation.NavigationCacheMode.Enabled;
        Responsive.Attach(this);
        SmoothScroll.Attach(PageScroll);
        BuildRows();
        if (Noxel.Core.Safety.SafetyRegistry.Find(Noxel.Core.Safety.SafetyRegistry.ColorEffects) is { Level: > Noxel.Core.Safety.SafetyLevel.None } safety)
            SafetyBadgeHost.Content = SafetyDialog.Badge(safety);
        InitLut();
        InitCurves();
        Loaded += (_, _) => { _c.ColorChanged += Refresh; _c.PresetsChanged += Refresh; _c.SafetyChanged += Refresh; _c.LutChanged += OnLutStateChanged; _c.NightWarmthChanged += OnNightWarmthChanged; _c.HdrColorChanged += OnHdrChanged; Refresh(); RefreshLut(); RefreshNight(); };
        Unloaded += (_, _) =>
        {
            _c.ColorChanged -= Refresh;
            _c.HdrColorChanged -= OnHdrChanged;
            _c.SafetyChanged -= Refresh;
            _c.LutChanged -= OnLutStateChanged;
            _c.NightWarmthChanged -= OnNightWarmthChanged;
            _c.PresetsChanged -= Refresh;
            if (CompareButton.IsChecked == true) _c.Compare(false);
            Flush();
        };
    }

    private static ColorRange RangeOf(ColorControl c) => c switch
    {
        ColorControl.Vibrance => ColorSettings.VibranceRange,
        ColorControl.Saturation => ColorSettings.SaturationRange,
        ColorControl.Brightness => ColorSettings.BrightnessRange,
        ColorControl.Contrast => ColorSettings.ContrastRange,
        ColorControl.Gamma => ColorSettings.GammaRange,
        ColorControl.DarkBoost => ColorSettings.DarkBoostRange,
        ColorControl.Highlights => ColorSettings.HighlightsRange,
        _ => ColorSettings.TemperatureRange,
    };

    private static double Get(ColorSettings s, ColorControl c) => c switch
    {
        ColorControl.Vibrance => s.Vibrance,
        ColorControl.Saturation => s.Saturation,
        ColorControl.Brightness => s.Brightness,
        ColorControl.Contrast => s.Contrast,
        ColorControl.Gamma => s.Gamma,
        ColorControl.DarkBoost => s.DarkBoost,
        ColorControl.Highlights => s.Highlights,
        _ => s.Temperature,
    };

    private static ColorSettings With(ColorSettings s, ColorControl c, double v) => c switch
    {
        ColorControl.Vibrance => s with { Vibrance = v },
        ColorControl.Saturation => s with { Saturation = v },
        ColorControl.Brightness => s with { Brightness = v },
        ColorControl.Contrast => s with { Contrast = v },
        ColorControl.Gamma => s with { Gamma = v },
        ColorControl.DarkBoost => s with { DarkBoost = v },
        ColorControl.Highlights => s with { Highlights = v },
        _ => s with { Temperature = v },
    };

    private void BuildRows()
    {
        foreach (var (c, name, desc, unit) in Defs)
        {
            var range = RangeOf(c);
            var grid = new Grid { ColumnSpacing = 12, Padding = new Thickness(0, 6, 0, 6) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var title = new StackPanel { Spacing = 1 };
            var nameRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            nameRow.Children.Add(new TextBlock { Text = name, Style = (Style)Application.Current.Resources["CardTitle"], FontSize = 17 });
            var badge = new Border { Style = (Style)Application.Current.Resources["Badge"], Margin = new Thickness(2, 0, 0, 0) };
            badge.Child = new TextBlock { Text = ColorCapabilities.EngineName(c).ToUpperInvariant(), Style = (Style)Application.Current.Resources["BadgeText"] };
            nameRow.Children.Add(badge);
            // Sensitive controls (or ranges) carry the compatibility icon with its explanation.
            var sensitive = c switch
            {
                ColorControl.Saturation => SafetyRegistry.ExtendedSaturation,
                ColorControl.DarkBoost => SafetyRegistry.DarkBoost,
                ColorControl.Highlights => SafetyRegistry.Highlights,
                _ => null,
            };
            if (sensitive is not null && SafetyRegistry.Find(sensitive) is { } feature) nameRow.Children.Add(SafetyDialog.Badge(feature));
            title.Children.Add(nameRow);
            title.Children.Add(new TextBlock { Text = desc, Style = (Style)Application.Current.Resources["FaintText"] });
            Grid.SetColumnSpan(title, 4);
            grid.Children.Add(title);

            var slider = new Slider
            {
                Minimum = range.Min, Maximum = range.Max, StepFrequency = range.Step,
                SmallChange = range.Step, LargeChange = range.Step * 10, Value = range.Default,
                TickPlacement = TickPlacement.None, IsThumbToolTipEnabled = true,
            };
            AutomationProperties.SetName(slider, name);
            Grid.SetRow(slider, 1);
            grid.Children.Add(slider);

            var number = new NumberBox
            {
                Minimum = range.Min, Maximum = range.Max, Value = range.Default, Width = 92,
                MinHeight = 44, Padding = new Thickness(12, 10, 12, 10),
                VerticalContentAlignment = VerticalAlignment.Center,
                SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Hidden,
                SmallChange = range.Step, LargeChange = range.Step * 10, VerticalAlignment = VerticalAlignment.Center,
                NumberFormatter = new global::Windows.Globalization.NumberFormatting.DecimalFormatter
                {
                    FractionDigits = c == ColorControl.Gamma ? 2 : 0, IntegerDigits = 1,
                    NumberRounder = new global::Windows.Globalization.NumberFormatting.IncrementNumberRounder { Increment = range.Step },
                },
            };
            AutomationProperties.SetName(number, name + " value");
            Grid.SetRow(number, 1); Grid.SetColumn(number, 1);
            grid.Children.Add(number);
            if (unit.Length > 0)
            {
                var u = new TextBlock { Text = unit, Style = (Style)Application.Current.Resources["MutedText"], VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(-6, 0, 0, 0) };
                Grid.SetRow(u, 1); Grid.SetColumn(u, 2);
                grid.Children.Add(u);
            }

            var reset = new Button { Style = (Style)Application.Current.Resources["IconButton"], Content = new FontIcon { Glyph = "", FontSize = 13 }, VerticalAlignment = VerticalAlignment.Center };
            AutomationProperties.SetName(reset, "Reset " + name);
            ToolTipService.SetToolTip(reset, "Reset to default");
            Grid.SetRow(reset, 1); Grid.SetColumn(reset, 3);
            grid.Children.Add(reset);

            var reason = new TextBlock { Style = (Style)Application.Current.Resources["FaintText"], Visibility = Visibility.Collapsed };
            reason.Foreground = (Microsoft.UI.Xaml.Media.Brush)Resources.ThemeDictionariesLookup("NoxelWarning");
            Grid.SetRow(reason, 2); Grid.SetColumnSpan(reason, 4);
            grid.Children.Add(reason);

            var row = new Row { Control = c, Range = range, Slider = slider, Number = number, Reset = reset, Reason = reason, Container = grid };
            // Only the user's own drag can hit the limit; refreshes and glides (which also change Value) never warn.
            bool dragging = false;
            slider.ValueChanged += (_, e) => { OnValue(row, e.NewValue, fromSlider: true); if (dragging) WarnIfAtLimit(row, e.NewValue); };
            slider.AddHandler(PointerReleasedEvent, new Microsoft.UI.Xaml.Input.PointerEventHandler((_, _) => dragging = false), handledEventsToo: true);
            slider.AddHandler(PointerCaptureLostEvent, new Microsoft.UI.Xaml.Input.PointerEventHandler((_, _) => dragging = false), handledEventsToo: true);
            // Pressing or arrow keys at the blocked limit: say why it stops there (the value itself can't move).
            slider.AddHandler(PointerPressedEvent, new Microsoft.UI.Xaml.Input.PointerEventHandler((_, _) => { dragging = true; WarnIfAtLimit(row, slider.Value); }), handledEventsToo: true);
            slider.AddHandler(KeyDownEvent, new Microsoft.UI.Xaml.Input.KeyEventHandler((_, e) =>
            {
                if (e.Key is global::Windows.System.VirtualKey.Right or global::Windows.System.VirtualKey.Up or global::Windows.System.VirtualKey.PageUp or global::Windows.System.VirtualKey.End
                    or global::Windows.System.VirtualKey.Left or global::Windows.System.VirtualKey.Down or global::Windows.System.VirtualKey.PageDown or global::Windows.System.VirtualKey.Home)
                    WarnIfAtLimit(row, slider.Value);
            }), handledEventsToo: true);
            slider.DoubleTapped += (_, _) => OnValue(row, range.Default, fromSlider: false);
            number.ValueChanged += (_, e) => { if (!double.IsNaN(e.NewValue)) OnValue(row, e.NewValue, fromSlider: false); };
            reset.Click += (_, _) => OnValue(row, range.Default, fromSlider: false);
            _rows[c] = row;
            Rows.Children.Add(grid);
        }
    }

    private void Refresh()
    {
        _updating = true;
        try
        {
            var caps = _c.ColorCaps;
            var s = _c.WorkingColor;
            _pending = s;
            _dirty = false;
            MasterSwitch.IsOn = _c.ColorEnabled;
            MasterSwitch.IsEnabled = _c.ColorBlockedReason is null;
            ToolTipService.SetToolTip(MasterSwitch, _c.ColorBlockedReason);
            LiveSwitch.IsOn = App.Settings.LivePreview;
            RefreshHdr();
            bool matrixReasonShown = false;
            foreach (var row in _rows.Values)
            {
                bool ok = caps.IsAvailable(row.Control);
                string reason = ok ? "" : caps.ReasonFor(row.Control);
                if (!ok && ColorCapabilities.EngineName(row.Control) == "Color matrix")
                {
                    if (matrixReasonShown) reason = "Unavailable for the same reason as Saturation.";
                    matrixReasonShown = true;
                }
                // Gaming Safety Mode: the slider can't go into the blocked range at all (range set before the value).
                var (min, max) = ColorSafety.AllowedRange(row.Control, row.Range, Blocked);
                row.Slider.Minimum = row.Number.Minimum = min;
                row.Slider.Maximum = row.Number.Maximum = max;
                double v = Math.Clamp(Get(s, row.Control), min, max);
                GlideTo(row.Slider, v);
                row.Number.Value = v;
                row.Slider.IsEnabled = row.Number.IsEnabled = row.Reset.IsEnabled = ok;
                row.Container.Opacity = ok ? 1 : 0.6;
                if (ok && ColorSafety.LimitingFeature(row.Control, Blocked) is { } limit)
                    reason = (limit == SafetyRegistry.ExtendedSaturation ? "Above 200 % is" : "Locked at 0:") +
                             " blocked by Gaming Safety Mode (Settings › Safety and compatibility).";
                row.Reason.Text = reason;
                row.Reason.Visibility = reason.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            }
            LookName.Text = _c.ActivePresetLabel;
            LookSummary.Text = SummaryWithLut(s);
            AppliedText.Text = _c.ColorEnabled ? "Applied to all displays" : _c.ColorBlockedReason is not null ? "Off: Gaming Safety Mode" : "Effects are off";
            ApplyButton.Visibility = App.Settings.LivePreview && _c.ColorEnabled ? Visibility.Collapsed : Visibility.Visible;
            ApplyButton.Content = _c.ColorEnabled ? "Apply changes" : "Apply look";
            var active = _c.ActivePreset;
            UpdatePresetButton.Visibility = active is { IsBuiltIn: false } && _c.ActivePresetModified ? Visibility.Visible : Visibility.Collapsed;
            UpdatePresetButton.Content = active is null ? "" : $"Update \"{active.Name}\"";
            BuildEngineList(caps);
            RetryButton.Visibility = caps.MatrixAvailable && caps.RampAvailable && caps.VibranceAvailable ? Visibility.Collapsed : Visibility.Visible;
            RefreshCurves();
        }
        finally { _updating = false; }
    }

    private void BuildEngineList(ColorCapabilities caps)
    {
        EngineList.Children.Clear();
        void Add(string title, bool ok, string detail)
        {
            var g = new Grid { ColumnSpacing = 8, RowSpacing = 2 };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.RowDefinitions.Add(new RowDefinition());
            g.RowDefinitions.Add(new RowDefinition());
            var icon = new FontIcon { Glyph = ok ? "" : "", FontSize = 12, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 3, 0, 0),
                Foreground = (Microsoft.UI.Xaml.Media.Brush)Resources.ThemeDictionariesLookup(ok ? "NoxelSuccess" : "NoxelWarning") };
            var t = new TextBlock { Text = title, Style = (Style)Application.Current.Resources["BodyText"], FontWeight = Microsoft.UI.Text.FontWeights.SemiBold };
            var d = new TextBlock { Text = detail, Style = (Style)Application.Current.Resources["FaintText"] };
            Grid.SetColumn(t, 1); Grid.SetColumn(d, 1); Grid.SetRow(d, 1);
            g.Children.Add(icon); g.Children.Add(t); g.Children.Add(d);
            EngineList.Children.Add(g);
        }
        Add("Vibrance · NVIDIA driver", caps.VibranceAvailable, caps.VibranceAvailable ? "Available. Same setting as NVIDIA Control Panel ▸ Digital vibrance; 50 is the driver default." : caps.VibranceReason);
        Add("Color matrix · saturation, brightness, contrast, temperature", caps.MatrixAvailable, caps.MatrixAvailable ? "Available. One combined matrix applied by Windows to the whole desktop." : caps.MatrixReason);
        Add("Gamma · hardware gamma ramp", caps.RampAvailable, caps.RampAvailable ? "Available. Applied in the GPU output stage." : caps.RampReason);
    }

    /// <summary>
    /// When values change from outside (preset applied, reset), the thumb glides to the new value instead of
    /// jumping. The colour itself is applied immediately elsewhere; this is purely visual, and the slider's
    /// ValueChanged events during the glide are ignored so nothing is re-applied.
    /// </summary>
    private void GlideTo(Slider slider, double v)
    {
        if (!Motion.Enabled || !IsLoaded || Math.Abs(slider.Value - v) < 1e-6)
        {
            slider.Value = v;
            return;
        }
        var anim = new DoubleAnimation
        {
            From = slider.Value, To = v, Duration = TimeSpan.FromMilliseconds(220), EnableDependentAnimation = true,
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        };
        var sb = new Storyboard();
        Storyboard.SetTarget(anim, slider);
        Storyboard.SetTargetProperty(anim, "Value");
        sb.Children.Add(anim);
        _gliding++;
        sb.Completed += (_, _) =>
        {
            sb.Stop();
            _updatingGlide = true;
            slider.Value = v;
            _updatingGlide = false;
            _gliding--;
        };
        sb.Begin();
    }
    private int _gliding;
    private bool _updatingGlide;

    private void OnValue(Row row, double v, bool fromSlider)
    {
        if (_updating || _updatingGlide || (_gliding > 0 && fromSlider)) return;
        v = row.Range.Clamp(Math.Round(v / row.Range.Step) * row.Range.Step);
        // Sensitive range (saturation above 200 %, Dark Boost, Highlights): blocked by Gaming Safety Mode, or asks first.
        if (ColorSafety.FeatureFor(row.Control, v) is { } feature && !_c.SensitiveAllowed(feature))
        {
            double safe = ColorSafety.SafeValue(row.Control, v);
            if (_c.Safety.WhyBlocked(feature) is { } why) _c.RaiseBlocked(feature, why);
            else if (!_askingSensitive) _ = AskSensitiveAsync(row, feature, v);
            v = safe;
        }
        _updating = true;
        try
        {
            if (Math.Abs(row.Slider.Value - v) > 1e-9) row.Slider.Value = v;
            if (Math.Abs(row.Number.Value - v) > 1e-9) row.Number.Value = v;
        }
        finally { _updating = false; }
        _pending = With(_pending, row.Control, v);
        _dirty = true;
        LookSummary.Text = SummaryWithLut(_pending);
        if (App.Settings.LivePreview || !_c.ColorEnabled) ScheduleFlush();
    }

    private bool _askingSensitive;

    private bool Blocked(string featureId) => _c.Safety.WhyBlocked(featureId) is not null;

    /// <summary>At the edge of a range that Gaming Safety Mode cuts short: the warning saying where to turn it on.</summary>
    private void WarnIfAtLimit(Row row, double value)
    {
        if (_updating || _updatingGlide || _gliding > 0 || ColorSafety.LimitingFeature(row.Control, Blocked) is not { } feature) return;
        var (min, max) = ColorSafety.AllowedRange(row.Control, row.Range, Blocked);
        bool atEdge = feature == SafetyRegistry.ExtendedSaturation ? value >= max - 1e-9 : true;
        if (atEdge && _c.Safety.WhyBlocked(feature) is { } why) _c.RaiseBlocked(feature, why);
    }

    /// <summary>First use of a Sensitive color feature: the compatibility warning; on "I understand" the value goes back in.</summary>
    private async Task AskSensitiveAsync(Row row, string feature, double wanted)
    {
        _askingSensitive = true;
        try
        {
            if (await SafetyDialog.ConfirmAsync(XamlRoot, ActualTheme, SafetyRegistry.Find(feature)!, _c.Safety))
            {
                _c.NotifySafetyChanged();
                OnValue(row, wanted, fromSlider: false);
            }
        }
        finally { _askingSensitive = false; }
    }

    /// <summary>Throttles live updates to ~30 per second while dragging.</summary>
    private void ScheduleFlush()
    {
        if (_throttle is null)
        {
            _throttle = DispatcherQueue.CreateTimer();
            _throttle.Interval = TimeSpan.FromMilliseconds(33);
            _throttle.IsRepeating = false;
            _throttle.Tick += (_, _) => Flush();
        }
        if (!_throttle.IsRunning) _throttle.Start();
    }

    private void Flush()
    {
        if (!_dirty) return;
        _dirty = false;
        var r = _c.SetWorkingColor(_pending);
        if (r is { Success: false } && !_warned)
        {
            _warned = true;
            _c.Raise("Color Studio", string.Join(" ", r.Problems.Distinct()), NoticeKind.Warning);
        }
    }
    private bool _warned;

    private void OnRetry(object sender, RoutedEventArgs e) => _c.RetryColorEngines();

    // ------------------------------------------------------------ import / copy a look

    private void OnImportTextChanged(object sender, TextChangedEventArgs e)
    {
        if (ImportPlaceholder is not null)
            ImportPlaceholder.Visibility = string.IsNullOrEmpty(ImportBox.Text) ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnImportKey(object sender, Microsoft.UI.Xaml.Input.KeyRoutedEventArgs e)
    {
        bool ctrl = Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(global::Windows.System.VirtualKey.Control)
            .HasFlag(global::Windows.UI.Core.CoreVirtualKeyStates.Down);
        if (e.Key == global::Windows.System.VirtualKey.Enter && ctrl) { OnImportLook(sender, e); e.Handled = true; }
    }

    private void OnImportLook(object sender, RoutedEventArgs e) => ImportText(ImportBox.Text, source: null);

    private async void OnImportFile(object sender, RoutedEventArgs e)
    {
        var picker = new global::Windows.Storage.Pickers.FileOpenPicker { SuggestedStartLocation = global::Windows.Storage.Pickers.PickerLocationId.DocumentsLibrary };
        picker.FileTypeFilter.Add(".json");
        picker.FileTypeFilter.Add(".noxel");
        picker.FileTypeFilter.Add(".txt");
        WinRT.Interop.InitializeWithWindow.Initialize(picker, WindowHelper.Hwnd(App.Main!));
        var file = await picker.PickSingleFileAsync();
        if (file is null) return;
        var props = await file.GetBasicPropertiesAsync();
        if (props.Size > LookCode.MaxInputChars) { ShowImport("That file is too large to be a NOXEL look.", ok: false); return; }
        ImportText(await global::Windows.Storage.FileIO.ReadTextAsync(file), file.Name);
    }

    private void ImportText(string text, string? source)
    {
        var r = LookCode.Parse(text);
        if (!r.Success) { ShowImport(r.Error ?? "Not a NOXEL look.", ok: false); return; }
        _pending = r.Settings!;
        _dirty = true;
        Flush();
        if (!_c.ColorEnabled) _c.SetColorEnabled(true);
        Refresh();
        var from = r.Name is not null ? $" from \"{r.Name}\"" : source is not null ? $" from {source}" : "";
        ShowImport($"Imported{from}: {r.Settings!.Summary()}. Use \"Save as preset…\" to keep it.", ok: true);
        ImportBox.Text = "";
    }

    private void ShowImport(string message, bool ok)
    {
        ImportStatus.Text = message;
        ImportStatus.Foreground = (Microsoft.UI.Xaml.Media.Brush)Resources.ThemeDictionariesLookup(ok ? "NoxelSuccess" : "NoxelWarning");
        ImportStatus.Visibility = Visibility.Visible;
    }

    private void OnCopyLook(object sender, RoutedEventArgs e)
    {
        Flush();
        var code = LookCode.Encode(_c.WorkingColor);
        var data = new global::Windows.ApplicationModel.DataTransfer.DataPackage();
        data.SetText(code);
        global::Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(data);
        ShowImport($"Copied: {code}", ok: true);
    }

    private void OnMasterToggled(object sender, RoutedEventArgs e)
    {
        if (_updating) return;
        Flush();
        _c.SetColorEnabled(MasterSwitch.IsOn);
    }

    private void OnLiveToggled(object sender, RoutedEventArgs e)
    {
        if (_updating) return;
        App.Settings.LivePreview = LiveSwitch.IsOn;
        _c.SaveSoon();
        Refresh();
    }

    private void OnApply(object sender, RoutedEventArgs e)
    {
        _dirty = true;
        Flush();
        if (!_c.ColorEnabled) _c.SetColorEnabled(true);
    }

    private void OnCompare(object sender, RoutedEventArgs e)
    {
        bool showOriginal = CompareButton.IsChecked == true;
        CompareButton.Content = showOriginal ? "Showing original — click to return" : "Compare with original";
        _c.Compare(showOriginal);
    }

    private void OnResetAll(object sender, RoutedEventArgs e)
    {
        _pending = ColorSettings.Default;
        _dirty = true;
        Flush();
    }

    private void OnRestore(object sender, RoutedEventArgs e)
    {
        CompareButton.IsChecked = false;
        _c.SetColorEnabled(false);
        _c.Raise("Original colors restored", "All color effects are off.", NoticeKind.Success);
    }

    private async void OnSave(object sender, RoutedEventArgs e)
    {
        Flush();
        var name = new TextBox { PlaceholderText = "Preset name", MaxLength = 48, Text = "" };
        var withDisplay = new CheckBox { Content = "Also save the current resolution and refresh rate", IsChecked = false };
        var dlg = Dialogs.Create(XamlRoot, ActualTheme, "Save as preset",
            new StackPanel { Spacing = 12, Children = { name, withDisplay } }, "Save", primaryIsDefault: true);
        if (await dlg.ShowSafeAsync() != ContentDialogResult.Primary) return;
        var n = string.IsNullOrWhiteSpace(name.Text) ? "My look" : name.Text.Trim();
        var p = _c.CaptureCurrent(n, withDisplay.IsChecked == true, includeColor: true);
        _c.Raise("Preset saved", $"\"{p.Name}\" is in your presets.", NoticeKind.Success);
        Refresh();
    }

    private void OnUpdatePreset(object sender, RoutedEventArgs e)
    {
        Flush();
        if (_c.ActivePreset is { IsBuiltIn: false } p)
        {
            _c.CaptureCurrent(p.Name, includeDisplay: false, includeColor: true, existing: p.Id);
            _c.Raise("Preset updated", $"\"{p.Name}\" now uses these colors.", NoticeKind.Success);
            Refresh();
        }
    }
}
