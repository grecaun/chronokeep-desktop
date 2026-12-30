using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Headless.XUnit;
using Chronokeep.Objects;
using Chronokeep.Test.UI.Infrastructure;
using Chronokeep.UI.MainPages;
using Chronokeep.UI.Parts;
using Chronokeep.UI.Util;

namespace Chronokeep.Test.UI
{
    /// <summary>
    /// The Age Groups and Segments pages: editing, saving, and when leaving the page recalculates
    /// (and clears uploaded) results.
    /// </summary>
    public class AgeGroupsAndSegmentsTests : UiTestBase
    {
        private Event SeedEvent(bool commonAgeGroups = true, int finishMaxOccurrences = 3)
        {
            Event e = AddEvent(makeCurrent: true);
            e.CommonAgeGroups = commonAgeGroups;
            e.FinishMaxOccurrences = finishMaxOccurrences;
            Db.UpdateEvent(e);
            return Db.GetCurrentEvent()!;
        }

        private AgeGroupsPage OpenAgeGroups()
        {
            AgeGroupsPage page = new(MainWindow, Db);
            Host(page);
            return page;
        }

        private static List<AgeGroupPart> AgeRows(AgeGroupsPage page) =>
            [.. Find<ListBox>(page, "AgeGroupsBox").Items.OfType<AgeGroupPart>()];

        private static List<(int, int)> Ranges(IEnumerable<AgeGroup> groups) =>
            [.. groups.Select(g => (g.StartAge, g.EndAge)).Order()];

        private static void SetRow(AgeGroupPart row, int start, int end)
        {
            Find<TextBox>(row, "StartAge").Text = start.ToString();
            Find<TextBox>(row, "EndAge").Text = end.ToString();
        }

        [AvaloniaFact]
        public void Default_ten_year_groups_cover_zero_to_ninety_nine()
        {
            Event e = SeedEvent();
            AgeGroupsPage page = OpenAgeGroups();

            Find<ComboBox>(page, "DefaultGroupsBox").SelectedIndex = 0;
            Click(Find<Button>(page, "AddDefault"));

            List<(int, int)> saved = Ranges(Db.GetAgeGroups(e.Identifier, Constants.Timing.COMMON_AGEGROUPS_DISTANCEID));
            Assert.Equal(10, saved.Count);
            Assert.Equal((0, 9), saved[0]);
            Assert.Equal((90, 99), saved[^1]);
            Assert.Equal(10, AgeRows(page).Count);
        }

        [AvaloniaFact]
        public void Saving_added_groups_fills_the_gaps_from_zero()
        {
            Event e = SeedEvent();
            AgeGroupsPage page = OpenAgeGroups();
            Click(Find<Button>(page, "Add"));
            Click(Find<Button>(page, "Add"));
            SetRow(AgeRows(page)[0], 20, 29);
            SetRow(AgeRows(page)[1], 40, 49);

            Click(Find<Button>(page, "Save"));

            Assert.Equal([(0, 19), (20, 29), (30, 39), (40, 49)],
                Ranges(Db.GetAgeGroups(e.Identifier, Constants.Timing.COMMON_AGEGROUPS_DISTANCEID)));
        }

        [AvaloniaFact]
        public void A_group_that_ends_before_it_starts_is_not_saved()
        {
            Event e = SeedEvent();
            AgeGroupsPage page = OpenAgeGroups();
            Click(Find<Button>(page, "Add"));
            SetRow(AgeRows(page)[0], 29, 20);

            Click(Find<Button>(page, "Save"));

            Assert.Empty(Db.GetAgeGroups(e.Identifier, Constants.Timing.COMMON_AGEGROUPS_DISTANCEID));
            // It's still there to be fixed.
            SetRow(Assert.Single(AgeRows(page)), 20, 29);
            Click(Find<Button>(page, "Save"));
            Assert.Equal([(0, 19), (20, 29)], Ranges(Db.GetAgeGroups(e.Identifier, Constants.Timing.COMMON_AGEGROUPS_DISTANCEID)));
        }

        [AvaloniaFact]
        public void Overlapping_groups_are_not_saved()
        {
            Event e = SeedEvent();
            AgeGroupsPage page = OpenAgeGroups();
            Click(Find<Button>(page, "Add"));
            Click(Find<Button>(page, "Add"));
            SetRow(AgeRows(page)[0], 0, 29);
            SetRow(AgeRows(page)[1], 25, 49);

            Click(Find<Button>(page, "Save"));

            Assert.Empty(Db.GetAgeGroups(e.Identifier, Constants.Timing.COMMON_AGEGROUPS_DISTANCEID));
        }

        [AvaloniaFact]
        public void Removing_a_row_and_saving_deletes_that_group()
        {
            Event e = SeedEvent();
            Db.AddAgeGroup(new AgeGroup(e.Identifier, Constants.Timing.COMMON_AGEGROUPS_DISTANCEID, 0, 39));
            Db.AddAgeGroup(new AgeGroup(e.Identifier, Constants.Timing.COMMON_AGEGROUPS_DISTANCEID, 40, 99));
            AgeGroupsPage page = OpenAgeGroups();

            Click(Find<Button>(AgeRows(page).Single(r => Find<TextBox>(r, "StartAge").Text == "40"), "RemoveButton"));
            Click(Find<Button>(page, "Save"));

            Assert.Equal([(0, 39)], Ranges(Db.GetAgeGroups(e.Identifier, Constants.Timing.COMMON_AGEGROUPS_DISTANCEID)));
        }

