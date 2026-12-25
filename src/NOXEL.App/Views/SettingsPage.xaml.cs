// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 reprinted

using System.Reflection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Noxel.App.Controls;
using Noxel.App.Infrastructure;
using Noxel.App.Services;
using Noxel.Core.Hotkeys;
using Noxel.Core.Infrastructure;
using Noxel.Core.Settings;
using Noxel.Windows.SystemIntegration;

namespace Noxel.App.Views;

public sealed partial class SettingsPage : Page
{
    private readonly NoxelController _c = App.Controller!;
    private AppSettings S => App.Settings;
    private bool _updating = true;
    private readonly Dictionary<HotkeyAction, (HotkeyRecorder Box, ToggleSwitch Enabled, TextBlock Error)> _hk = new();

    public SettingsPage()
    {
        InitializeComponent();
        WireSearchEscape();
        NavigationCacheMode = Microsoft.UI.Xaml.Navigation.NavigationCacheMode.Enabled;
        Responsive.Attach(this);
        SmoothScroll.Attach(PageScroll);
        BuildSwatches();
        BuildHotkeyRows();
        Loaded += (_, _) =>
        {
            _c.Hotkeys.RegistrationChanged += RefreshHotkeyErrors;
            _c.MonitorsChanged += RefreshDisplay;
            ConfigHistory.Shared.Changed += OnHistoryChanged;
            _c.SafetyChanged += LoadSafety;
            Load();
            ApplySearch(SearchBox.Text);
        };
        Unloaded += (_, _) =>
        {
            _c.Hotkeys.RegistrationChanged -= RefreshHotkeyErrors;
            _c.MonitorsChanged -= RefreshDisplay;
            ConfigHistory.Shared.Changed -= OnHistoryChanged;
            _c.SafetyChanged -= LoadSafety;
        };
    }

    private void Load()
    {
        _updating = true;
        try
        {
            ThemeRadios.SelectedIndex = S.Theme switch { ThemePreference.Light => 1, ThemePreference.System => 2, _ => 0 };
            HexBox.Text = S.AccentHex;
            TransparencySwitch.IsOn = S.TransparencyEnabled;
            GlassSlider.Value = S.GlassIntensity;
            MaterialBox.SelectedIndex = S.WindowMaterial == WindowMaterial.Translucent ? 1 : 0;
            AnimationsSwitch.IsOn = S.AnimationsEnabled;
            BackdropBox.SelectedIndex = Math.Max(0, Array.IndexOf(Noxel.Core.Settings.AppSettings.Backdrops, S.Backdrop));
            BackdropImageOpacitySlider.Value = Math.Round(S.BackdropImageOpacity * 100);
            RefreshBackdropImage();
            CommunityCardSwitch.IsOn = S.CommunityCardVisible(UpdateService.CurrentVersion().ToString());
            TelegramRow.Icon ??= CommunityLink.Icon(18);
            MotionBlurSwitch.IsOn = S.MotionBlur;
            SmoothScrollSwitch.IsOn = S.SmoothScrolling;
            RespectSystemSwitch.IsOn = S.RespectSystemReducedMotion;
            ReducedMotionSwitch.IsOn = S.ReducedMotion;
            IntroSwitch.IsOn = S.PlayIntro;
            UpdateMotionDependencies();

            StartWithWindowsSwitch.IsOn = StartupRegistration.IsEnabled();
            StartupCompactSwitch.IsOn = S.StartupOpensCompact;
            ReapplySwitch.IsOn = S.ReapplyLookOnStartup;
            MinimizeTraySwitch.IsOn = S.MinimizeToTray;
            CloseTraySwitch.IsOn = S.CloseToTray;
            var presets = _c.Presets.All.ToList();
            DefaultPresetBox.ItemsSource = new[] { "None (keep the last look)" }.Concat(presets.Select(p => p.Name)).ToList();
            DefaultPresetBox.Tag = presets;
            DefaultPresetBox.SelectedIndex = S.DefaultPresetId is { } d ? 1 + presets.FindIndex(p => p.Id == d) : 0;
            if (DefaultPresetBox.SelectedIndex < 0) DefaultPresetBox.SelectedIndex = 0;

            HotkeysSwitch.IsOn = S.HotkeysEnabled;
            foreach (var (action, row) in _hk)
            {
                var b = S.Hotkeys[action];
                row.Box.Gesture = b.Gesture;
                row.Enabled.IsOn = b.Enabled;
                row.Box.IsEnabled = S.HotkeysEnabled;
                row.Enabled.IsEnabled = S.HotkeysEnabled;
            }
            RefreshHotkeyErrors();
            RefreshDisplay();
            ConfirmSlider.Value = S.ConfirmSeconds;
            ShowConfirmSeconds(S.ConfirmSeconds);
            LoggingSwitch.IsOn = S.DiagnosticLogging;

            var asm = Assembly.GetExecutingAssembly();
            var info = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "";
            AboutVersion.Text = $"Version {asm.GetName().Version?.ToString(3)} · build {info}";
            var company = asm.GetCustomAttribute<AssemblyCompanyAttribute>()?.Company;
            AboutDeveloper.Text = "Developer: " + (string.IsNullOrWhiteSpace(company) ? "not specified" : company);
            LoadRecovery();
            LoadSafety();
        }
        finally { _updating = false; }
    }

