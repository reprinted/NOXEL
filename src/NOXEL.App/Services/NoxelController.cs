// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 reprinted

using Microsoft.UI.Dispatching;
using Noxel.Core.Color;
using Noxel.Core.Display;
using Noxel.Core.Hotkeys;
using Noxel.Core.Infrastructure;
using Noxel.Core.Presets;
using Noxel.Core.Settings;
using Noxel.Windows.ColorApi;
using Noxel.Windows.DisplayApi;
using Noxel.Windows.SystemIntegration;

namespace Noxel.App.Services;

public enum NoticeKind { Info, Success, Warning, Error }
public sealed record NoticeAction(string Label, Action Run, bool Closes = true);

/// <summary>A notification. Errors, Persistent notices and notices with Actions never auto-dismiss.</summary>
public sealed record Notice(string Title, string Message, NoticeKind Kind)
{
    public IReadOnlyList<NoticeAction>? Actions { get; init; }
    public bool Persistent { get; init; }
    /// <summary>Optional identity: a newer notice with the same key replaces the older one.</summary>
    public string? Key { get; init; }
    public Action? OnDismissed { get; init; }
}
public enum WindowRequest { Main, Compact, Settings, Toggle }

/// <summary>
/// The application backend. Lives on the UI thread; owns every service and exposes the operations the
/// views, tray and hotkeys share. All OS work is event-driven (no polling).
/// </summary>
public sealed partial class NoxelController
{
    public static NoxelController? Current { get; private set; }

    public DispatcherQueue Ui { get; }
    public SettingsStore SettingsStore { get; }
    public AppSettings Settings => SettingsStore.Current;
    public PresetStore Presets { get; } = new(AppPaths.Presets);
    public DisplayService Display { get; } = new();
    public NativeHost Host { get; private set; } = null!;
    public ColorService Color { get; private set; } = null!;
    public HotkeyService Hotkeys { get; private set; } = null!;
    public DisplayChangeManager Changes { get; private set; } = null!;

    public IReadOnlyList<MonitorInfo> Monitors { get; private set; } = Array.Empty<MonitorInfo>();
    public bool IsReady { get; private set; }
    /// <summary>True when the working colors differ from the active preset.</summary>
    public bool ActivePresetModified { get; private set; }
    private string? _selectedMonitorId;

    public event Action? Ready;
    public event Action? MonitorsChanged;
    public event Action? ColorChanged;
    /// <summary>Gaming Safety Mode or acknowledgments changed.</summary>
    public event Action? SafetyChanged;

    /// <summary>Feature compatibility and safety (Noxel.Core.Safety): Gaming Safety Mode and acknowledgments.</summary>
    public Noxel.Core.Safety.SafetyGate Safety => _safety ??= new(() => Settings.SafetyAcks, () => Settings.GamingSafetyMode);
    private Noxel.Core.Safety.SafetyGate? _safety;

    /// <summary>Why color effects can't be turned on right now (Gaming Safety Mode), or null.</summary>
    public string? ColorBlockedReason => Safety.WhyBlocked(Noxel.Core.Safety.SafetyRegistry.ColorEffects, ForegroundProcess);

    /// <summary>Gaming Safety Mode: everything with a safety level above None goes off and stays off.</summary>
    public void SetGamingSafetyMode(bool on)
    {
        if (Settings.GamingSafetyMode == on) return;
        Settings.GamingSafetyMode = on;
        // The sliders show what is really applied: values Gaming Safety Mode doesn't allow come down to the limit
        // (saturation 200 %, Dark Boost and Highlights 0) instead of showing a number that isn't on screen.
        if (on) Settings.WorkingColor = WithoutBlocked(Settings.WorkingColor);
        if (on && Settings.ColorEnabled && ColorBlockedReason is not null) { Settings.ColorEnabled = false; LookOff(); UpdateTray(); ColorChanged?.Invoke(); }
        // Sensitive features (LUT Approximation) follow the mode; standard color effects stay as they are.
        else if (Settings.ColorEnabled) ApplyColorInternal(report: false);
        ConfigHistory.Shared.Add(new HistoryEntry { Kind = HistoryKind.MonitorControl, Summary = on ? "Gaming Safety Mode turned on." : "Gaming Safety Mode turned off." });
        Raise("Gaming Safety Mode", on ? "On. Potentially sensitive features stay off." : "Off. Potentially sensitive features can be turned on (each asks first).", NoticeKind.Info);
        SaveSoon();
        SafetyChanged?.Invoke();
    }

    /// <summary>
    /// The look with every slider value that is blocked right now (Gaming Safety Mode) brought to its limit. Values that
    /// only wait for an acknowledgment are kept: the warning asks for them when they are used. Curves are kept as they
    /// are; their editor shows that they are off.
    /// </summary>
    private ColorSettings WithoutBlocked(ColorSettings s) =>
        Noxel.Core.Color.ColorSafety.WithoutBlocked(s, id => Safety.WhyBlocked(id) is not null);

    /// <summary>An acknowledgment was given (or the safety state changed outside this class).</summary>
    public void NotifySafetyChanged() { SaveSoon(); SafetyChanged?.Invoke(); }

    /// <summary>Forgets every saved compatibility acknowledgment. Returns how many there were.</summary>
    public int ResetSafetyAcknowledgments()
    {
        int n = Safety.ResetAll();
        SaveSoon();
        SafetyChanged?.Invoke();
        return n;
    }
    public event Action? PresetsChanged;
    public event Action<Notice>? NoticeRaised;
    public event Action<string>? NoticeDismissed;
    public event Action? ReleaseNotesRequested;
    public event Action? InstallUpdateRequested;
    public UpdateService Updates { get; private set; } = null!;

    public void RaiseNotice(Notice n)
    {
        Log.Info($"[{n.Kind}] {n.Title}: {n.Message}");
        if (n.Key is { } key) NoticeDismissed?.Invoke(key);
        NoticeRaised?.Invoke(n);
    }

    public void DismissNotice(string key) => NoticeDismissed?.Invoke(key);
    public void RequestReleaseNotes() => ReleaseNotesRequested?.Invoke();
    public void RequestInstallUpdate() => InstallUpdateRequested?.Invoke();
    public event Action<WindowRequest>? WindowRequested;
    public event Action? ExitRequested;

    private DispatcherQueueTimer? _topologyTimer, _reapplyTimer, _saveTimer, _rampRecheckTimer;
    private volatile IReadOnlyList<TrayMenuItem> _traySnapshot = Array.Empty<TrayMenuItem>();
    private readonly Dictionary<int, Guid> _trayPresetIds = new();
    private bool _shutDown;

    private const int TrayOpen = 1, TrayCompact = 2, TrayToggleColor = 3, TrayNative = 4, TrayStretched = 5, TraySettings = 6, TrayExit = 7, TrayPresetBase = 100;

    public NoxelController(DispatcherQueue ui, SettingsStore settings)
    {
        Ui = ui;
        SettingsStore = settings;
        Current = this;
    }

    // ======================= Startup =======================

