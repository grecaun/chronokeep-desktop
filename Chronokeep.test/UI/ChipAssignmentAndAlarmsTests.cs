using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Chronokeep.Helpers;
using Chronokeep.Objects;
using Chronokeep.Test.UI.Infrastructure;
using Chronokeep.UI.MainPages;
using Chronokeep.UI.MainPages.Timing;
using Chronokeep.UI.Parts;
using Chronokeep.UI.Util;

namespace Chronokeep.Test.UI
{
    /// <summary>The Chip Assignment page (bib/chip links and ignored chips) and the timing Alarms page.</summary>
    public class ChipAssignmentAndAlarmsTests : UiTestBase
    {
        public ChipAssignmentAndAlarmsTests()
        {
            // Ignored chips and alarms live in process-wide lists; start each test empty.
            Globals.UpdateIgnoredChips(Db);
            Alarm.ClearAlarms();
        }

        public override void Dispose()
        {
            Alarm.ClearAlarms();
            Db.RemoveBibChipAssociations(Db.GetBibChips(-1));
            Globals.UpdateIgnoredChips(Db);
            base.Dispose();
        }

        private async Task<ChipAssignmentPage> OpenChips()
        {
            ChipAssignmentPage page = new(MainWindow, Db);
            Host(page);
            await WaitUntil(() => Find<ColumnList>(page, "BibChipList").ItemsSource != null, because: "chips to load");
            await Settle(100);
            return page;
        }

        private static List<BibChipAssociation> Listed(ChipAssignmentPage page, string list = "BibChipList") =>
            [.. Find<ColumnList>(page, list).ItemsSource!.Cast<BibChipAssociation>()];

        private List<(string Bib, string Chip)> Stored(int eventId) =>
            [.. Db.GetBibChips(eventId).Select(b => (b.Bib, b.Chip)).OrderBy(b => b.Bib.PadLeft(6))];

        private void AddChips(int eventId, params (string Bib, string Chip)[] chips) =>
            Db.AddBibChipAssociation(eventId, [.. chips.Select(c => new BibChipAssociation { EventId = eventId, Bib = c.Bib, Chip = c.Chip })]);

        [AvaloniaFact]
        public async Task Lists_the_events_chips_and_suggests_the_next_chip()
        {
            Event e = AddEvent(makeCurrent: true);
            AddChips(e.Identifier, ("1", "1001"), ("2", "1002"));

            ChipAssignmentPage page = await OpenChips();

            Assert.Equal(2, Listed(page).Count);
            Assert.Equal("1003", Find<TextBox>(page, "SingleChipBox").Text);
            Assert.Equal("1003", Find<TextBox>(page, "RangeStartChipBox").Text);
        }

        [AvaloniaFact]
        public async Task Saving_a_single_link_stores_it_and_moves_to_the_next_bib()
        {
            Event e = AddEvent(makeCurrent: true);
            ChipAssignmentPage page = await OpenChips();
            Find<TextBox>(page, "SingleBibBox").Text = "7";
            Find<TextBox>(page, "SingleChipBox").Text = "5007";

            Click(Find<Button>(page, "SaveSingleButton"));
            await WaitUntil(() => Listed(page).Count == 1, because: "the list to refresh");

            Assert.Equal([("7", "5007")], Stored(e.Identifier));
            Assert.Equal("8", Find<TextBox>(page, "SingleBibBox").Text);
        }

