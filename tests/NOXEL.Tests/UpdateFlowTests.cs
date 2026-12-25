// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 reprinted

using System.Net;
using System.Net.Sockets;
using Noxel.Core.Updates;
using Xunit;

namespace Noxel.Tests;

/// <summary>The in-app update flow: retries, resume, messages, check timing, progress and unfinished installs.</summary>
public class UpdateFlowTests
{
    [Fact]
    public void Retries_WaitLonger_ThenStop()
    {
        Assert.Equal(TimeSpan.Zero, UpdateFlow.DelayBefore(1));
        Assert.True(UpdateFlow.DelayBefore(2) < UpdateFlow.DelayBefore(3));
        Assert.True(UpdateFlow.DelayBefore(3) < UpdateFlow.DelayBefore(UpdateFlow.MaxAttempts));
        Assert.Null(UpdateFlow.DelayBefore(UpdateFlow.MaxAttempts + 1));
    }

    [Theory]
    [InlineData(0, 1000, 0)]
    [InlineData(400, 1000, 400)]
    [InlineData(1000, 1000, 0)]   // complete or bigger: start over and verify from scratch
    [InlineData(1200, 1000, 0)]
    public void Resume_ContinuesOnlyFromAPartialFile(long partial, long size, long expected) =>
        Assert.Equal(expected, UpdateFlow.ResumeFrom(partial, size));

    [Fact]
    public void Resume_NeedsAPartialAnswerAtTheRightPlace()
    {
        Assert.True(UpdateFlow.ContinuesAt(HttpStatusCode.PartialContent, 400, 1000, 400, 1000));
        Assert.True(UpdateFlow.ContinuesAt(HttpStatusCode.PartialContent, 400, null, 400, 1000));
        Assert.False(UpdateFlow.ContinuesAt(HttpStatusCode.OK, null, null, 400, 1000));               // whole file sent
        Assert.False(UpdateFlow.ContinuesAt(HttpStatusCode.PartialContent, 0, 1000, 400, 1000));     // wrong place
        Assert.False(UpdateFlow.ContinuesAt(HttpStatusCode.PartialContent, 400, 999, 400, 1000));    // a different file
    }

    public static IEnumerable<object[]> Transient() => new[]
    {
        new object[] { new TimeoutException() },
        new object[] { new HttpRequestException("reset", new SocketException((int)SocketError.ConnectionReset)) },
        new object[] { new HttpRequestException("busy", null, HttpStatusCode.ServiceUnavailable) },
        new object[] { new HttpRequestException("slow down", null, HttpStatusCode.TooManyRequests) },
        new object[] { new IOException("dropped", new SocketException((int)SocketError.ConnectionAborted)) },
        new object[] { new TaskCanceledException("slow", new TimeoutException()) },
    };

    public static IEnumerable<object[]> NotTransient() => new[]
    {
        new object[] { new HttpRequestException("gone", null, HttpStatusCode.NotFound) },
        new object[] { new HttpRequestException("denied", null, HttpStatusCode.Forbidden) },
        new object[] { new IOException("disk full") { HResult = unchecked((int)0x80070070) } },
        new object[] { new UnauthorizedAccessException() },
        new object[] { new InvalidOperationException() },
    };

    [Theory, MemberData(nameof(Transient))]
    public void DroppedConnections_AreRetried(Exception ex) => Assert.True(UpdateFlow.IsTransient(ex));

    [Theory, MemberData(nameof(NotTransient))]
    public void RealFailures_AreNotRetried(Exception ex) => Assert.False(UpdateFlow.IsTransient(ex));

    [Fact]
    public void Messages_AreInPlainWords()
    {
        Assert.Contains("offline", UpdateFlow.Describe(new HttpRequestException("x", new SocketException((int)SocketError.HostNotFound))));
        Assert.Contains("disk space", UpdateFlow.Describe(new IOException("x") { HResult = unchecked((int)0x80070070) }));
        Assert.Contains("limiting", UpdateFlow.Describe(new HttpRequestException("x", null, HttpStatusCode.TooManyRequests)));
        Assert.Contains("isn't on GitHub", UpdateFlow.Describe(new HttpRequestException("x", null, HttpStatusCode.NotFound)));
        Assert.Contains("stopped", UpdateFlow.Describe(new TimeoutException()));
        Assert.Contains("dropped", UpdateFlow.Describe(new IOException("x", new SocketException((int)SocketError.ConnectionReset))));
        foreach (var ex in Transient().Concat(NotTransient()).Select(o => (Exception)o[0]))
            Assert.DoesNotContain("Exception", UpdateFlow.Describe(ex));
    }

