// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 reprinted

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Noxel.App.Infrastructure;
using Noxel.App.Services;
using Noxel.Core.Safety;

namespace Noxel.App.Views;

/// <summary>Settings › Safety and compatibility: Gaming Safety Mode, the marked features, and acknowledgments.</summary>
public sealed partial class SettingsPage
{
    private void LoadSafety()
    {
        _updating = true;
        GamingSafetySwitch.IsOn = S.GamingSafetyMode;
        _updating = false;
        var res = Application.Current.Resources;
        SafetyFeatureList.Children.Clear();
        foreach (var f in SafetyRegistry.All.Where(f => f.Level != SafetyLevel.None))
        {
            var row = new StackPanel { Spacing = 2 };
            var head = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            head.Children.Add(SafetyDialog.Badge(f));
            head.Children.Add(new TextBlock { Text = f.Name, Style = (Style)res["BodyText"], FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
            head.Children.Add(new TextBlock { Text = Status(f), Style = (Style)res["FaintText"], VerticalAlignment = VerticalAlignment.Center });
            row.Children.Add(head);
            row.Children.Add(new TextBlock { Text = f.Mechanism, Style = (Style)res["MutedText"], TextWrapping = TextWrapping.Wrap });
            SafetyFeatureList.Children.Add(row);
        }
        if (SafetyFeatureList.Children.Count == 0)
            SafetyFeatureList.Children.Add(new TextBlock { Style = (Style)res["FaintText"], TextWrapping = TextWrapping.Wrap,
                Text = "None in this version. Each one added later shows here with how it works and asks for your acknowledgment before its first use." });
        int saved = S.SafetyAcks.Count;
        ResetAcksButton.IsEnabled = saved > 0;
        AcksStatus.Text = saved == 0 ? "No acknowledgments saved." : saved == 1 ? "1 acknowledgment saved." : $"{saved} acknowledgments saved.";
    }

    private string Status(FeatureSafety f) => f.Level switch
    {
        SafetyLevel.Info => S.GamingSafetyMode ? "· Off (Gaming Safety Mode)" : "· Note only, no acknowledgment needed",
        SafetyLevel.Sensitive => S.GamingSafetyMode ? "· Off (Gaming Safety Mode)"
            : _c.Safety.NeedsAcknowledgment(f.Id) ? "· Asks before first use" : "· Acknowledged",
        _ => "",
    };

    private void OnGamingSafetyToggled(object sender, RoutedEventArgs e)
    {
        if (_updating) return;
        _c.SetGamingSafetyMode(GamingSafetySwitch.IsOn);
    }

    private async void OnResetAcks(object sender, RoutedEventArgs e)
    {
        if (!await Dialogs.ConfirmDestructiveAsync(XamlRoot, ActualTheme, "Reset acknowledgments?",
                "Every feature with a compatibility warning will show it again before its next use.", "Reset"))
            return;
        int n = _c.ResetSafetyAcknowledgments();
        _c.Raise("Safety and compatibility", n == 1 ? "1 acknowledgment was reset." : $"{n} acknowledgments were reset.", NoticeKind.Success);
    }
}