        [AvaloniaTheory]
        [InlineData(false, true)]
        [InlineData(false, false)]
        [InlineData(true, true)]
        [InlineData(true, false)]
        public async Task Saving_asks_before_replacing_a_linked_chip(bool range, bool replace)
        {
            AllowDialogs();
            Event e = AddEvent(makeCurrent: true);
            AddChips(e.Identifier, ("50", "5007"));
            ChipAssignmentPage page = await OpenChips();
            string bibBox = range ? "RangeStartBibBox" : "SingleBibBox";
            Find<TextBox>(page, bibBox).Text = "7";
            if (range) Find<TextBox>(page, "RangeEndBibBox").Text = "8";
            Find<TextBox>(page, range ? "RangeStartChipBox" : "SingleChipBox").Text = "5007";
            Pump();

            Click(Find<Button>(page, range ? "SaveRangeButton" : "SaveSingleButton"));
            DialogBox box = Assert.Single(OpenDialogs());
            Assert.EndsWith("Replace it?\nChip 5007 - Bib 50 to Bib 7", DialogText(box));
            Assert.Equal([("50", "5007")], Stored(e.Identifier));
            Answer(box, replace);
            await Settle(100);
            page.Closing();

            (string, string)[] saved = range ? [("7", "5007"), ("8", "5008")] : [("7", "5007")];
            Assert.Equal(replace ? saved : [("50", "5007")], Stored(e.Identifier));
            Assert.Equal(!replace ? "7" : range ? "9" : "8", Find<TextBox>(page, bibBox).Text);
            // Results are only worked out again if something was saved.
            Assert.Equal(replace ? 1 : 0, MainWindow.NotifyTimingWorkerCalls);
        }

        [AvaloniaFact]
        public async Task Saving_a_link_again_doesnt_ask()
        {
            AllowDialogs();
            Event e = AddEvent(makeCurrent: true);
            AddChips(e.Identifier, ("7", "5007"));
            ChipAssignmentPage page = await OpenChips();
            Find<TextBox>(page, "SingleBibBox").Text = "7";
            Find<TextBox>(page, "SingleChipBox").Text = "05007";

            Click(Find<Button>(page, "SaveSingleButton"));

            Assert.Empty(OpenDialogs());
            Assert.Equal("7", Assert.Single(Stored(e.Identifier)).Bib);
        }

        [AvaloniaFact]
        public async Task Hex_chips_are_saved_and_suggested_in_hex()
        {
            Event e = AddEvent(makeCurrent: true);
            Db.SetAppSetting(Constants.Settings.DEFAULT_CHIP_TYPE, Constants.Settings.CHIP_TYPE_HEX);
            AddChips(e.Identifier, ("1", "FF"));
            ChipAssignmentPage page = await OpenChips();
            Assert.Equal("100", Find<TextBox>(page, "SingleChipBox").Text);

            Find<TextBox>(page, "SingleBibBox").Text = "2";
            Click(Find<Button>(page, "SaveSingleButton"));

            Assert.Contains(("2", "100"), Stored(e.Identifier));
        }

        [AvaloniaTheory]
        [InlineData("DEC", "058003700123", "58003700123")]
        [InlineData("DEC", "058003700123", "058003700123")]
        [InlineData("HEX", "0580037ab123", "580037ab123")]
        [InlineData("HEX", "0580037ab123", "0580037AB123")]
        public async Task A_chip_typed_on_the_page_is_found_however_the_reader_sends_it(string kind, string typed, string sent)
        {
            Event e = AddEvent(makeCurrent: true);
            Db.SetAppSetting(Constants.Settings.DEFAULT_CHIP_TYPE, kind);
            ChipAssignmentPage page = await OpenChips();
            Find<TextBox>(page, "SingleBibBox").Text = "2";
            Find<TextBox>(page, "SingleChipBox").Text = typed;

            Click(Find<Button>(page, "SaveSingleButton"));
            Db.AddChipRead(new ChipRead(e.Identifier, Constants.Timing.LOCATION_FINISH, sent, DateTime.Parse(e.Date).AddHours(9)));

            Assert.Equal("2", Assert.Single(Db.GetChipReads(e.Identifier)).Bib);
        }

        [AvaloniaFact]
        public async Task A_range_links_each_bib_to_the_next_chip()
        {
            Event e = AddEvent(makeCurrent: true);
            ChipAssignmentPage page = await OpenChips();
            Find<TextBox>(page, "RangeStartChipBox").Text = "2000";
            Find<TextBox>(page, "RangeStartBibBox").Text = "10";
            Find<TextBox>(page, "RangeEndBibBox").Text = "12";
            Pump();
            Assert.Equal("2002", Find<TextBlock>(page, "RangeEndChipLabel").Text);

            Click(Find<Button>(page, "SaveRangeButton"));

            Assert.Equal([("10", "2000"), ("11", "2001"), ("12", "2002")], Stored(e.Identifier));
            Assert.Equal("13", Find<TextBox>(page, "RangeStartBibBox").Text);
        }

