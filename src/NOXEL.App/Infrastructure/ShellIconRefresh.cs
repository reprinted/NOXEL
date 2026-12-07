// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 reprinted

using System.Diagnostics;
using System.Runtime.InteropServices;
using Noxel.Core.Infrastructure;

namespace Noxel.App.Infrastructure;

/// <summary>
/// After an update, Windows can keep showing NOXEL's previous icon on the taskbar: pinned shortcuts and the shell
/// icon cache hold their own copy. On the first launch after an update this asks the shell to reload NOXEL's icons:
/// change notifications for the exe and its shortcuts, then Windows' own icon-cache refresh (ie4uinit -show).
/// It runs once, in the background, with no window. Windows may still keep a pinned icon until the next sign-in.
/// </summary>
public static class ShellIconRefresh
{
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern void SHChangeNotify(int eventId, uint flags, string? item1, IntPtr item2);
    [DllImport("shell32.dll")]
    private static extern void SHChangeNotify(int eventId, uint flags, IntPtr item1, IntPtr item2);

    private const int SHCNE_UPDATEITEM = 0x00002000;
    private const int SHCNE_ASSOCCHANGED = 0x08000000;
    private const uint SHCNF_IDLIST = 0x0000;
    private const uint SHCNF_PATHW = 0x0005;
    private const uint SHCNF_FLUSHNOWAIT = 0x3000;

    public static void RunInBackground() => Task.Run(Run);

    private static void Run()
    {
        try
        {
            foreach (var path in Targets())
                SHChangeNotify(SHCNE_UPDATEITEM, SHCNF_PATHW | SHCNF_FLUSHNOWAIT, path, IntPtr.Zero);
            SHChangeNotify(SHCNE_ASSOCCHANGED, SHCNF_IDLIST | SHCNF_FLUSHNOWAIT, IntPtr.Zero, IntPtr.Zero);

            var tool = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "ie4uinit.exe");
            if (File.Exists(tool))
            {
                using var p = Process.Start(new ProcessStartInfo(tool, "-show") { UseShellExecute = false, CreateNoWindow = true });
                p?.WaitForExit(10_000);
            }
            Log.Info("Shell icons refreshed after update.");
        }
        catch (Exception ex) { Log.Error("Shell icon refresh", ex); } // cosmetic only
    }

    /// <summary>The exe and NOXEL's shortcuts: taskbar pin, Start menu and desktop.</summary>
    private static IEnumerable<string> Targets()
    {
        if (Environment.ProcessPath is { } exe) yield return exe;
        var roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var folders = new[]
        {
            Path.Combine(roaming, "Microsoft", "Internet Explorer", "Quick Launch", "User Pinned", "TaskBar"),
            Environment.GetFolderPath(Environment.SpecialFolder.Programs),
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
        };
        foreach (var dir in folders)
        {
            if (!Directory.Exists(dir)) continue;
            foreach (var lnk in Directory.EnumerateFiles(dir, "NOXEL*.lnk")) yield return lnk;
        }
    }
}
