/*
Chronokeep Desktop - Race Scoring Software
Copyright (C) 2026 James Sentinella

This program is free software: you can redistribute it and/or modify
it under the terms of the GNU Affero General Public License as published by
the Free Software Foundation, either version 3 of the License, or
(at your option) any later version.

This program is distributed in the hope that it will be useful,
but WITHOUT ANY WARRANTY; without even the implied warranty of
MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
GNU Affero General Public License for more details.

You should have received a copy of the GNU Affero General Public License
along with this program.  If not, see <https://www.gnu.org/licenses/>.
 */

using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Chronokeep.Helpers;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Chronokeep.UI.Parts;

/// <summary>
/// A list with headings over its columns, like the timing page's results, for anywhere a table of items is shown.
/// Give it its columns with <see cref="Attach"/>. Fixed columns fit the list's width; columns that can be resized and
/// picked scroll sideways when they don't fit. Ctrl+C (Cmd+C on a Mac) copies the selected rows as tab separated text.
/// </summary>
public sealed class ColumnList : UserControl
{
    private readonly ListBox list = new();
    private readonly ColumnHeader header = new();
    private readonly Grid grid = new() { RowDefinitions = new RowDefinitions("28,*") };
    // The text of each column showing for an item, for copying.
    private Func<object, IEnumerable<string?>>? rowText;

    public ColumnList()
    {
        list.Classes.Add("columns");
        Grid.SetRow(list, 1);
        grid.Children.Add(header);
        grid.Children.Add(list);
        Content = grid;
        list.KeyDown += List_KeyDown;
    }

    /// <summary>The list under the headings.</summary>
    public ListBox List => list;

    public IEnumerable? ItemsSource
    {
        get => list.ItemsSource;
        set => list.ItemsSource = value;
    }

    public object? SelectedItem
    {
        get => list.SelectedItem;
        set => list.SelectedItem = value;
    }

    public int SelectedIndex
    {
        get => list.SelectedIndex;
        set => list.SelectedIndex = value;
    }

    /// <summary>The selected items, or none.</summary>
    public IList SelectedItems => list.SelectedItems ?? new List<object>();

    /// <summary>Multiple works like the DataGrid's Extended: Ctrl and Shift pick more than one.</summary>
    public SelectionMode SelectionMode
    {
        get => list.SelectionMode;
        set => list.SelectionMode = value;
    }

    public event EventHandler<SelectionChangedEventArgs>? SelectionChanged
    {
        add => list.SelectionChanged += value;
        remove => list.SelectionChanged -= value;
    }

    public void SelectAll() => list.SelectAll();

    /// <summary>Shows the items in these columns.</summary>
    /// <param name="onItem">Called when a row is given an item, for anything about the row other than its columns.</param>
    internal void Attach<T>(ListColumns columns, Action<ColumnRow<T>, T>? onItem = null) where T : class
    {
        columns.Attach(list, header, onItem);
        rowText = item => item is T found ? columns.Visible.Select(c => ((ListColumn<T>)c).Text(found)) : [];
        if (columns.Fixed)
        {
            // Fits the width it's given, so a column that fills has something to fill.
            list.SetValue(ScrollViewer.HorizontalScrollBarVisibilityProperty, ScrollBarVisibility.Disabled);
            Content = grid;
        }
        else
        {
            // The headings scroll sideways with the rows.
            list.SetValue(ScrollViewer.HorizontalScrollBarVisibilityProperty, ScrollBarVisibility.Hidden);
            Content = new ScrollViewer
            {
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Content = grid,
            };
        }
    }

    private async void List_KeyDown(object? sender, KeyEventArgs e)
    {
        if (Key.C != e.Key || (false == e.KeyModifiers.HasFlag(KeyModifiers.Control) && false == e.KeyModifiers.HasFlag(KeyModifiers.Meta)))
        {
            return;
        }
        e.Handled = true;
        try
        {
            string text = SelectedText();
            if (text.Length < 1 || TopLevel.GetTopLevel(this)?.Clipboard is not { } clipboard) return;
            await clipboard.SetTextAsync(text);
        }
        catch (Exception ex)
        {
            Log.E("UI.Parts.ColumnList", $"Unable to copy the selected rows. {ex.Message}");
        }
    }

    /// <summary>The selected rows in the order they're shown, a line each, with a tab between columns.</summary>
    internal string SelectedText()
    {
        StringBuilder output = new();
        if (null == rowText || null == list.SelectedItems || 0 == list.SelectedItems.Count) return output.ToString();
        HashSet<object> selected = new(list.SelectedItems.Cast<object>(), ReferenceEqualityComparer.Instance);
        foreach (object? item in list.Items)
        {
            if (null == item || false == selected.Contains(item)) continue;
            output.AppendLine(string.Join('\t', rowText(item)));
        }
        return output.ToString();
    }
}