    public async Task InitializeAsync(bool startupLaunch)
    {
        string? displayRecovery = null;
        await Task.Run(() =>
        {
            displayRecovery = DisplayChangeManager.RecoverFromCrash(Display);
            // A Monitor Control "Disconnect display" that was never confirmed (NOXEL closed or crashed meanwhile).
            if (MonitorControlService.RecoverPendingLayout() is { } layout)
                displayRecovery = (displayRecovery is null ? "" : displayRecovery + " ") + (layout.Success
                    ? "A display layout change you hadn't confirmed was undone."
                    : layout.Message);
            // An HDR switch that was never confirmed.
            if (HdrService.RecoverPending() is { } hdr)
                displayRecovery = (displayRecovery is null ? "" : displayRecovery + " ") + hdr.Message;
            Presets.Load();
            Host = new NativeHost();
            Monitors = Display.Enumerate();
            _hdrSignature = HdrSignature();
            // A Windows LUT profile left by a NOXEL that crashed or was killed goes back first.
            if (LutService.RecoverFromJournal())
                displayRecovery = (displayRecovery is null ? "" : displayRecovery + " ") + "A LUT color profile NOXEL had set was removed after NOXEL closed unexpectedly.";
            if (HdrColorService.RecoverFromJournal())
                displayRecovery = (displayRecovery is null ? "" : displayRecovery + " ") + "An HDR color profile NOXEL had set was removed after NOXEL closed unexpectedly.";
            Color = new ColorService(Host);
            Color.Initialize(Monitors);
        });

        Changes = new DisplayChangeManager(Display, SettingsStore, Ui);
        Changes.PersistFailed += (p, why) => Ui.TryEnqueue(() => RaiseNotice(new Notice($"{p.Monitor.FriendlyName}: {p.NewMode} is on for now",
            "Windows didn't save it, so it may go back after a restart or sign-out. " + why, NoticeKind.Warning) { Key = "persist-" + p.Monitor.StableId }));
        Hotkeys = new HotkeyService(Host, SettingsStore, Presets);
        Presets.Changed += (_, _) => { Hotkeys.RegisterAll(); UpdateTray(); PresetsChanged?.Invoke(); };
        // The emergency reset runs straight from the hotkey thread, so it still works when the UI is stuck.
        Hotkeys.ActionPressed += a =>
        {
            if (a == HotkeyAction.EmergencyReset) ThreadPool.QueueUserWorkItem(_ => EmergencyResetNow("hotkey"));
            else Ui.TryEnqueue(() => _ = OnHotkeyAsync(a));
        };
        Hotkeys.PresetPressed += id => Ui.TryEnqueue(() => _ = ApplyPresetAsync(id, fromHotkey: true));
        Host.Signal += s => Ui.TryEnqueue(() => OnSignal(s));
        Host.SessionEnding += () => App.Session?.End();   // a Windows sign-out or shutdown is a clean exit, not a crash
        Host.TrayActivated += () => Ui.TryEnqueue(() => WindowRequested?.Invoke(WindowRequest.Toggle));
        Host.TrayCommand += id => Ui.TryEnqueue(() => OnTrayCommand(id));
        Host.TrayMenuProvider = () => _traySnapshot;
        Host.TrayMenuRequested += (x, y) => Ui.TryEnqueue(() => OnTrayMenuRequested(x, y));

        // Right after Windows starts, the native host thread can be busy for a while: put these off instead of failing.
        if (!StartupSteps.TryRun("hotkeys", Hotkeys.RegisterAll)) RetryLater("hotkeys", () => Hotkeys.RegisterAll());
        if (Color.MatrixProbeTimedOut) RetryLater("color effect", () =>
        {
            Color.Reprobe(Monitors);
            if (Color.MatrixProbeTimedOut) throw new TimeoutException("Windows' color effect is still busy.");
            ColorCapsChanged();
        });
        Updates = new UpdateService(this);
        Updates.Start();
        Host.ShowTray(Path.Combine(AppContext.BaseDirectory, "Assets", "noxel.ico"), "NOXEL");
        if (Settings.StartWithWindows != StartupRegistration.IsEnabled() && Settings.StartWithWindows)
            StartupRegistration.SetEnabled(true); // exe moved since last run: refresh the path

        ResetBlockedGamma(notify: false);
        if (SafeMode) Settings.ColorEnabled = false;   // safe mode: nothing is re-applied automatically
        else if (Settings.ColorEnabled && Settings.ReapplyLookOnStartup && ColorBlockedReason is null) ApplyColorInternal(report: false);
        else Settings.ColorEnabled = false;

        ScheduleNightWarmth();
        StartGameProfiles();
        IsReady = true;
        UpdateTray();
        Ready?.Invoke();
        if (displayRecovery is not null) Raise("Display restored", displayRecovery, NoticeKind.Warning);
        if (!SafeMode && startupLaunch && Settings.DefaultPresetId is { } startupPreset && Presets.Find(startupPreset) is not null)
            _ = ApplyPresetAsync(startupPreset, fromHotkey: true);
        if (Presets.LoadWarning is not null) Raise("Presets", Presets.LoadWarning, NoticeKind.Warning);
        if (SettingsStore.LoadWarning is not null) Raise("Settings", SettingsStore.LoadWarning, NoticeKind.Warning);
        if (SafeMode)
        {
            Raise("Safe mode", "NOXEL closed unexpectedly twice in a row, so it started without re-applying your look or startup preset. Everything else works normally.", NoticeKind.Warning);
            ConfigHistory.Shared.Add(new HistoryEntry { Kind = HistoryKind.SafeMode, Summary = "Started in safe mode after repeated unexpected exits." });
        }
        if (SettingsStore.MigratedFrom is { } from)
            ConfigHistory.Shared.Add(new HistoryEntry { Kind = HistoryKind.SettingsUpgraded, Summary = $"Settings upgraded from version {from} to {AppSettings.CurrentVersion}; the old file was backed up." });
    }

    // ======================= Monitors =======================

    public MonitorInfo? SelectedMonitor => DisplayService.Match(Monitors, _selectedMonitorId ?? Settings.PreferredMonitorId);

    public void SelectMonitor(string stableId)
    {
        _selectedMonitorId = stableId;
        MonitorsChanged?.Invoke();
    }

    public MonitorInfo? ToggleMonitor => DisplayService.Match(Monitors, Settings.PreferredMonitorId);

    public void RefreshMonitors()
    {
        try { Monitors = Display.Enumerate(); }
        catch (Exception ex) { Log.Error("Enumerate", ex); Raise("Monitors", "Couldn't read monitor information: " + ex.Message, NoticeKind.Error); }
        UpdateTray();
        MonitorsChanged?.Invoke();
    }

    private void OnSignal(SystemSignal s)
    {
        switch (s)
        {
            case SystemSignal.DisplayChanged:
            case SystemSignal.DevicesChanged:
                Debounce(ref _topologyTimer, TimeSpan.FromMilliseconds(500), () =>
                {
                    RefreshMonitors();
                    Color.OnTopologyChanged(Monitors);
                    // HDR turned on or off somewhere: the SDR LUT profile and the HDR look follow.
                    var hdrSig = HdrSignature();
                    if (hdrSig != _hdrSignature)
                    {
                        _hdrSignature = hdrSig;
                        _mhc2Key = null;
                        _hdrKey = null;
                        if (Settings.ColorEnabled) ApplyColorInternal(report: false);
                        HdrColorChanged?.Invoke();
                    }
                    ResetBlockedGamma(notify: true);
                    ColorChanged?.Invoke();
                    // A monitor device that was just enabled can take a moment before Windows accepts gamma ramps.
                    Debounce(ref _rampRecheckTimer, TimeSpan.FromSeconds(2), () =>
                    {
                        if (!Color.RecheckRamp(Monitors)) return;
                        ResetBlockedGamma(notify: true);
                        if (Settings.ColorEnabled) Color.Reapply();
                        ColorChanged?.Invoke();
                    });
                });
                break;
            case SystemSignal.SessionUnlocked:
            case SystemSignal.Resumed:
                // The clock jumped while asleep: bring night warmth up to date, then re-arm its timer.
                Ui.TryEnqueue(() => { if (Settings.NightWarmth.Enabled && Settings.ColorEnabled) ApplyColorInternal(report: false); ScheduleNightWarmth(); });
                // Windows (and some drivers) reset color state on unlock / resume; turn the look back on.
                Debounce(ref _reapplyTimer, TimeSpan.FromSeconds(1.5), () => { if (Settings.ColorEnabled) { Color.Reapply(); _hdrKey = null; ApplyHdr(_hdrLook); } });
                break;
        }
    }