        [AvaloniaFact]
        public async Task A_reverse_range_counts_bibs_down_while_chips_count_up()
        {
            Event e = AddEvent(makeCurrent: true);
            ChipAssignmentPage page = await OpenChips();
            Find<TextBox>(page, "RangeStartChipBox").Text = "2000";
            Find<TextBox>(page, "RangeStartBibBox").Text = "12";
            Find<TextBox>(page, "RangeEndBibBox").Text = "10";
            Pump();

            Click(Find<Button>(page, "SaveRangeButton"));

            Assert.Equal([("10", "2002"), ("11", "2001"), ("12", "2000")], Stored(e.Identifier));
        }

        [AvaloniaFact]
        public async Task Delete_removes_the_selected_links_and_recalculates_when_leaving()
        {
            Event e = AddEvent(makeCurrent: true);
            AddChips(e.Identifier, ("1", "1001"), ("2", "1002"));
            ChipAssignmentPage page = await OpenChips();
            ColumnList list = Find<ColumnList>(page, "BibChipList");
            list.SelectedItem = Listed(page).Single(b => b.Bib == "1");

            Click(Find<Button>(page, "Delete"));
            page.Closing();

            Assert.Equal([("2", "1002")], Stored(e.Identifier));
            Assert.Equal(1, MainWindow.NetworkClearResultsCalls);
        }

        [AvaloniaFact]
        public async Task Delete_with_nothing_selected_changes_nothing()
        {
            Event e = AddEvent(makeCurrent: true);
            AddChips(e.Identifier, ("1", "1001"));
            ChipAssignmentPage page = await OpenChips();

            Click(Find<Button>(page, "Delete"));
            page.Closing();

            Assert.Single(Stored(e.Identifier));
            Assert.Equal(0, MainWindow.NetworkClearResultsCalls);
        }

        [AvaloniaFact]
        public async Task Ignored_chips_are_added_and_removed_from_what_timing_ignores()
        {
            AddEvent(makeCurrent: true);
            ChipAssignmentPage page = await OpenChips();

            Find<TextBox>(page, "IgnoredChipBox").Text = "9999";
            Click(Find<Button>(page, "SaveIgnored"));
            await WaitUntil(() => Listed(page, "IgnoredChipList").Count == 1, because: "the ignored list to refresh");
            Assert.Contains(Globals.GetIgnoredChips(), c => c.Chip == "9999");

            Find<ColumnList>(page, "IgnoredChipList").SelectedItem = Listed(page, "IgnoredChipList").Single();
            Click(Find<Button>(page, "DeleteIgnored"));

            Assert.Empty(Db.GetBibChips(-1));
            Assert.DoesNotContain(Globals.GetIgnoredChips(), c => c.Chip == "9999");
        }

        [AvaloniaFact]
        public async Task Copy_brings_over_a_previous_events_chips()
        {
            Event old = AddEvent("Last Year", DateString(2025));
            AddChips(old.Identifier, ("1", "1001"), ("2", "1002"));
            Event e = AddEvent("This Year", DateString(2026), makeCurrent: true);
            ChipAssignmentPage page = await OpenChips();
            ComboBox previous = Find<ComboBox>(page, "PreviousEvents");
            previous.SelectedItem = previous.Items.OfType<ComboBoxItem>().Single(i => (string)i.Tag! == old.Identifier.ToString());

            Click(Find<Button>(page, "Copy"));

            Assert.Equal([("1", "1001"), ("2", "1002")], Stored(e.Identifier));
            Assert.Equal(2, Stored(old.Identifier).Count);
        }

        [AvaloniaFact]
        public async Task Changing_the_chip_type_is_remembered()
        {
            AddEvent(makeCurrent: true);
            ChipAssignmentPage page = await OpenChips();

            Find<ComboBox>(page, "ChipTypeBox").SelectedIndex = 1;
            Pump();

            Assert.Equal(Constants.Settings.CHIP_TYPE_HEX, Db.GetAppSetting(Constants.Settings.DEFAULT_CHIP_TYPE)!.Value);
        }

