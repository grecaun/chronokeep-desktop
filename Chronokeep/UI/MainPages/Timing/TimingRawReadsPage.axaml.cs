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
using Avalonia.Collections;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Selection;
using Avalonia.Threading;
using Chronokeep.Database;
using Chronokeep.Helpers;
using Chronokeep.Interfaces.UI;
using Chronokeep.Objects;
using Chronokeep.Timing;
using Chronokeep.UI.Timing.Windows;
using Chronokeep.UI.Parts;
using Chronokeep.UI.Util;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Chronokeep.UI.MainPages.Timing;

public partial class TimingRawReadsPage : UserControl, ISubPage
{
    private readonly IdbInterface database;
    private readonly ITimingPage parent;
    private readonly Event? theEvent;
    private readonly IMainWindow mWindow;

    // The most places the list is changed in before it's quicker to replace it.
    private const int MAX_ROW_CHANGES = 100;
    /// <summary>The least time between updates while reads come in.</summary>
    internal static TimeSpan UpdateEvery { get; set; } = TimeSpan.FromMilliseconds(500);

    private readonly ListColumns columns;
    private AvaloniaList<ChipRead> shown = [];
    private bool updating;
    private bool updateAgain;
    // Goes up when something else is picked to show.
    private int filterVersion;

    public TimingRawReadsPage(ITimingPage parent, IdbInterface database, IMainWindow mWindow)
    {
        InitializeComponent();
        Log.D("UI.Timing.TimingRawReadsPage", "Page initialized.");
        this.parent = parent;
        this.database = database;
        this.mWindow = mWindow;
        theEvent = database.GetCurrentEvent();
        Log.D("UI.Timing.TimingRawReadsPage", "Current event fetched.");
        columns = new ListColumns(database, Constants.Settings.RAW_READS_COLUMNS, Columns());
        columns.Attach<ChipRead>(UpdateListView, HeaderPanel);
        ShowReads();
        Log.D("UI.Timing.TimingRawReadsPage", "View updated.");
        this.mWindow = mWindow;
        if (parent is not MinTimingPage) return;
        DoneButton.IsEnabled = false;
        DoneButton.IsVisible = false;
    }

    private static List<ListColumn> Columns() =>
    [
        new ListColumn<ChipRead>("Box", "Box", "Box", 80, r => r.Box),
        new ListColumn<ChipRead>("Location", "Location", "Location", 80, r => r.LocationName),
        new ListColumn<ChipRead>("Chip", "Chip", "Chip", 120, r => r.ChipNumber),
        new ListColumn<ChipRead>("Bib", "Bib", "Bib", 70, r => r.Bib),
        new ListColumn<ChipRead>("Name", "Name", "Name", 140, r => r.Name),
        new ListColumn<ChipRead>("Clock", "Clock", "Clock", 170, r => r.TimeString),
        new ListColumn<ChipRead>("NetTime", "Net Time", "Net Time", 100, r => r.NetTime),
        new ListColumn<ChipRead>("Status", "Status", "Status", 100, r => r.StatusName),
        new ListColumn<ChipRead>("Type", "Type", "Type", 100, r => r.TypeName),
    ];

    public void UpdateView()
    {
        Log.D("UI.Timing.TimingRawReadsPage", "Update View called.");
        UpdateReads();
    }

    // Called each time reads are processed.
    public void CancelableUpdateView(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        UpdateReads();
    }

    public void Search(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        ShowReads();
    }

    /// <summary>What's picked on the Timing page and this one to choose which reads show. Safe mode only has what's on this one.</summary>
    private sealed record Filters(SortType Sort, PeopleType People, string Search, bool ManualOnly, string Location, bool IgnoredOnly, string Reader);

    private Filters CurrentFilters() => new(parent.GetSortType(), parent.GetPeopleType(), parent.GetSearchValue(),
        OnlyManualBox.IsChecked == true, parent.GetLocation(), OnlyIgnoreBox.IsChecked == true, parent.GetReader());

    private List<ChipRead> FetchReads() => parent is MinTimingPage
        ? database.GetChipReadsSafemode(theEvent!.Identifier)
        : database.GetChipReads(theEvent!.Identifier);