    // ======================= Color =======================

    public ColorSettings WorkingColor => Settings.WorkingColor;
    public bool ColorEnabled => Settings.ColorEnabled;
    /// <summary>
    /// What the controls can do. With HDR on, Windows ignores the matrix and gamma ramp; when "Look in HDR" is on, the
    /// HDR profile carries those controls instead, so they stay usable.
    /// </summary>
    public ColorCapabilities ColorCaps
    {
        get
        {
            var caps = Color?.Capabilities ?? new ColorCapabilities();
            return caps.HdrActive && Settings.HdrColor
                ? caps with { MatrixAvailable = true, MatrixReason = "", RampAvailable = true, RampReason = "" }
                : caps;
        }
    }

    public ColorApplyResult? SetWorkingColor(ColorSettings s, bool markModified = true)
    {
        Settings.WorkingColor = s.Clamped();
        if (markModified) ActivePresetModified = true;
        ColorApplyResult? r = null;
        if (Settings.ColorEnabled) r = ApplyLook(Settings.WorkingColor);
        SaveSoon();
        ColorChanged?.Invoke();
        return r;
    }

    public ColorApplyResult? SetColorEnabled(bool on)
    {
        if (on == Settings.ColorEnabled && (on == Color.IsActive)) return Color.LastResult;
        if (on && ColorBlockedReason is { } blocked)
        {
            RaiseBlocked(Noxel.Core.Safety.SafetyRegistry.ColorEffects, blocked);
            ColorChanged?.Invoke();   // switches showing "on" go back to off
            return null;
        }
        Settings.ColorEnabled = on;
        ColorApplyResult? r = null;
        if (on) r = ApplyColorInternal(report: true);
        else LookOff();
        ConfigHistory.Shared.Add(new HistoryEntry { Kind = on ? HistoryKind.ColorOn : HistoryKind.ColorOff, Summary = on ? $"Color effects on ({ActivePresetLabel})." : "Color effects off." });
        Raise(on ? "Color effects on" : "Color effects off", on ? ActivePresetLabel : "Original colors restored.", NoticeKind.Success, quietWhenHidden: true);
        SaveSoon();
        UpdateTray();
        ColorChanged?.Invoke();
        return r;
    }

    /// <summary>
    /// When Windows blocks gamma ramps (e.g. the monitor device was just disabled) the gamma value can't be shown on
    /// screen any more, so it goes back to its default (1.00) instead of lingering as a setting that does nothing.
    /// It is not counted as an edit of the active preset; the preset itself keeps its gamma.
    /// </summary>
    private void ResetBlockedGamma(bool notify)
    {
        if (Color.Capabilities.RampAvailable || Settings.WorkingColor.RampIsDefault) return;
        Settings.WorkingColor = Settings.WorkingColor with { Gamma = ColorSettings.GammaRange.Default, DarkBoost = 0, Highlights = 0 };
        if (Settings.ColorEnabled) ApplyLook(Settings.WorkingColor);
        SaveSoon();
        if (notify)
            Raise("Gamma reset", "Gamma is back to 1.00 because Windows no longer allows gamma changes on this display.",
                  NoticeKind.Info, quietWhenHidden: true);
    }

    /// <summary>Called right before Monitor Control disables a monitor device: gamma there must be undone first.</summary>
    public void PrepareMonitorDisable(MonitorInfo? display)
    {
        if (display is not null) Color.ResetRampFor(display.DeviceName);
    }

    /// <summary>A monitor disable didn't happen (UAC cancelled, failed): put the look back on that display.</summary>
    public void MonitorDisableCancelled()
    {
        if (Settings.ColorEnabled) Color.Reapply();
    }

    public void ToggleColor() => SetColorEnabled(!Settings.ColorEnabled);

    /// <summary>The color effect answered after a put-off startup probe: apply the look with it and refresh the UI.</summary>
    private void ColorCapsChanged()
    {
        if (Settings.ColorEnabled) ApplyLook(Settings.WorkingColor);
        ColorChanged?.Invoke();
    }

    /// <summary>
    /// Retries a startup step that timed out because the native host thread was still busy (right after Windows
    /// starts). Waits off the UI thread until the host answers again, then runs the step on the UI thread.
    /// </summary>
    private void RetryLater(string name, Action step)
    {
        _ = Task.Run(async () =>
        {
            foreach (var wait in StartupSteps.RetryDelays)
            {
                await Task.Delay(wait);
                if (!StartupSteps.TryRun(name + " (host check)", () => Host.Invoke(() => true))) continue;
                var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                if (!Ui.TryEnqueue(() =>
                {
                    try { done.SetResult(StartupSteps.TryRun(name, step)); }
                    catch (Exception ex) { Log.Error("Startup retry: " + name, ex); done.SetResult(true); }
                })) return;
                if (await done.Task) { Log.Info($"Startup: {name} done on a retry."); return; }
            }
            Log.Info($"Startup: {name} still not done after retrying for a few minutes.");
        });
    }

    public void RetryColorEngines()
    {
        Color.Reprobe(Monitors);
        if (Settings.ColorEnabled) ApplyLook(Settings.WorkingColor);
        ColorChanged?.Invoke();
        var caps = Color.Capabilities;
        Raise("Color engines checked", caps.MatrixAvailable ? "The color matrix is available." : caps.MatrixReason, caps.MatrixAvailable ? NoticeKind.Success : NoticeKind.Warning);
    }

    /// <summary>Temporarily shows original colors (compare) without changing the saved on/off state.</summary>
    public void Compare(bool showOriginal)
    {
        if (!Settings.ColorEnabled) return;
        if (showOriginal) LookOff();
        else ApplyLook(Settings.WorkingColor);
    }

    private ColorApplyResult ApplyColorInternal(bool report)
    {
        var r = ApplyLook(Settings.WorkingColor);
        if (report && !r.Success) Raise("Some color settings weren't applied", string.Join(" ", r.Problems.Distinct()), NoticeKind.Warning);
        return r;
    }

    // ======================= LUT Approximation =======================

    /// <summary>What LUT Approximation is doing right now (for the UI).</summary>
    public sealed record LutState(Noxel.Core.Color.Lut.LutSelection? Selection, Noxel.Core.Color.Lut.LutApproximation? Fit, bool Active, string? Message);
    public LutState Lut { get; private set; } = new(null, null, false, null);
    public event Action? LutChanged;
    private string? _mhc2Key;
    // Set when the last profile write for _mhc2Key left no profile in place, so slider moves don't retry it over and over.
    private string? _mhc2FailedNote;