        private AlarmsPage OpenAlarms(out TimingPage timing)
        {
            timing = new TimingPage(MainWindow, Db);
            Host(timing);
            AlarmsPage page = new(timing, Db);
            Host(page);
            return page;
        }

        private static List<AlarmPart> AlarmRows(AlarmsPage page) =>
            [.. Find<ListBox>(page, "AlarmsBox").Items.OfType<AlarmPart>()];

        private static void SetAlarm(AlarmPart row, string bib, string chip = "")
        {
            Find<TextBox>(row, "BibBox").Text = bib;
            Find<TextBox>(row, "ChipBox").Text = chip;
        }

        [AvaloniaFact]
        public void Alarms_page_shows_the_current_alarms()
        {
            Event e = AddEvent(makeCurrent: true);
            Alarm.AddAlarms([new Alarm(-1, "5", "", true, 1), new Alarm(-1, "", "1234", false, 0)]);

            List<AlarmPart> rows = AlarmRows(OpenAlarms(out _));

            Assert.Equal(2, rows.Count);
            Assert.Contains(rows, r => Find<TextBox>(r, "BibBox").Text == "5");
            Assert.Contains(rows, r => Find<TextBox>(r, "ChipBox").Text == "1234");
        }

        [AvaloniaFact]
        public void Saving_stores_new_alarms_and_a_bib_alarm_drops_its_chip()
        {
            Event e = AddEvent(makeCurrent: true);
            AlarmsPage page = OpenAlarms(out _);
            Click(Find<Button>(page, "AddButton"));
            Click(Find<Button>(page, "AddButton"));
            SetAlarm(AlarmRows(page)[0], "42", "should-be-dropped");
            SetAlarm(AlarmRows(page)[1], "", "7777");

            Click(Find<Button>(page, "SaveButton"));

            List<Alarm> saved = Db.GetAlarms(e.Identifier);
            Assert.Equal(2, saved.Count);
            Assert.Equal("", saved.Single(a => a.Bib == "42").Chip);
            Assert.Contains(saved, a => a.Chip == "7777");
            Assert.NotNull(Alarm.GetAlarmByBib("42"));
        }

        [AvaloniaFact]
        public void The_same_chip_written_two_ways_is_a_duplicate_alarm()
        {
            Event e = AddEvent(makeCurrent: true);
            AlarmsPage page = OpenAlarms(out _);
            Click(Find<Button>(page, "AddButton"));
            Click(Find<Button>(page, "AddButton"));
            SetAlarm(AlarmRows(page)[0], "", "0ab1");
            SetAlarm(AlarmRows(page)[1], "", "AB1");

            Click(Find<Button>(page, "SaveButton"));

            Assert.Empty(Db.GetAlarms(e.Identifier));
        }

        [AvaloniaFact]
        public void An_alarm_goes_off_for_a_bib_with_other_capitals()
        {
            Alarm.ClearAlarms();
            Alarm.AddAlarm(new Alarm(-1, "a12", "", true, 3));

            Assert.NotNull(Alarm.GetAlarmByBib("A12"));
            Assert.True(Alarm.GetAlarmDictionaries().Item1.ContainsKey("A12"));
        }

        [AvaloniaTheory]
        [InlineData("42", "42")]
        [InlineData("a12", "A12")]
        public void Duplicate_bibs_are_not_saved(string first, string second)
        {
            Event e = AddEvent(makeCurrent: true);
            AlarmsPage page = OpenAlarms(out _);
            Click(Find<Button>(page, "AddButton"));
            Click(Find<Button>(page, "AddButton"));
            SetAlarm(AlarmRows(page)[0], first);
            SetAlarm(AlarmRows(page)[1], second);

            Click(Find<Button>(page, "SaveButton"));

            Assert.Empty(Db.GetAlarms(e.Identifier));
        }

