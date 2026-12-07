// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 reprinted

namespace Noxel.Core.Community;

/// <summary>
/// Official community links, kept in one place. NOXEL never connects to these itself: the app only hands the address
/// to the default browser when the user clicks a link. GitHub stays the official download and source code platform.
/// </summary>
public static class CommunityLinks
{
    /// <summary>The official NOXEL Telegram channel (confirmed by the owner, 2026-12-07).</summary>
    public const string TelegramChannel = "https://t.me/noxelhome";
    public const string TelegramHandle = "@noxelhome";

    /// <summary>What the channel is for, shown next to the links.</summary>
    public static readonly IReadOnlyList<string> TelegramTopics = new[]
    {
        "Development logs",
        "Upcoming feature previews",
        "Performance benchmarks",
        "Community polls",
        "Release announcements",
        "Early UI previews",
    };
}