        [AvaloniaFact]
        public void Reset_drops_unsaved_rows()
        {
            SeedEvent();
            AgeGroupsPage page = OpenAgeGroups();
            Click(Find<Button>(page, "Add"));

            Click(Find<Button>(page, "ResetBtn"));

            Assert.Empty(AgeRows(page));
        }

        [AvaloniaTheory]
        [InlineData(0, 29, 25, 49)]
        [InlineData(0, 29, 49, 30)]
        public async Task Groups_that_cannot_be_saved_stay_when_switching_distances_or_saving(int start, int end, int start2, int end2)
        {
            Event e = SeedEvent(commonAgeGroups: false);
            Distance fiveK = AddDistance(e.Identifier, "5K");
            Distance tenK = AddDistance(e.Identifier, "10K");
            Db.AddAgeGroup(new AgeGroup(e.Identifier, tenK.Identifier, 0, 99));
            AllowDialogs();
            AgeGroupsPage page = OpenAgeGroups();
            ComboBox distances = Find<ComboBox>(page, "DistancesBox");
            void Pick(Distance d)
            {
                distances.SelectedItem = distances.Items.OfType<ComboBoxItem>().Single(i => (string)i.Tag! == d.Identifier.ToString());
                Pump();
            }
            Pick(fiveK);
            Click(Find<Button>(page, "Add"));
            Click(Find<Button>(page, "Add"));
            SetRow(AgeRows(page)[0], start, end);
            SetRow(AgeRows(page)[1], start2, end2);

            Pick(tenK);
            await WaitForDialog("Unable to save");
            page.KeyboardCtrlS();

            Assert.Equal("5K", ((ComboBoxItem)distances.SelectedItem!).Content);
            Assert.Equal([$"{start2}", $"{end2}"], new[] { "StartAge", "EndAge" }.Select(x => Find<TextBox>(AgeRows(page)[1], x).Text));
            Assert.Empty(Db.GetAgeGroups(e.Identifier, fiveK.Identifier));

            SetRow(AgeRows(page)[1], 30, 49);
            Pick(tenK);

            Assert.Equal("10K", ((ComboBoxItem)distances.SelectedItem!).Content);
            Assert.Equal([(0, 29), (30, 49)], Ranges(Db.GetAgeGroups(e.Identifier, fiveK.Identifier)));
            Assert.Equal([(0, 99)], Ranges(Db.GetAgeGroups(e.Identifier, tenK.Identifier)));
        }

        [AvaloniaFact]
        public void Each_distance_keeps_its_own_groups_when_switching()
        {
            Event e = SeedEvent(commonAgeGroups: false);
            Distance fiveK = AddDistance(e.Identifier, "5K");
            Distance tenK = AddDistance(e.Identifier, "10K");
            Db.AddAgeGroup(new AgeGroup(e.Identifier, tenK.Identifier, 0, 99));
            AgeGroupsPage page = OpenAgeGroups();
            ComboBox distances = Find<ComboBox>(page, "DistancesBox");
            distances.SelectedItem = distances.Items.OfType<ComboBoxItem>().Single(i => (string)i.Tag! == fiveK.Identifier.ToString());
            Pump();
            Click(Find<Button>(page, "Add"));
            SetRow(AgeRows(page).Single(), 0, 49);

            distances.SelectedItem = distances.Items.OfType<ComboBoxItem>().Single(i => (string)i.Tag! == tenK.Identifier.ToString());
            Pump();

            Assert.Equal([(0, 49)], Ranges(Db.GetAgeGroups(e.Identifier, fiveK.Identifier)));
            Assert.Equal([(0, 99)], Ranges(Db.GetAgeGroups(e.Identifier, tenK.Identifier)));
            Assert.Equal("99", Find<TextBox>(AgeRows(page).Single(), "EndAge").Text);
        }

        [AvaloniaFact]
        public void Leaving_age_groups_without_changes_does_not_clear_results()
        {
            Event e = SeedEvent(commonAgeGroups: false);
            Distance fiveK = AddDistance(e.Identifier, "5K");
            Db.AddAgeGroup(new AgeGroup(e.Identifier, fiveK.Identifier, 0, 99));
            AgeGroupsPage page = OpenAgeGroups();

            page.Closing();

            Assert.Equal(0, MainWindow.NetworkClearResultsCalls);
            Assert.Equal([(0, 99)], Ranges(Db.GetAgeGroups(e.Identifier, fiveK.Identifier)));
        }

        [AvaloniaFact]
        public void Leaving_after_changing_groups_assigns_them_and_recalculates()
        {
            Event e = SeedEvent();
            Distance d = AddDistance(e.Identifier);
            Participant runner = AddParticipant(e.Identifier, d, "1", birthday: "1990/01/02");
            AgeGroupsPage page = OpenAgeGroups();
            Find<ComboBox>(page, "DefaultGroupsBox").SelectedIndex = 0;
            Click(Find<Button>(page, "AddDefault"));

            page.Closing();

            int age = runner.GetAge(e.Date);
            Participant updated = Db.GetParticipantEventSpecific(e.Identifier, runner.EventSpecific.Identifier)!;
            Assert.Equal($"{age / 10 * 10}-{age / 10 * 10 + 9}", updated.EventSpecific.AgeGroupName);
            Assert.Equal(1, MainWindow.NetworkClearResultsCalls);
            Assert.Equal(1, MainWindow.NotifyTimingWorkerCalls);
        }

