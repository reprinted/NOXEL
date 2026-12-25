// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 reprinted

using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Microsoft.UI.Dispatching;
using Noxel.Core.Infrastructure;
using Noxel.Core.Settings;
using Noxel.Core.Updates;

namespace Noxel.App.Services;

public enum InstallKind { Installed, Portable }
public enum DownloadStage { None, Downloading, Verifying, Ready, Failed }

/// <summary>
/// GitHub-release based updates for NOXEL.
///
/// Source: the fixed public repository reprinted/NOXEL-Releases (GitHub REST "latest release", which never returns
/// drafts or prereleases). Checks: ~40 s after start, then every 24 h while running, plus on demand — one HTTPS
/// request each, nothing runs in between. Offline or GitHub errors are reported quietly.
///
/// A download is only accepted when ALL of these hold:
///  1. it comes from the release returned by the fixed API URL, over HTTPS, from github.com / *.githubusercontent.com
///     (also after redirects);
///  2. the release tag is a valid semantic version newer than this build;
///  3. its size equals the size GitHub reports;
///  4. its SHA-256 equals GitHub's own asset digest and/or the release's SHA256SUMS.txt (if both exist they must agree;
///     if neither exists NOXEL refuses to install and offers the manual download page);
///  5. it is a Windows executable whose embedded product version equals the release version;
///  6. if a pinned code-signing publisher is configured (<see cref="RequiredSigner"/>), a valid Authenticode signature
///     from that publisher.
/// Note: a checksum published in the same GitHub release proves integrity, not publisher identity — anyone who
/// controls the GitHub account controls both. Code signing (6) is the planned upgrade; no keys live in the app.
/// </summary>
public sealed class UpdateService
{
    /// <summary>Set to the certificate subject (e.g. "CN=…") once NOXEL builds are code-signed. Null = not enforced.</summary>
    public static readonly string? RequiredSigner = null;

    private static readonly HttpClient Http = CreateClient();
    private readonly NoxelController _c;
    private readonly DispatcherQueue _ui;
    private DispatcherQueueTimer? _firstCheck, _daily;
    private CancellationTokenSource? _downloadCts;
    private bool _checking;

    public SemVer Current { get; }
    public InstallKind Kind { get; }
    // An installed copy updates with NOXEL-Setup.exe, a portable one with NOXEL.exe.
    public string AssetName => Kind == InstallKind.Portable ? UpdateSource.PortableAsset : UpdateSource.InstallerAsset;

    public ReleaseInfo? Latest { get; private set; }
    public UpdateCheckResult? LastResult { get; private set; }
    public bool Checking => _checking;

    public DownloadStage Stage { get; private set; }
    public long Received { get; private set; }
    public long Total { get; private set; }
    public double BytesPerSecond { get; private set; }
    public string StageMessage { get; private set; } = "";
    public string? ReadyPath { get; private set; }
    public string? ReadySha256 { get; private set; }
    public SemVer? ReadyVersion { get; private set; }

    public event Action? Changed;

    /// <summary>Local test override (any build): only loopback URLs are accepted, so it can never point at the internet.</summary>
    private static string ApiUrl => Environment.GetEnvironmentVariable("NOXEL_UPDATE_TEST_API") is { } t
        && Uri.TryCreate(t, UriKind.Absolute, out var u) && u.IsLoopback ? t : UpdateSource.LatestReleaseApi;
    private static bool TestMode => ApiUrl != UpdateSource.LatestReleaseApi;

    public UpdateService(NoxelController c)
    {
        _c = c;
        _ui = c.Ui;
        Current = CurrentVersion();
        var exeDir = Path.GetDirectoryName(Environment.ProcessPath ?? AppContext.BaseDirectory) ?? "";
        Kind = File.Exists(Path.Combine(exeDir, "unins000.exe")) ? InstallKind.Installed : InstallKind.Portable;
    }

    public static SemVer CurrentVersion()
    {
        var info = typeof(UpdateService).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        return SemVer.TryParse(info, out var v) ? v : new SemVer(0, 0, 0, "");
    }

