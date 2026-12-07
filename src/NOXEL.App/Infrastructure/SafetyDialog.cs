// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 reprinted

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;
using Noxel.Core.Safety;

namespace Noxel.App.Infrastructure;

/// <summary>
/// "Before you enable this feature": the compatibility warning shown before a sensitive feature's first use (and
/// again when its implementation or risk changes). Built on NOXEL's standard dialog; the facts come from the
/// feature's own declaration in SafetyRegistry, so the warning always matches what the code actually does.
/// </summary>
public static class SafetyDialog
{
    /// <summary>"Extended saturation (above 200 %)" → ("Extended saturation", "above 200 %"); no brackets → (name, "").</summary>
    internal static (string Name, string Detail) SplitName(string name)
    {
        int i = name.IndexOf(" (", StringComparison.Ordinal);
        if (i <= 0 || !name.EndsWith(')')) return (name, "");
        return (name[..i], name[(i + 2)..^1].Trim());
    }

    /// <summary>
    /// Shows the warning in NOXEL's standard dialog (same look as "Keep these display settings?"): a question as the
    /// title, one plain paragraph, the verified facts, the remember box, and Enable / Cancel. Cancel has the focus.
    /// True when the user chose Enable (the acknowledgment is recorded through the gate).
    /// </summary>
    public static async Task<bool> ConfirmAsync(XamlRoot root, ElementTheme theme, FeatureSafety f, SafetyGate gate)
    {
        var res = Application.Current.Resources;
        var (name, detail) = SplitName(f.Name);
        var panel = new StackPanel { Spacing = 8, MaxWidth = 420 };
        panel.Children.Add(new TextBlock { Style = (Style)res["BodyText"], TextWrapping = TextWrapping.Wrap,
            Text = "This feature may be restricted by some games or anti-cheat systems." });
        panel.Children.Add(new TextBlock { Style = (Style)res["MutedText"], TextWrapping = TextWrapping.Wrap, Text = f.Mechanism });
        var facts = new StackPanel { Spacing = 6, Margin = new Thickness(0, 6, 0, 0) };
        foreach (var fact in f.Facts.OrderByDescending(x => x.Positive))
        {
            var row = new Grid { ColumnSpacing = 10 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition());
            var icon = new FontIcon { Glyph = fact.Positive ? "" : "", FontSize = 13, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 3, 0, 0) };
            icon.SetValue(FontIcon.ForegroundProperty, fact.Positive ? res["NoxelTextSecondary"] : res.ThemeDictionariesLookup("NoxelWarning"));
            row.Children.Add(icon);
            var text = new TextBlock { Text = fact.Text, Style = (Style)res["MutedText"], TextWrapping = TextWrapping.Wrap };
            Grid.SetColumn(text, 1);
            row.Children.Add(text);
            AutomationProperties.SetName(row, (fact.Positive ? "Yes: " : "Note: ") + fact.Text);
            facts.Children.Add(row);
        }
        panel.Children.Add(facts);
        panel.Children.Add(new TextBlock { Style = (Style)res["MutedText"], TextWrapping = TextWrapping.Wrap,
            Text = "Check your game's rules before using it during gameplay.", Margin = new Thickness(0, 6, 0, 0) });
        var remember = new CheckBox { Content = "Remember my choice", Margin = new Thickness(0, 4, 0, 0) };
        panel.Children.Add(remember);

        // "Extended saturation" reads as "extended saturation" mid-sentence; names like "RGB curves" keep their case.
        var lower = name.Length > 1 && char.IsUpper(name[0]) && !char.IsUpper(name[1]) ? char.ToLowerInvariant(name[0]) + name[1..] : name;
        var title = detail.Length > 0 ? $"Enable {lower} ({detail})?" : $"Enable {lower}?";
        var d = Dialogs.Create(root, theme, title, panel, "Enable", "Cancel");
        // Warning symbol beside the title, in NOXEL's warning colour.
        var head = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        var sign = new FontIcon { Glyph = "", FontSize = 20, VerticalAlignment = VerticalAlignment.Center };
        sign.SetValue(FontIcon.ForegroundProperty, res.ThemeDictionariesLookup("NoxelWarning"));
        AutomationProperties.SetAccessibilityView(sign, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
        head.Children.Add(sign);
        head.Children.Add(new TextBlock { Text = title, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, MaxWidth = 380 });
        d.Title = head;
        AutomationProperties.SetName(d, title);
        // Start on Cancel (not the checkbox), so Enter never turns the feature on by accident.
        // The dialog gives its first focusable element (the checkbox) the initial focus; send that first focus to Cancel.
        bool first = true;
        Dialogs.WhenPartReady(d, "CloseButton", b =>
        {
            if (remember.FocusState != FocusState.Unfocused) { first = false; b.Focus(FocusState.Programmatic); }
            remember.GotFocus += (_, _) => { if (first) { first = false; b.Focus(FocusState.Programmatic); } };
        });
        d.Opened += (_, _) => _ = Task.Delay(400).ContinueWith(_ => first = false);
        if (await d.ShowSafeAsync() != ContentDialogResult.Primary) return false;
        gate.Acknowledge(f.Id, remember.IsChecked == true);
        return true;
    }

    /// <summary>The subtle warning icon placed beside a feature, with the explanation as its tooltip.</summary>
    public static FrameworkElement Badge(FeatureSafety f)
    {
        var icon = (FontIcon)XamlReader.Load(
            "<FontIcon xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' Glyph='&#xE7BA;' FontSize='13' Foreground='{ThemeResource NoxelWarning}' VerticalAlignment='Center' />");
        var tip = $"{f.Mechanism} No process injection or game memory access. Some competitive rules still restrict tools like this, so check your game's rules. Gaming Safety Mode turns it off.";
        ToolTipService.SetToolTip(icon, tip);
        AutomationProperties.SetName(icon, $"{f.Name}: compatibility note. {tip}");
        AutomationProperties.SetAccessibilityView(icon, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Content);
        return icon;
    }
}