    private static string[] ReaderNames(List<ChipRead> reads) => ["All Readers", .. reads.Select(read => read.Box).Distinct()];

    /// <summary>Shows the reads for what's picked now, from the end of the list, with nothing selected.</summary>
    private void ShowReads() => ReloadReads(toEnd: true);

    /// <summary>Shows the reads again after changing the ones selected, without leaving the spot in the list.</summary>
    private void ShowChangedReads() => ReloadReads(toEnd: false);

    private void ReloadReads(bool toEnd)
    {
        if (theEvent == null) return;
        // Anything still being fetched is for what was picked before.
        filterVersion++;
        List<ChipRead> reads = FetchReads();
        parent.SetReaders(ReaderNames(reads), true);
        SortWorker(reads, CurrentFilters());
        UpdateListView.SelectedItems?.Clear();
        ApplyReads(reads);
        if (toEnd)
        {
            ScrollToEnd();
        }
    }

    /// <summary>
    /// Adds new reads to the list while it's open. The reads are fetched and sorted in the background and only the rows
    /// that are different are changed, so what's selected and the spot in the list stay as they are.
    /// </summary>
    internal async void UpdateReads()
    {
        if (theEvent == null) return;
        updateAgain = true;
        // Reads can come in faster than it's worth showing them, so anything more is shown by the update that's going.
        if (updating) return;
        updating = true;
        try
        {
            while (updateAgain && TopLevel.GetTopLevel(this) != null)
            {
                updateAgain = false;
                int version = filterVersion;
                Filters filters = CurrentFilters();
                (List<ChipRead> reads, string[] readers) = await Task.Run(() =>
                {
                    List<ChipRead> fetched = FetchReads();
                    string[] names = ReaderNames(fetched);
                    SortWorker(fetched, filters);
                    return (fetched, names);
                });
                // Left for another page while these were fetched.
                if (TopLevel.GetTopLevel(this) == null) return;
                if (version != filterVersion)
                {
                    // Something else was picked while these were fetched, which showed every read there was then.
                    updateAgain = true;
                    continue;
                }
                // There's nothing but All Readers when the reads couldn't be fetched because the database was busy.
                if (readers.Length > 1)
                {
                    parent.SetReaders(readers, true);
                    bool follow = IsAtEnd() && UpdateListView.SelectedItems is not { Count: > 0 };
                    ApplyReads(reads);
                    if (follow)
                    {
                        ScrollToEnd();
                    }
                }
                await Task.Delay(UpdateEvery);
            }
        }
        catch (Exception ex)
        {
            Log.E("UI.Timing.TimingRawReadsPage", $"Error updating the reads. {ex.Message}");
        }
        finally
        {
            updating = false;
        }
    }

    private bool IsAtEnd() => UpdateListView.Scroll is not { } scroll || scroll.Offset.Y + scroll.Viewport.Height >= scroll.Extent.Height - 1;

    private void ScrollToEnd()
    {
        if (shown.Count < 1) return;
        Dispatcher.UIThread.Post(() => UpdateListView.ScrollIntoView(shown.Count - 1));
    }

    private void ApplyReads(List<ChipRead> reads)
    {
        // Every row is the same height, so the ones in view are held in place by how many rows were put in or taken out above them.
        IScrollable? scroll = UpdateListView.Scroll;
        double spot = scroll?.Offset.Y ?? 0;
        double rowHeight = shown.Count > 0 ? (scroll?.Extent.Height ?? 0) / shown.Count : 0;
        int top = rowHeight > 0 ? (int)Math.Ceiling(spot / rowHeight) : 0;
        List<ChipRead> inView = spot > 0 ? [.. shown.Skip(top)] : [];
        bool replaced = !ChangeRows(reads);
        if (replaced)
        {
            ReplaceRows(reads);
        }
        if (inView.Count > 0)
        {
            // The first one in view that's still there.
            HashSet<ChipRead> still = new(reads, ReferenceEqualityComparer.Instance);
            int kept = inView.FindIndex(still.Contains);
            int moved = kept < 0 ? 0 : reads.IndexOf(inView[kept]) - (top + kept);
            if (replaced || moved != 0)
            {
                UpdateListView.UpdateLayout();
                scroll!.Offset = scroll.Offset.WithY(Math.Max(0, spot + (moved * rowHeight)));
            }
        }
        // Processing a read changes its status, and the read itself is the same one.
        columns.RefreshRows();
    }

