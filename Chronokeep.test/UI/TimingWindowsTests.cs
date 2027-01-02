using Avalonia.Input;
using Avalonia.Headless;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Chronokeep.Objects;
using Chronokeep.Test.UI.Infrastructure;
using Chronokeep.UI.Participants;
using Chronokeep.UI.Parts;
using Chronokeep.UI.Timing.Windows;
using Chronokeep.UI.Util;

namespace Chronokeep.Test.UI
{
    /// <summary>
    /// The Wave, Manual Entry, Change Multiple Participants, and Participant Conflicts windows.
    /// </summary>
    public class TimingWindowsTests : UiTestBase
    {
        /// <summary>An event that started at 8:00:00.000 with a 5K in wave 1 and a 10K in wave 2.</summary>
        private (Event Event, Distance FiveK, Distance TenK) SeedRace(long startSeconds = 8 * 3600, int startMilliseconds = 0)
        {
            Event e = AddEvent(makeCurrent: true);
            e.StartSeconds = startSeconds;
            e.StartMilliseconds = startMilliseconds;
            Db.UpdateEvent(e);
            Distance fiveK = AddDistance(e.Identifier, "5K");
            Distance tenK = AddDistance(e.Identifier, "10K");
            fiveK.Wave = 1;
            tenK.Wave = 2;
            Db.UpdateDistance(fiveK);
            Db.UpdateDistance(tenK);
            Db.SetWaveTimes(e.Identifier, 2, 300, 0);
            return (Db.GetCurrentEvent()!, Db.GetDistance(fiveK.Identifier)!, Db.GetDistance(tenK.Identifier)!);
        }

        private WaveWindow OpenWaves() => Show(new WaveWindow(MainWindow, Db));

        private static WavePart WaveRow(WaveWindow window, int wave) =>
            Find<ListBox>(window, "WaveList").Items.OfType<WavePart>().Single(w => w.GetWave() == wave);

        private static string WaveText(WaveWindow window, int wave) => Find<MaskedTextBox>(WaveRow(window, wave), "StartOffset").Text!;

        private static void SetWaveText(WaveWindow window, int wave, string text) =>
            Find<MaskedTextBox>(WaveRow(window, wave), "StartOffset").Text = text;

        private (long, int) Offset(Distance d)
        {
            Distance saved = Db.GetDistance(d.Identifier)!;
            return (saved.StartOffsetSeconds, saved.StartOffsetMilliseconds);
        }

        [AvaloniaFact]
        public void Waves_show_their_offsets_from_the_race_start()
        {
            SeedRace();

            WaveWindow window = OpenWaves();

            Assert.Equal("00:00:00.000", WaveText(window, 1));
            Assert.Equal("00:05:00.000", WaveText(window, 2));
        }

        [AvaloniaFact]
        public void Setting_a_new_offset_saves_it_and_recalculates()
        {
            (_, _, Distance tenK) = SeedRace();
            WaveWindow window = OpenWaves();

            SetWaveText(window, 2, "00:07:30.250");
            Click(Find<Button>(window, "SetButton"));

            Assert.Equal((450L, 250), Offset(tenK));
            Assert.Equal(1, MainWindow.UpdateTimingCalls);
            Assert.False(window.IsVisible);
        }

        [AvaloniaFact]
        public void Setting_without_changes_does_not_recalculate()
        {
            SeedRace();
            WaveWindow window = OpenWaves();

            Click(Find<Button>(window, "SetButton"));

            Assert.Equal(0, MainWindow.UpdateTimingCalls);
        }

        [AvaloniaFact]
        public void A_minus_wave_starts_before_the_race_start()
        {
            (_, _, Distance tenK) = SeedRace();
            WaveWindow window = OpenWaves();

            Click(Find<Button>(WaveRow(window, 2), "WavePlus"));
            Click(Find<Button>(window, "SetButton"));

            Assert.Equal((-300L, 0), Offset(tenK));
        }

        [AvaloniaFact]
        public void Time_of_day_shows_and_saves_clock_times()
        {
            (_, _, Distance tenK) = SeedRace();
            WaveWindow window = OpenWaves();

            Find<RadioButton>(window, "TimeOfDayButton").IsChecked = true;
            Pump();
            Assert.Equal("08:05:00.000", WaveText(window, 2));

            SetWaveText(window, 2, "08:10:00.500");
            Click(Find<Button>(window, "SetButton"));

            Assert.Equal((600L, 500), Offset(tenK));
        }

