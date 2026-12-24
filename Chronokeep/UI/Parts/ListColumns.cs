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

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Chronokeep.Database;
using Chronokeep.Helpers;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;

namespace Chronokeep.UI.Parts;

/// <summary>
/// A column of a list, which can be hidden and resized.
/// </summary>
/// <param name="key">What its width and whether it's hidden are saved under, so it must never change.</param>
/// <param name="header">The heading over the column.</param>
/// <param name="name">What it's called in the menu to pick columns, where there's room for more than the heading.</param>
/// <param name="width">How wide it is until it's resized.</param>
/// <param name="hidden">Whether it's hidden until it's picked.</param>
internal abstract class ListColumn(string key, string header, string name, double width, bool hidden)
{
    public string Key { get; } = key;
    public string Header { get; set; } = header;
    public string Name { get; } = name;
    public double DefaultWidth { get; } = width;
    public bool DefaultHidden { get; } = hidden;
    public double Width { get; set; } = width;
    public bool Hidden { get; set; } = hidden;
    /// <summary>False when the event doesn't use the column. It's left out, but how it was set up is kept.</summary>
    public bool Available { get; set; } = true;
    /// <summary>
    /// Takes up whatever width the other columns leave, but never less than <see cref="Width"/>. Only works in a list
    /// that doesn't scroll sideways.
    /// </summary>
    public bool Fill { get; init; } = false;
}

/// <param name="text">What the column shows for an item.</param>
internal sealed class ListColumn<T>(string key, string header, string name, double width, Func<T, string?> text, bool hidden = false)
    : ListColumn(key, header, name, width, hidden)
{
    public Func<T, string?> Text { get; } = text;
}

/// <summary>
/// The columns of a list. Only what was changed from how the columns start out is saved, in one setting for each list,
/// so columns added later show up.
/// </summary>
internal sealed class ListColumns
{
    internal const double MIN_WIDTH = 15;
    internal const double MAX_WIDTH = 1000;

    /// <summary>What was changed about a column. Null for what wasn't.</summary>
    internal sealed class Change
    {
        public double? Width { get; set; }
        public bool? Hidden { get; set; }
    }

