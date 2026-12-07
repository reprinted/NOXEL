// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 reprinted

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Noxel.App.Controls;

/// <summary>
/// One setting: icon, title and description on the left, its control (Content) on the right, and optional extra
/// content (Below) under it inside the same tile. In narrow layouts the control moves under the text.
/// </summary>
public sealed class SettingRow : ContentControl
{
    /// <summary>Width under which the control moves below the text.</summary>
    private const double StackBelow = 560;

    private Grid? _grid;
    private FrameworkElement? _icon, _desc, _content, _below, _divider;
    private bool _showDivider = true;
    private bool _narrow;

    /// <summary>The thin line above the row; the settings page hides it on the first visible row of each card.</summary>
    public bool ShowDivider
    {
        get => _showDivider;
        set { _showDivider = value; if (_divider is not null) _divider.Visibility = value ? Visibility.Visible : Visibility.Collapsed; }
    }

    public SettingRow()
    {
        SizeChanged += (_, e) => { if (e.NewSize.Width > 0 && (e.NewSize.Width < StackBelow) != _narrow) Arrange(); };
    }

    public static readonly DependencyProperty TitleProperty = DependencyProperty.Register(nameof(Title), typeof(string), typeof(SettingRow), new PropertyMetadata("", OnTextChanged));
    public static readonly DependencyProperty DescriptionProperty = DependencyProperty.Register(nameof(Description), typeof(string), typeof(SettingRow), new PropertyMetadata("", OnTextChanged));
    public static readonly DependencyProperty GlyphProperty = DependencyProperty.Register(nameof(Glyph), typeof(string), typeof(SettingRow), new PropertyMetadata("", OnTextChanged));
    public static readonly DependencyProperty IconProperty = DependencyProperty.Register(nameof(Icon), typeof(object), typeof(SettingRow), new PropertyMetadata(null, OnTextChanged));
    public static readonly DependencyProperty BelowProperty = DependencyProperty.Register(nameof(Below), typeof(object), typeof(SettingRow), new PropertyMetadata(null, OnTextChanged));

    public string Title { get => (string)GetValue(TitleProperty); set => SetValue(TitleProperty, value); }
    public string Description { get => (string)GetValue(DescriptionProperty); set => SetValue(DescriptionProperty, value); }
    /// <summary>Segoe Fluent Icons glyph. Ignored when <see cref="Icon"/> is set.</summary>
    public string Glyph { get => (string)GetValue(GlyphProperty); set => SetValue(GlyphProperty, value); }
    /// <summary>A custom icon element (e.g. a PathIcon), instead of a glyph.</summary>
    public object? Icon { get => GetValue(IconProperty); set => SetValue(IconProperty, value); }
    /// <summary>Extra content under the row, inside the same tile (lists, status, secondary buttons).</summary>
    public object? Below { get => GetValue(BelowProperty); set => SetValue(BelowProperty, value); }
    /// <summary>Extra words the settings search matches (not shown).</summary>
    public string Keywords { get; set; } = "";

    private static void OnTextChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) => ((SettingRow)d).UpdateParts();

    protected override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        _grid = GetTemplateChild("RowGrid") as Grid;
        _icon = GetTemplateChild("IconHost") as FrameworkElement;
        _desc = GetTemplateChild("DescriptionText") as FrameworkElement;
        _content = GetTemplateChild("ContentHost") as FrameworkElement;
        _below = GetTemplateChild("BelowHost") as FrameworkElement;
        _divider = GetTemplateChild("Divider") as FrameworkElement;
        ShowDivider = _showDivider;
        UpdateParts();
        Arrange();
    }

    private void UpdateParts()
    {
        if (_desc is not null) _desc.Visibility = string.IsNullOrEmpty(Description) ? Visibility.Collapsed : Visibility.Visible;
        if (_icon is ContentPresenter ip)
        {
            ip.Content = Icon ?? (string.IsNullOrEmpty(Glyph) ? null : new FontIcon { Glyph = Glyph, FontSize = 18 });
            ip.Visibility = ip.Content is null ? Visibility.Collapsed : Visibility.Visible;
        }
        if (_below is not null) _below.Visibility = Below is null ? Visibility.Collapsed : Visibility.Visible;
        if (string.IsNullOrEmpty(AutomationProperties.GetName(this)) && Content is DependencyObject c && string.IsNullOrEmpty(AutomationProperties.GetName(c)))
            AutomationProperties.SetName(c, Title);
        Arrange();
    }

    /// <summary>Wide: [icon | text | control]. Narrow: the control goes under the text.</summary>
    private void Arrange()
    {
        if (_content is null) return;
        _content.Visibility = Content is null ? Visibility.Collapsed : Visibility.Visible;
        _narrow = ActualWidth > 0 && ActualWidth < StackBelow;
        // Switches stay on the right at any width; wider controls (lists, sliders, buttons) move under the text.
        bool narrow = _narrow && Content is not ToggleSwitch;
        Grid.SetRow(_content, narrow ? 1 : 0);
        Grid.SetColumn(_content, narrow ? 1 : 2);
        _content.HorizontalAlignment = narrow ? HorizontalAlignment.Left : HorizontalAlignment.Right;
        if (_content is ContentPresenter cp) cp.HorizontalContentAlignment = _content.HorizontalAlignment;
        if (Content is FrameworkElement fe) fe.HorizontalAlignment = _content.HorizontalAlignment;
        // A switch in a row is just the switch (40 px track + 12 px gap): WinUI's ToggleSwitch measures 154 px even with MinWidth 0
        // (room for its On/Off text), which left a gap between the knob and the right edge.
        if (Content is ToggleSwitch ts) { ts.MinWidth = 0; ts.Width = 52; ts.Margin = new Thickness(0, 0, narrow ? 0 : -12, 0); ts.OnContent = ""; ts.OffContent = ""; }
        _content.Margin = narrow ? new Thickness(0, 10, 0, 0) : new Thickness(0);
    }

    /// <summary>Everything the settings search looks at: title, description, keywords and visible text inside.</summary>
    public string SearchText()
    {
        var sb = new System.Text.StringBuilder().Append(Title).Append(' ').Append(Description).Append(' ').Append(Keywords);
        Collect(this, sb, 0);
        return sb.ToString();
    }

    private static void Collect(DependencyObject o, System.Text.StringBuilder sb, int depth)
    {
        if (depth > 40) return;
        if (o is TextBlock t) sb.Append(' ').Append(t.Text);
        else if (o is ContentControl { Content: string s }) sb.Append(' ').Append(s);
        else if (o is ToggleSwitch { Header: string h }) sb.Append(' ').Append(h);
        int n = VisualTreeHelper.GetChildrenCount(o);
        for (int i = 0; i < n; i++) Collect(VisualTreeHelper.GetChild(o, i), sb, depth + 1);
    }
}