    /// <summary>
    /// Takes out the rows that are gone and puts in the new ones. The list keeps everything else about itself.
    /// </summary>
    /// <returns>False if nothing was done since the rows are too different, or the ones that stay changed places.</returns>
    private bool ChangeRows(List<ChipRead> reads)
    {
        if (shown.Count < 1) return false;
        HashSet<ChipRead> wanted = new(reads, ReferenceEqualityComparer.Instance);
        HashSet<ChipRead> had = new(shown, ReferenceEqualityComparer.Instance);
        // Nothing can be changed in place unless the ones that stay are in the same order.
        using (IEnumerator<ChipRead> kept = shown.Where(wanted.Contains).GetEnumerator())
        {
            int changes = shown.Count(read => !wanted.Contains(read));
            bool adding = false;
            foreach (ChipRead read in reads)
            {
                if (had.Contains(read))
                {
                    adding = false;
                    if (!kept.MoveNext() || !ReferenceEquals(kept.Current, read)) return false;
                }
                else if (!adding)
                {
                    adding = true;
                    changes++;
                }
            }
            if (changes > MAX_ROW_CHANGES) return false;
        }
        for (int i = shown.Count - 1; i >= 0; i--)
        {
            if (!wanted.Contains(shown[i]))
            {
                shown.RemoveAt(i);
            }
        }
        for (int i = 0; i < reads.Count; i++)
        {
            if (had.Contains(reads[i])) continue;
            int start = i;
            while (i + 1 < reads.Count && !had.Contains(reads[i + 1]))
            {
                i++;
            }
            shown.InsertRange(start, reads.GetRange(start, i - start + 1));
        }
        return true;
    }

    /// <summary>Puts in a whole new list, then selects the same reads.</summary>
    private void ReplaceRows(List<ChipRead> reads)
    {
        HashSet<int> selected = [.. UpdateListView.SelectedItems?.OfType<ChipRead>().Select(read => read.ReadId) ?? []];
        shown = [.. reads];
        UpdateListView.ItemsSource = shown;
        if (selected.Count < 1) return;
        using (UpdateListView.Selection.BatchUpdate())
        {
            for (int i = 0; i < reads.Count; i++)
            {
                if (selected.Contains(reads[i].ReadId))
                {
                    UpdateListView.Selection.Select(i);
                }
            }
        }
    }

    public void Closing() { }

    public static void UpdateDatabase() { }

    public void KeyboardCtrlA() { }

    public void KeyboardCtrlS() { }

    public void KeyboardCtrlZ() { }

    private static void SortWorker(
        List<ChipRead> reads,
        Filters filters
        )
    {
        (SortType sortType, PeopleType peopleType, string search, bool manualOnly, string location, bool ignoredOnly, string reader) = filters;
        if (peopleType == PeopleType.UNKNOWN)
        {
            reads.RemoveAll(read => read.Name.Length > 0);
        }
        reads.RemoveAll(read => read.IsNotMatch(search));
        if (manualOnly)
        {
            reads.RemoveAll(read => read.Type == Constants.Timing.CHIPREAD_TYPE_CHIP);
        }
        if (ignoredOnly)
        {
            reads.RemoveAll(read =>
                read.Status != Constants.Timing.CHIPREAD_STATUS_DNF_IGNORE
                && read.Status != Constants.Timing.CHIPREAD_STATUS_DNS_IGNORE
                && read.Status != Constants.Timing.CHIPREAD_STATUS_IGNORE
                );
        }
        if (!string.IsNullOrEmpty(location) && !location.Equals("All Locations", StringComparison.OrdinalIgnoreCase))
        {
            reads.RemoveAll(read => !read.LocationName.Equals(location, StringComparison.OrdinalIgnoreCase));
        }
        if (!string.IsNullOrEmpty(reader) && !reader.Equals("All Readers", StringComparison.OrdinalIgnoreCase))
        {
            reads.RemoveAll(read => !read.Box.Equals(reader, StringComparison.OrdinalIgnoreCase));
        }
        if (sortType == SortType.BIB)
        {
            reads.Sort((one, two) => InOrder(ChipRead.CompareByBib(one, two), one, two));
        }
        else
        {
            reads.Sort((one, two) => InOrder(one.CompareTo(two), one, two));
        }
    }