        [AvaloniaTheory]
        [InlineData(0, "00:00:00.000")]
        [InlineData(300, "00:05:00.000")]
        [InlineData(-300, "00:05:00.000")]
        public void Time_of_day_before_the_race_starts_keeps_the_offsets(int offset, string shown)
        {
            (Event e, _, Distance tenK) = SeedRace(startSeconds: -1);
            Db.SetWaveTimes(e.Identifier, 2, offset, 0);
            WaveWindow window = OpenWaves();

            Find<RadioButton>(window, "TimeOfDayButton").IsChecked = true;
            Pump();
            Assert.Equal(shown, WaveText(window, 2));
            Click(Find<Button>(window, "SetButton"));

            Assert.Equal((offset, 0), Offset(tenK));
        }

        [AvaloniaFact]
        public void Time_of_day_carries_milliseconds_into_seconds()
        {
            // The race started at 7:59:59.500; a wave at 8:00:00.200 starts 0.7 seconds later.
            (_, _, Distance tenK) = SeedRace(startSeconds: (7 * 3600) + (59 * 60) + 59, startMilliseconds: 500);
            WaveWindow window = OpenWaves();
            Find<RadioButton>(window, "TimeOfDayButton").IsChecked = true;
            Pump();

            SetWaveText(window, 2, "08:00:00.200");
            Click(Find<Button>(window, "SetButton"));

            Assert.Equal((0L, 700), Offset(tenK));
        }

        [AvaloniaFact]
        public void Time_of_day_shows_a_wave_half_a_second_before_the_start()
        {
            (Event e, _, _) = SeedRace(startMilliseconds: 200);
            Db.SetWaveTimes(e.Identifier, 2, 0, -500);
            WaveWindow window = OpenWaves();

            Find<RadioButton>(window, "TimeOfDayButton").IsChecked = true;
            Pump();

            Assert.Equal("07:59:59.700", WaveText(window, 2));
        }

        [AvaloniaFact]
        public void Done_closes_without_saving()
        {
            (_, _, Distance tenK) = SeedRace();
            WaveWindow window = OpenWaves();
            SetWaveText(window, 2, "00:09:00.000");

            Click(Find<Button>(window, "DoneButton"));

            Assert.Equal((300L, 0), Offset(tenK));
            Assert.False(window.IsVisible);
        }

        private ManualEntryWindow OpenManualEntry(Event e, bool dnf = false)
        {
            List<TimingLocation> locations = [
                new TimingLocation(Constants.Timing.LOCATION_FINISH, e.Identifier, "Finish", 1, 0),
                .. Db.GetTimingLocations(e.Identifier)];
            return Show(dnf ? ManualEntryWindow.NewWindow(MainWindow, Db) : ManualEntryWindow.NewWindow(MainWindow, Db, locations));
        }

        private static void Enter(ManualEntryWindow window, string bib, string time, string mode = "NetTimeButton")
        {
            Find<TextBox>(window, "BibBox").Text = bib;
            Find<MaskedTextBox>(window, "TimeBox").Text = time;
            Find<RadioButton>(window, mode).IsChecked = true;
            Pump();
            Click(Find<Button>(window, "Add"));
        }

        private DateTime RaceDay(Event e) => DateTime.Parse(e.Date).Date;

        [AvaloniaTheory]
        [InlineData(true)]
        [InlineData(false)]
        public void Time_of_day_shows_its_date_which_starts_as_race_day(bool dnf)
        {
            (Event e, _, _) = SeedRace();
            ManualEntryWindow window = OpenManualEntry(e, dnf);
            Control date = Find<DockPanel>(window, "DatePanel");
            Assert.False(date.IsVisible);

            Enter(window, "7", "23:00:00.000", "TimeOfDayButton");
            Assert.True(date.IsVisible);
            Find<DatePicker>(window, "DateBox").SelectedDate = RaceDay(e).AddDays(1);
            Enter(window, "8", "01:30:00.000", "TimeOfDayButton");

            Assert.Equal([RaceDay(e).AddHours(23), RaceDay(e).AddHours(25.5)], Db.GetChipReads(e.Identifier).Select(r => r.Time).Order());
            Find<RadioButton>(window, "NetTimeButton").IsChecked = true;
            Assert.False(date.IsVisible);
        }

