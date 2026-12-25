// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 reprinted

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Noxel.App.Infrastructure;
using Noxel.App.Services;
using Noxel.Core.Settings;
using Noxel.Windows.SystemIntegration;

namespace Noxel.App.Views;

/// <summary>
/// Updates: the installed and latest version, checking, downloading and installing, and the update mode. Its own
/// sidebar page since Dec 2026 (it was a group inside Settings).
/// </summary>
public sealed partial class UpdatesPage : Page
{
    private readonly NoxelController _c = App.Controller!;
    private AppSettings S => App.Settings;
    private bool _updating = true;

    public UpdatesPage()
    {
        InitializeComponent();
        NavigationCacheMode = Microsoft.UI.Xaml.Navigation.NavigationCacheMode.Enabled;
        SmoothScroll.Attach(PageScroll);
        Loaded += (_, _) =>
        {
            _c.Updates.Changed += RefreshUpdates;
            _updating = true;
            try { UpdateModeBox.SelectedIndex = (int)S.UpdateMode; }
            finally { _updating = false; }
            RefreshUpdates();
        };
        Unloaded += (_, _) => _c.Updates.Changed -= RefreshUpdates;
    }


    private void RefreshUpdates()
    {
        var u = _c.Updates;
        UpdCurrent.Text = $"v{u.Current} · {(u.Kind == InstallKind.Installed ? "installed copy" : "portable NOXEL.exe")}";
        UpdLatest.Text = u.Latest is { } r ? $"v{r.Version}" + (r.PublishedAt is { } p ? $" · {p.LocalDateTime:d MMM yyyy}" : "")
            : S.LatestKnownVersion is { } k ? $"v{k}" : "Not checked yet";
        UpdChecked.Text = S.LastUpdateCheck is { } t ? t.LocalDateTime.ToString("g") : "Never";
        UpdStatus.Text = u.Checking ? "Checking GitHub…"
            : u.Stage is DownloadStage.Downloading or DownloadStage.Verifying or DownloadStage.Ready or DownloadStage.Failed ? u.StageMessage
            : u.LastResult?.Message ?? "";
        bool available = u.LastResult?.Status == Noxel.Core.Updates.UpdateCheckStatus.UpdateAvailable;
        UpdCheck.IsEnabled = !u.Checking && u.Stage != DownloadStage.Downloading;
        UpdNotes.IsEnabled = u.Latest is not null;
        bool ready = u.Stage == DownloadStage.Ready;
        UpdNow.Content = ready ? "Install and restart" : u.Stage == DownloadStage.Failed ? "Try again" : "Update now";
        UpdNow.IsEnabled = !u.Checking && (ready || (available && u.Stage is DownloadStage.None or DownloadStage.Failed));
        bool busy = u.Stage is DownloadStage.Downloading or DownloadStage.Verifying;
        UpdProgressPanel.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        if (busy)
        {
            UpdFile.Text = u.AssetName;
            double pct = u.Total > 0 ? u.Received * 100.0 / u.Total : 0;
            UpdBar.Value = pct;
            UpdBar.IsIndeterminate = u.Stage == DownloadStage.Verifying;
            UpdProgressText.Text = u.Stage == DownloadStage.Verifying ? "Verifying SHA-256…"
                : Noxel.Core.Updates.UpdateFlow.Progress(u.Received, u.Total, u.BytesPerSecond);
            UpdCancel.IsEnabled = u.Stage == DownloadStage.Downloading;
        }
    }

    private void OnUpdateModeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_updating || UpdateModeBox.SelectedIndex < 0) return;
        S.UpdateMode = (UpdateMode)UpdateModeBox.SelectedIndex;
        _c.SaveSoon();
    }

    private async void OnUpdateCheck(object sender, RoutedEventArgs e) => await _c.Updates.CheckAsync(manual: true);
    private async void OnUpdateNotes(object sender, RoutedEventArgs e) => await App.Current.ShowReleaseNotesAsync();
    private void OnUpdateCancel(object sender, RoutedEventArgs e) => _c.Updates.CancelDownload();
    private async void OnUpdateNow(object sender, RoutedEventArgs e) => await _c.Updates.UpdateNowAsync();
}
