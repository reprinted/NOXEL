// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 reprinted

using System.Net;
using System.Net.Sockets;
using System.Text.Json;

namespace Noxel.Core.Updates;

/// <summary>
/// The rules of the in-app update flow that don't need Windows or the network, kept here so they can be tested:
/// retrying and resuming a download that was cut off, plain messages for what went wrong, when to check again,
/// what the progress line says, and how NOXEL tells on its next start that an install didn't finish.
/// </summary>
public static class UpdateFlow
{
    // ------------------------------------------------------------ retry and resume

    /// <summary>A download is tried this many times in a row before NOXEL gives up and says why.</summary>
    public const int MaxAttempts = 4;

    /// <summary>No data for this long counts as a cut-off download (it is resumed, not left on "Downloading").</summary>
    public static readonly TimeSpan StallTimeout = TimeSpan.FromSeconds(30);

    /// <summary>Wait before attempt <paramref name="attempt"/> (1-based); null when no more attempts are left.</summary>
    public static TimeSpan? DelayBefore(int attempt) => attempt switch
    {
        <= 1 => TimeSpan.Zero,
        2 => TimeSpan.FromSeconds(3),
        3 => TimeSpan.FromSeconds(10),
        4 => TimeSpan.FromSeconds(30),
        _ => null,
    };

    /// <summary>Where to continue a download from, given the bytes already saved. 0 = start over.</summary>
    public static long ResumeFrom(long partialLength, long assetSize) =>
        partialLength > 0 && partialLength < assetSize ? partialLength : 0;

    /// <summary>
    /// Whether the server's answer to a resume request continues the file exactly where it stopped
    /// (206 Partial Content starting at <paramref name="offset"/> of a file of <paramref name="size"/> bytes).
    /// Anything else means starting over from the beginning.
    /// </summary>
    public static bool ContinuesAt(HttpStatusCode status, long? rangeFrom, long? rangeLength, long offset, long size) =>
        status == HttpStatusCode.PartialContent && rangeFrom == offset && (rangeLength is null || rangeLength == size);

    /// <summary>True for failures worth retrying: the connection dropped or stalled, or GitHub had a moment.</summary>
    public static bool IsTransient(Exception ex) => ex switch
    {
        TimeoutException => true,
        OperationCanceledException { InnerException: TimeoutException } => true,   // GitHub didn't answer in time
        HttpRequestException h when h.StatusCode is { } code => (int)code >= 500 || code is HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests,
        HttpRequestException => true,              // no status: DNS, refused, reset, TLS dropped
        IOException io when IsNetwork(io) => true,
        _ => false,
    };

    // ------------------------------------------------------------ plain messages

    /// <summary>What went wrong, in words a user can act on.</summary>
    public static string Describe(Exception ex) => ex switch
    {
        TimeoutException => "The download stopped and didn't continue. Check your internet connection and try again.",
        OperationCanceledException => "GitHub took too long to answer. Check your internet connection and try again.",
        HttpRequestException { StatusCode: HttpStatusCode.NotFound } => "The update file isn't on GitHub any more. Check for updates again.",
        HttpRequestException { StatusCode: HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests } => "GitHub is limiting downloads right now. Try again in a few minutes.",
        HttpRequestException { StatusCode: { } code } when (int)code >= 500 => "GitHub had a problem sending the file. Try again in a few minutes.",
        HttpRequestException h when FindSocket(h) is { SocketErrorCode: SocketError.HostNotFound or SocketError.NoData or SocketError.TryAgain } =>
            "NOXEL can't reach GitHub. You may be offline. NOXEL keeps working and you can try again once you're connected.",
        HttpRequestException => "The connection to GitHub dropped. Check your internet connection and try again.",
        IOException io when IsNetwork(io) => "The connection to GitHub dropped. Check your internet connection and try again.",
        IOException io when IsDiskFull(io) => "There isn't enough free disk space to download the update. Free up some space and try again.",
        UnauthorizedAccessException => "Windows didn't let NOXEL save the update in its folder. Try again, or download it from the releases page.",
        IOException => "The update couldn't be saved. Try again.",
        _ => "Something went wrong while downloading the update. Nothing was installed; try again later.",   // details go to the log
    };

