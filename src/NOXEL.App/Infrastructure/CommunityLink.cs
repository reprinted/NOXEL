// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 reprinted

using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using Noxel.App.Services;
using Noxel.Core.Community;
using Noxel.Core.Infrastructure;

namespace Noxel.App.Infrastructure;

/// <summary>
/// The Telegram channel link and its icon. Opening it only hands the address to the default browser, on a click:
/// NOXEL makes no connection of its own, embeds no browser and keeps no record of the click.
/// </summary>
internal static class CommunityLink
{
    // Telegram's mark (circle with a paper plane), on a 24-unit grid. Path data from Simple Icons (CC0).
    private const string TelegramPath =
        "M11.944 0A12 12 0 0 0 0 12a12 12 0 0 0 12 12 12 12 0 0 0 12-12A12 12 0 0 0 12 0a12 12 0 0 0-.056 0zm4.962 7.224c.1-.002.321.023.465.14a.506.506 0 0 1 .171.325c.016.093.036.306.02.472-.18 1.898-.962 6.502-1.36 8.627-.168.9-.499 1.201-.82 1.23-.696.065-1.225-.46-1.9-.902-1.056-.693-1.653-1.124-2.678-1.8-1.185-.78-.417-1.21.258-1.91.177-.184 3.247-2.977 3.307-3.23.007-.032.014-.15-.056-.212s-.174-.041-.249-.024c-.106.024-1.793 1.14-5.061 3.345-.48.33-.913.49-1.302.48-.428-.008-1.252-.241-1.865-.44-.752-.245-1.349-.374-1.297-.789.027-.216.325-.437.893-.663 3.498-1.524 5.83-2.529 6.998-3.014 3.332-1.386 4.025-1.627 4.476-1.635z";

    /// <summary>A new Telegram icon of <paramref name="size"/> device-independent pixels (a geometry can't be shared).</summary>
    public static PathIcon Icon(double size)
    {
        var g = (Geometry)XamlBindingHelper.ConvertValue(typeof(Geometry), TelegramPath);
        g.Transform = new ScaleTransform { ScaleX = size / 24, ScaleY = size / 24 };
        return new PathIcon { Data = g, Width = size, Height = size };
    }

    private static long _lastOpen = long.MinValue / 2;

    public static string TopicsText => string.Join(" · ", CommunityLinks.TelegramTopics);

    /// <summary>Opens the channel in the default browser. Only call from a user's click.</summary>
    public static async void OpenTelegram()
    {
        // One click, one tab: NavigationView can report a footer item invoked twice for a single click.
        var now = Environment.TickCount64;
        if (now - _lastOpen < 1000) return;
        _lastOpen = now;
        var uri = new Uri(CommunityLinks.TelegramChannel);
#if DEBUG
        // Design checks record the launch instead of opening a browser.
        if (Environment.GetEnvironmentVariable("NOXEL_TEST_LOG_LAUNCH") is { Length: > 0 } log)
        {
            try { File.AppendAllText(log, $"{DateTime.Now:O} {uri}{Environment.NewLine}"); } catch { }
            return;
        }
#endif
        try
        {
            if (!await global::Windows.System.Launcher.LaunchUriAsync(uri))
                App.Controller?.RaiseNotice(new Notice("Couldn't open the browser", $"Open {CommunityLinks.TelegramChannel} yourself.", NoticeKind.Warning));
        }
        catch (Exception ex)
        {
            Log.Warn($"Telegram link: {ex.Message}");
        }
    }
}