        private Distance FirstDistance(Event e) => Db.GetDistances(e.Identifier).FirstOrDefault() ?? AddDistance(e.Identifier);

        private SegmentsPage OpenSegments()
        {
            FirstDistance(Db.GetCurrentEvent()!);
            SegmentsPage page = new(MainWindow, Db);
            Host(page);
            return page;
        }

        private static List<SegmentPart> SegmentRows(SegmentsPage page) =>
            [.. (Find<ItemsControl>(page, "SegmentsBox").ItemsSource ?? Array.Empty<object>()).OfType<SegmentPart>()];

        private static DistanceSegmentHolderPart Holder(SegmentsPage page) =>
            (Find<ItemsControl>(page, "SegmentsBox").ItemsSource ?? Array.Empty<object>()).OfType<DistanceSegmentHolderPart>().First();

        private int AddSavedSegment(Event e, string name, int occurrence = 0) =>
            Db.AddSegment(new Segment(e.Identifier, FirstDistance(e).Identifier, Constants.Timing.LOCATION_FINISH,
                occurrence, 0.0, 3.1, Constants.Distances.MILES, name, "", ""));

        private void AddSavedSegment(Event e, string name, int occurrence, double distance, int unit) =>
            Db.AddSegment(new Segment(e.Identifier, FirstDistance(e).Identifier, Constants.Timing.LOCATION_FINISH,
                occurrence, 0.0, distance, unit, name, "", ""));

        private static List<LoopSegmentPart> LoopRows(SegmentsPage page) =>
            [.. (Find<ItemsControl>(page, "SegmentsBox").ItemsSource ?? Array.Empty<object>()).OfType<LoopSegmentPart>()];

        [AvaloniaTheory]
        [InlineData(false)]
        [InlineData(true)]
        public void Tooltips_dont_cover_the_distances_buttons(bool atBottom)
        {
            SeedEvent();
            SegmentsPage page = OpenSegments();
            Button[] buttons = [.. new[] { "AddButton", "AddLoopButton", "ClearButton", "CourseButton" }.Select(x => Find<Button>(Holder(page), x))];
            if (atBottom)
            {
                // Moves the page down until the buttons are just above the window's bottom edge.
                double down = TopLevel.GetTopLevel(page)!.ClientSize.Height - AreaOf(buttons[0]).Bottom - 5;
                page.Margin = new Thickness(0, down, 0, -down);
                Pump();
            }

            foreach (Button button in buttons)
            {
                Rect shown = AreaOfTip(button);
                Assert.All(buttons, x => Assert.False(shown.Intersects(AreaOf(x)),
                    $"The tooltip for {button.Name} at {shown} covers {x.Name} at {AreaOf(x)}."));
            }
        }

        [AvaloniaFact]
        public void A_loop_and_a_point_in_it_are_saved_together()
        {
            Event e = SeedEvent(finishMaxOccurrences: 4);
            Distance d = AddDistance(e.Identifier);
            d.FinishOccurrence = 2;
            Db.UpdateDistance(d);
            AllowDialogs();
            SegmentsPage page = OpenSegments();

            Click(Find<Button>(Holder(page), "AddLoopButton"));
            LoopSegmentPart loop = Assert.Single(LoopRows(page));
            Find<TextBox>(loop, "SegName").Text = "Pigtail";
            Find<ComboBox>(loop, "Occurrence").SelectedIndex = 1;
            Find<TextBox>(loop, "LoopLength").Text = "5";
            Click(Find<Button>(loop, "AddPointButton"));
            // Adding the point keeps what was typed into the loop.
            Assert.Equal("Pigtail", Find<TextBox>(Assert.Single(LoopRows(page)), "SegName").Text);
            Find<TextBox>(Assert.Single(SegmentRows(page)), "SegName").Text = "Halfway";
            Find<TextBox>(Assert.Single(SegmentRows(page)), "CumDistance").Text = "2.5";
            Click(Find<Button>(page, "UpdateBtn"));

            Assert.Equal("", string.Join(" | ", OpenDialogs().Select(DialogText)));
            List<Segment> saved = Db.GetSegments(e.Identifier);
            Segment savedLoop = Assert.Single(saved, s => s.IsLoop);
            Segment point = Assert.Single(saved, s => s.Name == "Halfway");
            Assert.Equal(("Pigtail", 2, 1), (savedLoop.Name, savedLoop.Occurrence, savedLoop.LoopCount));
            Assert.Equal((savedLoop.Identifier, 1), (point.ParentId, point.Occurrence));
        }

        [AvaloniaFact]
        public void The_start_line_note_only_shows_when_a_loop_leaves_from_the_start()
        {
            Event e = SeedEvent(finishMaxOccurrences: 4);
            Distance d = AddDistance(e.Identifier);
            d.FinishOccurrence = 3;
            Db.UpdateDistance(d);
            SegmentsPage page = OpenSegments();
            TextBlock Note() => Find<TextBlock>(Assert.Single(LoopRows(page)), "StartNote");

            Click(Find<Button>(Holder(page), "AddLoopButton"));
            Find<ComboBox>(Assert.Single(LoopRows(page)), "Occurrence").SelectedIndex = 1;
            Click(Find<Button>(Assert.Single(LoopRows(page)), "AddPointButton"));
            Find<TextBox>(Assert.Single(SegmentRows(page)), "SegName").Text = "Out";
            page.UpdateLoopNotes();
            // Without a length, 0 into the loop could just be a distance nobody set.
            Assert.False(Note().IsVisible);

            Find<TextBox>(Assert.Single(LoopRows(page)), "LoopLength").Text = "5";
            page.UpdateLoopNotes();
            Assert.True(Note().IsVisible);
            Assert.Contains("Out is the start line", Note().Text);

            Find<TextBox>(Assert.Single(SegmentRows(page)), "CumDistance").Text = "2";
            page.UpdateLoopNotes();
            Assert.False(Note().IsVisible);
        }