    private static readonly JsonSerializerOptions saveOptions = new() { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    private readonly IdbInterface? database;
    private readonly string? setting;

    public ListColumns(IdbInterface database, string setting, IReadOnlyList<ListColumn> columns)
    {
        this.database = database;
        this.setting = setting;
        All = columns;
        Load();
        Visible = FindVisible();
    }

    /// <summary>
    /// Columns that stay as they're made: they can't be resized or hidden, and nothing about them is saved.
    /// </summary>
    public ListColumns(IReadOnlyList<ListColumn> columns)
    {
        All = columns;
        Visible = FindVisible();
    }

    public IReadOnlyList<ListColumn> All { get; }
    /// <summary>Whether the columns stay as they're made, with nothing to resize, pick or save.</summary>
    public bool Fixed => null == setting;
    /// <summary>The columns shown, in order.</summary>
    public IReadOnlyList<ListColumn> Visible { get; private set; }

    /// <summary>A column was resized.</summary>
    public event Action? Resized;
    /// <summary>A column was hidden or shown.</summary>
    public event Action? VisibleChanged;
    /// <summary>The items in the list may show something else now.</summary>
    public event Action? ItemsChanged;

    /// <summary>Has the rows on screen show their items again, for when something about them changed.</summary>
    public void RefreshRows() => ItemsChanged?.Invoke();

    private List<ListColumn> FindVisible() => [.. All.Where(c => c is { Available: true, Hidden: false })];

    /// <summary>Resizes a column. It isn't saved until <see cref="Save"/>, since this is called over and over while dragging.</summary>
    public void Resize(ListColumn column, double width)
    {
        width = Math.Clamp(Math.Round(width), MIN_WIDTH, MAX_WIDTH);
        if (width.Equals(column.Width)) return;
        column.Width = width;
        Resized?.Invoke();
    }

    /// <summary>Hides or shows a column and saves it. The last column showing can't be hidden.</summary>
    public void SetHidden(ListColumn column, bool hidden)
    {
        if (column.Hidden == hidden || (hidden && Visible.Count <= 1 && Visible.Contains(column))) return;
        column.Hidden = hidden;
        Visible = FindVisible();
        VisibleChanged?.Invoke();
        Save();
    }

    /// <summary>
    /// Leaves a column out, or puts it back, for when what the list shows doesn't need it. Not saved, since it's
    /// worked out again each time.
    /// </summary>
    public void SetAvailable(ListColumn column, bool available)
    {
        if (column.Available == available) return;
        column.Available = available;
        Visible = FindVisible();
        VisibleChanged?.Invoke();
    }

    /// <summary>
    /// How wide each of some columns is in a row the given width. A column that fills gets what the others leave.
    /// </summary>
    /// <param name="shown">The columns in the row, in order.</param>
    /// <param name="available">The width of the row, or infinity to give every column its own width.</param>
    internal static double[] Widths(IReadOnlyList<ListColumn> shown, double available)
    {
        double[] output = new double[shown.Count];
        double used = 0;
        int fill = -1;
        for (int i = 0; i < shown.Count; i++)
        {
            output[i] = shown[i].Width;
            used += shown[i].Width;
            if (shown[i].Fill && fill < 0)
            {
                fill = i;
            }
        }
        if (0 <= fill && false == double.IsInfinity(available) && available > used)
        {
            output[fill] += available - used;
        }
        return output;
    }

    /// <summary>Puts every column back to how it started out.</summary>
    public void Reset()
    {
        foreach (ListColumn column in All)
        {
            column.Width = column.DefaultWidth;
            column.Hidden = column.DefaultHidden;
        }
        Visible = FindVisible();
        VisibleChanged?.Invoke();
        Save();
    }

    /// <summary>Shows the columns in a list, under their headings.</summary>
    /// <param name="onItem">Called when a row is given an item, for anything about the row other than its columns.</param>
    public void Attach<T>(ListBox list, ColumnHeader header, Action<ColumnRow<T>, T>? onItem = null) where T : class
    {
        header.Columns = this;
        // Rows are reused as the list scrolls and updates.
        list.ItemTemplate = new FuncDataTemplate<T>((_, _) => new ColumnRow<T>(this, onItem), supportsRecycling: true);
    }

    private void Load()
    {
        if (null == database || null == setting) return;
        Dictionary<string, Change>? changes = null;
        try
        {
            string? saved = PendingSave(database, setting) ?? database.GetAppSetting(setting)?.Value;
            if (!string.IsNullOrEmpty(saved))
            {
                changes = JsonSerializer.Deserialize<Dictionary<string, Change>>(saved);
            }
        }
        catch (Exception ex)
        {
            Log.E("UI.Parts.ListColumns", $"Unable to read the saved columns, using the usual ones. {ex.Message}");
        }
        if (changes == null) return;
        foreach (ListColumn column in All)
        {
            if (!changes.TryGetValue(column.Key, out Change? change) || change == null) continue;
            column.Width = Math.Clamp(change.Width ?? column.DefaultWidth, MIN_WIDTH, MAX_WIDTH);
            column.Hidden = change.Hidden ?? column.DefaultHidden;
        }
        // Something has to show for there to be headings to pick columns from.
        if (FindVisible().Count < 1)
        {
            foreach (ListColumn column in All)
            {
                column.Hidden = column.DefaultHidden;
            }
        }
    }

    public void Save()
    {
        if (null == database || null == setting) return;
        Dictionary<string, Change> changes = [];
        foreach (ListColumn column in All)
        {
            bool resized = !column.Width.Equals(column.DefaultWidth);
            bool toggled = column.Hidden != column.DefaultHidden;
            if (resized || toggled)
            {
                changes[column.Key] = new Change { Width = resized ? column.Width : null, Hidden = toggled ? column.Hidden : null };
            }
        }
        QueueSave(database, setting, JsonSerializer.Serialize(changes, saveOptions));
    }

    // Saving waits for the database, which can be busy saving results, so it's never done where the window would wait for it.
    // They're saved in order, and one that's still waiting is what's loaded if the list is opened again.
    private static readonly Dictionary<(IdbInterface, string), string> pending = [];
    private static Task lastSave = Task.CompletedTask;

    private static string? PendingSave(IdbInterface database, string setting)
    {
        lock (pending)
        {
            return pending.GetValueOrDefault((database, setting));
        }
    }

    private static void QueueSave(IdbInterface database, string setting, string value)
    {
        lock (pending)
        {
            pending[(database, setting)] = value;
            lastSave = lastSave.ContinueWith(_ =>
            {
                try
                {
                    database.SetAppSetting(setting, value);
                }
                catch (Exception ex)
                {
                    Log.E("UI.Parts.ListColumns", $"Unable to save the columns. {ex.Message}");
                }
                lock (pending)
                {
                    if (pending.GetValueOrDefault((database, setting)) == value)
                    {
                        pending.Remove((database, setting));
                    }
                }
            }, TaskScheduler.Default);
        }
    }

    /// <summary>Finishes once everything waiting to be saved has been.</summary>
    internal static Task Saved()
    {
        lock (pending)
        {
            return lastSave;
        }
    }
}

/// <summary>
/// A row of a list with <see cref="ListColumns"/>. Only the columns showing are made, and their text is set directly rather
/// than bound, since drawing the rows is nearly all of what updating a list takes.
/// </summary>
internal sealed class ColumnRow<T> : Panel where T : class
{
    private readonly ListColumns columns;
    private readonly Action<ColumnRow<T>, T>? onItem;
    private IReadOnlyList<ListColumn> built = [];