    /// <summary>Applies the look: the LUT (Windows profile or NOXEL's engines) is prepared first, then the color engines.</summary>
    private ColorApplyResult ApplyLook(Noxel.Core.Color.ColorSettings look)
    {
        PrepareLut();
        // Sensitive parts (saturation above 200 %, Dark Boost, Highlights) only when allowed: Gaming Safety Mode off
        // and acknowledged. Otherwise they are applied as neutral; the saved look keeps the user's values.
        var applied = Noxel.Core.Color.ColorSafety.Restrict(look, SensitiveAllowed);
        // Night warmth (blue-light filter) on top of the look, by schedule.
        double night = NightFactor;
        if (night > 0) applied = applied with { Temperature = Math.Clamp(applied.Temperature + Settings.NightWarmth.Warmth * night, -100, 100) };
        ApplyHdr(applied);
        return Color.Apply(applied);
    }

    // ======================= HDR look (Beta) =======================

    private string? _hdrKey, _hdrSignature;
    private Noxel.Core.Color.ColorSettings _hdrLook = Noxel.Core.Color.ColorSettings.Default;
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _hdrTimer;
    private int _hdrSeq;
    public event Action? HdrColorChanged;

    /// <summary>What the HDR look did per HDR display (empty when off or no HDR display).</summary>
    public IReadOnlyList<HdrColorService.DisplayResult> HdrResults { get; private set; } = Array.Empty<HdrColorService.DisplayResult>();

    public bool AnyHdrDisplay => Monitors.Any(m => m.IsActive && m.HdrEnabled);

    private string HdrSignature() => string.Join("|", Monitors.Where(m => m.IsActive && m.HdrEnabled).Select(m => $"{m.TargetAdapter}:{m.SourceId}"));

    /// <summary>
    /// The look on HDR displays through a Windows HDR profile. Coalesced (profiles are files Windows installs, so a
    /// slider drag applies at most a few times a second) and run off the UI thread.
    /// </summary>
    private void ApplyHdr(Noxel.Core.Color.ColorSettings applied)
    {
        _hdrLook = applied;
        bool wanted = Settings.HdrColor && Settings.ColorEnabled && AnyHdrDisplay;
        if (!wanted)
        {
            _hdrKey = null;
            bool had = HdrColorService.Active || HdrResults.Count > 0;
            HdrResults = Array.Empty<HdrColorService.DisplayResult>();
            _hdrTimer?.Stop();
            ++_hdrSeq;
            if (HdrColorService.Active) { try { HdrColorService.RemoveAll(); } catch (Exception ex) { Log.Error("HDR profile restore", ex); } }
            if (had) HdrColorChanged?.Invoke();
            return;
        }
        var lut = Lut is { Active: true, Selection: { } sel } ? LutService.Fit(sel, Noxel.Core.Color.Lut.LutBackend.WindowsMhc2) : null;
        if (lut is { Accuracy.Grade: Noxel.Core.Color.Lut.LutGrade.Rejected }) lut = null;
        var key = Noxel.Core.Color.LookCode.Encode(applied) + "|" + (lut is null ? "" : $"{Lut.Selection!.Id}:{lut.Intensity:0.00}") + "|" + HdrSignature();
        if (key == _hdrKey) return;
        _hdrKey = key;
        if (_hdrTimer is null)
        {
            _hdrTimer = Ui.CreateTimer();
            _hdrTimer.IsRepeating = false;
            _hdrTimer.Interval = TimeSpan.FromMilliseconds(250);
        }
        _hdrPending = (applied, lut, Monitors);
        if (_hdrTimer.IsRunning) return;
        _hdrTimer.Tick -= OnHdrTimer;
        _hdrTimer.Tick += OnHdrTimer;
        _hdrTimer.Start();
    }

    private (Noxel.Core.Color.ColorSettings Look, Noxel.Core.Color.Lut.LutApproximation? Lut, IReadOnlyList<MonitorInfo> Displays) _hdrPending;

    private void OnHdrTimer(object? sender, object e)
    {
        var (look, lut, displays) = _hdrPending;
        int seq = ++_hdrSeq;
        Task.Run(() =>
        {
            if (Volatile.Read(ref _hdrSeq) != seq) return;   // turned off or superseded meanwhile
            List<HdrColorService.DisplayResult> r;
            try { r = HdrColorService.Apply(look, lut, displays, () => Volatile.Read(ref _hdrSeq) == seq); }
            catch (Exception ex) { Log.Error("HDR look", ex); r = new() { new("HDR", false, "NOXEL couldn't apply the look in HDR: " + ex.Message) }; }
            Ui.TryEnqueue(() =>
            {
                if (seq != _hdrSeq) return;   // a newer change is on its way
                HdrResults = r;
                if (r.Any(x => !x.Applied)) _hdrKey = null;   // retry on the next change
                HdrColorChanged?.Invoke();
            });
        });
    }

    /// <summary>Turns the HDR look on or off (applies right away when color effects are on).</summary>
    public void SetHdrColor(bool on)
    {
        Settings.HdrColor = on;
        _hdrKey = null;
        if (Settings.ColorEnabled) ApplyColorInternal(report: false); else ApplyHdr(_hdrLook);
        ConfigHistory.Shared.Add(new HistoryEntry { Kind = HistoryKind.ColorOn, Summary = on ? "Look in HDR turned on (Beta)." : "Look in HDR turned off." });
        SaveSoon();
        HdrColorChanged?.Invoke();
        ColorChanged?.Invoke();   // the controls' availability depends on it
    }

    // ======================= Night warmth (blue-light filter) =======================

    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _nightTimer;
    public event Action? NightWarmthChanged;

    /// <summary>How much of the night warmth applies right now (0..1).</summary>
    public double NightFactor => Noxel.Core.Color.NightWarmth.Factor(Settings.NightWarmth, DateTime.Now, TimeZoneInfo.Local.GetUtcOffset(DateTime.Now));

    /// <summary>Plain status for the UI, e.g. "On now (until 07:00)" or "Starts at 21:00".</summary>
    public string NightWarmthStatus
    {
        get
        {
            var s = Settings.NightWarmth;
            if (!s.Enabled) return "Off.";
            var now = DateTime.Now;
            var off = TimeZoneInfo.Local.GetUtcOffset(now);
            if (s.FollowSun && (s.Latitude is null || s.Longitude is null)) return "Enter your latitude and longitude to follow sunset and sunrise.";
            var w = Noxel.Core.Color.NightWarmth.Window(s, now.Date, off);
            if (w is null) return "The sun doesn't set at this location today, so no warmth is added.";
            double f = NightFactor;
            string Hm(TimeSpan t) => DateTime.Today.Add(t).ToString("t");
            var yesterday = Noxel.Core.Color.NightWarmth.Window(s, now.Date.AddDays(-1), off);
            var end = f > 0 && now.TimeOfDay < (yesterday ?? w.Value).End ? (yesterday ?? w.Value).End : w.Value.End;
            string col = Settings.ColorEnabled ? "" : " Color effects are off, so nothing is shown.";
            return (f >= 0.999 ? $"On now, until {Hm(end)}." : f > 0 ? $"Fading ({f:P0}), until {Hm(end)}." : $"Starts at {Hm(w.Value.Start)}, ends at {Hm(w.Value.End)}.") + col;
        }
    }

    public void SetNightWarmth(Noxel.Core.Color.NightWarmthSettings s)
    {
        Settings.NightWarmth = s.Sanitized();
        if (Settings.NightWarmth.Enabled && !Settings.ColorEnabled) SetColorEnabled(true);
        else if (Settings.ColorEnabled) ApplyColorInternal(report: false);
        ScheduleNightWarmth();
        SaveSoon();
        NightWarmthChanged?.Invoke();
    }

