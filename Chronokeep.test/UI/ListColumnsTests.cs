using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Chronokeep.Constants;
using Chronokeep.Database;
using Chronokeep.Objects;
using Chronokeep.Test.MemStore;
using Chronokeep.Test.UI.Infrastructure;
using Chronokeep.UI.MainPages;
using Chronokeep.UI.MainPages.Timing;
using Chronokeep.UI.Parts;
using TimingConstants = Chronokeep.Constants.Timing;

namespace Chronokeep.Test.UI
{
    /// <summary>
    /// Hiding and resizing the columns of the results and raw reads on the Timing page.
    /// </summary>
    public class ListColumnsTests : UiTestBase
    {
        private static readonly string[] usualResults =
            ["Loc", "Occ", "System Time", "Time", "Chip Time", "Bib", "Name", "Pl", "G", "GP", "Age Grp", "AP", "Distance", "T", "Segment", "Completed"];

        private Event Seed()
        {
            Event theEvent = AddEvent(makeCurrent: true);
            Distance distance = AddDistance(theEvent.Identifier);
            Participant ann = AddParticipant(theEvent.Identifier, distance, "1", first: "Ann", last: "Alpha", division: "Open");
            Db.AddChipReads([NewRead(theEvent.Identifier, "1001", 60)]);
            Db.AddTimingResults([new(theEvent.Identifier, TimingConstants.TIMERESULT_DUMMYREAD, ann.EventSpecific.Identifier,
                TimingConstants.LOCATION_FINISH, TimingConstants.SEGMENT_FINISH, 1, 1500, 0, "", 1500, 0,
                DateTime.Now, "1", TimingConstants.TIMERESULT_STATUS_NONE, "Open")]);
            return Db.GetCurrentEvent()!;
        }

        private async Task<TimingResultsPage> OpenResults(IdbInterface? database = null)
        {
            TimingPage timing = new(MainWindow, database ?? Db);
            Host(timing).Width = 1600;
            TimingResultsPage page = (TimingResultsPage)Find<ContentControl>(timing, "TimingFrame").Content!;
            await WaitUntil(() => Find<ListBox>(page, "UpdateListView").ItemCount == 1, because: "results to load");
            await Settle(50);
            return page;
        }

        private async Task<TimingRawReadsPage> OpenReads()
        {
            TimingPage timing = new(MainWindow, Db);
            Host(timing).Width = 1600;
            TimingRawReadsPage page = new(timing, Db, MainWindow);
            Find<ContentControl>(timing, "TimingFrame").Content = page;
            await Settle(50);
            return page;
        }

        private static ColumnHeader Header(Control page) => Find<ColumnHeader>(page, "HeaderPanel");
        private static string[] Headings(Control page) => [.. Header(page).Children.OfType<TextBlock>().Select(t => t.Text!)];
        private static Panel Row(Control page) => Find<ListBox>(page, "UpdateListView").GetVisualDescendants().OfType<Panel>()
            .Single(p => p is ColumnRow<TimeResult> or ColumnRow<ChipRead>);
        private static string[] Cells(Control page) => [.. Row(page).Children.OfType<TextBlock>().Select(t => t.Text ?? "")];
        private static double Left(Control page, string heading) => Header(page).Children.OfType<TextBlock>().Single(t => t.Text == heading).Bounds.X;

        private static void Pick(Control page, string name)
        {
            MenuItem item = Header(page).ContextMenu!.Items.OfType<MenuItem>().Single(i => (string)i.Header! == name);
            Assert.True(item.IsEnabled, $"{name} is disabled.");
            item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Pump();
        }

        /// <summary>Drags the right edge of a heading with the mouse.</summary>
        private static void Drag(Control page, string heading, double by)
        {
            ColumnHeader header = Header(page);
            Window window = (Window)TopLevel.GetTopLevel(header)!;
            TextBlock text = header.Children.OfType<TextBlock>().Single(t => t.Text == heading);
            int next = header.Children.IndexOf(text) + 1;
            Point edge = header.TranslatePoint(new Point(header.Children[next].Bounds.Right, 10), window)!.Value;
            window.MouseMove(edge);
            window.MouseDown(edge, MouseButton.Left);
            for (int step = 1; step <= 4; step++)
            {
                window.MouseMove(edge + new Point(by * step / 4, 0), RawInputModifiers.LeftMouseButton);
                Pump();
            }
            window.MouseUp(edge + new Point(by, 0), MouseButton.Left);
            Pump();
        }

        [AvaloniaFact]
        public async Task Results_start_without_division_and_with_distance_completed()
        {
            Seed();

            TimingResultsPage page = await OpenResults();

            Assert.Equal(usualResults, Headings(page));
            string[] cells = Cells(page);
            Assert.Equal(usualResults.Length, cells.Length);
            Assert.Equal("Ann Alpha", cells[6]);
            Assert.Equal("3.1 Miles", cells[^1]);
        }