    public ColumnRow(ListColumns columns, Action<ColumnRow<T>, T>? onItem)
    {
        this.columns = columns;
        this.onItem = onItem;
        Build();
    }

    private void Build()
    {
        built = columns.Visible;
        Children.Clear();
        Children.AddRange(built.Select(_ => new TextBlock { Margin = new Thickness(4) }));
        Fill();
    }

    private void Fill()
    {
        T? item = DataContext as T;
        for (int i = 0; i < built.Count; i++)
        {
            ((TextBlock)Children[i]).Text = item == null ? "" : ((ListColumn<T>)built[i]).Text(item);
        }
        if (item != null)
        {
            onItem?.Invoke(this, item);
        }
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        Fill();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        columns.Resized += InvalidateMeasure;
        columns.VisibleChanged += Build;
        columns.ItemsChanged += Fill;
        if (!ReferenceEquals(built, columns.Visible))
        {
            Build();
        }
        InvalidateMeasure();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        columns.Resized -= InvalidateMeasure;
        columns.VisibleChanged -= Build;
        columns.ItemsChanged -= Fill;
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        double[] widths = ListColumns.Widths(built, availableSize.Width);
        double width = 0;
        double height = 0;
        for (int i = 0; i < built.Count; i++)
        {
            Children[i].Measure(new Size(widths[i], double.PositiveInfinity));
            width += built[i].Width;
            height = Math.Max(height, Children[i].DesiredSize.Height);
        }
        return new Size(width, height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        double[] widths = ListColumns.Widths(built, finalSize.Width);
        double x = 0;
        for (int i = 0; i < built.Count; i++)
        {
            Children[i].Arrange(new Rect(x, 0, widths[i], finalSize.Height));
            x += widths[i];
        }
        return finalSize;
    }
}

/// <summary>
/// The headings over a list with <see cref="ListColumns"/>. Dragging the edge of one resizes its column, and right-clicking
/// them picks which columns show.
/// </summary>
public sealed class ColumnHeader : Panel
{
    // How close to the edge of a heading the mouse has to be to drag it.
    private const double EDGE = 5;
    private static readonly Cursor resizeCursor = new(StandardCursorType.SizeWestEast);

    private ListColumns? columns;
    private IReadOnlyList<ListColumn> built = [];
    private readonly List<(MenuItem Item, ListColumn Column)> menuItems = [];
    private ListColumn? dragging;
    private double dragStart;
    private double dragWidth;

    public ColumnHeader()
    {
        // Without a background only the text would react to the mouse.
        Background = Brushes.Transparent;
    }