        [AvaloniaTheory]
        [InlineData("a12", "A12")]
        [InlineData("A12", "A12")]
        [InlineData("b7", "B7")]
        [InlineData("B7", "B7")]
        [InlineData("zz9", "ZZ9")]
        public void Bibs_are_matched_however_they_are_typed(string typed, string expected)
        {
            (Event e, Distance fiveK, _) = SeedRace();
            AddParticipant(e.Identifier, fiveK, "A12", first: "Letters");
            AddParticipant(e.Identifier, fiveK, "B7", first: "Upper");
            foreach (bool dnf in new[] { false, true })
            {
                ManualEntryWindow window = OpenManualEntry(e, dnf);
                Enter(window, typed, dnf ? "00:46:00.000" : "00:45:00.000");
            }

            Assert.Equal([expected, expected], Db.GetChipReads(e.Identifier).Select(r => r.Bib));
        }

        [AvaloniaTheory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task Adding_with_no_bib_typed_adds_nothing(bool dnf)
        {
            (Event e, _, _) = SeedRace();
            AllowDialogs();
            ManualEntryWindow window = OpenManualEntry(e, dnf);

            Click(Find<Button>(window, "Add"));

            await WaitForDialog("Invalid bib");
            Assert.Empty(Db.GetChipReads(e.Identifier));
        }

        [AvaloniaTheory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task A_second_dnf_asks_before_it_replaces_the_first(bool replace)
        {
            (Event e, Distance fiveK, _) = SeedRace();
            AddParticipant(e.Identifier, fiveK, "12");
            AddParticipant(e.Identifier, fiveK, "13");
            AllowDialogs();
            ManualEntryWindow window = OpenManualEntry(e, dnf: true);
            Enter(window, "13", "00:20:00.000");
            Enter(window, "12", "00:30:00.000");
            Assert.Empty(OpenDialogs());

            Enter(window, "12", "00:45:00.000");
            Click(Find<Button>(window, "Add"));

            DialogBox dialog = await WaitForDialog("Bib 12 was already marked DNF at Start/Finish at 08:30:00");
            Assert.Single(OpenDialogs());
            Assert.Equal(2, Db.GetChipReads(e.Identifier).Count);
            Assert.Equal(0, MainWindow.NotifyTimingWorkerCalls);

            Answer(dialog, replace);

            List<(string, int, int)> entries = [.. Db.GetChipReads(e.Identifier).OrderBy(r => r.Time).Select(r => (r.Bib, r.Time.Minute, r.Status))];
            Assert.Equal(replace
                ? [("13", 20, Constants.Timing.CHIPREAD_STATUS_DNF), ("12", 30, Constants.Timing.CHIPREAD_STATUS_DNF_IGNORE), ("12", 45, Constants.Timing.CHIPREAD_STATUS_DNF)]
                : [("13", 20, Constants.Timing.CHIPREAD_STATUS_DNF), ("12", 30, Constants.Timing.CHIPREAD_STATUS_DNF)], entries);
            Assert.Equal(replace ? 1 : 0, MainWindow.NotifyTimingWorkerCalls);
            Assert.Equal("", Find<TextBox>(window, "BibBox").Text);
            // The next person can be added.
            Enter(window, "14", "00:50:00.000");
            Assert.Contains(Db.GetChipReads(e.Identifier), r => r.Bib == "14");
        }

        [AvaloniaFact]
        public void Net_time_adds_the_runners_wave_offset_to_the_race_start()
        {
            (Event e, _, Distance tenK) = SeedRace();
            AddParticipant(e.Identifier, tenK, "200");
            ManualEntryWindow window = OpenManualEntry(e);

            Enter(window, "200", "00:45:00.000");

            ChipRead read = Assert.Single(Db.GetChipReads(e.Identifier));
            Assert.Equal("200", read.Bib);
            Assert.Equal(RaceDay(e).AddHours(8).AddMinutes(5 + 45), read.Time);
            Assert.Equal(Constants.Timing.LOCATION_FINISH, read.LocationId);
            Assert.Equal("", Find<TextBox>(window, "BibBox").Text);
        }

        [AvaloniaFact]
        public void Clock_time_ignores_the_wave_offset()
        {
            (Event e, _, Distance tenK) = SeedRace();
            AddParticipant(e.Identifier, tenK, "200");
            ManualEntryWindow window = OpenManualEntry(e);

            Enter(window, "200", "00:45:00.000", "ClockTimeButton");

            Assert.Equal(RaceDay(e).AddHours(8).AddMinutes(45), Assert.Single(Db.GetChipReads(e.Identifier)).Time);
        }

        [AvaloniaFact]
        public void Time_of_day_uses_the_time_as_entered()
        {
            (Event e, _, _) = SeedRace();
            ManualEntryWindow window = OpenManualEntry(e);

            Enter(window, "7", "09:12:34.500", "TimeOfDayButton");

            Assert.Equal(RaceDay(e).AddHours(9).AddMinutes(12).AddSeconds(34).AddMilliseconds(500),
                Assert.Single(Db.GetChipReads(e.Identifier)).Time);
        }

        [AvaloniaFact]
        public void A_blank_time_or_blank_bib_adds_nothing()
        {
            (Event e, _, _) = SeedRace();
            ManualEntryWindow window = OpenManualEntry(e);

            Enter(window, "7", "00:00:00.000");
            Enter(window, "   ", "00:30:00.000");

            Assert.Empty(Db.GetChipReads(e.Identifier));
        }

        [AvaloniaFact]
        public void Entries_go_to_the_chosen_location()
        {
            (Event e, _, _) = SeedRace();
            int mile = Db.AddTimingLocation(new TimingLocation(e.Identifier, "Mile 6"));
            ManualEntryWindow window = OpenManualEntry(e);
            ComboBox locations = Find<ComboBox>(window, "LocationBox");
            locations.SelectedItem = locations.Items.OfType<ComboBoxItem>().Single(i => (string)i.Content! == "Mile 6");

            Enter(window, "7", "00:20:00.000");

            Assert.Equal(mile, Assert.Single(Db.GetChipReads(e.Identifier)).LocationId);
        }

        [AvaloniaFact]
        public void Closing_after_adding_recalculates_and_closing_without_adding_does_not()
        {
            (Event e, _, _) = SeedRace();
            ManualEntryWindow untouched = OpenManualEntry(e);
            untouched.Close();
            Pump();
            Assert.Equal(0, MainWindow.NotifyTimingWorkerCalls);

            ManualEntryWindow window = OpenManualEntry(e);
            Enter(window, "7", "00:20:00.000");
            window.Close();
            Pump();

            Assert.Equal(1, MainWindow.NotifyTimingWorkerCalls);
        }

        [AvaloniaFact]
        public void Dnf_entries_need_a_bib_and_are_marked_dnf()
        {
            (Event e, _, _) = SeedRace();
            ManualEntryWindow window = OpenManualEntry(e, dnf: true);

            Enter(window, "", "00:00:00.000");
            Assert.Empty(Db.GetChipReads(e.Identifier));

            Enter(window, "9", "00:00:00.000");
            ChipRead dnf = Assert.Single(Db.GetChipReads(e.Identifier));
            Assert.Equal(Constants.Timing.CHIPREAD_STATUS_DNF, dnf.Status);
            Assert.Equal("9", dnf.Bib);
        }

        [AvaloniaFact]
        public void Change_multiple_moves_everyone_to_the_chosen_distance()
        {
            (Event e, Distance fiveK, Distance tenK) = SeedRace();
            AddParticipant(e.Identifier, fiveK, "1", first: "Ann");
            AddParticipant(e.Identifier, tenK, "2", first: "Ben");
            List<Participant> everyone = Db.GetParticipants(e.Identifier);
            Dictionary<string, int> versions = everyone.ToDictionary(p => p.FirstName, p => p.EventSpecific.Version);
            ChangeMultiParticipantWindow window = Show(new ChangeMultiParticipantWindow(MainWindow, Db, everyone));
            List<DistanceSwitchPart> rows = Rows(window);
            Assert.Equal(["5K: 1 person", "10K: 1 person"], rows.Select(Describe));
            Pick(rows[0], "10K");

            Click(Find<Button>(window, "Change"));

            Dictionary<string, Participant> saved = Db.GetParticipants(e.Identifier).ToDictionary(p => p.FirstName);
            Assert.All(saved.Values, p => Assert.Equal("10K", p.Distance));
            Assert.Equal(versions["Ann"] + 1, saved["Ann"].EventSpecific.Version);
            Assert.Equal(versions["Ben"], saved["Ben"].EventSpecific.Version);
            Assert.Equal(1, MainWindow.NotifyTimingWorkerCalls);
            Assert.Equal(1, MainWindow.NetworkClearResultsCalls);
            Assert.False(window.IsVisible);
        }

        private static List<DistanceSwitchPart> Rows(ChangeMultiParticipantWindow window) =>
            [.. Find<StackPanel>(window, "DistanceRows").Children.Cast<DistanceSwitchPart>()];

        private static string Describe(DistanceSwitchPart row) => $"{Find<TextBlock>(row, "DistanceName").Text}: {Find<TextBlock>(row, "PeopleCount").Text}";

        private static void Pick(DistanceSwitchPart row, string distance)
        {
            ComboBox box = Find<ComboBox>(row, "DistanceBox");
            box.SelectedItem = box.Items.OfType<ComboBoxItem>().Single(i => (string)i.Content! == distance);
        }

        [AvaloniaFact]
        public void Change_multiple_has_a_row_for_each_distance_and_can_swap_them()
        {
            (Event e, Distance fiveK, Distance tenK) = SeedRace();
            Distance early = AddDistance(e.Identifier, "5K Early");
            AddDistance(e.Identifier, "Nobody Selected");
            AddParticipant(e.Identifier, fiveK, "1", first: "Ann");
            AddParticipant(e.Identifier, fiveK, "2", first: "Ben");
            AddParticipant(e.Identifier, tenK, "3", first: "Cat");
            AddParticipant(e.Identifier, early, "4", first: "Dee");
            List<Participant> chosen = Db.GetParticipants(e.Identifier);
            AddParticipant(e.Identifier, fiveK, "5", first: "Eve");
            ChangeMultiParticipantWindow window = Show(new ChangeMultiParticipantWindow(MainWindow, Db, chosen));
            Dictionary<string, DistanceSwitchPart> rows = Rows(window).ToDictionary(Describe);
            Assert.Equal(["10K: 1 person", "5K Early: 1 person", "5K: 2 people"], rows.Keys.Order(StringComparer.Ordinal));
            Pick(rows["5K: 2 people"], "10K");
            Pick(rows["10K: 1 person"], "5K");

            Click(Find<Button>(window, "Change"));

            // Eve wasn't selected, and Dee's distance was left as it was.
            Assert.Equal([("Ann", "10K"), ("Ben", "10K"), ("Cat", "5K"), ("Dee", "5K Early"), ("Eve", "5K")],
                SavedDb.GetParticipants(e.Identifier).Select(p => (p.FirstName, p.Distance)).Order());
        }

        [AvaloniaTheory]
        [InlineData("5K", "10K", "10K", "Half")]
        [InlineData("10K", "5K", "5K", "Half")]
        [InlineData("5K", "10K", "10K", "5K")]
        public void Change_multiple_moves_someone_in_two_distances_in_any_order(string from, string to, string otherFrom, string otherTo)
        {
            AllowDialogs();
            (Event e, Distance fiveK, Distance tenK) = SeedRace();
            AddDistance(e.Identifier, "Half");
            AddParticipant(e.Identifier, fiveK, "", first: "Ann");
            AddParticipant(e.Identifier, tenK, "", first: "Ann");
            ChangeMultiParticipantWindow window = Show(new ChangeMultiParticipantWindow(MainWindow, Db, Db.GetParticipants(e.Identifier)));
            Dictionary<string, DistanceSwitchPart> rows = Rows(window).ToDictionary(r => Find<TextBlock>(r, "DistanceName").Text!);
            Pick(rows[from], to);
            Pick(rows[otherFrom], otherTo);

            Click(Find<Button>(window, "Change"));
            Pump();

            Assert.Empty(OpenDialogs());
            string[] expected = [.. new[] { to, otherTo }.Order()];
            Assert.Equal(expected, SavedDb.GetParticipants(e.Identifier).Select(p => p.Distance).Order());
            Assert.Equal(expected, Db.GetParticipants(e.Identifier).Select(p => p.Distance).Order());
        }

        [AvaloniaFact]
        public void Change_multiple_says_when_someone_is_already_in_the_distance()
        {
            AllowDialogs();
            (Event e, Distance fiveK, Distance tenK) = SeedRace();
            AddParticipant(e.Identifier, fiveK, "", first: "Ann");
            List<Participant> chosen = Db.GetParticipants(e.Identifier);
            AddParticipant(e.Identifier, tenK, "", first: "Ann");
            ChangeMultiParticipantWindow window = Show(new ChangeMultiParticipantWindow(MainWindow, Db, chosen));
            Pick(Rows(window)[0], "10K");

            Click(Find<Button>(window, "Change"));
            Pump();

            Assert.Contains("1 person wasn't changed", DialogText(Assert.Single(OpenDialogs())));
            Assert.Equal(["10K", "5K"], SavedDb.GetParticipants(e.Identifier).Select(p => p.Distance).Order());
        }

        [AvaloniaFact]
        public void Change_multiple_with_nothing_picked_doesnt_work_out_results_again()
        {
            (Event e, Distance fiveK, _) = SeedRace();
            AddParticipant(e.Identifier, fiveK, "1");
            ChangeMultiParticipantWindow window = Show(new ChangeMultiParticipantWindow(MainWindow, Db, Db.GetParticipants(e.Identifier)));

            Click(Find<Button>(window, "Change"));

            Assert.False(window.IsVisible);
            Assert.Equal(0, MainWindow.NotifyTimingWorkerCalls);
            Assert.Equal(0, Assert.Single(Db.GetParticipants(e.Identifier)).EventSpecific.Version);
        }

        [AvaloniaFact]
        public void Change_multiple_keeps_what_was_downloaded_while_it_was_open()
        {
            (Event e, Distance fiveK, _) = SeedRace();
            AddParticipant(e.Identifier, fiveK, "1", first: "Ann");
            ChangeMultiParticipantWindow window = Show(new ChangeMultiParticipantWindow(MainWindow, Db, [.. Db.GetParticipants(e.Identifier).Select(p => p.Clone())]));
            Participant newer = Db.GetParticipants(e.Identifier).Single().Clone();
            newer.EventSpecific.Division = "Masters";
            Db.UpdateParticipant(newer);
            Pick(Rows(window)[0], "10K");

            Click(Find<Button>(window, "Change"));

            Participant saved = Assert.Single(SavedDb.GetParticipants(e.Identifier));
            Assert.Equal(("10K", "Masters"), (saved.Distance, saved.EventSpecific.Division));
        }

        [AvaloniaFact]
        public void Change_multiple_cancel_changes_nothing()
        {
            (Event e, Distance fiveK, _) = SeedRace();
            AddParticipant(e.Identifier, fiveK, "1");
            ChangeMultiParticipantWindow window = Show(new ChangeMultiParticipantWindow(MainWindow, Db, Db.GetParticipants(e.Identifier)));
            Pick(Rows(window)[0], "10K");

            Click(Find<Button>(window, "Cancel"));

            Assert.Equal("5K", Assert.Single(Db.GetParticipants(e.Identifier)).Distance);
            Assert.Equal(0, MainWindow.NotifyTimingWorkerCalls);
        }

        [AvaloniaFact]
        public void Conflicts_window_lists_the_conflicting_participants()
        {
            (Event e, Distance fiveK, _) = SeedRace();
            AddParticipant(e.Identifier, fiveK, "1", first: "Ann");
            AddParticipant(e.Identifier, fiveK, "1", first: "Annie");
            List<Participant> conflicts = Db.GetParticipants(e.Identifier);

            ParticipantConflicts window = Show(ParticipantConflicts.NewWindow(MainWindow, Db, conflicts));

            Assert.Equal(["Ann", "Annie"], Find<ColumnList>(window, "ParticipantsList").ItemsSource!.Cast<Participant>().Select(p => p.FirstName).Order());
        }

        [AvaloniaFact]
        public async Task Closing_a_message_with_enter_doesnt_enter_the_form_under_it()
        {
            AllowDialogs();
            (Event e, _, _) = SeedRace();
            ManualEntryWindow window = OpenManualEntry(e);
            TextBox bib = Find<TextBox>(window, "BibBox");
            PressKey(bib, PhysicalKey.Enter);
            DialogBox message = await WaitForDialog("Invalid bib");
            Find<Button>(message, "RightButton").Focus();
            message.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            Pump();
            Assert.Empty(OpenDialogs());

            // The message is gone by the time the key is let go.
            bib.Focus();
            window.KeyReleaseQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            Pump();

            Assert.Empty(OpenDialogs());
        }

        [AvaloniaTheory]
        [InlineData("Add")]
        [InlineData("BibBox")]
        [InlineData("TimeBox")]
        public void Enter_adds_one_manual_entry(string control)
        {
            AllowDialogs();
            (Event e, _, _) = SeedRace();
            ManualEntryWindow window = OpenManualEntry(e);
            Find<TextBox>(window, "BibBox").Text = "7";
            Find<MaskedTextBox>(window, "TimeBox").Text = "00:30:00.000";

            PressKey(Find<Control>(window, control), PhysicalKey.Enter);

            // Adding one moves to the bib, which is blank by then.
            Assert.Empty(OpenDialogs());
            Assert.Equal("7", Assert.Single(Db.GetChipReads(e.Identifier)).Bib);
        }
    }
}