        [AvaloniaFact]
        public void Leaving_saves_every_alarm_it_can_and_says_which_it_could_not()
        {
            AllowDialogs();
            Event e = AddEvent(makeCurrent: true);
            Alarm.ClearAlarms();
            Alarm.AddAlarm(new Alarm(-1, "42", "", true, 3));
            Alarm.SaveAlarms(e.Identifier, Db);
            AlarmsPage page = OpenAlarms(out _);
            for (int i = 0; i < 4; i++) Click(Find<Button>(page, "AddButton"));
            SetAlarm(AlarmRows(page)[1], "7");
            SetAlarm(AlarmRows(page)[2], "42");

            page.Closing();
            Pump();

            // The one that was already saved is kept, and the blank rows are left out.
            Assert.Equal(["42", "7"], Db.GetAlarms(e.Identifier).Select(a => a.Bib).Order());
            Assert.Equal(3, Alarm.GetAlarmByBib("42")!.AlarmSound);
            Assert.Contains("bib 42", DialogText(Assert.Single(OpenDialogs())));
        }

        [AvaloniaFact]
        public void Alarms_without_a_bib_or_chip_are_not_saved()
        {
            Event e = AddEvent(makeCurrent: true);
            AlarmsPage page = OpenAlarms(out _);
            Click(Find<Button>(page, "AddButton"));
            Click(Find<Button>(page, "AddButton"));

            Click(Find<Button>(page, "SaveButton"));

            Assert.Empty(Db.GetAlarms(e.Identifier));
        }

        [AvaloniaFact]
        public void Removing_an_alarm_deletes_it()
        {
            Event e = AddEvent(makeCurrent: true);
            Alarm.AddAlarm(new Alarm(-1, "5", "", true, 0));
            Alarm.SaveAlarms(e.Identifier, Db);
            AlarmsPage page = OpenAlarms(out _);

            Click(Find<Button>(AlarmRows(page).Single(), "RemoveButton"));

            Assert.Empty(AlarmRows(page));
            Assert.Empty(Db.GetAlarms(e.Identifier));
            Assert.Null(Alarm.GetAlarmByBib("5"));
        }

        private AlarmsPage OpenSavedAlarms(Event e, params string[] bibs)
        {
            Alarm.AddAlarms([.. bibs.Select(b => new Alarm(-1, b, "", true, 0))]);
            Alarm.SaveAlarms(e.Identifier, Db);
            return OpenAlarms(out _);
        }

        private static AlarmPart AlarmRow(AlarmsPage page, string bib) =>
            AlarmRows(page).Single(r => Find<TextBox>(r, "BibBox").Text == bib);

        private static string Bibs(IEnumerable<Alarm> alarms) => string.Join(",", alarms.Select(a => a.Bib).Order());

        [AvaloniaFact]
        public void Changing_an_alarms_bib_replaces_the_old_one()
        {
            Event e = AddEvent(makeCurrent: true);
            AlarmsPage page = OpenSavedAlarms(e, "5");

            // Saved twice from the same row, the second time after it's already been changed once.
            SetAlarm(AlarmRows(page).Single(), "6");
            page.KeyboardCtrlS();
            SetAlarm(AlarmRows(page).Single(), "7");
            page.KeyboardCtrlS();

            Assert.Equal("7", Bibs(SavedDb.GetAlarms(e.Identifier)));
            Assert.Equal("7", Bibs(Db.GetAlarms(e.Identifier)));
            Assert.Null(Alarm.GetAlarmByBib("5"));
            Assert.NotNull(Alarm.GetAlarmByBib("7"));
        }

        [AvaloniaFact]
        public void Swapping_two_alarms_bibs_keeps_both()
        {
            Event e = AddEvent(makeCurrent: true);
            AlarmsPage page = OpenSavedAlarms(e, "5", "6");
            AlarmPart five = AlarmRow(page, "5"), six = AlarmRow(page, "6");
            SetAlarm(five, "6");
            SetAlarm(six, "5");

            Click(Find<Button>(page, "SaveButton"));

            Assert.Equal("5,6", Bibs(SavedDb.GetAlarms(e.Identifier)));
        }