    private void Save()
    {
        _c.SaveSoon();
    }

    // ------------------------------------------------------------ appearance

    private void BuildSwatches()
    {
        foreach (var (name, hex) in ThemeService.AccentPresets)
        {
            var color = ThemeService.ParseHex(hex)!.Value;
            var b = new Button
            {
                Width = 44, Height = 44, Padding = new Thickness(0), CornerRadius = new CornerRadius(22),
                Background = new SolidColorBrush(color), BorderThickness = new Thickness(2),
                BorderBrush = new SolidColorBrush(Microsoft.UI.Colors.Transparent), Tag = hex,
            };
            AutomationProperties.SetName(b, name + " accent");
            ToolTipService.SetToolTip(b, name);
            b.Click += (s, _) => SetAccent((string)((Button)s).Tag);
            Swatches.Children.Add(b);
        }
    }

    private void SetAccent(string hex)
    {
        var c = ThemeService.ParseHex(hex);
        if (c is null) { HexError.Text = "Use the #RRGGBB format, for example #9B7BFF."; return; }
        HexError.Text = "";
        S.AccentHex = ThemeService.ToHex(c.Value);
        HexBox.Text = S.AccentHex;
        ThemeService.ApplyAccent(c.Value);
        Save();
    }

    private void OnHexApply(object sender, RoutedEventArgs e) => SetAccent(HexBox.Text.Trim().StartsWith('#') ? HexBox.Text.Trim() : "#" + HexBox.Text.Trim());