        private static string? StartOf(LoopSegmentPart loop) => Find<TextBlock>(loop, "StartsAt").Text;

        private void Leave(Control box)
        {
            box.Focus();
            Pump();
            TopLevel.GetTopLevel(box)!.FocusManager!.Focus(null);
            Pump();
        }

        [AvaloniaFact]
        public void A_loop_starts_at_the_segment_before_it_and_follows_it()
        {
            Event e = SeedEvent(finishMaxOccurrences: 5);
            Distance d = AddDistance(e.Identifier);
            d.FinishOccurrence = 4;
            Db.UpdateDistance(d);
            AllowDialogs();
            AddSavedSegment(e, "Out and back", 1, 5, Constants.Distances.MILES);
            SegmentsPage page = OpenSegments();

            Click(Find<Button>(Holder(page), "AddLoopButton"));
            LoopSegmentPart loop = Assert.Single(LoopRows(page));
            Assert.Equal("Out and back (5 Miles)", StartOf(loop));
            Find<TextBox>(loop, "LoopLength").Text = "5";
            Find<TextBox>(loop, "LoopCount").Text = "3";

            TextBox distance = Find<TextBox>(Assert.Single(SegmentRows(page)), "CumDistance");
            distance.Text = "6";
            Leave(distance);
            Assert.Equal("Out and back (6 Miles)", StartOf(loop));

            // Saving works it out too, without leaving the box first.
            distance.Text = "7";
            Click(Find<Button>(page, "UpdateBtn"));

            Assert.Equal("", string.Join(" | ", OpenDialogs().Select(DialogText)));
            Assert.Equal(7, Db.GetSegments(e.Identifier).Single(s => s.IsLoop).CumulativeDistance);
            Assert.Equal("Out and back (7 Miles)", StartOf(Assert.Single(LoopRows(page))));
            Assert.Equal("Out and back (7 Miles)", StartOf(Assert.Single(LoopRows(OpenSegments()))));
        }

        private static string Names(SegmentsPage page) => string.Join(", ", (Find<ItemsControl>(page, "SegmentsBox").ItemsSource ?? Array.Empty<object>())
            .OfType<Control>().Where(x => x is SegmentPart or LoopSegmentPart).Select(x => Find<TextBox>(x, "SegName").Text));

        private static SegmentPart RowNamed(SegmentsPage page, string name) => SegmentRows(page).Single(x => Find<TextBox>(x, "SegName").Text == name);

        private SegmentsPage OpenThreeSegments()
        {
            Event e = SeedEvent(finishMaxOccurrences: 6);
            AllowDialogs();
            AddSavedSegment(e, "A", 1, 1, Constants.Distances.MILES);
            AddSavedSegment(e, "B", 2, 2, Constants.Distances.MILES);
            AddSavedSegment(e, "C", 3, 3, Constants.Distances.MILES);
            return OpenSegments();
        }

        [AvaloniaFact]
        public void Where_a_loop_starts_is_shown_while_typing()
        {
            Event e = SeedEvent(finishMaxOccurrences: 5);
            AllowDialogs();
            AddSavedSegment(e, "Out", 1, 5, Constants.Distances.MILES);
            SegmentsPage page = OpenSegments();
            Click(Find<Button>(Holder(page), "AddLoopButton"));
            LoopSegmentPart loop = Assert.Single(LoopRows(page));
            TextBox name = Find<TextBox>(Assert.Single(SegmentRows(page)), "SegName");
            TextBox distance = Find<TextBox>(Assert.Single(SegmentRows(page)), "CumDistance");

            Type(name, "Turn");
            Assert.True(name.IsFocused);
            Assert.Equal("Turn (5 Miles)", StartOf(loop));
            Type(distance, "6.2");
            Assert.True(distance.IsFocused);
            Assert.Equal("Turn (6.2 Miles)", StartOf(loop));

            // Emptying the box to type something else isn't an error.
            PressKey(distance, PhysicalKey.Backspace);
            distance.Text = "";
            Pump();
            Assert.Empty(OpenDialogs());
        }

        [AvaloniaFact]
        public void Segments_are_put_in_order_when_a_distance_is_finished()
        {
            SegmentsPage page = OpenThreeSegments();
            SegmentPart row = RowNamed(page, "A");
            TextBox distance = Find<TextBox>(row, "CumDistance");

            Type(distance, "2.5");
            // It stays put while it's typed.
            Assert.Equal("A, B, C", Names(page));
            PressKey(distance, PhysicalKey.Tab);

            Assert.Equal("B, A, C", Names(page));
            // The row is the same one, with the cursor on the next box.
            Assert.Same(row, RowNamed(page, "A"));
            Assert.True(Find<ComboBox>(row, "DistanceUnit").IsFocused);

            Type(distance, "9");
            PressKey(distance, PhysicalKey.Enter);
            Assert.Equal("B, C, A", Names(page));
            Assert.True(distance.IsFocused);

            distance.SelectAll();
            Type(distance, "0.5");
            Find<TextBox>(RowNamed(page, "C"), "Gps").Focus();
            Pump();
            Assert.Equal("A, B, C", Names(page));
            Assert.True(Find<TextBox>(RowNamed(page, "C"), "Gps").IsFocused);
            Assert.Empty(OpenDialogs());
        }

