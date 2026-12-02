// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 reprinted

using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Markup;
using Noxel.App.Services;
using Noxel.Core.Display;
using Noxel.Core.Infrastructure;

namespace Noxel.App.Views;

/// <summary>
/// Monitor Control › Arrangement: drag the displays to match the desk, like Windows Settings. Tiles snap to valid
/// spots (touching an edge, never overlapping). Apply uses the same safe layout change as everything else on the page:
/// unsaved until Keep, undone on timeout, crash or emergency reset.
/// </summary>
public sealed partial class MonitorControlPage
{
    private List<MonitorInfo> _arrDisplays = new();
    private List<LayoutRect> _arrRects = new();
    private List<LayoutRect> _arrOriginal = new();
    private Canvas? _arrCanvas;
    private Button? _arrApply, _arrReset;
    private TextBlock? _arrNote;
    private readonly List<Border> _arrTiles = new();
    private double _arrScale = 0.05, _arrOffX, _arrOffY;

    private const string TileXaml =
        "<Border xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' CornerRadius='10' BorderThickness='1.5' " +
        "Background='{ThemeResource NoxelGlassFillSubtle}' BorderBrush='{ThemeResource NoxelGlassStroke}' />";
    private const string PrimaryTileXaml =
        "<Border xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' CornerRadius='10' BorderThickness='1.5' " +
        "Background='{ThemeResource NoxelAccentSoft}' BorderBrush='{ThemeResource NoxelAccent}' />";

    private UIElement? BuildArrangementCard(IReadOnlyList<MonitorInfo> displays)
    {
        _arrDisplays = displays.Where(d => d.IsActive && d.Current.Width > 0).ToList();
        if (_arrDisplays.Count < 2) return null;
        _arrRects = _arrDisplays.Select(d => new LayoutRect(d.StableId, d.FriendlyName, d.PositionX, d.PositionY, d.Current.Width, d.Current.Height)).ToList();
        _arrOriginal = _arrRects.ToList();

        var res = Application.Current.Resources;
        var card = new Border { Style = (Style)res["GlassCard"] };
        var stack = new StackPanel { Spacing = 12 };
        card.Child = stack;
        stack.Children.Add(new TextBlock { Text = "Arrangement", Style = (Style)res["CardTitle"] });
        stack.Children.Add(new TextBlock { Style = (Style)res["MutedText"], TextWrapping = TextWrapping.Wrap,
            Text = "Drag the displays to match how they sit on your desk, so the mouse moves between them where you expect. The main display is highlighted. Arrow keys move the selected display." });

        _arrCanvas = new Canvas { Height = 240, HorizontalAlignment = HorizontalAlignment.Stretch, Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Transparent) };
        AutomationProperties.SetName(_arrCanvas, "Display arrangement");
        _arrCanvas.SizeChanged += (_, _) => LayoutTiles();
        stack.Children.Add(_arrCanvas);

        _arrTiles.Clear();
        for (int i = 0; i < _arrDisplays.Count; i++) _arrCanvas.Children.Add(BuildTile(i));