    /// <summary>One timer, set for the next change (every minute only while fading). None while the feature is off.</summary>
    private void ScheduleNightWarmth()
    {
        _nightTimer?.Stop();
        if (!Settings.NightWarmth.Enabled) return;
        if (_nightTimer is null)
        {
            _nightTimer = Ui.CreateTimer();
            _nightTimer.IsRepeating = false;
            _nightTimer.Tick += (_, _) =>
            {
                if (Settings.ColorEnabled) ApplyColorInternal(report: false);
                NightWarmthChanged?.Invoke();
                ScheduleNightWarmth();
            };
        }
        var now = DateTime.Now;
        var wait = Noxel.Core.Color.NightWarmth.NextCheck(Settings.NightWarmth, now, TimeZoneInfo.Local.GetUtcOffset(now));
        _nightTimer.Interval = wait < TimeSpan.FromSeconds(30) ? TimeSpan.FromSeconds(30) : wait;
        _nightTimer.Start();
    }

    /// <summary>A Sensitive feature may run now (not blocked, acknowledged).</summary>
    public bool SensitiveAllowed(string featureId) => Safety.WhyBlocked(featureId) is null && !Safety.NeedsAcknowledgment(featureId);

    /// <summary>Everything in the look off, including a Windows LUT profile.</summary>
    private void LookOff()
    {
        Color.EngineLut = null;
        try { LutService.RemoveMhc2(); } catch (Exception ex) { Log.Error("LUT profile restore", ex); }
        _mhc2Key = null;
        _hdrKey = null;
        _hdrTimer?.Stop();
        ++_hdrSeq;
        try { HdrColorService.RemoveAll(); } catch (Exception ex) { Log.Error("HDR profile restore", ex); }
        if (HdrResults.Count > 0) { HdrResults = Array.Empty<HdrColorService.DisplayResult>(); HdrColorChanged?.Invoke(); }
        Color.Disable();
        SetLutState(Settings.WorkingLut, null, false, null);
    }

    /// <summary>
    /// Decides how the working LUT is applied: refused (Gaming Safety Mode, no acknowledgment, can't be reproduced),
    /// Windows MHC2 profile (only after the pipeline check confirmed it works here), or NOXEL's own engines.
    /// </summary>
    private void PrepareLut()
    {
        var sel = Settings.WorkingLut;
        string? reason = null;
        if (sel is null || !sel.Enabled || !Settings.ColorEnabled) reason = "";
        else if (Safety.WhyBlocked(Noxel.Core.Safety.SafetyRegistry.LutApproximation) is { } blocked) reason = blocked;
        else if (Safety.NeedsAcknowledgment(Noxel.Core.Safety.SafetyRegistry.LutApproximation)) reason = "LUT Approximation is waiting for your acknowledgment.";
        // "Show in recordings": matrix only, through NOXEL's engines (the gamma ramp, like a Windows profile, isn't captured).
        bool recordings = sel?.ForRecordings == true;
        bool windows = !recordings && Settings.WindowsLutPipelineWorks == true;
        var fit = reason is null ? LutService.Fit(sel!, windows ? Noxel.Core.Color.Lut.LutBackend.WindowsMhc2 : Noxel.Core.Color.Lut.LutBackend.NoxelEngines,
                                                  curvesAvailable: !recordings && (windows || Color.Capabilities.RampAvailable)) : null;
        if (reason is null && fit is null) reason = "The LUT file is missing from NOXEL's data folder. Import it again.";
        if (reason is null && fit!.Accuracy.Grade == Noxel.Core.Color.Lut.LutGrade.Rejected) reason = fit.Accuracy.Describe();
        if (reason is not null)
        {
            Color.EngineLut = null;
            if (LutService.Mhc2Active) { try { LutService.RemoveMhc2(); } catch (Exception ex) { Log.Error("LUT profile restore", ex); } }
            _mhc2Key = null;
            SetLutState(sel, fit, false, reason.Length == 0 ? null : reason);
            return;
        }
        string? note = null;
        if (windows)
        {
            Color.EngineLut = null;
            var key = $"{sel!.Id}:{(int)Math.Round(sel.Intensity * 100)}";
            if (key != _mhc2Key || (!LutService.Mhc2Active && _mhc2FailedNote is null))
            {
                var problems = LutService.ApplyMhc2(fit!, sel.Name, Monitors);
                _mhc2Key = key;
                if (problems.Count > 0) note = string.Join(" ", problems);
                _mhc2FailedNote = LutService.Mhc2Active ? null : (note ?? "Windows didn't take the LUT color profile. Change the LUT or its strength to try again.");
            }
            else if (!LutService.Mhc2Active) note = _mhc2FailedNote;
        }
        else
        {
            if (LutService.Mhc2Active) { try { LutService.RemoveMhc2(); } catch (Exception ex) { Log.Error("LUT profile restore", ex); } _mhc2Key = null; }
            Color.EngineLut = fit;
            if (!recordings && !Color.Capabilities.RampAvailable) note = "Windows blocks gamma ramps here, so only the matrix part of the LUT is used (the accuracy shown accounts for that).";
        }
        SetLutState(sel, fit, true, note);
    }

    private void SetLutState(Noxel.Core.Color.Lut.LutSelection? sel, Noxel.Core.Color.Lut.LutApproximation? fit, bool active, string? message)
    {
        Lut = new LutState(sel, fit, active, message);
        LutChanged?.Invoke();
    }

    /// <summary>Sets (or clears) the LUT in the working look and re-applies. The caller handles the first-use warning.</summary>
    public void SetWorkingLut(Noxel.Core.Color.Lut.LutSelection? sel)
    {
        Settings.WorkingLut = sel?.Sanitized();
        ActivePresetModified = Settings.ActivePresetId is not null;
        if (Settings.ColorEnabled) ApplyColorInternal(report: true); else PrepareLut();
        ConfigHistory.Shared.Add(new HistoryEntry { Kind = HistoryKind.ColorOn, Summary = sel is null ? "LUT Approximation removed from the look."
            : !sel.Enabled ? $"LUT Approximation off ({sel.Name} kept in the look)."
            : $"LUT Approximation: {sel.Name} at {sel.Intensity:P0}{(sel.ForRecordings ? ", shown in recordings" : "")}." });
        SaveSoon();
        ColorChanged?.Invoke();
    }

    /// <summary>The Windows pipeline check result (from the "did the screen change?" test).</summary>
    public void SetWindowsLutPipeline(bool? works)
    {
        Settings.WindowsLutPipelineWorks = works;
        _mhc2Key = null;
        if (Settings.ColorEnabled) ApplyColorInternal(report: false); else PrepareLut();
        SaveSoon();
    }

    // ======================= Presets =======================

    public Preset? ActivePreset => Settings.ActivePresetId is { } id ? Presets.Find(id) : null;

    public string ActivePresetLabel => ActivePreset is { } p ? (ActivePresetModified ? p.Name + " (edited)" : p.Name) : "No preset";

    private int _presetApplyGen;