    private void OnHexKey(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == global::Windows.System.VirtualKey.Enter) { OnHexApply(sender, e); e.Handled = true; }
    }

    private void OnBackdropChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_updating || BackdropBox.SelectedIndex < 0) return;
        var chosen = Noxel.Core.Settings.AppSettings.Backdrops[BackdropBox.SelectedIndex];
        if (chosen == "Custom" && S.BackdropImage is null)
        {
            // Nothing chosen yet: open the file picker; the background switches once a file is picked.
            _updating = true;
            BackdropBox.SelectedIndex = Math.Max(0, Array.IndexOf(Noxel.Core.Settings.AppSettings.Backdrops, S.Backdrop));
            _updating = false;
            OnBackdropImagePick(sender, new RoutedEventArgs());
            return;
        }
        S.Backdrop = chosen;
        App.Main?.ApplyBackdrop();
        Save();
    }


    // ------------------------------------------------------------ your own background

    private const long MaxBackdropBytes = 40L * 1024 * 1024;

    private void RefreshBackdropImage()
    {
        bool has = S.BackdropImage is { } p && File.Exists(p);
        BackdropImageName.Text = has ? "Using " + Path.GetFileName(S.BackdropImage) : "No file chosen yet.";
        BackdropImageRemove.IsEnabled = has;
        BackdropImageOpacitySlider.IsEnabled = has;
    }

    private async void OnBackdropImagePick(object sender, RoutedEventArgs e)
    {
        var picker = new global::Windows.Storage.Pickers.FileOpenPicker { SuggestedStartLocation = global::Windows.Storage.Pickers.PickerLocationId.PicturesLibrary };
        foreach (var t in Noxel.Core.Settings.AppSettings.BackdropImageTypes) picker.FileTypeFilter.Add(t);
        WinRT.Interop.InitializeWithWindow.Initialize(picker, WindowHelper.Hwnd(App.Main!));
        var file = await picker.PickSingleFileAsync();
        if (file is null) return;
        try
        {
            var info = new FileInfo(file.Path);
            if (info.Length > MaxBackdropBytes)
            {
                _c.Raise("That file is too big", "Pick a GIF or picture under 40 MB.", NoticeKind.Warning);
                return;
            }
            // Keep NOXEL's own copy, so moving or deleting the original doesn't break the background. One copy at a time.
            Directory.CreateDirectory(AppPaths.Backgrounds);
            var ext = Path.GetExtension(file.Path).ToLowerInvariant();
            var dest = Path.Combine(AppPaths.Backgrounds, "background-" + DateTime.UtcNow.ToString("yyyyMMddHHmmss") + ext);
            await Task.Run(() => File.Copy(file.Path, dest, overwrite: true));
            var old = S.BackdropImage;
            S.BackdropImage = dest;
            S.Backdrop = "Custom";
            _updating = true;
            BackdropBox.SelectedIndex = Array.IndexOf(Noxel.Core.Settings.AppSettings.Backdrops, "Custom");
            _updating = false;
            DeleteOldBackdrop(old, dest);
            App.Main?.ApplyBackdrop();
            Save();
            RefreshBackdropImage();
        }
        catch (Exception ex)
        {
            Log.Warn($"Background picture: {ex.Message}");
            _c.Raise("Couldn't use that file", "NOXEL couldn't copy it. Try another file.", NoticeKind.Error);
        }
    }

    private static void DeleteOldBackdrop(string? old, string? keep)
    {
        if (old is null || old == keep) return;
        try
        {
            // Only ever NOXEL's own copies.
            if (Path.GetDirectoryName(Path.GetFullPath(old)) == Path.GetFullPath(AppPaths.Backgrounds) && File.Exists(old)) File.Delete(old);
        }
        catch { /* best effort */ }
    }

    private void OnBackdropImageOpacityChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
    {
        if (_updating) return;
        S.BackdropImageOpacity = Math.Round(e.NewValue) / 100.0;
        App.Main?.ApplyBackdrop();
        Save();
    }

    private void OnBackdropImageRemove(object sender, RoutedEventArgs e)
    {
        var old = S.BackdropImage;
        S.BackdropImage = null;
        if (S.Backdrop == "Custom") S.Backdrop = "Classic";
        _updating = true;
        BackdropBox.SelectedIndex = Math.Max(0, Array.IndexOf(Noxel.Core.Settings.AppSettings.Backdrops, S.Backdrop));
        _updating = false;
        DeleteOldBackdrop(old, null);
        App.Main?.ApplyBackdrop();
        Save();
        RefreshBackdropImage();
    }

    private void OnThemeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_updating || ThemeRadios.SelectedIndex < 0) return;
        var theme = ThemeRadios.SelectedIndex switch { 1 => ThemePreference.Light, 2 => ThemePreference.System, _ => ThemePreference.Dark };
        if (theme == S.Theme) return; // RadioButtons can report the old item while selection moves
        S.Theme = theme;
        App.Current.ApplyThemeToAllWindows();
        Save();
        _c.Raise("Theme changed", S.Theme switch { ThemePreference.Light => "Light", ThemePreference.System => "Following Windows", _ => "Dark" }, NoticeKind.Success);
    }

    private void OnAppearanceToggled(object sender, RoutedEventArgs e)
    {
        if (_updating) return;
        S.TransparencyEnabled = TransparencySwitch.IsOn;
        S.AnimationsEnabled = AnimationsSwitch.IsOn;
        S.MotionBlur = MotionBlurSwitch.IsOn;
        S.SmoothScrolling = SmoothScrollSwitch.IsOn;
        S.RespectSystemReducedMotion = RespectSystemSwitch.IsOn;
        S.ReducedMotion = ReducedMotionSwitch.IsOn;
        ThemeService.ApplyGlass(S);
        App.Current.ApplyThemeToAllWindows();
        UpdateMotionDependencies();
        SmoothScroll.ApplySettings();
        Save();
    }

    /// <summary>
    /// Keeps dependent options honest: a saved preference is never erased, but a switch that currently has no
    /// effect is disabled with the reason shown, instead of pretending to work.
    /// </summary>
    private void UpdateMotionDependencies()
    {
        bool anim = ThemeService.AnimationsAllowed(S);
        bool systemOff = ThemeService.SystemReducedMotion;
        GlassSlider.IsEnabled = S.TransparencyEnabled;
        MaterialBox.IsEnabled = S.TransparencyEnabled;
        AnimationsSwitch.IsEnabled = !S.ReducedMotion;
        MotionBlurSwitch.IsEnabled = anim;
        MotionBlurRow.Description = anim
            ? "A short fading motion trail behind pages as they slide in, drawn by the Windows compositor. Never used while scrolling or on dialogs."
            : "Needs animations. It turns back on by itself when animations are allowed again.";
        bool smoothOk = ThemeService.SmoothScrollingAllowed(S);
        SmoothScrollSwitch.IsEnabled = smoothOk;
        SmoothScrollRow.Description = smoothOk
            ? "On: the mouse wheel glides pages smoothly. Off: each wheel step moves the page at once."
            : "Unavailable while reduced motion applies; each wheel step moves the page at once. Touchpad and keyboard scrolling always work.";
        IntroSwitch.IsEnabled = !S.ReducedMotion;
        IntroRow.Description = ThemeService.IntroStatus(S);
        SystemMotionRow.Description = systemOff
            ? (S.RespectSystemReducedMotion
                ? "On: Windows \"Animation effects\" is off on this PC, so NOXEL plays no intro, animations or smooth scrolling."
                : "Off (default): NOXEL uses its own settings above. Windows \"Animation effects\" is off on this PC; turn this on to follow it.")
            : "Windows \"Animation effects\" is on, so this switch makes no difference right now.";
    }

    private void OnMaterialChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_updating || MaterialBox.SelectedIndex < 0) return;
        S.WindowMaterial = MaterialBox.SelectedIndex == 1 ? WindowMaterial.Translucent : WindowMaterial.Mica;
        ThemeService.ApplyGlass(S);
        App.Current.ApplyThemeToAllWindows();
        Save();
    }

    private void OnGlassChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
    {
        if (_updating) return;
        S.GlassIntensity = e.NewValue;
        ThemeService.ApplyGlass(S);
        Save();
    }

    // ------------------------------------------------------------ startup

    private void OnStartupToggled(object sender, RoutedEventArgs e)
    {
        if (_updating) return;
        if (ReferenceEquals(sender, StartWithWindowsSwitch))
        {
            var err = StartupRegistration.SetEnabled(StartWithWindowsSwitch.IsOn);
            if (err is not null)
            {
                _c.Raise("Start with Windows", err, NoticeKind.Error);
                _updating = true; StartWithWindowsSwitch.IsOn = StartupRegistration.IsEnabled(); _updating = false;
            }
            S.StartWithWindows = StartWithWindowsSwitch.IsOn;
        }
        S.StartupOpensCompact = StartupCompactSwitch.IsOn;
        S.ReapplyLookOnStartup = ReapplySwitch.IsOn;
        S.MinimizeToTray = MinimizeTraySwitch.IsOn;
        S.CloseToTray = CloseTraySwitch.IsOn;
        S.PlayIntro = IntroSwitch.IsOn;
        S.SkipIntroOnRestore = true; // reopening from the tray never replays the intro
        UpdateMotionDependencies();
        Save();
    }

    private void OnDefaultPresetChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_updating || DefaultPresetBox.Tag is not List<Noxel.Core.Presets.Preset> list) return;
        S.DefaultPresetId = DefaultPresetBox.SelectedIndex > 0 ? list[DefaultPresetBox.SelectedIndex - 1].Id : null;
        Save();
    }

    // ------------------------------------------------------------ hotkeys

    private void BuildHotkeyRows()
    {
        foreach (var action in Enum.GetValues<HotkeyAction>())
        {
            var grid = new Grid { ColumnSpacing = 12 };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(190) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition());
            grid.RowDefinitions.Add(new RowDefinition());
            var label = new TextBlock { Text = HotkeyDefaults.Describe(action), Style = (Style)Application.Current.Resources["BodyText"], FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
            var box = new HotkeyRecorder { HorizontalAlignment = HorizontalAlignment.Stretch };
            var a = action;
            box.Validator = g => _c.Hotkeys.FindConflict(g, a);
            var sw = new ToggleSwitch { OnContent = "", OffContent = "", MinWidth = 0, Width = 52, Margin = new Thickness(0, 0, -12, 0), VerticalAlignment = VerticalAlignment.Center };
            AutomationProperties.SetName(sw, "Enable " + HotkeyDefaults.Describe(action));
            AutomationProperties.SetName(box, HotkeyDefaults.Describe(action) + " shortcut");
            var err = new TextBlock { Style = (Style)Application.Current.Resources["FaintText"], Visibility = Visibility.Collapsed };
            Grid.SetColumn(box, 1); Grid.SetColumn(sw, 2);
            Grid.SetRow(err, 1); Grid.SetColumnSpan(err, 3);
            grid.Children.Add(label); grid.Children.Add(box); grid.Children.Add(sw); grid.Children.Add(err);
            box.GestureChanged += (_, g) =>
            {
                S.Hotkeys[a].Gesture = g;
                _c.SaveNow();
                _c.Hotkeys.RegisterAll();
                _c.UpdateTray();
            };
            box.Rejected += (_, msg) => { err.Text = msg; err.Visibility = Visibility.Visible; };
            sw.Toggled += (_, _) =>
            {
                if (_updating) return;
                S.Hotkeys[a].Enabled = sw.IsOn;
                _c.SaveNow();
                _c.Hotkeys.RegisterAll();
            };
            _hk[action] = (box, sw, err);
            HotkeyRows.Children.Add(grid);
        }
    }

    private void RefreshHotkeyErrors()
    {
        foreach (var (action, row) in _hk)
        {
            var e = _c.Hotkeys.Errors.GetValueOrDefault(action);
            if (e is null && HotkeyGesture.TryParse(S.Hotkeys[action].Gesture, out var g) && g.IsBareFunctionKey && S.Hotkeys[action].Enabled)
                e = $"{g} alone is reserved by NOXEL in every app while it runs.";
            row.Error.Text = e ?? "";
            row.Error.Visibility = e is null ? Visibility.Collapsed : Visibility.Visible;
        }
    }

    private void OnHotkeysToggled(object sender, RoutedEventArgs e)
    {
        if (_updating) return;
        S.HotkeysEnabled = HotkeysSwitch.IsOn;
        _c.SaveNow();
        _c.Hotkeys.RegisterAll();
        Load();
    }

    private void OnResetHotkeys(object sender, RoutedEventArgs e)
    {
        S.Hotkeys = HotkeyDefaults.Create();
        S.HotkeysEnabled = true;
        _c.SaveNow();
        _c.Hotkeys.RegisterAll();
        Load();
    }

    // ------------------------------------------------------------ display

    private void RefreshDisplay()
    {
        bool was = _updating;
        _updating = true;
        try
        {
            var mons = _c.Monitors.Where(m => m.IsActive).ToList();
            PreferredMonitorBox.ItemsSource = new[] { "Primary monitor" }.Concat(mons.Select(m => m.DisplayLabel)).ToList();
            PreferredMonitorBox.Tag = mons;
            int i = S.PreferredMonitorId is null ? 0 : 1 + mons.FindIndex(m => m.StableId == S.PreferredMonitorId);
            PreferredMonitorBox.SelectedIndex = Math.Max(0, i);
            var tm = _c.ToggleMonitor;
            var n = tm is null ? null : _c.NativeFor(tm);
            var st = tm is null ? null : _c.StretchedFor(tm);
            NativeRow.Description = $"Native: {(n is { } nn ? nn.ToString() : "unknown")} · Stretched: {(st is { } ss ? ss.ToString() : "not set")}";
        }
        finally { _updating = was; }
    }

    private void OnPreferredMonitorChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_updating || PreferredMonitorBox.Tag is not List<Noxel.Core.Display.MonitorInfo> mons) return;
        S.PreferredMonitorId = PreferredMonitorBox.SelectedIndex > 0 ? mons[PreferredMonitorBox.SelectedIndex - 1].StableId : null;
        Save();
        _c.UpdateTray();
        RefreshDisplay();
    }

    private void OnConfirmChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
    {
        if (_updating) return;
        S.ConfirmSeconds = (int)e.NewValue;
        ShowConfirmSeconds(S.ConfirmSeconds);
        Save();
    }

    private void ShowConfirmSeconds(int s) =>
        ConfirmRow.Description = $"An unconfirmed display change reverts after {s} seconds.";

    private void OnForgetModes(object sender, RoutedEventArgs e)
    {
        S.KnownGoodModes.Clear();
        Save();
        _c.Raise("Display", "NOXEL will ask you to confirm every display mode again.", NoticeKind.Success);
    }

    private void OnOpenDisplay(object sender, RoutedEventArgs e) => App.Main?.NavigateTo("Display");
    private void OnOpenPresets(object sender, RoutedEventArgs e) => App.Main?.NavigateTo("Presets");

    private void OnRestoreBuiltIns(object sender, RoutedEventArgs e)
    {
        _c.Presets.RestoreBuiltIns();
        _c.Raise("Built-in presets restored", "Favorites and shortcuts of built-in presets were reset and the Custom slot was cleared.", NoticeKind.Success);
    }


    // ------------------------------------------------------------ diagnostics

    private void OnLoggingToggled(object sender, RoutedEventArgs e)
    {
        if (_updating) return;
        S.DiagnosticLogging = LoggingSwitch.IsOn;
        Log.Enabled = S.DiagnosticLogging;
        Save();
    }

    private void OnOpenLogs(object sender, RoutedEventArgs e) => App.OpenFolder(AppPaths.Logs);
    private void OnOpenSettingsFolder(object sender, RoutedEventArgs e) => App.OpenFolder(AppPaths.Root);
    private void OnOpenProgramFolder(object sender, RoutedEventArgs e) => App.OpenFolder(Path.GetDirectoryName(StartupRegistration.ExePath()) ?? AppContext.BaseDirectory);

    private void OnOpenLicense(object sender, RoutedEventArgs e) => OpenTextFile("LICENSE.txt");
    private void OnOpenNotices(object sender, RoutedEventArgs e) => OpenTextFile("THIRD-PARTY-NOTICES.txt");
    private void OnOpenTelegram(object sender, RoutedEventArgs e) => CommunityLink.OpenTelegram();

    private async void OnOpenReleases(object sender, RoutedEventArgs e) =>
        await global::Windows.System.Launcher.LaunchUriAsync(new Uri(Noxel.Core.Updates.UpdateSource.ReleasesPage));

    private void OnCommunityCardToggled(object sender, RoutedEventArgs e)
    {
        if (_updating) return;
        // Off: hidden until the next update (as when the card's own close button is used). On: shows now.
        S.CommunityCardDismissedVersion = CommunityCardSwitch.IsOn ? null : UpdateService.CurrentVersion().ToString();
        Save();
        App.Main?.RefreshSidebar();
    }

    private async void OnOpenSource(object sender, RoutedEventArgs e) =>
        await global::Windows.System.Launcher.LaunchUriAsync(new Uri($"https://github.com/reprinted/NOXEL/tree/v{UpdateService.CurrentVersion()}"));

    // The copy next to NOXEL.exe (installer / release folder) wins; the bundled copy is the fallback for a lone exe.
    private void OpenTextFile(string name)
    {
        var beside = Path.Combine(Path.GetDirectoryName(StartupRegistration.ExePath()) ?? "", name);
        var path = File.Exists(beside) ? beside : Path.Combine(AppContext.BaseDirectory, name);
        try
        {
            if (!File.Exists(path)) throw new FileNotFoundException(name);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Log.Warn($"Could not open {name}: {ex.Message}");
            _c.Raise(name, "The file could not be opened.", NoticeKind.Warning);
        }
    }

    private void OnDeleteLogs(object sender, RoutedEventArgs e)
    {
        Log.DeleteAll();
        _c.Raise("Diagnostics", "Logs deleted.", NoticeKind.Success);
    }

    /// <summary>Scrolls a settings group into view by its title (the sidebar's Updates item).</summary>
    public void ShowSection(string title)
    {
        var heading = FindHeading(this, title);
        heading?.StartBringIntoView(new BringIntoViewOptions { VerticalAlignmentRatio = 0, VerticalOffset = -16, AnimationDesired = Animations.Motion.Enabled });
    }

    private static TextBlock? FindHeading(DependencyObject root, string title)
    {
        int n = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < n; i++)
        {
            var child = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChild(root, i);
            if (child is TextBlock t && t.Text == title && t.Style == (Style)Application.Current.Resources["SettingsGroupTitle"]) return t;
            if (FindHeading(child, title) is { } found) return found;
        }
        return null;
    }
}