        [AvaloniaFact]
        public void Segments_are_put_in_order_when_a_unit_or_occurrence_changes()
        {
            SegmentsPage page = OpenThreeSegments();

            Find<ComboBox>(RowNamed(page, "C"), "DistanceUnit").SelectedIndex = 2;
            Pump();
            Assert.Equal("C, A, B", Names(page));

            Find<ComboBox>(RowNamed(page, "C"), "DistanceUnit").SelectedIndex = 0;
            TextBox distance = Find<TextBox>(RowNamed(page, "B"), "CumDistance");
            distance.Text = "3";
            Leave(distance);
            Assert.Equal("A, B, C", Names(page));
            // At the same distance they're in the order they're crossed.
            Find<ComboBox>(RowNamed(page, "B"), "Occurrence").SelectedItem =
                Find<ComboBox>(RowNamed(page, "B"), "Occurrence").Items.OfType<ComboBoxItem>().Single(x => (string)x.Tag! == "4");
            Pump();
            Assert.Equal("A, C, B", Names(page));
        }

        [AvaloniaFact]
        public void A_loop_and_its_points_move_together()
        {
            Event e = SeedEvent(finishMaxOccurrences: 8);
            AddSavedSegment(e, "Out", 1, 5, Constants.Distances.MILES);
            SegmentsPage page = OpenSegments();
            Click(Find<Button>(Holder(page), "AddLoopButton"));
            Click(Find<Button>(Assert.Single(LoopRows(page)), "AddPointButton"));
            Find<TextBox>(SegmentRows(page).Single(x => x.MySegment.IsSubSegment), "SegName").Text = "Point";
            Assert.Equal("Out, Loop, Point", Names(page));

            // The loop takes the first crossing once nothing else has it, so it starts at the start.
            ComboBox occurrence = Find<ComboBox>(RowNamed(page, "Out"), "Occurrence");
            occurrence.SelectedItem = occurrence.Items.OfType<ComboBoxItem>().Single(x => (string)x.Tag! == "4");
            Pump();

            Assert.Equal("Loop, Point, Out", Names(page));
            Assert.Equal("Start", StartOf(Assert.Single(LoopRows(page))));
        }

        [AvaloniaFact]
        public void A_button_clicked_right_after_typing_a_distance_is_the_one_that_works()
        {
            SegmentsPage page = OpenThreeSegments();
            TopLevel top = TopLevel.GetTopLevel(page)!;
            ((Window)top).Width = 1300;
            ((Window)top).Height = 600;
            Pump();
            Type(Find<TextBox>(RowNamed(page, "A"), "CumDistance"), "9");
            Button remove = Find<Button>(RowNamed(page, "B"), "RemoveButton");
            Point at = remove.TranslatePoint(new Point(remove.Bounds.Width / 2, remove.Bounds.Height / 2), top)!.Value;

            top.MouseDown(at, MouseButton.Left);
            Pump();
            Assert.Equal("A, B, C", Names(page));
            top.MouseUp(at, MouseButton.Left);
            Pump();

            Assert.Equal("C, A", Names(page));
        }

        [AvaloniaFact]
        public async Task A_long_list_keeps_the_row_being_used_in_view()
        {
            Event e = SeedEvent(finishMaxOccurrences: 60);
            for (int i = 1; i <= 40; i++)
            {
                AddSavedSegment(e, $"S{i}", i, i, Constants.Distances.MILES);
            }
            SegmentsPage page = OpenSegments();
            TopLevel top = TopLevel.GetTopLevel(page)!;
            ((Window)top).Width = 1300;
            ((Window)top).Height = 500;
            Pump();
            SegmentPart row = RowNamed(page, "S2");
            TextBox distance = Find<TextBox>(row, "CumDistance");

            foreach (string typed in new[] { "39.5", "0.5", "20.5" })
            {
                distance.SelectAll();
                Type(distance, typed);
                PressKey(distance, PhysicalKey.Enter);
                await Settle();

                Assert.Equal(SegmentRows(page).OrderBy(x => x.MySegment.CumulativeDistance), SegmentRows(page));
                Assert.True(distance.IsFocused);
                double y = distance.TranslatePoint(default, top)!.Value.Y;
                Assert.InRange(y, 0, 460);
            }
        }

        [AvaloniaFact]
        public async Task A_segment_partway_through_a_loop_stops_the_save()
        {
            Event e = SeedEvent(finishMaxOccurrences: 5);
            Distance d = AddDistance(e.Identifier);
            d.FinishOccurrence = 4;
            Db.UpdateDistance(d);
            AllowDialogs();
            AddSavedSegment(e, "Mile 10", 4, 10, Constants.Distances.MILES);
            SegmentsPage page = OpenSegments();

            Click(Find<Button>(Holder(page), "AddLoopButton"));
            LoopSegmentPart loop = Assert.Single(LoopRows(page));
            Find<TextBox>(loop, "LoopLength").Text = "5";
            Find<TextBox>(loop, "LoopCount").Text = "3";
            Click(Find<Button>(page, "UpdateBtn"));

            Assert.Contains("partway through Loop", DialogText(await WaitForDialog("can't be saved")));
            Assert.DoesNotContain(Db.GetSegments(e.Identifier), s => s.IsLoop);
        }