        _arrNote = new TextBlock { Style = (Style)res["FaintText"], TextWrapping = TextWrapping.Wrap };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        _arrApply = new Button { Content = "Apply arrangement", Style = (Style)res["NoxelPrimaryButton"], IsEnabled = false };
        _arrReset = new Button { Content = "Reset", IsEnabled = false };
        _arrApply.Click += (_, _) => _ = ApplyArrangementAsync();
        _arrReset.Click += (_, _) => { _arrRects = _arrOriginal.ToList(); LayoutTiles(); UpdateArrangementState(); };
        buttons.Children.Add(_arrApply);
        buttons.Children.Add(_arrReset);
        stack.Children.Add(buttons);
        stack.Children.Add(_arrNote);
        UpdateArrangementState();
        return card;
    }

    private Border BuildTile(int index)
    {
        var d = _arrDisplays[index];
        var tile = (Border)XamlReader.Load(d.IsPrimary ? PrimaryTileXaml : TileXaml);
        var res = Application.Current.Resources;
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, Spacing = 2, Margin = new Thickness(6) };
        text.Children.Add(new TextBlock { Text = d.FriendlyName, Style = (Style)res["BodyText"], FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, HorizontalAlignment = HorizontalAlignment.Center });
        text.Children.Add(new TextBlock { Text = $"{d.Current.Width}×{d.Current.Height}" + (d.IsPrimary ? " · main" : ""), Style = (Style)res["FaintText"], HorizontalAlignment = HorizontalAlignment.Center });
        tile.Child = text;
        tile.IsTabStop = true;
        tile.UseSystemFocusVisuals = true;
        AutomationProperties.SetName(tile, $"{d.FriendlyName}{(d.IsPrimary ? ", main display" : "")}. Use the arrow keys to move it.");
        ProtectedCursorHelper.SetSizeAll(tile);

        global::Windows.Foundation.Point? grab = null;
        tile.PointerPressed += (_, e) =>
        {
            if (_busy) return;
            var p = e.GetCurrentPoint(_arrCanvas).Position;
            grab = new global::Windows.Foundation.Point(p.X - Canvas.GetLeft(tile), p.Y - Canvas.GetTop(tile));
            tile.CapturePointer(e.Pointer);
            tile.Focus(FocusState.Pointer);
            e.Handled = true;
        };
        tile.PointerMoved += (_, e) =>
        {
            if (grab is not { } g) return;
            var p = e.GetCurrentPoint(_arrCanvas).Position;
            MoveTo(index, ToDesktopX(p.X - g.X), ToDesktopY(p.Y - g.Y), layoutAll: false);
            e.Handled = true;
        };
        void Release(object _, PointerRoutedEventArgs e)
        {
            if (grab is null) return;
            grab = null;
            tile.ReleasePointerCaptures();
            LayoutTiles();       // re-fit the view to the final arrangement
            UpdateArrangementState();
            e.Handled = true;
        }
        tile.PointerReleased += Release;
        tile.PointerCaptureLost += (s, e) => { if (grab is not null) Release(s, e); };
        tile.KeyDown += (_, e) =>
        {
            if (_busy) return;
            var r = _arrRects[index];
            int stepX = Math.Max(16, r.W / 20), stepY = Math.Max(16, r.H / 20);
            (int dx, int dy) = e.Key switch
            {
                global::Windows.System.VirtualKey.Left => (-stepX, 0), global::Windows.System.VirtualKey.Right => (stepX, 0),
                global::Windows.System.VirtualKey.Up => (0, -stepY), global::Windows.System.VirtualKey.Down => (0, stepY), _ => (0, 0),
            };
            if (dx == 0 && dy == 0) return;
            MoveTo(index, r.X + dx, r.Y + dy, layoutAll: true);
            UpdateArrangementState();
            e.Handled = true;
        };
        _arrTiles.Add(tile);
        return tile;
    }

    private void MoveTo(int index, int desiredX, int desiredY, bool layoutAll)
    {
        int snap = (int)Math.Round(14 / _arrScale);   // about 14 screen pixels
        var (x, y) = DisplayLayout.Snap(_arrRects, index, desiredX, desiredY, snap);
        _arrRects[index] = _arrRects[index] with { X = x, Y = y };
        if (layoutAll) LayoutTiles(); else PlaceTile(index);
    }

    private double ToDesktopX(double canvasX) => (canvasX - _arrOffX) / _arrScale;
    private double ToDesktopY(double canvasY) => (canvasY - _arrOffY) / _arrScale;
    private void MoveTo(int index, double x, double y, bool layoutAll) => MoveTo(index, (int)Math.Round(x), (int)Math.Round(y), layoutAll);

    /// <summary>Fits the whole arrangement into the canvas, centered, with a margin for dragging.</summary>
    private void LayoutTiles()
    {
        if (_arrCanvas is null || _arrCanvas.ActualWidth <= 0) return;
        int minX = _arrRects.Min(r => r.X), minY = _arrRects.Min(r => r.Y);
        int maxX = _arrRects.Max(r => r.X + r.W), maxY = _arrRects.Max(r => r.Y + r.H);
        double w = _arrCanvas.ActualWidth, h = _arrCanvas.Height;
        _arrScale = Math.Min((w - 48) / Math.Max(1, maxX - minX), (h - 48) / Math.Max(1, maxY - minY));
        _arrScale = Math.Clamp(_arrScale, 0.01, 0.25);
        _arrOffX = (w - (maxX - minX) * _arrScale) / 2 - minX * _arrScale;
        _arrOffY = (h - (maxY - minY) * _arrScale) / 2 - minY * _arrScale;
        for (int i = 0; i < _arrTiles.Count; i++) PlaceTile(i);
    }

    private void PlaceTile(int i)
    {
        var r = _arrRects[i];
        var t = _arrTiles[i];
        t.Width = Math.Max(24, r.W * _arrScale - 4);
        t.Height = Math.Max(24, r.H * _arrScale - 4);
        Canvas.SetLeft(t, _arrOffX + r.X * _arrScale + 2);
        Canvas.SetTop(t, _arrOffY + r.Y * _arrScale + 2);
    }

    private void UpdateArrangementState()
    {
        if (_arrApply is null || _arrReset is null || _arrNote is null) return;
        bool changed = !_arrRects.SequenceEqual(_arrOriginal);
        var why = DisplayLayout.WhyInvalid(_arrRects);
        _arrApply.IsEnabled = changed && why is null && !_busy;
        _arrReset.IsEnabled = changed && !_busy;
        _arrNote.Text = why ?? (changed ? "Not applied yet. Apply it, then choose Keep within 15 seconds or it goes back." : "");
    }

    private async Task ApplyArrangementAsync()
    {
        if (_busy) return;
        var placed = _arrDisplays.Select((d, i) => (d, _arrRects[i].X, _arrRects[i].Y)).ToList();
        SetBusy(true);
        try
        {
            var (result, pending) = MonitorControlService.SetArrangement(placed);
            if (pending is null) { Notify("Arrangement not changed", result.Message, NoticeKind.Error); return; }
            _c.RefreshMonitors();
            bool keep = await CountdownAsync("Keep this arrangement?", "Move the mouse between the displays to check it. Do nothing to go back.", "Keep", "Go back");
            var final = keep ? pending.Keep() : pending.Revert();
            ConfigHistory.Shared.Add(new HistoryEntry
            {
                Kind = HistoryKind.MonitorControl,
                Summary = !final.Success ? $"Changing the display arrangement failed: {final.Message}" : keep ? "Display arrangement changed." : "Display arrangement change undone.",
            });
            Notify("Arrangement", final.Success ? (keep ? "The new arrangement is saved." : "The previous arrangement is back.") : final.Message,
                final.Success ? NoticeKind.Success : NoticeKind.Error);
        }
        finally { _c.RefreshMonitors(); SetBusy(false); _ = RescanAsync(refreshDisplays: false); }
    }
}

/// <summary>Sets the "move" cursor on a tile. UIElement.ProtectedCursor is protected and Border is sealed, so it is set by reflection (cosmetic; ignored if unavailable).</summary>
internal static class ProtectedCursorHelper
{
    public static void SetSizeAll(UIElement element)
    {
        try
        {
            typeof(UIElement).GetProperty("ProtectedCursor", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                ?.SetValue(element, InputSystemCursor.Create(InputSystemCursorShape.SizeAll));
        }
        catch { /* cosmetic */ }
    }
}