    private static HttpClient CreateClient()
    {
        var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = true,
            MaxAutomaticRedirections = 5,
            AutomaticDecompression = DecompressionMethods.All,
            ConnectTimeout = TimeSpan.FromSeconds(15),
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        };
        var h = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
        h.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("NOXEL-Updater", CurrentVersion().ToString()));
        return h;
    }

    // ------------------------------------------------------------ scheduling

    public void Start()
    {
        CheckLastInstall();
        _firstCheck = _ui.CreateTimer();
        _firstCheck.Interval = TestMode ? TimeSpan.FromSeconds(3) : TimeSpan.FromSeconds(40);
        _firstCheck.IsRepeating = false;
        _firstCheck.Tick += async (_, _) => { if (_c.Settings.UpdateMode != UpdateMode.Manual) await CheckAsync(manual: false); };
        _firstCheck.Start();
        _daily = _ui.CreateTimer();
        _daily.Interval = TimeSpan.FromHours(24);
        _daily.IsRepeating = true;
        _daily.Tick += async (_, _) => { if (_c.Settings.UpdateMode != UpdateMode.Manual) await CheckAsync(manual: false); };
        _daily.Start();
    }

    public void Stop()
    {
        _firstCheck?.Stop();
        _daily?.Stop();
        _downloadCts?.Cancel();
    }

    // ------------------------------------------------------------ check

    public async Task<UpdateCheckResult> CheckAsync(bool manual, bool quiet = false)
    {
        if (_checking) return LastResult ?? new UpdateCheckResult(UpdateCheckStatus.Error, null, "A check is already running.");
        _checking = true;
        Raise();
        UpdateCheckResult result;
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            using var req = new HttpRequestMessage(HttpMethod.Get, ApiUrl);
            req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
            req.Headers.Add("X-GitHub-Api-Version", "2022-11-28");
            using var resp = await Http.SendAsync(req, cts.Token);
            if (resp.StatusCode == HttpStatusCode.NotFound)
                result = UpdateDecision.Evaluate(Current, null);
            else if (resp.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests)
                result = new(UpdateCheckStatus.Error, null, "GitHub is limiting requests right now. NOXEL will try again later.");
            else if (!resp.IsSuccessStatusCode)
                result = new(UpdateCheckStatus.Error, null, $"GitHub answered {(int)resp.StatusCode}. NOXEL will try again later.");
            else
            {
                var json = await resp.Content.ReadAsStringAsync(cts.Token);
                var release = GitHubReleaseParser.Parse(json, out var err, allowLoopback: TestMode);
                result = release is null ? new(UpdateCheckStatus.Error, null, err) : UpdateDecision.Evaluate(Current, release);
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or OperationCanceledException or IOException)
        {
            result = new(UpdateCheckStatus.Offline, null, "Couldn't reach GitHub. NOXEL works offline and will check again later.");
        }
        finally { _checking = false; }
        return Finish(result, manual, quiet);
    }

    private UpdateCheckResult Finish(UpdateCheckResult result, bool manual, bool quiet = false)
    {
        LastResult = result;
        if (result.Release is not null) Latest = result.Release;
        // Offline or a GitHub error: look again in an hour instead of tomorrow.
        if (_daily is not null && !manual) _daily.Interval = UpdateFlow.NextCheckAfter(result.Status);
        var s = _c.Settings;
        s.LastUpdateCheck = DateTimeOffset.Now;
        if (result.Release is not null) s.LatestKnownVersion = result.Release.Version.ToString();
        _c.SaveSoon();
        Log.Info($"Update check: {result.Status} {result.Message}");

        if (quiet) { Raise(); return result; }   // "Update now" looked again and carries on by itself
        if (result.Status == UpdateCheckStatus.UpdateAvailable && result.Release is { } r)
        {
            if (ReadyVersion is { } rv && rv.CompareTo(r.Version) == 0 && Stage == DownloadStage.Ready) NotifyReady();
            else if (s.UpdateMode == UpdateMode.AutoDownload && Stage != DownloadStage.Downloading) _ = DownloadAsync();
            else NotifyAvailable(r);
        }
        else if (manual)
        {
            _c.RaiseNotice(new Notice(result.Status == UpdateCheckStatus.UpToDate ? "You're up to date" : "Update check",
                result.Message, result.Status is UpdateCheckStatus.UpToDate or UpdateCheckStatus.NoReleases ? NoticeKind.Info : NoticeKind.Warning) { Key = "update" });
        }
        Raise();
        return result;
    }

    private bool _installWhenReady;

    /// <summary>
    /// "Update now": one click. Looks on GitHub again (unless it just did) so it is always the newest release,
    /// downloads and checks it, then hands over to the installer or portable updater; NOXEL closes and reopens.
    /// An already verified download of that same version is installed straight away.
    /// </summary>
    public async Task UpdateNowAsync()
    {
        if (Stage is DownloadStage.Downloading or DownloadStage.Verifying) { _installWhenReady = true; return; }
        if (UpdateFlow.ShouldLookAgain(_c.Settings.LastUpdateCheck, DateTimeOffset.Now))
            await CheckAsync(manual: true, quiet: true);
        if (LastResult?.Status != UpdateCheckStatus.UpdateAvailable || Latest is not { } newest)
        {
            _c.RaiseNotice(new Notice(LastResult?.Status == UpdateCheckStatus.UpToDate ? "You're up to date" : "Couldn't update",
                LastResult?.Message ?? "Couldn't reach GitHub. Try again in a moment.",
                LastResult?.Status == UpdateCheckStatus.UpToDate ? NoticeKind.Info : NoticeKind.Warning) { Key = "update" });
            return;
        }
        if (Stage == DownloadStage.Ready && ReadyVersion is { } rv && rv.CompareTo(newest.Version) == 0)
        {
            _c.RequestInstallUpdate();
            return;
        }
        _installWhenReady = true;
        _c.RaiseNotice(new Notice($"Updating to NOXEL v{newest.Version}", "Downloading and checking it. NOXEL then closes, updates and reopens by itself. Your settings are kept.", NoticeKind.Info) { Key = "update" });
        await DownloadAsync();
    }

    private void NotifyAvailable(ReleaseInfo r)
    {
        _c.RaiseNotice(new Notice($"NOXEL v{r.Version} available", "Update now downloads and checks it, then NOXEL closes, updates and reopens. Your settings are kept.", NoticeKind.Info)
        {
            Key = "update",
            Persistent = true,
            Actions = new[]
            {
                new NoticeAction("Update now", () => _ = UpdateNowAsync()),
                new NoticeAction("Later", () => { }),
                new NoticeAction("View changes", () => _c.RequestReleaseNotes(), Closes: false),
            },
        });
        if (App.IsMainWindowHidden) _c.Host?.ShowBalloon($"NOXEL v{r.Version} available", "Open NOXEL and choose Update now.");
    }

    private void NotifyReady()
    {
        var title = $"NOXEL v{ReadyVersion} is ready to install";
        _c.RaiseNotice(new Notice(title, "Downloaded and verified. NOXEL will close, update and reopen.", NoticeKind.Success)
        {
            Key = "update",
            Persistent = true,
            Actions = new[]
            {
                new NoticeAction("Install now", () => _c.RequestInstallUpdate()),
                new NoticeAction("Later", () => { }),
            },
        });
    }

    // ------------------------------------------------------------ download + verification

    public async Task DownloadAsync()
    {
        var release = Latest;
        if (release is null || Stage == DownloadStage.Downloading) return;
        _c.RaiseNotice(new Notice($"Downloading NOXEL v{release.Version}", "Progress is shown on the Updates page. You can keep using NOXEL.", NoticeKind.Info) { Key = "update" });
        var asset = release.Asset(AssetName);
        if (asset is null) { Fail($"This release doesn't include {AssetName}. Download it manually from the releases page."); return; }
        if (asset.Size <= 0 || asset.Size > UpdateSource.MaxAssetBytes) { Fail("The release reports an invalid file size."); return; }

        _downloadCts?.Dispose();
        _downloadCts = new CancellationTokenSource();
        var ct = _downloadCts.Token;
        Stage = DownloadStage.Downloading;
        StageMessage = "Preparing download…";
        Received = 0; Total = asset.Size; BytesPerSecond = 0; ReadyPath = null;
        Raise();

        var folder = release.Version.ToString();
        var dir = Path.Combine(AppPaths.Root, "updates", folder);
        var final = Path.Combine(dir, asset.Name);
        var partial = final + ".partial";
        try
        {
            var expected = await ExpectedHashAsync(release, asset, ct);
            if (expected is null)
            {
                Fail("This release has no published SHA-256 checksum, so NOXEL can't verify it and won't install it. Download it manually if you trust the source.");
                return;
            }
            Directory.CreateDirectory(dir);
            CleanOtherVersions(folder);

            // Downloaded and verified before (NOXEL restarted, or an install didn't finish): checked again and reused.
            if (TryUseDownloaded(final, asset, expected, release)) return;

            // A dropped or stalled connection is retried a few times, continuing from the part already saved.
            for (int attempt = 1; ; attempt++)
            {
                try
                {
                    await DownloadOnceAsync(asset, partial, ct);
                    break;
                }
                catch (Exception ex) when (!ct.IsCancellationRequested && UpdateFlow.IsTransient(ex) && UpdateFlow.DelayBefore(attempt + 1) is { } wait)
                {
                    Log.Warn($"Update download attempt {attempt} of {UpdateFlow.MaxAttempts}: {ex.GetType().Name}: {ex.Message}");
                    BytesPerSecond = 0;
                    StageMessage = UpdateFlow.RetryMessage(attempt + 1, wait);
                    Raise();
                    await Task.Delay(wait, ct);
                }
            }

            Stage = DownloadStage.Verifying;
            StageMessage = "Verifying…";
            Raise();
            if (new FileInfo(partial).Length != asset.Size) { Delete(partial); Fail("The download was incomplete. Nothing was installed; try again."); return; }
            var actual = await Task.Run(() => HashFile(partial), ct);
            if (actual != expected) { Delete(partial); Fail("Checksum mismatch: the downloaded file doesn't match the release. It was deleted and will not run."); return; }
            var verdict = VerifyExecutable(partial, release.Version);
            if (verdict is not null) { Delete(partial); Fail(verdict); return; }

            File.Move(partial, final, overwrite: true);
            MarkReady(final, actual, release, $"Verified (SHA-256 {actual[..12]}…). Ready to install.");
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            Delete(partial);
            _installWhenReady = false;
            Stage = DownloadStage.None;
            StageMessage = "Download cancelled.";
            Raise();
        }
        catch (RejectedDownloadException ex)
        {
            Delete(partial);
            Fail(ex.Message);
        }
        catch (Exception ex) when (UpdateFlow.IsTransient(ex))
        {
            // Out of attempts: keep what was saved, so the next try continues where this one stopped.
            Log.Warn("Update download: " + ex);
            Fail(UpdateFlow.Describe(ex) + " The part already downloaded is kept, so the next try continues from there.");
        }
        catch (Exception ex)
        {
            // Anything else must still end the download, or the Updates page would show "Downloading" forever.
            Log.Warn("Update download: " + ex);
            Delete(partial);
            Fail(UpdateFlow.Describe(ex));
        }
    }

    /// <summary>A download NOXEL refuses (wrong size, unexpected host). Not retried; the partial file is deleted.</summary>
    private sealed class RejectedDownloadException(string message) : Exception(message);

    /// <summary>One attempt: continues <paramref name="partial"/> where it stopped when the server allows it.</summary>
    private async Task DownloadOnceAsync(ReleaseAsset asset, string partial, CancellationToken ct)
    {
        long offset = UpdateFlow.ResumeFrom(File.Exists(partial) ? new FileInfo(partial).Length : 0, asset.Size);
        if (offset == 0) Delete(partial);
        Received = offset;
        StageMessage = offset > 0 ? "Continuing the download…" : "Downloading";
        Raise();

        using var req = new HttpRequestMessage(HttpMethod.Get, asset.DownloadUrl);
        if (offset > 0) req.Headers.Range = new RangeHeaderValue(offset, null);
        var resp = await Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
        using (resp)
        {
            if (!UpdateSource.IsTrustedDownloadUri(resp.RequestMessage?.RequestUri, TestMode))
                throw new RejectedDownloadException("The download was redirected to an unexpected host. Rejected.");
            resp.EnsureSuccessStatusCode();
            var range = resp.Content.Headers.ContentRange;
            bool append = offset > 0 && UpdateFlow.ContinuesAt(resp.StatusCode, range?.From, range?.Length, offset, asset.Size);
            if (!append) offset = 0;   // the server sent the whole file: start over
            if (resp.Content.Headers.ContentLength is { } len && len != asset.Size - offset)
                throw new RejectedDownloadException("The server reported a different file size than the release. Rejected.");
            Received = offset;

            await using var input = await resp.Content.ReadAsStreamAsync(ct);
            await using var output = new FileStream(partial, append ? FileMode.Append : FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16, FileOptions.Asynchronous);
            using var stall = CancellationTokenSource.CreateLinkedTokenSource(ct);
            var buffer = new byte[1 << 16];
            var clock = Stopwatch.StartNew();
            long lastBytes = Received; var lastTick = TimeSpan.Zero;
            while (true)
            {
                int n;
                stall.CancelAfter(UpdateFlow.StallTimeout);
                try { n = await input.ReadAsync(buffer, stall.Token); }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                { throw new TimeoutException($"No data for {UpdateFlow.StallTimeout.TotalSeconds:0} s."); }
                if (n == 0) break;
                if (Received + n > asset.Size)
                    throw new RejectedDownloadException("The download is larger than the release says. It was deleted and nothing was installed.");
                await output.WriteAsync(buffer.AsMemory(0, n), ct);
                Received += n;
                if (clock.Elapsed - lastTick > TimeSpan.FromMilliseconds(250))
                {
                    double now = (Received - lastBytes) / (clock.Elapsed - lastTick).TotalSeconds;
                    BytesPerSecond = BytesPerSecond <= 0 ? now : BytesPerSecond * 0.7 + now * 0.3;   // steadier "time left"
                    lastBytes = Received; lastTick = clock.Elapsed;
                    StageMessage = "Downloading";
                    Raise();
                }
            }
        }
        if (Received != asset.Size) throw new TimeoutException("The connection closed before the whole file arrived.");
    }

    /// <summary>Uses an update downloaded earlier when it still checks out (same size, checksum and version).</summary>
    private bool TryUseDownloaded(string final, ReleaseAsset asset, string expected, ReleaseInfo release)
    {
        try
        {
            if (!File.Exists(final)) return false;
            if (new FileInfo(final).Length == asset.Size && HashFile(final) == expected
                && VerifyExecutable(final, release.Version) is null)
            {
                Received = asset.Size;
                MarkReady(final, expected, release, "Already downloaded and verified again. Ready to install.");
                return true;
            }
            Delete(final);
        }
        catch (Exception ex) { Log.Warn("Update: couldn't reuse the earlier download: " + ex.Message); Delete(final); }
        return false;
    }

    private void MarkReady(string path, string sha256, ReleaseInfo release, string message)
    {
        ReadyPath = path;
        ReadySha256 = sha256;
        ReadyVersion = release.Version;
        BytesPerSecond = 0;
        Stage = DownloadStage.Ready;
        StageMessage = message;
        Raise();
        if (_installWhenReady)
        {
            _installWhenReady = false;
            if (InstallBlocker() is null) { _c.RequestInstallUpdate(); return; }
        }
        NotifyReady();
    }

    private static string HashFile(string path)
    {
        using var fs = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(fs)).ToLowerInvariant();
    }

    public void CancelDownload() => _downloadCts?.Cancel();

    private static async Task<string?> ExpectedHashAsync(ReleaseInfo release, ReleaseAsset asset, CancellationToken ct)
    {
        string? fromSums = null;
        var sums = release.Asset(UpdateSource.ChecksumAsset);
        if (sums is { Size: > 0 and < 65536 })
        {
            using var resp = await Http.GetAsync(sums.DownloadUrl, ct);
            if (resp.IsSuccessStatusCode && UpdateSource.IsTrustedDownloadUri(resp.RequestMessage?.RequestUri, TestMode))
                GitHubReleaseParser.ParseChecksums(await resp.Content.ReadAsStringAsync(ct)).TryGetValue(asset.Name, out fromSums);
        }
        if (asset.Sha256 is { } digest && fromSums is { } listed && digest != listed) return null; // disagreeing sources: refuse
        return asset.Sha256 ?? fromSums;
    }

    /// <summary>The file must be a PE executable whose product version is exactly the release version.</summary>
    private static string? VerifyExecutable(string path, SemVer expected)
    {
        using (var fs = File.OpenRead(path))
        {
            if (fs.ReadByte() != 'M' || fs.ReadByte() != 'Z') return "The download isn't a Windows program. Rejected.";
        }
        var info = FileVersionInfo.GetVersionInfo(path);
        if (!SemVer.TryParse(info.ProductVersion, out var v) || v.CompareTo(expected) != 0)
            return $"The file says it is version {info.ProductVersion ?? "unknown"}, not v{expected}. Rejected.";
        if (RequiredSigner is { } signer && !Authenticode.IsSignedBy(path, signer))
            return "The file isn't signed by NOXEL's publisher. Rejected.";
        return null;
    }

    private void Fail(string message)
    {
        _installWhenReady = false;
        Stage = DownloadStage.Failed;
        StageMessage = message;
        Log.Warn("Update: " + message);
        Raise();
        _c.RaiseNotice(new Notice("Update not installed", message, NoticeKind.Error) { Key = "update" });
    }

    private static void CleanOtherVersions(string keep)
    {
        try
        {
            var root = Path.Combine(AppPaths.Root, "updates");
            foreach (var d in Directory.GetDirectories(root))
                if (!string.Equals(Path.GetFileName(d), keep, StringComparison.OrdinalIgnoreCase)) Directory.Delete(d, recursive: true);
        }
        catch { }
    }

    private static void Delete(string path) { try { File.Delete(path); } catch { } }

    // ------------------------------------------------------------ did the last install finish?

    private static string UpdatesDir => Path.Combine(AppPaths.Root, "updates");
    private static string InstallAttemptPath => Path.Combine(UpdatesDir, "install-attempt.json");

    private static void WriteInstallAttempt(InstallAttempt a)
    {
        try { Directory.CreateDirectory(UpdatesDir); File.WriteAllText(InstallAttemptPath, a.ToJson()); }
        catch (Exception ex) { Log.Warn("Update: couldn't note the install attempt: " + ex.Message); }
    }

    /// <summary>On start: an install handed over last time that didn't leave NOXEL on the new version is reported.</summary>
    private void CheckLastInstall()
    {
        InstallAttempt? attempt = null;
        try { if (File.Exists(InstallAttemptPath)) attempt = InstallAttempt.FromJson(File.ReadAllText(InstallAttemptPath)); }
        catch (Exception ex) { Log.Warn("Update: couldn't read the install note: " + ex.Message); }
        if (attempt is null) { Delete(InstallAttemptPath); return; }
        var outcome = attempt.Evaluate(Current, DateTimeOffset.Now);
        Delete(InstallAttemptPath);
        if (outcome != InstallAttempt.Outcome.NotFinished) return;
        Log.Warn($"Update: the install of v{attempt.Version} didn't finish; still on v{Current}.");
        bool installer = attempt.Kind == nameof(InstallKind.Installed);
        _ui.TryEnqueue(() => _c.RaiseNotice(new Notice($"The update to v{attempt.Version} didn't finish",
            $"NOXEL is still on v{Current}, and your settings and presets are kept. " +
            (installer ? "The installer's log is in the updates folder." : "Windows may have blocked replacing NOXEL.exe.") +
            " You can try again now.", NoticeKind.Warning)
        {
            Key = "update",
            Persistent = true,
            Actions = new[]
            {
                new NoticeAction("Try again", () => _ = RetryAfterFailedInstallAsync()),
                new NoticeAction("Open folder", () => App.OpenFolder(UpdatesDir), Closes: false),
            },
        }));
    }

    private async Task RetryAfterFailedInstallAsync()
    {
        var r = await CheckAsync(manual: true);
        if (r.Status == UpdateCheckStatus.UpdateAvailable && Stage is DownloadStage.None or DownloadStage.Failed) await DownloadAsync();
    }

    // ------------------------------------------------------------ install

    /// <summary>Null when installing is safe right now, otherwise the reason it isn't.</summary>
    public string? InstallBlocker()
    {
        if (Stage != DownloadStage.Ready || ReadyPath is null || !File.Exists(ReadyPath)) return "Download and verify the update first.";
        if (_c.Changes?.Pending is not null) return "Finish the display Keep/Revert confirmation first. Updates never run during a display change.";
        return null;
    }

    /// <summary>Re-verifies the file, saves state and hands over to the installer / portable updater. NOXEL then exits.</summary>
    public string? Install()
    {
        var blocker = InstallBlocker();
        if (blocker is not null) return blocker;
        var path = ReadyPath!;
        using (var fs = File.OpenRead(path))
        {
            var again = Convert.ToHexString(SHA256.HashData(fs)).ToLowerInvariant();
            if (again != ReadySha256) { Delete(path); Stage = DownloadStage.Failed; Raise(); return "The downloaded file changed after verification. It was deleted."; }
        }
        _c.SaveNow();
        // Read on the next start: if NOXEL then still runs the old version, the user is told the install didn't finish.
        WriteInstallAttempt(new InstallAttempt(ReadyVersion?.ToString() ?? "", Kind.ToString(), DateTimeOffset.Now));
        try
        {
            if (Path.GetFileName(path).Equals(UpdateSource.InstallerAsset, StringComparison.OrdinalIgnoreCase))
            {
                var log = Path.Combine(AppPaths.Root, "updates", "install.log");
                Process.Start(new ProcessStartInfo(path, $"/SILENT /SUPPRESSMSGBOXES /NORESTART /NOCANCEL /RELAUNCH=1 /LOG=\"{log}\"") { UseShellExecute = true });
            }
            else
            {
                var target = Environment.ProcessPath ?? throw new InvalidOperationException("Unknown executable path.");
                Process.Start(new ProcessStartInfo(path, $"--apply-portable-update --pid {Environment.ProcessId} --target \"{target}\"") { UseShellExecute = false });
            }
        }
        catch (Exception ex)
        {
            Delete(InstallAttemptPath);
            return "Couldn't start the update: " + ex.Message;
        }
        Log.Info($"Handing over to {Path.GetFileName(path)} v{ReadyVersion}");
        App.Current.ExitApp();
        return null;
    }

    private void Raise() => _ui.TryEnqueue(() => Changed?.Invoke());
}