        [AvaloniaFact]
        public void Removing_what_a_loop_starts_at_moves_it_back_to_the_start()
        {
            Event e = SeedEvent(finishMaxOccurrences: 5);
            AddDistance(e.Identifier);
            AllowDialogs();
            AddSavedSegment(e, "Out and back", 1, 5, Constants.Distances.MILES);
            SegmentsPage page = OpenSegments();
            Click(Find<Button>(Holder(page), "AddLoopButton"));

            Click(Find<Button>(Assert.Single(SegmentRows(page)), "RemoveButton"));

            LoopSegmentPart loop = Assert.Single(LoopRows(page));
            Assert.Equal("Start", StartOf(loop));
            Assert.Equal(0, loop.MySegment.CumulativeDistance);
        }

        [AvaloniaFact]
        public void A_second_loop_starts_where_the_first_is_done()
        {
            Event e = SeedEvent(finishMaxOccurrences: 9);
            AddDistance(e.Identifier);
            SegmentsPage page = OpenSegments();
            Click(Find<Button>(Holder(page), "AddLoopButton"));
            Segment first = Assert.Single(LoopRows(page)).MySegment;
            Find<TextBox>(LoopRows(page)[0], "SegName").Text = "Short";
            Find<TextBox>(LoopRows(page)[0], "LoopLength").Text = "5";
            Find<TextBox>(LoopRows(page)[0], "LoopCount").Text = "3";

            Click(Find<Button>(Holder(page), "AddLoopButton"));

            LoopSegmentPart second = LoopRows(page).Single(x => !ReferenceEquals(x.MySegment, first));
            Assert.Equal("End of Short (15 Miles)", StartOf(second));
            Assert.Equal("Start", StartOf(LoopRows(page).Single(x => ReferenceEquals(x.MySegment, first))));
        }

        [AvaloniaFact]
        public async Task Leaving_with_problems_asks_to_stay_or_leave()
        {
            Event e = SeedEvent(finishMaxOccurrences: 4);
            Distance d = AddDistance(e.Identifier);
            d.FinishOccurrence = 2;
            Db.UpdateDistance(d);
            AllowDialogs();
            SegmentsPage page = OpenSegments();
            // A loop without a length warns.
            Click(Find<Button>(Holder(page), "AddLoopButton"));
            int left = 0;

            Assert.False(page.ReadyToLeave(() => left++));
            DialogBox dialog = await WaitForDialog("doesn't say how long");
            Assert.Equal(("Leave Anyway", "Stay Here"), ((string?)Find<Button>(dialog, "LeftButton").Content, (string?)Find<Button>(dialog, "RightButton").Content));
            Answer(dialog, false);
            Assert.Equal(0, left);

            Assert.False(page.ReadyToLeave(() => left++));
            Answer(await WaitForDialog("doesn't say how long"), true);
            Assert.Equal(1, left);
            // Once they've said to leave, it doesn't ask again.
            Assert.True(page.ReadyToLeave(() => left++));
        }

        [AvaloniaFact]
        public void Leaving_without_problems_doesnt_ask()
        {
            Event e = SeedEvent(finishMaxOccurrences: 4);
            AddSavedSegment(e, "Mile 1", 1, 1, Constants.Distances.MILES);
            SegmentsPage page = OpenSegments();

            Assert.True(page.ReadyToLeave(() => { }));
            Assert.Empty(OpenDialogs());
        }

        [AvaloniaFact]
        public async Task A_segment_on_a_loops_crossing_stops_the_save()
        {
            Event e = SeedEvent(finishMaxOccurrences: 4);
            Distance d = AddDistance(e.Identifier);
            d.FinishOccurrence = 2;
            Db.UpdateDistance(d);
            AllowDialogs();
            AddSavedSegment(e, "Mile 10", 2, 10, Constants.Distances.MILES);
            SegmentsPage page = OpenSegments();

            Click(Find<Button>(Holder(page), "AddLoopButton"));
            Find<TextBox>(Assert.Single(LoopRows(page)), "LoopCount").Text = "2";
            Click(Find<Button>(page, "UpdateBtn"));
            DialogBox dialog = await WaitForDialog("can't be saved");

            Assert.Contains("Mile 10", DialogText(dialog));
            Assert.DoesNotContain(Db.GetSegments(e.Identifier), s => s.IsLoop);
        }

        [AvaloniaFact]
        public async Task Saving_segments_in_mixed_units_asks_first()
        {
            Event e = SeedEvent(finishMaxOccurrences: 4);
            AllowDialogs();
            AddSavedSegment(e, "55k", 1, 55, Constants.Distances.KILOMETERS);
            AddSavedSegment(e, "60k", 2, 60, Constants.Distances.MILES);
            AddSavedSegment(e, "65k", 3, 65, Constants.Distances.KILOMETERS);
            SegmentsPage page = OpenSegments();
            Find<TextBox>(SegmentRows(page).First(), "SegName").Text = "Renamed";

            Click(Find<Button>(page, "UpdateBtn"));
            DialogBox dialog = await WaitForDialog("60k (Miles)");

            Assert.Contains("the others are in Kilometers", DialogText(dialog));
            Assert.DoesNotContain(Db.GetSegments(e.Identifier), s => s.Name == "Renamed");
            Answer(dialog, yes: true);
            Assert.Contains(Db.GetSegments(e.Identifier), s => s.Name == "Renamed");
        }