    [Theory]
    [InlineData(UpdateCheckStatus.Offline, 1)]
    [InlineData(UpdateCheckStatus.Error, 1)]
    [InlineData(UpdateCheckStatus.UpToDate, 24)]
    [InlineData(UpdateCheckStatus.UpdateAvailable, 24)]
    public void Offline_ChecksAgainSooner(UpdateCheckStatus status, int hours) =>
        Assert.Equal(TimeSpan.FromHours(hours), UpdateFlow.NextCheckAfter(status));

    [Fact]
    public void UpdateNow_LooksAgainUnlessItJustDid()
    {
        var now = new DateTimeOffset(2026, 12, 25, 7, 0, 0, TimeSpan.Zero);
        Assert.True(UpdateFlow.ShouldLookAgain(null, now));
        Assert.True(UpdateFlow.ShouldLookAgain(now.AddHours(-3), now));
        Assert.False(UpdateFlow.ShouldLookAgain(now.AddMinutes(-1), now));
        Assert.True(UpdateFlow.ShouldLookAgain(now.AddDays(1), now));   // clock moved back: look again
    }

    [Fact]
    public void Progress_SaysHowMuchAndHowLong()
    {
        var mb = 1048576L;
        Assert.Equal("10.0 MB of 40.0 MB · 25% · 2.0 MB/s · about 15 s left", UpdateFlow.Progress(10 * mb, 40 * mb, 2.0 * mb));
        Assert.Equal("10.0 MB of 40.0 MB · 25%", UpdateFlow.Progress(10 * mb, 40 * mb, 0));
        Assert.Equal("about 2 min left", UpdateFlow.TimeLeft(90 * mb, 1.0 * mb));
        Assert.Null(UpdateFlow.TimeLeft(0, 1.0 * mb));
    }

    [Fact]
    public void RetryMessage_SaysTheDownloadIsKept()
    {
        var m = UpdateFlow.RetryMessage(2, TimeSpan.FromSeconds(3));
        Assert.Contains("3 s", m);
        Assert.Contains($"attempt 2 of {UpdateFlow.MaxAttempts}", m);
        Assert.Contains("kept", m);
    }

    [Fact]
    public void InstallAttempt_RoundTrips()
    {
        var a = new InstallAttempt("1.3.1", "Installed", new DateTimeOffset(2026, 12, 25, 6, 0, 0, TimeSpan.Zero));
        Assert.Equal(a, InstallAttempt.FromJson(a.ToJson()));
        Assert.Null(InstallAttempt.FromJson("not json"));
        Assert.Null(InstallAttempt.FromJson(""));
    }

    [Fact]
    public void InstallAttempt_ToldApartByTheVersionNowRunning()
    {
        var at = new DateTimeOffset(2026, 12, 25, 6, 0, 0, TimeSpan.Zero);
        var a = new InstallAttempt("1.3.1", "Installed", at);
        SemVer.TryParse("1.3.1", out var same);
        SemVer.TryParse("1.4.0", out var newer);
        SemVer.TryParse("1.3.0", out var older);
        Assert.Equal(InstallAttempt.Outcome.Finished, a.Evaluate(same, at.AddMinutes(1)));
        Assert.Equal(InstallAttempt.Outcome.Finished, a.Evaluate(newer, at.AddMinutes(1)));
        Assert.Equal(InstallAttempt.Outcome.NotFinished, a.Evaluate(older, at.AddMinutes(1)));
        Assert.Equal(InstallAttempt.Outcome.None, a.Evaluate(older, at.AddDays(8)));
        Assert.Equal(InstallAttempt.Outcome.None, new InstallAttempt("", "Portable", at).Evaluate(older, at));
    }
}