    /// <summary>An I/O error from the connection (reading the download), not from the disk.</summary>
    private static bool IsNetwork(IOException io) => io is HttpIOException || FindSocket(io) is not null;

    private static bool IsDiskFull(IOException io) => (io.HResult & 0xFFFF) is 0x70 or 0x27; // ERROR_DISK_FULL, ERROR_HANDLE_DISK_FULL

    private static SocketException? FindSocket(Exception? e)
    {
        for (; e is not null; e = e.InnerException) if (e is SocketException s) return s;
        return null;
    }

    // ------------------------------------------------------------ checking

    /// <summary>"Update now" looks on GitHub again first unless it looked this recently, so it gets the newest release.</summary>
    public static readonly TimeSpan RecheckBeforeUpdate = TimeSpan.FromMinutes(5);

    public static bool ShouldLookAgain(DateTimeOffset? lastCheck, DateTimeOffset now) =>
        lastCheck is not { } t || now - t > RecheckBeforeUpdate || t > now;

    /// <summary>How long until the next automatic check: sooner after being offline or a GitHub error.</summary>
    public static TimeSpan NextCheckAfter(UpdateCheckStatus status) =>
        status is UpdateCheckStatus.Offline or UpdateCheckStatus.Error ? TimeSpan.FromHours(1) : TimeSpan.FromHours(24);

    // ------------------------------------------------------------ progress

    /// <summary>"12.3 MB of 66.7 MB · 18% · 4.2 MB/s · about 13 s left".</summary>
    public static string Progress(long received, long total, double bytesPerSecond)
    {
        const double MB = 1048576.0;
        double pct = total > 0 ? received * 100.0 / total : 0;
        var text = $"{received / MB:0.0} MB of {total / MB:0.0} MB · {pct:0}%";
        if (bytesPerSecond > 1)
        {
            text += $" · {bytesPerSecond / MB:0.0} MB/s";
            var left = TimeLeft(total - received, bytesPerSecond);
            if (left is not null) text += " · " + left;
        }
        return text;
    }

    /// <summary>"about 13 s left", "about 2 min left"; null when it can't be told.</summary>
    public static string? TimeLeft(long bytesLeft, double bytesPerSecond)
    {
        if (bytesLeft <= 0 || bytesPerSecond <= 1) return null;
        double s = bytesLeft / bytesPerSecond;
        if (s > 6 * 3600) return null;
        return s < 60 ? $"about {Math.Max(1, (int)Math.Ceiling(s))} s left" : $"about {(int)Math.Ceiling(s / 60)} min left";
    }

    /// <summary>Shown while waiting between attempts.</summary>
    public static string RetryMessage(int nextAttempt, TimeSpan wait) =>
        $"The connection dropped. Trying again in {Math.Max(1, (int)Math.Round(wait.TotalSeconds))} s (attempt {nextAttempt} of {MaxAttempts}). The part already downloaded is kept.";
}

/// <summary>
/// Written just before NOXEL hands over to the installer or the portable updater, and read on the next start, so an
/// install that didn't finish (the installer failed, Windows blocked it, the PC restarted) is reported instead of
/// NOXEL silently staying on the old version.
/// </summary>
public sealed record InstallAttempt(string Version, string Kind, DateTimeOffset StartedAt)
{
    public enum Outcome { None, Finished, NotFinished }

    public string ToJson() => JsonSerializer.Serialize(this);

    public static InstallAttempt? FromJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try { return JsonSerializer.Deserialize<InstallAttempt>(json); }
        catch (JsonException) { return null; }
    }

    /// <summary>
    /// Finished when NOXEL now runs the version it tried to install (or newer). Not finished when it still runs an
    /// older one, as long as the attempt is recent; an attempt older than a week is just cleaned up.
    /// </summary>
    public Outcome Evaluate(SemVer current, DateTimeOffset now)
    {
        if (!SemVer.TryParse(Version, out var target)) return Outcome.None;
        if (current.CompareTo(target) >= 0) return Outcome.Finished;
        return now - StartedAt < TimeSpan.FromDays(7) ? Outcome.NotFinished : Outcome.None;
    }
}