        [AvaloniaFact]
        public void Saving_segments_in_one_unit_does_not_ask()
        {
            Event e = SeedEvent(finishMaxOccurrences: 4);
            AllowDialogs();
            AddSavedSegment(e, "Mile 3", 1, 3, Constants.Distances.MILES);
            AddSavedSegment(e, "Mile 6", 2, 6, Constants.Distances.MILES);
            SegmentsPage page = OpenSegments();
            Find<TextBox>(SegmentRows(page).First(), "SegName").Text = "Renamed";

            Click(Find<Button>(page, "UpdateBtn"));

            Assert.Empty(OpenDialogs());
            Assert.Contains(Db.GetSegments(e.Identifier), s => s.Name == "Renamed");
        }

        [AvaloniaFact]
        public void Adding_a_segment_and_updating_saves_it()
        {
            Event e = SeedEvent();
            SegmentsPage page = OpenSegments();

            Click(Find<Button>(Holder(page), "AddButton"));
            SegmentPart row = Assert.Single(SegmentRows(page));
            Find<TextBox>(row, "SegName").Text = "Halfway";
            Click(Find<Button>(page, "UpdateBtn"));

            Segment saved = Assert.Single(Db.GetSegments(e.Identifier));
            Assert.Equal("Halfway", saved.Name);
            Assert.Equal(Constants.Timing.LOCATION_FINISH, saved.LocationId);
        }

        [AvaloniaFact]
        public void Editing_a_segment_saves_it_and_recalculates_when_leaving()
        {
            Event e = SeedEvent();
            AddSavedSegment(e, "Halfway");
            SegmentsPage page = OpenSegments();

            Find<TextBox>(Assert.Single(SegmentRows(page)), "SegName").Text = "Mile 13";
            Click(Find<Button>(page, "UpdateBtn"));
            page.Closing();

            Assert.Equal("Mile 13", Assert.Single(Db.GetSegments(e.Identifier)).Name);
            Assert.Equal(1, MainWindow.NetworkClearResultsCalls);
        }

        [AvaloniaFact]
        public void Leaving_segments_without_changes_does_not_clear_results()
        {
            Event e = SeedEvent();
            AddSavedSegment(e, "Halfway");
            SegmentsPage page = OpenSegments();

            Click(Find<Button>(page, "UpdateBtn"));
            page.Closing();

            Assert.Equal(0, MainWindow.NetworkClearResultsCalls);
            Assert.Equal(0, MainWindow.NotifyTimingWorkerCalls);
        }

        [AvaloniaFact]
        public void Removing_a_segment_deletes_it_and_recalculates_when_leaving()
        {
            Event e = SeedEvent();
            AddSavedSegment(e, "Halfway");
            SegmentsPage page = OpenSegments();

            Click(Find<Button>(Assert.Single(SegmentRows(page)), "RemoveButton"));
            page.Closing();

            Assert.Empty(Db.GetSegments(e.Identifier));
            Assert.Empty(SegmentRows(page));
            Assert.Equal(1, MainWindow.NetworkClearResultsCalls);
        }

        [AvaloniaFact]
        public void Reset_discards_unsaved_segment_edits()
        {
            Event e = SeedEvent();
            AddSavedSegment(e, "Halfway");
            SegmentsPage page = OpenSegments();
            Find<TextBox>(Assert.Single(SegmentRows(page)), "SegName").Text = "Typed but reset";

            Click(Find<Button>(page, "ResetBtn"));

            Assert.Equal("Halfway", Find<TextBox>(Assert.Single(SegmentRows(page)), "SegName").Text);
            Assert.Equal("Halfway", Assert.Single(Db.GetSegments(e.Identifier)).Name);
        }

        private static DistanceSegmentHolderPart HolderOf(SegmentsPage page, string distance) =>
            Find<ItemsControl>(page, "SegmentsBox").ItemsSource!.OfType<DistanceSegmentHolderPart>().Single(h => Find<TextBlock>(h, "DistanceName").Text == distance);

        [AvaloniaFact]
        public async Task Clearing_a_distance_removes_only_its_segments()
        {
            Event e = SeedEvent(finishMaxOccurrences: 6);
            Distance half = AddDistance(e.Identifier, "Half");
            Distance full = AddDistance(e.Identifier, "Full");
            AllowDialogs();
            foreach (Distance d in new[] { half, full })
            {
                Db.AddSegment(new Segment(e.Identifier, d.Identifier, Constants.Timing.LOCATION_FINISH, 1, 0, 3, Constants.Distances.MILES, $"{d.Name} 3", "", ""));
            }
            int loop = Db.AddSegment(new Segment(e.Identifier, half.Identifier, Constants.Timing.LOCATION_FINISH, 2, 5, 3, Constants.Distances.MILES, "Loop", "", "")
            {
                Type = Constants.Timing.SEGMENT_TYPE_LOOP,
                LoopCount = 1,
            });
            Db.AddSegment(new Segment(e.Identifier, half.Identifier, Constants.Timing.LOCATION_FINISH, 1, 0, 1, Constants.Distances.MILES, "In loop", "", "") { ParentId = loop });
            SegmentsPage page = OpenSegments();
            // One that isn't saved goes too, and what's typed for the other distance stays.
            Click(Find<Button>(HolderOf(page, "Half"), "AddButton"));
            Find<TextBox>(SegmentRows(page).Single(r => r.MySegment.DistanceId == full.Identifier), "SegName").Text = "Typed";

            Click(Find<Button>(HolderOf(page, "Half"), "ClearButton"));
            Answer(await WaitForDialog("segments and loops for Half"), yes: false);
            Assert.Equal(4, Db.GetSegments(e.Identifier).Count);

            Click(Find<Button>(HolderOf(page, "Half"), "ClearButton"));
            Answer(await WaitForDialog("segments and loops for Half"), yes: true);

            Assert.Equal("Full 3", Assert.Single(Db.GetSegments(e.Identifier)).Name);
            Assert.Empty(LoopRows(page));
            Assert.Equal("Typed", Find<TextBox>(Assert.Single(SegmentRows(page)), "SegName").Text);
            Assert.False(Find<Button>(HolderOf(page, "Half"), "ClearButton").IsEnabled);
            Assert.True(Find<Button>(HolderOf(page, "Full"), "ClearButton").IsEnabled);

            page.Closing();
            Assert.Equal(1, MainWindow.NotifyTimingWorkerCalls);
        }