        [AvaloniaFact]
        public void Removing_a_changed_alarm_removes_the_saved_one()
        {
            Event e = AddEvent(makeCurrent: true);
            AlarmsPage page = OpenSavedAlarms(e, "5");
            SetAlarm(AlarmRows(page).Single(), "6");

            Click(Find<Button>(AlarmRows(page).Single(), "RemoveButton"));

            Assert.Null(Alarm.GetAlarmByBib("5"));
            Assert.Empty(SavedDb.GetAlarms(e.Identifier));
            Assert.Empty(Db.GetAlarms(e.Identifier));
        }

        [AvaloniaFact]
        public void Undo_brings_back_the_saved_alarms_after_a_repeated_bib()
        {
            Event e = AddEvent(makeCurrent: true);
            AlarmsPage page = OpenSavedAlarms(e, "5", "6");
            SetAlarm(AlarmRow(page, "5"), "6");
            Click(Find<Button>(page, "SaveButton"));

            page.KeyboardCtrlZ();

            Assert.Equal(["5", "6"], AlarmRows(page).Select(r => Find<TextBox>(r, "BibBox").Text).Order());
        }

        [AvaloniaFact]
        public void An_alarm_going_off_turns_its_row_off_and_keeps_unsaved_changes()
        {
            Event e = AddEvent(makeCurrent: true);
            Alarm.AddAlarms([new Alarm(-1, "5", "", true, 0), new Alarm(-1, "6", "", true, 0)]);
            Alarm.SaveAlarms(e.Identifier, Db);
            AlarmsPage page = OpenAlarms(out _);
            AlarmPart five = AlarmRow(page, "5"), six = AlarmRow(page, "6");
            SetAlarm(six, "60");
            Click(Find<Button>(page, "AddButton"));
            SetAlarm(AlarmRows(page)[^1], "77");

            // What the main window does when an alarm goes off.
            foreach (string bib in new[] { "5", "6" })
            {
                Alarm alarm = Alarm.GetAlarmByBib(bib)!;
                alarm.Enabled = false;
                Alarm.SaveAlarm(e.Identifier, Db, alarm);
                page.UpdateEnabled();
            }

            Assert.Equal(["5", "60", "77"], AlarmRows(page).Select(r => Find<TextBox>(r, "BibBox").Text).Order());
            Assert.False(five.GetUpdatedAlarm().Enabled);
            // It's for a different bib now, which hasn't gone off.
            Assert.True(six.GetUpdatedAlarm().Enabled);
        }

        [AvaloniaFact]
        public void Spaces_around_an_alarms_chip_are_left_out()
        {
            AddEvent(makeCurrent: true);
            AlarmsPage page = OpenAlarms(out _);
            Click(Find<Button>(page, "AddButton"));
            SetAlarm(AlarmRows(page).Single(), "", " 1234 ");

            Click(Find<Button>(page, "SaveButton"));

            Assert.NotNull(Alarm.GetAlarmByChip("1234"));
        }

        [AvaloniaFact]
        public void Leaving_saves_valid_alarms_when_save_on_page_change_is_on()
        {
            Event e = AddEvent(makeCurrent: true);
            AlarmsPage page = OpenAlarms(out _);
            Click(Find<Button>(page, "AddButton"));
            SetAlarm(AlarmRows(page).Single(), "88");

            page.Closing();

            Assert.Equal("88", Assert.Single(Db.GetAlarms(e.Identifier)).Bib);
        }

        [AvaloniaTheory]
        [InlineData("done", true)]
        [InlineData("RawButton", true)]
        [InlineData("PrintButton", true)]
        [InlineData("AwardButton", true)]
        [InlineData("leave", true)]
        [InlineData("leave", false)]
        public void Alarms_are_saved_however_the_page_is_left(string how, bool saveOnChange)
        {
            Event e = AddEvent(makeCurrent: true);
            Db.SetAppSetting(Constants.Settings.UPDATE_ON_PAGE_CHANGE, saveOnChange ? Constants.Settings.SETTING_TRUE : Constants.Settings.SETTING_FALSE);
            Alarm.ClearAlarms();
            TimingPage timing = new(MainWindow, Db);
            Host(timing);
            Click(Find<Button>(timing, "AlarmButton"));
            AlarmsPage page = (AlarmsPage)Find<ContentControl>(timing, "TimingFrame").Content!;
            Click(Find<Button>(page, "AddButton"));
            SetAlarm(AlarmRows(page).Single(), "88");
            // Opening it again keeps what's been typed.
            Click(Find<Button>(timing, "AlarmButton"));
            Assert.Same(page, Find<ContentControl>(timing, "TimingFrame").Content);

            switch (how)
            {
                case "done": Click(Find<Button>(page, "DoneButton")); break;
                case "leave": timing.Closing(); break;
                default: Click(Find<Button>(timing, how)); break;
            }

            Assert.Equal(saveOnChange ? ["88"] : [], Db.GetAlarms(e.Identifier).Select(x => x.Bib));
        }

