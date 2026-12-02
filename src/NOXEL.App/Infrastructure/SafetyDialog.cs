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
    // Theme-aware brushes need {ThemeResource}, so the layout is XAML; the text is filled in below.
    private const string Layout = @"
<StackPanel xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' Spacing='16' MaxWidth='440'>
  <Grid>
    <Grid Width='56' Height='56' HorizontalAlignment='Left'>
      <Border CornerRadius='16' Background='{ThemeResource NoxelWarning}' Opacity='0.14' />
      <Viewbox Width='28' Height='28'>
        <Canvas Width='24' Height='24'>
          <Path Data='M12,2.5 L19.5,5.3 V11 C19.5,15.8 16.3,19.6 12,21.5 C7.7,19.6 4.5,15.8 4.5,11 V5.3 Z' Stroke='{ThemeResource NoxelWarning}' StrokeThickness='1.8' StrokeLineJoin='Round' />
          <Path Data='M12,8 V12.6' Stroke='{ThemeResource NoxelWarning}' StrokeThickness='2' StrokeStartLineCap='Round' StrokeEndLineCap='Round' />
          <Ellipse Canvas.Left='10.9' Canvas.Top='14.8' Width='2.2' Height='2.2' Fill='{ThemeResource NoxelWarning}' />
        </Canvas>
      </Viewbox>
    </Grid>
    <TextBlock Text='NOXEL / Compatibility' HorizontalAlignment='Right' VerticalAlignment='Center' Foreground='{ThemeResource NoxelTextTertiary}' FontSize='13' />
  </Grid>
  <StackPanel Spacing='8'>
    <TextBlock x:Name='Title' FontSize='22' FontWeight='SemiBold' TextWrapping='Wrap' Foreground='{ThemeResource NoxelTextPrimary}' />
    <TextBlock x:Name='Lead' TextWrapping='Wrap' Foreground='{ThemeResource NoxelTextSecondary}' />
    <TextBlock x:Name='How' TextWrapping='Wrap' FontSize='13' Foreground='{ThemeResource NoxelTextTertiary}' />
  </StackPanel>
  <Border Height='1' Background='{ThemeResource NoxelDivider}' />
  <StackPanel x:Name='Facts' Spacing='10' />
  <TextBlock Text=""Check your game's rules before using this feature during gameplay."" TextWrapping='Wrap' Foreground='{ThemeResource NoxelTextSecondary}' />
  <CheckBox x:Name='Remember' Content='Remember my acknowledgment for this feature' />
  <Grid ColumnSpacing='12' Margin='0,4,0,0'>
    <Grid.ColumnDefinitions><ColumnDefinition Width='*' /><ColumnDefinition Width='*' /></Grid.ColumnDefinitions>
    <Button x:Name='CancelButton' Content='Cancel' HorizontalAlignment='Stretch' />
    <Button x:Name='AcceptButton' Grid.Column='1' Content='I understand' HorizontalAlignment='Stretch' />
  </Grid>
</StackPanel>";

    private const string FactXaml = @"
<StackPanel xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' Orientation='Horizontal' Spacing='12'>
  <FontIcon Glyph='{0}' FontSize='16' Foreground='{{ThemeResource {1}}}' VerticalAlignment='Center' />
  <TextBlock Text='{2}' TextWrapping='Wrap' VerticalAlignment='Center' Foreground='{{ThemeResource NoxelTextPrimary}}' />
</StackPanel>";

    /// <summary>Shows the warning. True when the user chose "I understand" (the acknowledgment is recorded through the gate).</summary>
    public static async Task<bool> ConfirmAsync(XamlRoot root, ElementTheme theme, FeatureSafety f, SafetyGate gate)
    {
        var content = (StackPanel)XamlReader.Load(Layout);
        ((TextBlock)content.FindName("Title")).Text = $"Before you enable {f.Name}";
        ((TextBlock)content.FindName("Lead")).Text = "This feature may be restricted by certain games or anti-cheat systems.";
        ((TextBlock)content.FindName("How")).Text = f.Mechanism;
        var facts = (StackPanel)content.FindName("Facts");
        foreach (var fact in f.Facts)
        {
            var row = (StackPanel)XamlReader.Load(string.Format(FactXaml,
                fact.Positive ? "&#xE930;" : "&#xE7BA;", fact.Positive ? "NoxelSuccess" : "NoxelWarning", System.Security.SecurityElement.Escape(fact.Text)));
            AutomationProperties.SetName(row, (fact.Positive ? "Yes: " : "Caution: ") + fact.Text);
            facts.Children.Add(row);
        }
        var remember = (CheckBox)content.FindName("Remember");
        // The buttons are part of the layout (Cancel left, the accent "I understand" right), so the dialog's own
        // button row is hidden. Esc and Cancel both mean no.
        var d = Dialogs.Create(root, theme, "", content, "", "");
        d.Title = null;
        d.PrimaryButtonText = ""; d.CloseButtonText = "";
        bool accepted = false;
        var res = Application.Current.Resources;
        ((Button)content.FindName("CancelButton")).Style = (Style)res["NoxelDialogButton"];
        ((Button)content.FindName("AcceptButton")).Style = (Style)res["NoxelDialogAccentButton"];
        ((Button)content.FindName("CancelButton")).Click += (_, _) => d.Hide();
        ((Button)content.FindName("AcceptButton")).Click += (_, _) => { accepted = true; d.Hide(); };
        d.Opened += (_, _) => ((Button)content.FindName("CancelButton")).Focus(FocusState.Programmatic);
        await d.ShowSafeAsync();
        if (!accepted) return false;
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