    public async Task<bool> ApplyPresetAsync(Guid id, bool fromHotkey = false)
    {
        var p = Presets.Find(id);
        if (p is null) { Raise("Preset", "That preset no longer exists.", NoticeKind.Error); return false; }
        // A newer preset apply (hotkey pressed again while a display change waits) owns the state from then on;
        // this one must not roll its colors back over it.
        int gen = ++_presetApplyGen;

        // 1) Validate the display part before touching anything.
        MonitorInfo? mon = null;
        DisplayMode? target = null;
        if (p.Display is { } d)
        {
            mon = DisplayService.Match(Monitors, p.MonitorId, fallbackToPrimary: p.MonitorId is null);
            if (mon is null)
            {
                Raise(p.Name, $"This preset targets {p.MonitorName ?? "a monitor"} which isn't connected. Nothing was changed.", NoticeKind.Error, fromHotkey);
                return false;
            }
            int w = d.KeepsResolution ? mon.Current.Width : d.Width;
            int h = d.KeepsResolution ? mon.Current.Height : d.Height;
            var g = mon.FindResolution(w, h);
            if (g is null)
            {
                Raise(p.Name, $"{w}×{h} isn't supported by {mon.FriendlyName}. Nothing was changed.", NoticeKind.Error, fromHotkey);
                return false;
            }
            int hz = d.RefreshHz == 0 ? g.MaxRefresh : d.RefreshHz;
            if (!g.RefreshRates.Contains(hz))
            {
                Raise(p.Name, $"{hz} Hz isn't available at {w}×{h} on {mon.FriendlyName} (supported: {string.Join(", ", g.RefreshRates)} Hz). Nothing was changed.", NoticeKind.Error, fromHotkey);
                return false;
            }
            target = new DisplayMode(w, h, hz);
        }

        // 2) Snapshot for rollback, then apply color.
        var prevColor = Settings.WorkingColor;
        var prevLut = Settings.WorkingLut;
        var prevEnabled = Settings.ColorEnabled;
        var prevActive = Settings.ActivePresetId;
        var prevModified = ActivePresetModified;
        ColorApplyResult? colorResult = null;
        if (p.Color is { } c)
        {
            // Under Gaming Safety Mode the sliders show what is applied (the preset file itself is unchanged).
            c = WithoutBlocked(c);
            Settings.WorkingColor = c;
            Settings.WorkingLut = p.Lut;
            // Gaming Safety Mode: the preset's colors are loaded but stay off.
            Settings.ColorEnabled = p.ColorEnabled && ColorBlockedReason is null;
            if (Settings.ColorEnabled) colorResult = ApplyLook(c);
            else LookOff();
        }
        Settings.ActivePresetId = p.Id;
        ActivePresetModified = false;
        ColorChanged?.Invoke();

        // 3) Apply the display mode (confirmation flow unless the mode was confirmed before).
        if (mon is not null && target is { } t && mon.Current != t)
        {
            bool confirm = !Changes.IsKnownGood(mon, t);
            if (confirm && fromHotkey) WindowRequested?.Invoke(WindowRequest.Main);
            var outcome = await Changes.ApplyAsync(mon, t, GpuScaling.DontChange, confirm, note: $"Preset: {p.Name}");
            if (!outcome.Kept && gen != _presetApplyGen) return false;   // superseded by a newer preset
            if (!outcome.Kept)
            {
                Settings.WorkingColor = prevColor;
                Settings.WorkingLut = prevLut;
                Settings.ColorEnabled = prevEnabled;
                Settings.ActivePresetId = prevActive;
                ActivePresetModified = prevModified;
                if (prevEnabled) ApplyLook(prevColor); else LookOff();
                ColorChanged?.Invoke();
                SaveSoon();
                UpdateTray();
                Raise(p.Name, outcome.Message + " The previous colors were restored too.", outcome.Applied ? NoticeKind.Info : NoticeKind.Warning, fromHotkey);
                return false;
            }
        }

        SaveSoon();
        UpdateTray();
        if (colorResult is { Success: false })
            Raise(p.Name, "Applied, with limits: " + string.Join(" ", colorResult.Problems.Distinct()), NoticeKind.Warning, fromHotkey);
        else
            Raise(p.Name, "Preset applied.", NoticeKind.Success, quietWhenHidden: true);
        ConfigHistory.Shared.Add(new HistoryEntry { Kind = HistoryKind.PresetApplied, Summary = $"Applied preset \"{p.Name}\"." });
        return true;
    }

    /// <summary>Captures the current state into a preset (new or existing user preset).</summary>
    public Preset CaptureCurrent(string name, bool includeDisplay, bool includeColor, Guid? existing = null)
    {
        var mon = SelectedMonitor;
        var preset = new Preset
        {
            Name = name,
            Description = "",
            MonitorId = includeDisplay ? mon?.StableId : null,
            MonitorName = includeDisplay ? mon?.FriendlyName : null,
            Display = includeDisplay && mon is not null ? new PresetDisplay { Width = mon.Current.Width, Height = mon.Current.Height, RefreshHz = mon.Current.RefreshHz } : null,
            Color = includeColor ? Settings.WorkingColor : null,
            Lut = includeColor ? Settings.WorkingLut : null,   // the LUT is part of the look
            ColorEnabled = Settings.ColorEnabled,
        };
        if (existing is { } id && Presets.Find(id) is { IsBuiltIn: false } old)
        {
            var updated = Presets.Update(old with
            {
                MonitorId = preset.MonitorId ?? old.MonitorId, MonitorName = preset.MonitorName ?? old.MonitorName,
                Display = includeDisplay ? preset.Display : old.Display,
                Color = includeColor ? preset.Color : old.Color, Lut = includeColor ? preset.Lut : old.Lut, ColorEnabled = preset.ColorEnabled,
            });
            Settings.ActivePresetId = updated.Id;
            ActivePresetModified = false;
            SaveSoon();
            return updated;
        }
        var added = Presets.Add(preset);
        Settings.ActivePresetId = added.Id;
        ActivePresetModified = false;
        SaveSoon();
        return added;
    }

    // ======================= Display =======================

    public DisplayMode? ResolveStored(MonitorInfo m, StoredMode? stored)
    {
        if (stored is null) return null;
        var g = m.FindResolution(stored.Width, stored.Height);
        if (g is null) return null;
        int hz = stored.RefreshHz == 0 ? g.MaxRefresh : stored.RefreshHz;
        return g.RefreshRates.Contains(hz) ? new DisplayMode(g.Width, g.Height, hz) : new DisplayMode(g.Width, g.Height, g.MaxRefresh);
    }

    public DisplayMode? NativeFor(MonitorInfo m) => ResolveStored(m, Settings.NativeMode) ?? m.NativeMode;
    public DisplayMode? StretchedFor(MonitorInfo m) => ResolveStored(m, Settings.StretchedMode);

    public async Task<DisplayOutcome> ApplyModeAsync(MonitorInfo m, DisplayMode mode, GpuScaling scaling = GpuScaling.DontChange, bool forceConfirm = true)
    {
        bool confirm = forceConfirm || !Changes.IsKnownGood(m, mode);
        var outcome = await Changes.ApplyAsync(m, mode, scaling, confirm);
        RefreshMonitors();
        if (outcome.Kept && Settings.ColorEnabled) Color.Reapply();
        Raise(m.FriendlyName, outcome.Message, outcome.Kept ? NoticeKind.Success : outcome.Applied ? NoticeKind.Info : NoticeKind.Warning, quietWhenHidden: outcome.Kept);
        return outcome;
    }