        [AvaloniaFact]
        public async Task Dragging_the_edge_of_a_heading_resizes_the_column_and_is_kept()
        {
            Seed();
            TimingResultsPage page = await OpenResults();
            double place = Left(page, "Pl");

            Drag(page, "Name", 60);

            Assert.Equal(place + 60, Left(page, "Pl"));
            // The rows line up with the headings.
            Assert.Equal(place + 60, Row(page).Children[7].Bounds.X - Row(page).Children[0].Bounds.X + Left(page, "Loc"));
            await ListColumns.Saved();
            Assert.Equal("""{"Name":{"Width":190}}""", SavedDb.GetAppSetting(Settings.RESULTS_COLUMNS)!.Value);
            // The same as starting the program again.
            TimingResultsPage reopened = await OpenResults(MemStoreTestBase.CreateStore(SavedDb));
            Assert.Equal(place + 60, Left(reopened, "Pl"));
        }

        [AvaloniaFact]
        public async Task A_column_can_only_be_made_so_narrow()
        {
            Seed();
            TimingResultsPage page = await OpenResults();

            Drag(page, "Bib", -300);

            Assert.Equal(ListColumns.MIN_WIDTH, Left(page, "Name") - Left(page, "Bib"));
        }

        [AvaloniaFact]
        public async Task Columns_are_picked_from_the_menu_and_kept()
        {
            Seed();
            TimingResultsPage page = await OpenResults();

            Pick(page, "Division");
            Pick(page, "Occurrence");

            Assert.Contains("Division", Headings(page));
            Assert.DoesNotContain("Occ", Headings(page));
            Assert.Equal(Headings(page).Length, Cells(page).Length);
            Assert.Equal("Open", Cells(page)[Array.IndexOf(Headings(page), "Division")]);
            await ListColumns.Saved();
            TimingResultsPage reopened = await OpenResults(MemStoreTestBase.CreateStore(SavedDb));
            Assert.Equal(Headings(page), Headings(reopened));
        }

        [AvaloniaFact]
        public async Task Reset_puts_the_columns_back()
        {
            Seed();
            TimingResultsPage page = await OpenResults();
            double place = Left(page, "Pl");
            Drag(page, "Name", 60);
            Pick(page, "Division");

            Pick(page, "Reset columns");

            Assert.Equal(usualResults, Headings(page));
            Assert.Equal(place, Left(page, "Pl"));
            await ListColumns.Saved();
            Assert.Equal("{}", SavedDb.GetAppSetting(Settings.RESULTS_COLUMNS)!.Value);
        }

        [AvaloniaFact]
        public async Task The_last_column_cant_be_hidden()
        {
            Seed();
            TimingRawReadsPage page = await OpenReads();
            foreach (string name in new[] { "Box", "Location", "Chip", "Bib", "Name", "Clock", "Net Time", "Status" })
            {
                Pick(page, name);
            }

            Assert.Equal(["Type"], Headings(page));
            Assert.False(Header(page).ContextMenu!.Items.OfType<MenuItem>().Single(i => (string)i.Header! == "Type").IsEnabled);
        }

        [AvaloniaFact]
        public async Task Raw_reads_have_their_own_columns()
        {
            Seed();
            TimingRawReadsPage reads = await OpenReads();

            Pick(reads, "Box");
            Drag(reads, "Chip", 40);

            Assert.Equal(["Location", "Chip", "Bib", "Name", "Clock", "Net Time", "Status", "Type"], Headings(reads));
            Assert.Equal("1001", Cells(reads)[1]);
            await ListColumns.Saved();
            Assert.Equal("""{"Box":{"Hidden":true},"Chip":{"Width":160}}""", SavedDb.GetAppSetting(Settings.RAW_READS_COLUMNS)!.Value);
            Assert.Null(SavedDb.GetAppSetting(Settings.RESULTS_COLUMNS));
            Assert.Equal(usualResults, Headings(await OpenResults()));
        }

        [AvaloniaTheory]
        [InlineData("not json")]
        [InlineData("null")]
        [InlineData("""{"Name":null,"Gone":{"Width":50}}""")]
        public async Task Saved_columns_that_cant_be_read_are_ignored(string saved)
        {
            Seed();
            Db.SetAppSetting(Settings.RESULTS_COLUMNS, saved);

            Assert.Equal(usualResults, Headings(await OpenResults()));
        }

        [AvaloniaFact]
        public async Task Places_are_left_out_when_the_event_doesnt_show_them_but_how_they_were_set_up_is_kept()
        {
            Event theEvent = Seed();
            Db.SetAppSetting(Settings.RESULTS_COLUMNS, """{"DivisionPlace":{"Hidden":false}}""");
            theEvent.DisplayPlacements = false;
            Db.UpdateEvent(theEvent);
            TimingResultsPage page = await OpenResults();

            Assert.Empty(Headings(page).Intersect(["Pl", "GP", "AP", "DP"]));

            Pick(page, "Bib");
            await ListColumns.Saved();
            Assert.Contains("DivisionPlace", SavedDb.GetAppSetting(Settings.RESULTS_COLUMNS)!.Value);
        }

        [AvaloniaFact]
        public async Task A_row_shows_what_changed_about_its_item_after_an_update()
        {
            Seed();
            TimingRawReadsPage page = await OpenReads();
            ListBox list = Find<ListBox>(page, "UpdateListView");
            ChipRead read = list.ItemsSource!.Cast<ChipRead>().Single();
            string before = Cells(page)[7];
            list.SelectedItems!.Add(read);

            Click(Find<Button>(page, "IgnoreButton"));
            await Settle(50);

            Assert.NotEqual(before, read.StatusName);
            Assert.Equal(read.StatusName, Cells(page)[7]);
        }
    }
}