    internal ListColumns? Columns
    {
        get => columns;
        set
        {
            if (columns != null)
            {
                columns.Resized -= InvalidateMeasure;
                columns.VisibleChanged -= Build;
            }
            columns = value;
            if (columns == null) return;
            columns.Resized += InvalidateMeasure;
            columns.VisibleChanged += Build;
            // Fixed columns have nothing to resize or pick.
            if (columns.Fixed)
            {
                menuItems.Clear();
                ContextMenu = null;
                ToolTip.SetTip(this, null);
            }
            else
            {
                BuildMenu(columns);
                ToolTip.SetTip(this, "Drag the edge of a heading to resize its column. Right-click to pick which columns show.");
            }
            Build();
        }
    }

    private void BuildMenu(ListColumns from)
    {
        menuItems.Clear();
        ContextMenu menu = new();
        foreach (ListColumn column in from.All.Where(c => c.Available))
        {
            // Stays open so several can be picked.
            MenuItem item = new() { Header = column.Name, ToggleType = MenuItemToggleType.CheckBox, StaysOpenOnClick = true };
            item.Click += (_, _) =>
            {
                from.SetHidden(column, !column.Hidden);
                UpdateMenu();
            };
            menuItems.Add((item, column));
            menu.Items.Add(item);
        }
        menu.Items.Add(new Separator());
        MenuItem reset = new() { Header = "Reset columns" };
        reset.Click += (_, _) => from.Reset();
        menu.Items.Add(reset);
        ContextMenu = menu;
    }

    private void UpdateMenu()
    {
        foreach ((MenuItem item, ListColumn column) in menuItems)
        {
            item.IsChecked = !column.Hidden;
            item.IsEnabled = column.Hidden || built.Count > 1;
        }
    }

    // A heading and the line at its edge for each column.
    private void Build()
    {
        built = columns!.Visible;
        Children.Clear();
        foreach (ListColumn column in built)
        {
            Children.Add(new TextBlock { Text = column.Header, Margin = new Thickness(4), IsHitTestVisible = false });
            Children.Add(new Border { Width = 1, Margin = new Thickness(0, 6), Background = Brushes.Gray, Opacity = 0.4, HorizontalAlignment = HorizontalAlignment.Right, IsHitTestVisible = false });
        }
        UpdateMenu();
        InvalidateMeasure();
    }

    /// <summary>The column whose edge is at a spot, if there is one.</summary>
    private ListColumn? EdgeAt(double x)
    {
        ListColumn? output = null;
        if (null == columns || columns.Fixed) return output;
        double nearest = EDGE;
        double edge = 0;
        foreach (ListColumn column in built)
        {
            edge += column.Width;
            if (Math.Abs(edge - x) > nearest) continue;
            nearest = Math.Abs(edge - x);
            output = column;
        }
        return output;
    }

    // Measured in the window, since resizing can scroll the headings under the mouse.
    private double WindowX(PointerEventArgs e) => e.GetPosition(TopLevel.GetTopLevel(this)).X;

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        dragging = EdgeAt(e.GetPosition(this).X);
        if (dragging == null) return;
        dragStart = WindowX(e);
        dragWidth = dragging.Width;
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (dragging != null)
        {
            columns!.Resize(dragging, dragWidth + WindowX(e) - dragStart);
            return;
        }
        Cursor = EdgeAt(e.GetPosition(this).X) == null ? null : resizeCursor;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        StopDragging();
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        StopDragging();
    }

    private void StopDragging()
    {
        if (dragging == null) return;
        bool resized = !dragging.Width.Equals(dragWidth);
        dragging = null;
        if (resized)
        {
            columns!.Save();
        }
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        double[] widths = ListColumns.Widths(built, availableSize.Width);
        double width = 0;
        double height = 0;
        for (int i = 0; i < Children.Count; i++)
        {
            Children[i].Measure(new Size(widths[i / 2], double.PositiveInfinity));
            height = Math.Max(height, Children[i].DesiredSize.Height);
            width += i % 2 == 0 ? built[i / 2].Width : 0;
        }
        return new Size(width, height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        double[] widths = ListColumns.Widths(built, finalSize.Width);
        double x = 0;
        for (int i = 0; i < Children.Count; i++)
        {
            double column = widths[i / 2];
            Children[i].Arrange(new Rect(x, 0, column, finalSize.Height));
            x += i % 2 == 1 ? column : 0;
        }
        return finalSize;
    }
}
