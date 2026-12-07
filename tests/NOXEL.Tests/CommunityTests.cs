// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 reprinted

using Noxel.Core.Community;
using Noxel.Core.Infrastructure;
using Noxel.Core.Settings;
using Xunit;

namespace Noxel.Tests;

public class CommunityLinkTests
{
    [Fact]
    public void TelegramChannel_IsTheOfficialHttpsAddress()
    {
        var uri = new Uri(CommunityLinks.TelegramChannel);
        Assert.Equal("https", uri.Scheme);
        Assert.Equal("t.me", uri.Host);
        Assert.Equal("/noxelhome", uri.AbsolutePath);
        Assert.Equal("@noxelhome", CommunityLinks.TelegramHandle);
    }

    [Fact]
    public void CommunityCard_IsShownByDefault() => Assert.False(new AppSettings().CommunityCardDismissed);
}

[Collection("AppPaths")]
public class CommunityCardPersistenceTests
{
    [Fact]
    public void Dismissal_SurvivesARestart()
    {
        using var d = new TempDataDir();
        var first = new SettingsStore(AppPaths.Settings);
        first.Load();
        first.Current.CommunityCardDismissed = true;
        first.Save();

        var second = new SettingsStore(AppPaths.Settings);
        second.Load();
        Assert.True(second.Current.CommunityCardDismissed);
        Assert.Null(second.MigratedFrom);   // a new field, not a schema change: no upgrade or backup
    }
}