    /// <summary>Turns a display, with the keep-or-go-back countdown.</summary>
    public async Task<DisplayOutcome> ApplyOrientationAsync(MonitorInfo m, DisplayOrientation orientation)
    {
        var outcome = await Changes.ApplyOrientationAsync(m, orientation);
        RefreshMonitors();
        if (outcome.Kept && Settings.ColorEnabled) Color.Reapply();
        Raise(m.FriendlyName, outcome.Message, outcome.Kept ? NoticeKind.Success : outcome.Applied ? NoticeKind.Info : NoticeKind.Warning, quietWhenHidden: outcome.Kept);
        return outcome;
    }

    public async Task ToggleNativeStretchedAsync(bool fromHotkey = false)
    {
        var m = ToggleMonitor;
        if (m is null) { Raise("Native / stretched", "No active monitor found.", NoticeKind.Error, fromHotkey); return; }
        var native = NativeFor(m);
        var stretched = StretchedFor(m);
        if (native is null || stretched is null)
        {
            Raise("Native / stretched", "Choose a stretched resolution first (Display ▸ Native / stretched).", NoticeKind.Warning, fromHotkey);
            if (fromHotkey) WindowRequested?.Invoke(WindowRequest.Main);
            return;
        }
        bool toNative = m.Current.SameResolution(stretched.Value);
        var target = toNative ? native.Value : stretched.Value;
        var scaling = toNative ? GpuScaling.DontChange : Settings.StretchedScaling;
        bool confirm = !Changes.IsKnownGood(m, target);
        if (confirm && fromHotkey) WindowRequested?.Invoke(WindowRequest.Main);
        await ApplyModeAsync(m, target, scaling, forceConfirm: confirm);
    }

    public async Task SwitchToNativeAsync()
    {
        var m = ToggleMonitor;
        if (m is null || NativeFor(m) is not { } n) { Raise("Native resolution", "The native resolution isn't known for this monitor.", NoticeKind.Warning); return; }
        await ApplyModeAsync(m, n, GpuScaling.DontChange, forceConfirm: !Changes.IsKnownGood(m, n));
    }

    public async Task SwitchToStretchedAsync()
    {
        var m = ToggleMonitor;
        if (m is null || StretchedFor(m) is not { } s) { Raise("Stretched resolution", "Choose a stretched resolution first (Display ▸ Native / stretched).", NoticeKind.Warning); return; }
        await ApplyModeAsync(m, s, Settings.StretchedScaling, forceConfirm: !Changes.IsKnownGood(m, s));
    }

    /// <summary>Turns color effects off and returns the monitor to its native mode (with confirmation).</summary>
    public async Task RestoreDefaultsAsync(MonitorInfo? m)
    {
        SetColorEnabled(false);
        Settings.ActivePresetId = BuiltInPresets.OriginalId;
        Settings.WorkingColor = ColorSettings.Default;
        ActivePresetModified = false;
        ColorChanged?.Invoke();
        SaveSoon();
        m ??= SelectedMonitor;
        if (m?.NativeMode is { } n && m.Current != n)
            await ApplyModeAsync(m, n, GpuScaling.DontChange, forceConfirm: true);
        else
            Raise("Defaults restored", "Color effects are off and the display is already at its native mode.", NoticeKind.Success);
    }

    // ======================= Hotkeys & tray =======================

    private async Task OnHotkeyAsync(HotkeyAction a)
    {
        switch (a)
        {
            case HotkeyAction.ToggleNativeStretched: await ToggleNativeStretchedAsync(fromHotkey: true); break;
            case HotkeyAction.ToggleColor: ToggleColor(); break;
            case HotkeyAction.Favorite1: await ApplyFavoriteAsync(0); break;
            case HotkeyAction.Favorite2: await ApplyFavoriteAsync(1); break;
            case HotkeyAction.ShowWindow: WindowRequested?.Invoke(WindowRequest.Main); break;
            case HotkeyAction.NextPreset: await StepPresetAsync(1, fromHotkey: true); break;
            case HotkeyAction.PreviousPreset: await StepPresetAsync(-1, fromHotkey: true); break;
            case HotkeyAction.EmergencyReset: break;   // handled off the UI thread (see the ActionPressed hook)
        }
    }

    private async Task ApplyFavoriteAsync(int index)
    {
        var fav = Presets.Favorites.ElementAtOrDefault(index);
        if (fav is null) { Raise("Favorites", $"There's no favorite preset #{index + 1}. Star a preset to add it.", NoticeKind.Warning, fromHotkey: true); return; }
        await ApplyPresetAsync(fav.Id, fromHotkey: true);
    }

    private void OnTrayCommand(int id)
    {
        switch (id)
        {
            case TrayOpen: WindowRequested?.Invoke(WindowRequest.Main); break;
            case TrayCompact: WindowRequested?.Invoke(WindowRequest.Compact); break;
            case TrayToggleColor: ToggleColor(); break;
            case TrayNative: _ = SwitchToNativeAsync(); break;
            case TrayStretched: _ = SwitchToStretchedAsync(); break;
            case TraySettings: WindowRequested?.Invoke(WindowRequest.Settings); break;
            case TrayExit: ExitRequested?.Invoke(); break;
            default:
                if (_trayPresetIds.TryGetValue(id, out var pid)) _ = ApplyPresetAsync(pid);
                break;
        }
    }

    /// <summary>Rebuilds the tray menu snapshot and tooltip (UI thread).</summary>
    public void UpdateTray()
    {
        if (Host is null) return;
        var m = ToggleMonitor;
        var items = new List<TrayMenuItem>
        {
            new(TrayOpen, "&Open NOXEL", IsDefault: true, AccessKey: true),
            new(TrayCompact, "&Compact view", AccessKey: true),
            TrayMenuItem.Separator,
            new(0, $"Preset: {ActivePresetLabel}", Enabled: false),
        };
        if (ActiveGame is { } game) items.Add(new TrayMenuItem(0, $"{game.Name} is running", Enabled: false));
        _trayPresetIds.Clear();
        var favs = new List<TrayMenuItem>();
        int i = 0;
        foreach (var f in Presets.Favorites.Take(12))
        {
            int id = TrayPresetBase + i++;
            _trayPresetIds[id] = f.Id;
            favs.Add(new TrayMenuItem(id, f.Name, Checked: f.Id == Settings.ActivePresetId));
        }
        items.Add(new TrayMenuItem(0, "&Favorite presets", Enabled: favs.Count > 0, Children: favs.Count > 0 ? favs : null, AccessKey: true));
        items.Add(new TrayMenuItem(TrayToggleColor, "Co&lor effects", Checked: Settings.ColorEnabled, AccessKey: true));
        items.Add(TrayMenuItem.Separator);
        var native = m is null ? null : NativeFor(m);
        var stretched = m is null ? null : StretchedFor(m);
        items.Add(new TrayMenuItem(TrayNative, native is { } n ? $"&Native resolution ({n.Width}×{n.Height})" : "&Native resolution", Enabled: native is not null, Checked: m is not null && native is { } nn && m.Current.SameResolution(nn), AccessKey: true));
        items.Add(new TrayMenuItem(TrayStretched, stretched is { } s ? $"S&tretched resolution ({s.Width}×{s.Height})" : "S&tretched resolution (not set)", Enabled: stretched is not null, Checked: m is not null && stretched is { } ss && m.Current.SameResolution(ss), AccessKey: true));
        items.Add(TrayMenuItem.Separator);
        items.Add(new TrayMenuItem(TraySettings, "&Settings", AccessKey: true));
        items.Add(new TrayMenuItem(TrayExit, "E&xit NOXEL", AccessKey: true));
        _traySnapshot = items;

        var tip = $"NOXEL · {ActivePresetLabel}";
        if (ActiveGame is { } g) tip += $" · {g.Name}";
        if (m is not null) tip += $"\n{m.Current.Width}×{m.Current.Height} · {m.CurrentRefreshText}";
        tip += Settings.ColorEnabled ? " · Color on" : " · Color off";
        Host.SetTrayTooltip(tip);
    }