        [AvaloniaFact]
        public void Every_distance_has_a_section()
        {
            Event e = SeedEvent();
            AddDistance(e.Identifier, "5K");
            AddDistance(e.Identifier, "10K");

            SegmentsPage page = OpenSegments();

            List<DistanceSegmentHolderPart> holders = [.. Find<ItemsControl>(page, "SegmentsBox").ItemsSource!.OfType<DistanceSegmentHolderPart>()];
            Assert.Equal(2, holders.Count);
        }

        [AvaloniaFact]
        public void New_segments_are_all_kept_when_one_of_them_is_removed()
        {
            Event e = SeedEvent(finishMaxOccurrences: 6);
            AllowDialogs();
            SegmentsPage page = OpenSegments();
            Find<TextBox>(Holder(page), "NumAdd").Text = "4";
            Click(Find<Button>(Holder(page), "AddButton"));
            Assert.Equal(4, SegmentRows(page).Count);

            // They're all at the same place until they're filled in.
            Click(Find<Button>(SegmentRows(page)[0], "RemoveButton"));
            Assert.Equal(3, SegmentRows(page).Count);
            for (int i = 0; i < 3; i++)
            {
                Find<TextBox>(SegmentRows(page)[i], "SegName").Text = $"S{i + 1}";
                Find<ComboBox>(SegmentRows(page)[i], "Occurrence").SelectedIndex = i + 1;
            }
            page.Closing();

            Assert.Equal(["S1", "S2", "S3"], Db.GetSegments(e.Identifier).Select(x => x.Name).Order());
            Assert.Equal("", string.Join(" | ", OpenDialogs().Select(DialogText)));
        }

        [AvaloniaFact]
        public void A_new_segment_where_another_one_is_stays_on_the_page_and_says_so()
        {
            Event e = SeedEvent(finishMaxOccurrences: 6);
            AllowDialogs();
            int first = AddSavedSegment(e, "First", 1);
            SegmentsPage page = OpenSegments();
            page.AddSegment(FirstDistance(e).Identifier);
            SegmentPart added = SegmentRows(page).Single(x => x.MySegment.Identifier < 1);
            Find<TextBox>(added, "SegName").Text = "Second";
            Find<ComboBox>(added, "Occurrence").SelectedIndex = 1;
            page.KeyboardCtrlS();

            Assert.Contains("Second", string.Join(" | ", OpenDialogs().Select(DialogText)));
            Assert.Equal((first, "First"), Db.GetSegments(e.Identifier).Select(x => (x.Identifier, x.Name)).Single());

            Find<ComboBox>(RowNamed(page, "Second"), "Occurrence").SelectedIndex = 2;
            page.KeyboardCtrlS();
            Assert.Equal(["First", "Second"], Db.GetSegments(e.Identifier).Select(x => x.Name).Order());
        }

        [AvaloniaFact]
        public void Two_loops_can_start_and_finish_at_the_same_reader()
        {
            Event e = SeedEvent(finishMaxOccurrences: 6);
            AllowDialogs();
            SegmentsPage page = OpenSegments();
            foreach (string name in new[] { "Big", "Small" })
            {
                Click(Find<Button>(Holder(page), "AddLoopButton"));
                LoopSegmentPart loop = LoopRows(page).Single(x => Find<TextBox>(x, "SegName").Text == "Loop");
                Find<TextBox>(loop, "SegName").Text = name;
                Find<TextBox>(loop, "LoopLength").Text = "Big" == name ? "5" : "2";
            }
            page.Closing();

            List<Segment> saved = Db.GetSegments(e.Identifier);
            Assert.Equal(["Big", "Small"], saved.Select(x => x.Name).Order());
            Assert.Equal(["Big", "Small"], SavedDb.GetSegments(e.Identifier).Select(x => x.Name).Order());
        }

        [AvaloniaFact]
        public void Undo_key_discards_unsaved_segment_edits()
        {
            Event e = SeedEvent();
            AddSavedSegment(e, "Halfway");
            SegmentsPage page = OpenSegments();
            Find<TextBox>(Assert.Single(SegmentRows(page)), "SegName").Text = "Typed but undone";
            Pump();
            // Adding a segment keeps what's been typed, so it isn't only in the row anymore.
            page.AddSegment(FirstDistance(e).Identifier);

            page.KeyboardCtrlZ();

            Assert.Equal("Halfway", Find<TextBox>(Assert.Single(SegmentRows(page)), "SegName").Text);
        }
    }
}
