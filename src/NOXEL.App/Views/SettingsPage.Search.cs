// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 reprinted

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Noxel.App.Controls;

namespace Noxel.App.Views;

/// <summary>
/// "Find a setting": hides the rows (and whole groups) that don't match every word typed. Matching looks at each row's
/// title, description, search keywords and the text inside it. Nothing is indexed ahead of time; there are ~40 rows.
/// </summary>
public sealed partial class SettingsPage
{
    private IEnumerable<(StackPanel Group, StackPanel Rows)> Groups()
    {
        foreach (var child in PagePanel.Children)
            if (child is StackPanel { Tag: "group" } g && g.Children.Count > 1 && g.Children[1] is Border { Child: StackPanel rows })
                yield return (g, rows);
    }

    private void OnSearchChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args) => ApplySearch(sender.Text);

    /// <summary>
    /// Esc clears the search. A keyboard accelerator scoped to the box, because the AutoSuggestBox's inner TextBox
    /// consumes Esc before any KeyDown handler on the box sees it.
    /// </summary>
    private void WireSearchEscape()
    {
        var esc = new KeyboardAccelerator { Key = global::Windows.System.VirtualKey.Escape, ScopeOwner = SearchBox };
        esc.Invoked += (_, a) =>
        {
            if (SearchBox.Text.Length == 0) return;   // nothing to clear: let Esc do whatever else it does
            SearchBox.Text = "";
            a.Handled = true;
        };
        SearchBox.KeyboardAccelerators.Add(esc);
        SearchBox.KeyboardAcceleratorPlacementMode = KeyboardAcceleratorPlacementMode.Hidden;
    }

    private void OnFindAccelerator(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        SearchBox.Focus(FocusState.Keyboard);
        args.Handled = true;
    }

    private void ApplySearch(string query)
    {
        var words = query.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        bool filtering = words.Length > 0;
        int shown = 0;
        foreach (var (group, rows) in Groups())
        {
            int inGroup = 0;
            foreach (var child in rows.Children)
            {
                bool visible;
                if (child is SettingRow row)
                {
                    var text = row.SearchText();
                    visible = !filtering || words.All(w => text.Contains(w, StringComparison.OrdinalIgnoreCase));
                }
                else visible = !filtering;   // headers such as the About logo block show only without a search
                child.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
                if (visible && child is SettingRow) inGroup++;
            }
            group.Visibility = !filtering || inGroup > 0 ? Visibility.Visible : Visibility.Collapsed;
            shown += inGroup;
        }
        UpdateDividers();
        NoResults.Visibility = filtering && shown == 0 ? Visibility.Visible : Visibility.Collapsed;
        NoResults.Text = $"No settings match \"{query.Trim()}\".";
    }

    /// <summary>A divider sits above every visible row except the first one in its card.</summary>
    private void UpdateDividers()
    {
        foreach (var (_, rows) in Groups())
        {
            bool first = true;
            foreach (var child in rows.Children)
            {
                if (child.Visibility != Visibility.Visible) continue;
                if (child is SettingRow row) row.ShowDivider = !first;
                first = false;
            }
        }
    }
}