    // ======================= Notices & persistence =======================

    /// <summary>
    /// A feature was blocked (Gaming Safety Mode or a game's rules): a warning that says where to turn it on. Shown on
    /// every attempt; repeated attempts replace the same card instead of stacking, and it stays up like other warnings.
    /// </summary>
    private readonly Dictionary<string, long> _blockedShownAt = new();

    public void RaiseBlocked(string featureId, string why)
    {
        // A slider drag hits the limit many times a second: the card is still up, so don't rebuild it on every tick.
        var now = Environment.TickCount64;
        if (_blockedShownAt.TryGetValue(featureId, out var at) && now - at < 2000) return;
        _blockedShownAt[featureId] = now;
        var name = Noxel.Core.Safety.SafetyRegistry.Find(featureId)?.Name ?? "This feature";
        RaiseNotice(new Notice($"{name} is blocked", why, NoticeKind.Warning) { Key = "safety-blocked:" + featureId });
    }

    public void Raise(string title, string message, NoticeKind kind, bool fromHotkey = false, bool quietWhenHidden = false)
    {
        Log.Info($"[{kind}] {title}: {message}");
        NoticeRaised?.Invoke(new Notice(title, message, kind));
        if (fromHotkey && !quietWhenHidden && kind is NoticeKind.Error or NoticeKind.Warning && App.IsMainWindowHidden)
            Host?.ShowBalloon(title, message);
    }

    public void SaveSoon() => Debounce(ref _saveTimer, TimeSpan.FromMilliseconds(700), SaveNow);

    public void SaveNow()
    {
        try { SettingsStore.Save(); }
        catch (Exception ex) { Raise("Settings", "Couldn't save settings: " + ex.Message, NoticeKind.Error); }
    }

    private void Debounce(ref DispatcherQueueTimer? timer, TimeSpan delay, Action action)
    {
        if (timer is null)
        {
            timer = Ui.CreateTimer();
            timer.IsRepeating = false;
        }
        var t = timer;
        t.Stop();
        t.Interval = delay;
        t.Tick -= OnDebounceTick;
        _debounceActions[t] = action;
        t.Tick += OnDebounceTick;
        t.Start();
    }

    private readonly Dictionary<DispatcherQueueTimer, Action> _debounceActions = new();

    private void OnDebounceTick(DispatcherQueueTimer sender, object args)
    {
        sender.Stop();
        if (_debounceActions.TryGetValue(sender, out var a))
        {
            try { a(); } catch (Exception ex) { Log.Error("Deferred action", ex); }
        }
    }

    // ======================= Shutdown =======================

    /// <summary>Explicit exit: revert unconfirmed display changes, restore colors, release hotkeys and the tray icon.</summary>
    public void Shutdown()
    {
        try { Updates?.Stop(); } catch { }
        if (_shutDown) return;
        _shutDown = true;
        try { _foreground?.Dispose(); } catch (Exception ex) { Log.Error("Game profiles on exit", ex); }
        try { Changes?.RevertPendingOnExit(); } catch (Exception ex) { Log.Error("Revert on exit", ex); }
        try { LutService.RemoveMhc2(); } catch (Exception ex) { Log.Error("LUT profile restore on exit", ex); }
        try { HdrColorService.RemoveAll(); } catch (Exception ex) { Log.Error("HDR profile restore on exit", ex); }
        try { Color?.Shutdown(); } catch (Exception ex) { Log.Error("Color restore on exit", ex); }
        _saveTimer?.Stop();
        SaveNow();
        try { Host?.Dispose(); } catch (Exception ex) { Log.Error("Host dispose", ex); }
    }

    /// <summary>Best effort from a crash handler (any thread).</summary>
    /// <summary>Crash path: colors back, and an unconfirmed display change reverted, before the process ends.</summary>
    public void EmergencyRestore()
    {
        try { Changes?.EmergencyRevert(); } catch { }
        try { LutService.RemoveMhc2(); } catch { }
        try { HdrColorService.RemoveAll(); } catch { }
        try { Color?.Shutdown(); } catch { }
    }

    /// <summary>Started in safe mode (repeated unexpected exits, or --safe-mode).</summary>
    public bool SafeMode { get; set; }

    private int _resetting;
    /// <summary>
    /// Emergency reset (hotkey, desktop shortcut, Settings button). Runs on a background thread and touches the UI only
    /// through the dispatcher, so it works when the window is unresponsive. Only returns to the last confirmed state.
    /// </summary>
    public void EmergencyResetNow(string source)
    {
        if (Interlocked.Exchange(ref _resetting, 1) == 1) return;
        try
        {
            Log.Warn($"Emergency reset ({source})");
            bool reverted = false; int modes = 0;
            try { reverted = Changes?.EmergencyRevert() == true; } catch (Exception ex) { Log.Error("Emergency: pending change", ex); }
            try { modes = EmergencyReset.RestoreSavedModes(Display); } catch (Exception ex) { Log.Error("Emergency: saved modes", ex); }
            try { MonitorControlService.RecoverPendingLayout(); } catch (Exception ex) { Log.Error("Emergency: layout", ex); }
            try { HdrService.RecoverPending(); } catch (Exception ex) { Log.Error("Emergency: HDR", ex); }
            // Colors: vibrance and ramps restore on this thread; the matrix needs the host thread, so cap the wait.
            try { LutService.RemoveMhc2(); } catch (Exception ex) { Log.Error("Emergency: LUT profile", ex); }
            try { HdrColorService.RemoveAll(); } catch (Exception ex) { Log.Error("Emergency: HDR profile", ex); }
            try { if (Color is { } c) { c.EngineLut = null; Task.Run(c.Disable).Wait(TimeSpan.FromSeconds(4)); } } catch (Exception ex) { Log.Error("Emergency: colors", ex); }
            var summary = "Colors back to original" + (reverted ? ", the unconfirmed display change reverted" : "") + (modes > 0 ? $", {modes} display{(modes == 1 ? "" : "s")} back to the saved mode" : "") + ".";
            ConfigHistory.Shared.Add(new HistoryEntry { Kind = HistoryKind.EmergencyReset, Summary = $"Emergency reset ({source}): {summary}" });
            Ui.TryEnqueue(() =>
            {
                Settings.ColorEnabled = false;
                // Forget what was installed, so turning effects back on reinstalls the LUT/HDR profiles.
                _mhc2Key = null;
                _hdrKey = null;
                _hdrTimer?.Stop();
                ++_hdrSeq;
                if (HdrResults.Count > 0) { HdrResults = Array.Empty<HdrColorService.DisplayResult>(); HdrColorChanged?.Invoke(); }
                SetLutState(Settings.WorkingLut, null, false, null);
                SaveSoon();
                RefreshMonitors();
                UpdateTray();
                ColorChanged?.Invoke();
                Raise("Emergency reset", summary, NoticeKind.Warning);
            });
        }
        finally { Interlocked.Exchange(ref _resetting, 0); }
    }
}