/// <summary>WinVerifyTrust-based Authenticode check (used once builds are code-signed).</summary>
internal static class Authenticode
{
    public static bool IsSignedBy(string path, string subject)
    {
        if (!IsTrusted(path)) return false;
        try
        {
#pragma warning disable SYSLIB0057
            using var cert = System.Security.Cryptography.X509Certificates.X509Certificate.CreateFromSignedFile(path);
#pragma warning restore SYSLIB0057
            return string.Equals(cert.Subject, subject, StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }

    private static bool IsTrusted(string path)
    {
        var fileInfo = new WINTRUST_FILE_INFO { cbStruct = (uint)Marshal.SizeOf<WINTRUST_FILE_INFO>(), pcwszFilePath = path };
        var pFile = Marshal.AllocHGlobal(Marshal.SizeOf<WINTRUST_FILE_INFO>());
        try
        {
            Marshal.StructureToPtr(fileInfo, pFile, false);
            var data = new WINTRUST_DATA
            {
                cbStruct = (uint)Marshal.SizeOf<WINTRUST_DATA>(), dwUIChoice = 2 /*none*/, fdwRevocationChecks = 0,
                dwUnionChoice = 1 /*file*/, pFile = pFile, dwStateAction = 0, dwProvFlags = 0x10 /*safer*/,
            };
            var action = new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE"); // WINTRUST_ACTION_GENERIC_VERIFY_V2
            return WinVerifyTrust(IntPtr.Zero, ref action, ref data) == 0;
        }
        finally { Marshal.FreeHGlobal(pFile); }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WINTRUST_FILE_INFO { public uint cbStruct; [MarshalAs(UnmanagedType.LPWStr)] public string pcwszFilePath; public IntPtr hFile; public IntPtr pgKnownSubject; }

    [StructLayout(LayoutKind.Sequential)]
    private struct WINTRUST_DATA
    {
        public uint cbStruct; public IntPtr pPolicyCallbackData; public IntPtr pSIPClientData; public uint dwUIChoice;
        public uint fdwRevocationChecks; public uint dwUnionChoice; public IntPtr pFile; public uint dwStateAction;
        public IntPtr hWVTStateData; public IntPtr pwszURLReference; public uint dwProvFlags; public uint dwUIContext; public IntPtr pSignatureSettings;
    }

    [DllImport("wintrust.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern int WinVerifyTrust(IntPtr hwnd, [MarshalAs(UnmanagedType.LPStruct)] ref Guid action, ref WINTRUST_DATA data);
}
