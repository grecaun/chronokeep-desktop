using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using Chronokeep.Objects;
using Chronokeep.Test.UI.Infrastructure;
using Chronokeep.UI.MainPages;
using Chronokeep.UI.MainPages.Timing;
using Chronokeep.UI.Parts;

namespace Chronokeep.Test.UI
{
    /// <summary>
    /// Raw reads show new reads while they're open, without losing what's selected or the spot in the list.
    /// </summary>
    public class RawReadsUpdateTests : UiTestBase
    {
        private readonly TimeSpan updateEvery = TimingRawReadsPage.UpdateEvery;
        private Event theEvent = new();
        private TimingPage timing = null!;

        public RawReadsUpdateTests() => TimingRawReadsPage.UpdateEvery = TimeSpan.FromMilliseconds(20);

        public override void Dispose()
        {
            TimingRawReadsPage.UpdateEvery = updateEvery;
            base.Dispose();
        }

        private async Task<TimingRawReadsPage> Open(int reads)
        {
            theEvent = AddEvent(makeCurrent: true);
            AddDistance(theEvent.Identifier);
            // Every other second, so there's room to add some in between.
            Db.AddChipReads([.. Enumerable.Range(1, reads).Select(i => NewRead(theEvent.Identifier, (1000 + i).ToString(), i * 2))]);
            timing = new TimingPage(MainWindow, Db);
            Host(timing);
            await Settle(50);
            Click(Find<Button>(timing, "RawButton"));
            await Settle(50);
            return Assert.IsType<TimingRawReadsPage>(Find<ContentControl>(timing, "TimingFrame").Content);
        }

        private static ListBox List(TimingRawReadsPage page) => Find<ListBox>(page, "UpdateListView");
        private static List<string> Chips(TimingRawReadsPage page) => [.. List(page).ItemsSource!.Cast<ChipRead>().Select(r => r.ChipNumber)];
        private static List<string> Selected(TimingRawReadsPage page) => [.. List(page).SelectedItems!.Cast<ChipRead>().Select(r => r.ChipNumber).Order()];

        private static void Select(TimingRawReadsPage page, params string[] chips)
        {
            foreach (ChipRead read in List(page).ItemsSource!.Cast<ChipRead>().Where(r => chips.Contains(r.ChipNumber)).ToList())
            {
                List(page).SelectedItems!.Add(read);
            }
            Pump();
        }

        /// <summary>The chip on the first row that's fully in view.</summary>
        private static string TopChip(TimingRawReadsPage page) => List(page).GetVisualDescendants().OfType<ListBoxItem>()
            .Where(row => row.IsEffectivelyVisible && row.DataContext is ChipRead && row.TranslatePoint(default, List(page))!.Value.Y > -1)
            .MinBy(row => row.TranslatePoint(default, List(page))!.Value.Y)!.DataContext is ChipRead read ? read.ChipNumber : "";

        // What processing new reads does.
        private async Task Update()
        {
            timing.UpdateView();
            await Settle(100);
        }

        [AvaloniaFact]
        public async Task New_reads_show_without_losing_whats_selected()
        {
            TimingRawReadsPage page = await Open(5);
            Select(page, "1002", "1004");

            Db.AddChipReads([NewRead(theEvent.Identifier, "early", 3), NewRead(theEvent.Identifier, "late", 100)]);
            await Update();

            Assert.Equal(["1001", "early", "1002", "1003", "1004", "1005", "late"], Chips(page));
            Assert.Equal(["1002", "1004"], Selected(page));
        }

        [AvaloniaFact]
        public async Task Deleted_reads_go_and_the_rest_stay_selected()
        {
            TimingRawReadsPage page = await Open(5);
            Select(page, "1002", "1004");

            Db.DeleteChipReads([.. Db.GetChipReads(theEvent.Identifier).Where(r => r.ChipNumber is "1001" or "1002")]);
            await Update();

            Assert.Equal(["1003", "1004", "1005"], Chips(page));
            Assert.Equal(["1004"], Selected(page));
        }

        [AvaloniaFact]
        public async Task Whats_selected_is_kept_when_the_whole_list_is_replaced()
        {
            TimingRawReadsPage page = await Open(5);
            Select(page, "1002", "1004");

            // A read that changes places, as when its time is edited.
            ChipRead moved = Db.GetChipReads(theEvent.Identifier).Single(r => r.ChipNumber == "1002");
            moved.TimeSeconds += 100;
            await Update();

            Assert.Equal(["1001", "1003", "1004", "1005", "1002"], Chips(page));
            Assert.Equal(["1002", "1004"], Selected(page));
        }

        [AvaloniaFact]
        public async Task The_spot_in_the_list_stays_while_reads_are_selected_or_its_scrolled_up()
        {
            TimingRawReadsPage page = await Open(300);
            Assert.Contains("1300", Shown(page));
            Select(page, "1298");

            Db.AddChipReads([.. Enumerable.Range(0, 50).Select(i => NewRead(theEvent.Identifier, $"a{i}", 1000 + i))]);
            await Update();
            Assert.Contains("1300", Shown(page));
            Assert.DoesNotContain("a49", Shown(page));

            List(page).SelectedItems!.Clear();
            List(page).ScrollIntoView(100);
            await Settle(50);
            string top = TopChip(page);
            Db.AddChipReads([NewRead(theEvent.Identifier, "last", 5000)]);
            await Update();
            Assert.Equal(top, TopChip(page));
        }