        private static List<WinnerAlarmPart> WinnerRows(AlarmsPage page) =>
            [.. Find<StackPanel>(page, "WinnerRows").Children.Cast<WinnerAlarmPart>()];

        private static void SetWinners(WinnerAlarmPart row, string overall, string ageGroup, bool doubleDip)
        {
            Find<TextBox>(row, "OverallBox").Text = overall;
            Find<TextBox>(row, "AgeGroupBox").Text = ageGroup;
            Find<ToggleSwitch>(row, "DoubleDipBox").IsChecked = doubleDip;
        }

        [AvaloniaFact]
        public void Winner_alarms_are_saved_for_the_event_and_its_distances()
        {
            Event e = AddEvent(makeCurrent: true);
            Distance five = AddDistance(e.Identifier, "5K"), ten = AddDistance(e.Identifier, "10K");
            AlarmsPage page = OpenAlarms(out _);
            Assert.Equal([null, ten.Identifier, five.Identifier], WinnerRows(page).Select(x => x.DistanceId));
            SetWinners(WinnerRows(page)[0], "3", "", false);
            SetWinners(WinnerRows(page)[1], "1", "2", true);

            Click(Find<Button>(page, "SaveButton"));

            Event saved = Db.GetEvent(e.Identifier)!;
            Assert.Equal((3, 0, false), (saved.OverallWinnerAlarms, saved.AgeGroupWinnerAlarms, saved.WinnerAlarmsDoubleDip));
            Distance own = Db.GetDistance(ten.Identifier)!, without = Db.GetDistance(five.Identifier)!;
            Assert.Equal((1, 2, true), (own.OverallWinnerAlarms, own.AgeGroupWinnerAlarms, own.WinnerAlarmsDoubleDip));
            Assert.False(without.HasWinnerAlarms);
            Assert.Equal((1, 2, true), (WinnerRows(page)[1].Overall, WinnerRows(page)[1].AgeGroup, WinnerRows(page)[1].DoubleDip));
        }

        [AvaloniaTheory]
        [InlineData(Constants.Timing.EVENT_TYPE_DISTANCE, true)]
        [InlineData(Constants.Timing.EVENT_TYPE_TIME, false)]
        [InlineData(Constants.Timing.EVENT_TYPE_MIXED, true)]
        public void Winner_alarms_are_only_for_events_with_distance_based_distances(int type, bool shown)
        {
            Event e = AddEvent(makeCurrent: true);
            e.EventType = type;
            Db.UpdateEvent(e);
            Db.SetCurrentEvent(e.Identifier);
            AddDistance(e.Identifier, "5K");

            AlarmsPage page = OpenAlarms(out _);

            Assert.Equal(shown, Find<StackPanel>(page, "WinnerPanel").IsVisible);
            Assert.Equal(shown ? 1 : 0, WinnerRows(page).Count);
        }

        [AvaloniaFact]
        public void Done_returns_to_the_results_view()
        {
            AddEvent(makeCurrent: true);
            TimingPage timing = new(MainWindow, Db);
            Host(timing);
            AlarmsPage page = new(timing, Db);
            Find<ContentControl>(timing, "TimingFrame").Content = page;
            Pump();

            Click(Find<Button>(page, "DoneButton"));

            Assert.IsType<TimingResultsPage>(Find<ContentControl>(timing, "TimingFrame").Content);
        }
    }
}
