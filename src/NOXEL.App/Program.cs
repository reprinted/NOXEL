// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 reprinted

using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Noxel.Core.Infrastructure;
using Noxel.Windows.SystemIntegration;

namespace Noxel.App;

public static class Program
{
    internal static SingleInstance? Instance { get; private set; }
    internal static string[] Args { get; private set; } = Array.Empty<string>();

    [STAThread]
    private static int Main(string[] args)
    {
        Args = args;
        // Testing only: keep a throwaway copy's settings, presets and downloads apart from the real ones.
        var testScope = "";
#if NOXEL_LIVE_PREVIEW
        // The fixed local preview EXE works by double-click, without an environment-variable launcher.
        AppPaths.Root = Path.Combine(Path.GetDirectoryName(Environment.ProcessPath!)!, "data");
        testScope = ".live-preview";
#else
        if (Environment.GetEnvironmentVariable("NOXEL_TEST_DATA_DIR") is { Length: > 0 } testData && Path.IsPathFullyQualified(testData))
        {
            AppPaths.Root = testData;
            testScope = ".test";
        }
        // Portable edition: a "NOXEL-data" folder next to NOXEL.exe keeps settings beside the app.
        else if (Path.GetDirectoryName(Environment.ProcessPath) is { } exeDir) AppPaths.UsePortableDataIfPresent(exeDir);
#endif
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            if (e.ExceptionObject is Exception ex) Log.Crash("Unhandled exception", ex);
            App.EmergencyRestore();
        };

        // Second launch: hand focus to the running instance instead of starting another tray process.
        // Portable update helper mode: this is the new, verified NOXEL.exe replacing the old one. No UI, no instance lock.
        if (args.Any(a => a.Equals("--apply-portable-update", StringComparison.OrdinalIgnoreCase)))
            return Services.PortableUpdater.Run(args);
        // Display-change watchdog (started only during a "Keep these settings?" countdown). No UI, no instance lock.
        if (args.Length > 0 && args[0] == Services.DisplayChangeManager.WatchdogSwitch)
            return Services.DisplayChangeManager.RunWatchdog(args);
        // Emergency reset from a shortcut or the command line: ask the running NOXEL, or restore directly.
        if (args.Any(a => a.Equals(Services.EmergencyReset.Switch, StringComparison.OrdinalIgnoreCase)))
            return Services.EmergencyReset.RunFromCommandLine(testScope);
        // Monitor Control helper (started elevated only when the user enables/disables a monitor device). No UI.
        if (Services.MonitorControlService.IsHelperInvocation(args))
            return Services.MonitorControlService.RunHelper(args);

        // Restart (after a backup restore or a portable-mode change): wait for the previous NOXEL to exit first.
        int ra = Array.FindIndex(args, a => a.Equals("--restart-after", StringComparison.OrdinalIgnoreCase));
        if (ra >= 0 && ra + 1 < args.Length && int.TryParse(args[ra + 1], out var oldPid))
        {
            try { using var old = System.Diagnostics.Process.GetProcessById(oldPid); old.WaitForExit(15000); } catch { }
        }
#if !NOXEL_LIVE_PREVIEW
        if (Path.GetDirectoryName(Environment.ProcessPath) is { } dir) AppPaths.RetireDisabledPortableFolder(dir);
#endif

        Instance = new SingleInstance(testScope);
        if (!Instance.IsFirst)
        {
            Infrastructure.WindowHelper.AllowAnyForeground();
            Instance.SignalFirstInstance();
            Instance.Dispose();
            return 0;
        }

        WinRT.ComWrappersSupport.InitializeComWrappers();
        Application.Start(p =>
        {
            var ctx = new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread());
            SynchronizationContext.SetSynchronizationContext(ctx);
            _ = new App();
        });
        Instance.Dispose();
        return 0;
    }
}