    // Reads at the same time go in the order they were saved, so they don't trade places each time they're sorted.
    private static int InOrder(int compared, ChipRead one, ChipRead two) => compared != 0 ? compared : one.ReadId.CompareTo(two.ReadId);

    private void OnlyIgnoreBox_Unchecked(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        Log.D("UI.Timing.TimingRawReadsPage", "Manual entries only box checked status changed.");
        ShowReads();
    }

    private void OnlyManualBox_Unchecked(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        Log.D("UI.Timing.TimingRawReadsPage", "Manual entries only box checked status changed.");
        ShowReads();
    }

    private void DeleteButton_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        Log.D("UI.Timing.TimingRawReadsPage", "Delete clicked.");
        string message = "Are you sure you wish to delete these records? They cannot be recovered if you have no other record of them.";
        if (UpdateListView.SelectedItems?.Cast<ChipRead>().Any(read => read.IsRemote) == true)
        {
            message += "\n\nSome are from a remote reader, and can come back the next time remote reads are turned on. To keep them out of the results, use Set Ignored instead.";
        }
        DialogBox.AsyncShow(
            message,
            "Yes",
            "No",
            () =>
            {
                List<ChipRead> readsToDelete = [];
                // Nothing selected means nothing to delete, so don't reset results.
                if (UpdateListView.SelectedItems == null || UpdateListView.SelectedItems.Count < 1) return;
                readsToDelete.AddRange(UpdateListView.SelectedItems.Cast<ChipRead>());
                database.DeleteChipReads(readsToDelete);
                TimingWorker.Recalculate(database, theEvent!.Identifier);
                mWindow.NetworkClearResults();
                ShowChangedReads();
                parent.NotifyTimingWorker();
            });
    }

    private void IgnoreButton_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        Log.D("UI.Timing.TimingRawReadsPage", "Ignore Button clicked.");
        // Nothing selected means nothing to change, so don't reset results or open the shift window.
        if (UpdateListView.SelectedItems == null || UpdateListView.SelectedItems.Count < 1) return;
        List<ChipRead> newChipReads = [];
        foreach (ChipRead read in UpdateListView.SelectedItems)
        {
            switch (read.Status)
            {
                // Check what the previous status was. If it was FORCE_IGNORE, then we can set to NONE
                case Constants.Timing.CHIPREAD_STATUS_IGNORE:
                    read.Status = Constants.Timing.CHIPREAD_STATUS_NONE;
                    break;
                // Else if it's DNF, we need to use the special status of DNF ignore
                // so we can restore it to DNF status if we want to un-ignore the read.
                case Constants.Timing.CHIPREAD_STATUS_DNF:
                    read.Status = Constants.Timing.CHIPREAD_STATUS_DNF_IGNORE;
                    break;
                case Constants.Timing.CHIPREAD_STATUS_DNF_IGNORE:
                    read.Status = Constants.Timing.CHIPREAD_STATUS_DNF;
                    break;
                // Treat DNS the same as DNF.
                case Constants.Timing.CHIPREAD_STATUS_DNS:
                    read.Status = Constants.Timing.CHIPREAD_STATUS_DNS_IGNORE;
                    break;
                case Constants.Timing.CHIPREAD_STATUS_DNS_IGNORE:
                    read.Status = Constants.Timing.CHIPREAD_STATUS_DNS;
                    break;
                // These reads are not DNF or DNS. Don't modify announcer reads.
                default:
                {
                    if (read.Status != Constants.Timing.CHIPREAD_STATUS_ANNOUNCER_SEEN &&
                        read.Status != Constants.Timing.CHIPREAD_STATUS_ANNOUNCER_USED)
                    {
                        read.Status = Constants.Timing.CHIPREAD_STATUS_IGNORE;
                    }

                    break;
                }
            }

            newChipReads.Add(read);
        }
        database.SetChipReadStatuses(newChipReads);
        TimingWorker.Recalculate(database, theEvent!.Identifier);
        mWindow.NetworkClearResults();
        ShowChangedReads();
        parent.NotifyTimingWorker();
    }

    private void ChangeDNS_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        Log.D("UI.Timing.TimingRawReadsPage", "ChangeDNS Button clicked.");
        // Nothing selected means nothing to change, so don't reset results or open the shift window.
        if (UpdateListView.SelectedItems == null || UpdateListView.SelectedItems.Count < 1) return;
        List<ChipRead> newChipReads = [];
        foreach (ChipRead read in UpdateListView.SelectedItems)
        {
            // Check what the previous status was. If it was STATUS_DNS we change it to NONE
            read.Status = read.Status == Constants.Timing.CHIPREAD_STATUS_DNS ? Constants.Timing.CHIPREAD_STATUS_NONE :
                // Else set it to DNS
                Constants.Timing.CHIPREAD_STATUS_DNS;
            newChipReads.Add(read);
        }
        database.SetChipReadStatuses(newChipReads);
        TimingWorker.Recalculate(database, theEvent!.Identifier);
        mWindow.NetworkClearResults();
        ShowChangedReads();
        parent.NotifyTimingWorker();
    }

    private void ChangeDNF_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        Log.D("UI.Timing.TimingRawReadsPage", "ChangeDNF Button clicked.");
        // Nothing selected means nothing to change, so don't reset results or open the shift window.
        if (UpdateListView.SelectedItems == null || UpdateListView.SelectedItems.Count < 1) return;
        List<ChipRead> newChipReads = [];
        foreach (ChipRead read in UpdateListView.SelectedItems)
        {
            // Check what the previous status was. If it was STATUS_DNF we change it to NONE
            read.Status = read.Status == Constants.Timing.CHIPREAD_STATUS_DNF ? Constants.Timing.CHIPREAD_STATUS_NONE :
                // Else set it to DNF
                Constants.Timing.CHIPREAD_STATUS_DNF;
            newChipReads.Add(read);
        }
        database.SetChipReadStatuses(newChipReads);
        TimingWorker.Recalculate(database, theEvent!.Identifier);
        mWindow.NetworkClearResults();
        ShowChangedReads();
        parent.NotifyTimingWorker();
    }

    private void Shift_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        Log.D("UI.Timing.TimingRawReadsPage", "Shift button clicked.");
        // Nothing selected means nothing to change, so don't reset results or open the shift window.
        if (UpdateListView.SelectedItems == null || UpdateListView.SelectedItems.Count < 1) return;
        List<ChipRead> localReads = [];
        localReads.AddRange(UpdateListView.SelectedItems.Cast<ChipRead>());
        EditRawReadsWindow editRawReadsWindow = new(parent, database, localReads);
        editRawReadsWindow.ShowDialog((Window)mWindow);
    }

    private void GlobalIgnore_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        Log.D("UI.Timing.TimingRawReadsPage", "Ignore Chip Button clicked.");
        // Nothing selected means nothing to change, so don't reset results or open the shift window.
        if (UpdateListView.SelectedItems == null || UpdateListView.SelectedItems.Count < 1) return;
        // Only reads from a chip can be ignored by chip; manual entries have no chip number.
        // Skip chips that are already ignored so the list doesn't fill with repeats.
        HashSet<string> alreadyIgnored = new(Globals.GetIgnoredChips().Select(c => c.Chip), ChipMatch.Comparer);
        List<BibChipAssociation> bibChips = [.. UpdateListView.SelectedItems.Cast<ChipRead>()
            .Where(read => read.Type == Constants.Timing.CHIPREAD_TYPE_CHIP && read.ChipNumber.Trim().Length > 0)
            .Select(read => read.ChipNumber.Trim())
            .Distinct()
            .Where(chip => !alreadyIgnored.Contains(chip))
            .Select(chip => new BibChipAssociation { Bib = chip, Chip = chip })];
        if (bibChips.Count < 1) return;
        database.AddBibChipAssociation(-1, bibChips);
        Globals.UpdateIgnoredChips(database);
    }

    private void DoneButton_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        Log.D("UI.Timing.TimingRawReadsPage", "Done Button clicked.");
        parent.SetReaders([], false);
        parent.LoadMainDisplay();
    }
}