        [AvaloniaTheory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task Reads_added_further_up_dont_move_the_ones_in_view(bool selected)
        {
            TimingRawReadsPage page = await Open(300);
            List(page).ScrollIntoView(150);
            await Settle(50);
            string top = TopChip(page);
            if (selected)
            {
                Select(page, "1150");
            }

            Db.AddChipReads([.. Enumerable.Range(1, 5).Select(i => NewRead(theEvent.Identifier, $"early{i}", (i * 2) + 1))]);
            await Update();

            Assert.Equal(305, Chips(page).Count);
            Assert.Equal(top, TopChip(page));

            // Enough in different places to replace the whole list.
            Db.AddChipReads([.. Enumerable.Range(10, 130).Select(i => NewRead(theEvent.Identifier, $"more{i}", (i * 2) + 1))]);
            await Update();

            Assert.Equal(435, Chips(page).Count);
            Assert.Equal(top, TopChip(page));
            Assert.Equal(selected ? ["1150"] : [], Selected(page));
        }

        [AvaloniaFact]
        public async Task The_end_of_the_list_is_followed_when_nothing_is_selected()
        {
            TimingRawReadsPage page = await Open(300);
            Assert.Contains("1300", Shown(page));

            Db.AddChipReads([.. Enumerable.Range(0, 50).Select(i => NewRead(theEvent.Identifier, $"a{i}", 1000 + i))]);
            await Update();

            Assert.Contains("a49", Shown(page));
        }

        private static List<string> Shown(TimingRawReadsPage page) => [.. List(page).GetVisualDescendants().OfType<ListBoxItem>()
            .Where(row => row.IsEffectivelyVisible && row.DataContext is ChipRead && row.TranslatePoint(default, List(page)) is { } at && at.Y > -1 && at.Y < List(page).Bounds.Height - 5)
            .Select(row => ((ChipRead)row.DataContext!).ChipNumber)];

        [AvaloniaFact]
        public async Task The_row_with_the_keyboard_keeps_it()
        {
            TimingRawReadsPage page = await Open(5);
            Select(page, "1002");
            RowOf(List(page), List(page).SelectedItem!).Focus();
            Db.AddChipReads([NewRead(theEvent.Identifier, "early", 1)]);
            await Update();

            PressKey((InputElement)TopLevel.GetTopLevel(page)!.FocusManager!.GetFocusedElement()!, PhysicalKey.ArrowDown, Avalonia.Input.RawInputModifiers.Shift);

            Assert.Equal(["1002", "1003"], Selected(page));
        }

        [AvaloniaFact]
        public async Task Rows_show_the_new_status_of_a_read()
        {
            TimingRawReadsPage page = await Open(3);
            ChipRead read = Db.GetChipReads(theEvent.Identifier).Single(r => r.ChipNumber == "1002");
            Panel row = RowOf(List(page), read).GetVisualDescendants().OfType<ColumnRow<ChipRead>>().Single();
            string before = ((TextBlock)row.Children[7]).Text!;

            read.Status = Constants.Timing.CHIPREAD_STATUS_IGNORE;
            await Update();

            Assert.NotEqual(before, read.StatusName);
            Assert.Equal(read.StatusName, ((TextBlock)row.Children[7]).Text);
        }

        [AvaloniaFact]
        public async Task Changing_reads_doesnt_leave_the_spot_in_the_list()
        {
            TimingRawReadsPage page = await Open(300);
            List(page).ScrollIntoView(150);
            await Settle(50);
            Select(page, "1149");
            string top = TopChip(page);

            Click(Find<Button>(page, "IgnoreButton"));
            await Settle(50);

            Assert.Empty(Selected(page));
            Assert.Equal(top, TopChip(page));
        }

        [AvaloniaFact]
        public async Task Picking_a_reader_shows_its_reads_and_it_stays_picked_as_reads_come_in()
        {
            TimingRawReadsPage page = await Open(3);
            ComboBox readers = Find<ComboBox>(timing, "ReaderSelectionBox");
            ChipRead other = NewRead(theEvent.Identifier, "other", 50);
            other.Box = "Other";
            Db.AddChipReads([other]);
            await Update();
            Assert.Equal(["All Readers", "Log", "Other"], readers.Items.Cast<string>());

            readers.SelectedItem = "Other";
            await Settle(50);
            Assert.Equal(["other"], Chips(page));

            ChipRead third = NewRead(theEvent.Identifier, "third", 60);
            third.Box = "Third";
            Db.AddChipReads([third]);
            await Update();

            Assert.Equal(["All Readers", "Log", "Other", "Third"], readers.Items.Cast<string>());
            Assert.Equal("Other", readers.SelectedItem);
            Assert.Equal(["other"], Chips(page));
        }

        [AvaloniaFact]
        public async Task An_update_that_finishes_after_leaving_doesnt_bring_back_the_readers()
        {
            TimingRawReadsPage page = await Open(3);

            page.UpdateReads();
            Click(Find<Button>(page, "DoneButton"));
            await Settle(100);

            Assert.False(Find<ComboBox>(timing, "ReaderSelectionBox").IsVisible);
        }

        [AvaloniaFact]
        public async Task Safe_mode_shows_new_reads_without_losing_whats_selected()
        {
            theEvent = AddEvent(makeCurrent: true);
            Db.AddChipReads([NewRead(theEvent.Identifier, "1001", 1), NewRead(theEvent.Identifier, "1002", 2)]);
            MinTimingPage safe = new(MainWindow, Db);
            Host(safe);
            await Settle(50);
            TimingRawReadsPage page = Assert.IsType<TimingRawReadsPage>(Find<ContentControl>(safe, "TimingFrame").Content);
            Select(page, "1001");

            Db.AddChipReads([NewRead(theEvent.Identifier, "1003", 3)]);
            safe.UpdateReads();
            await Settle(100);

            Assert.Equal(["1001", "1002", "1003"], Chips(page));
            Assert.Equal(["1001"], Selected(page));
        }
    }
}
