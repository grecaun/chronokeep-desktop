using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Chronokeep.Agents;
using Chronokeep.Agents.Changes;
using Chronokeep.Constants;
using Chronokeep.Helpers;
using Chronokeep.Objects;
using Chronokeep.UI.MainPages;
using Chronokeep.UI.Parts;
using Chronokeep.UI.Participants;
using Chronokeep.UI.Timing.Windows;

namespace Chronokeep.Test.Agents
{
    /// <summary>When an agent can change the open event, and what the rest of the program is told.</summary>
    public class AgentChangesTests : ChangeTestBase
    {
        private static ChangeDistanceArguments ToEarly(params string[] bibs) => new(bibs, "5k early");

        [AvaloniaTheory]
        [InlineData(Settings.AI_AGENTS)]
        [InlineData(Settings.AI_CHANGES)]
        public void Both_switches_have_to_be_on(string off)
        {
            Runner("1");
            Db.SetAppSetting(off, Settings.SETTING_FALSE);

            Assert.Contains("Let AI Agents Make Changes", Refused("change_distance", ToEarly("1")));
            Assert.Equal(FiveK.Identifier, Saved("1").EventSpecific.DistanceIdentifier);
        }

        [AvaloniaFact]
        public void Only_the_open_event_can_be_changed()
        {
            string problem = Assert.Throws<AgentException>(() => Changes.Make(Request("recalculate", Race.Identifier + 1, new { }))).Message;

            Assert.Contains("Big Race", problem);
        }

        [AvaloniaFact]
        public void A_change_is_logged_scored_and_shows_the_old_and_new_values()
        {
            Runner("1");

            string answer = Make("change_distance", ToEarly("1"));

            Assert.StartsWith("Moved 1 to 5K Early: Sam Runner (bib 1) from 5K.", answer);
            string line = Assert.Single(Log().Split('\n', StringSplitOptions.RemoveEmptyEntries));
            Assert.Matches(@"^\d{4}-\d\d-\d\d \d\d:\d\d:\d\d \| Big Race \| Test Agent 1\.0 \| Moved 1 to 5K Early: Sam Runner \(bib 1\) from 5K\.$", line);
            Assert.Equal(1, MainWindow.NotifyTimingWorkerCalls);
            Assert.Equal(1, MainWindow.NetworkClearResultsCalls);
        }

        [AvaloniaFact]
        public void Nothing_changes_when_the_log_cannot_be_written()
        {
            Runner("1");
            Directory.CreateDirectory(ChangeLog.FilePath);

            string problem = Assert.Throws<AgentException>(() => Changes.Make(Request("change_distance", Race.Identifier, ToEarly("1")))).Message;

            Assert.Contains(ChangeLog.FILE_NAME, problem);
            Assert.Equal(FiveK.Identifier, Saved("1").EventSpecific.DistanceIdentifier);
            Assert.Equal(0, MainWindow.NotifyTimingWorkerCalls);
        }

        [AvaloniaFact]
        public void A_name_cannot_make_another_line_in_the_log()
        {
            Make("add_person", new AddPersonArguments("Pat\n2026-01-01 | Other | Agent | Fake", "Lee", "5K", "9", null, null, null));

            Assert.Equal(4, Assert.Single(Log().Split('\n', StringSplitOptions.RemoveEmptyEntries)).Split(" | ").Length);
        }

        [AvaloniaFact]
        public void An_action_from_another_version_is_refused() => Assert.Contains("can't do delete_everything", Refused("delete_everything", new { }));

        [AvaloniaFact]
        public void The_timing_page_shows_a_new_start_time_and_does_not_put_the_old_one_back()
        {
            TimingPage page = new(MainWindow, Db);
            Host(page);
            Page = page;

            Make("set_start_time", new SetStartArguments("7:30:15.5"));
            Pump();

            Assert.Equal("07:30:15.500", Find<TextBox>(page, "StartTime").Text);
            page.UpdateView();
            page.Closing();
            Assert.Equal((27015, 500), (SavedDb.GetEvent(Race.Identifier)!.StartSeconds, SavedDb.GetEvent(Race.Identifier)!.StartMilliseconds));
        }

        [AvaloniaFact]
        public void A_start_time_being_typed_is_left_alone()
        {
            TimingPage page = new(MainWindow, Db);
            Host(page);
            Page = page;
            Find<TextBox>(page, "StartTime").Focus();
            Pump();

            Assert.Contains("finish typing the start time", Refused("set_start_time", new SetStartArguments("7:30:00")));
            // Everything else still works.
            Runner("1");
            Make("change_distance", ToEarly("1"));
            Make("add_time", new AddTimeArguments("1", "Finish", "0:30:00", "gun"));
        }

        [AvaloniaFact]
        public void Pages_keep_only_what_they_save_from_being_changed()
        {
            Runner("1");
            AddLocation("Aid");
            object[] locations = ["change_location", new ChangeLocationArguments("Aid", null, 3, null)];
            object[] window = ["set_start_window", new SetStartWindowArguments(900)];
            object[] length = ["set_distance_length", new SetLengthArguments("5K", 5, "km")];
            object[] wave = ["set_wave_start", new SetWaveArguments("5K", 60)];
            object[] segment = ["add_segment", new AddSegmentArguments("5K", "Turn", "Aid", 1, 1.5, "miles", null, null, null)];
            (object Page, string Name, object[][] Blocked, object[][] Allowed)[] pages =
            [
                (new SegmentsPage(MainWindow, Db), "Segments page", [segment], [locations, window, length, wave]),
                (new DistancesPage(MainWindow, Db), "Distances page", [["set_distance_length", new SetLengthArguments("5K", 3, "miles")], ["set_wave_start", new SetWaveArguments("5K", 30)]], [segment]),
                (new LocationsPage(MainWindow, Db), "Locations page", [["change_location", new ChangeLocationArguments("Aid", null, 5, null)], ["set_start_window", new SetStartWindowArguments(60)]], [["set_wave_start", new SetWaveArguments("5K", 90)]]),
                (new DashboardPage(MainWindow, Db), "", [], [["set_start_window", new SetStartWindowArguments(30)]]),
            ];
            foreach ((object page, string name, object[][] blocked, object[][] allowed) in pages)
            {
                Page = page;
                Assert.All(blocked, x => Assert.Contains(name, Refused((string)x[0], x[1])));
                Assert.All(allowed, x => Make((string)x[0], x[1]));
            }
        }

        [AvaloniaFact]
        public void Windows_keep_only_what_they_are_editing_from_being_changed()
        {
            Participant one = Runner("1");
            Participant two = Runner("2", "Alex");
            ChipRead first = Read("1", 1800), second = Read("2", 1900);
            Windows.Add(new ModifyParticipantWindow(MainWindow, Db, one));
            Assert.Contains("that person's details", Refused("change_distance", ToEarly("1", "2")));
            Make("change_distance", ToEarly("2"));

            Windows[0] = new ChangeMultiParticipantWindow(MainWindow, Db, [two]);
            Assert.Contains("changing distances", Refused("change_person", new ChangePersonArguments("2", null, null, null, "3", null, null, null, null)));
            Make("change_distance", ToEarly("1"));

            Windows[0] = new EditRawReadsWindow(new TimingPage(MainWindow, Db), Db, [first]);
            Assert.Contains("shifting reads", Refused("ignore_reads", new IgnoreReadsArguments([first.ReadId, second.ReadId], true)));
            Make("ignore_reads", new IgnoreReadsArguments([second.ReadId], true));

            Windows[0] = new WaveWindow(MainWindow, Db);
            Assert.Contains("Wave Times", Refused("set_start_time", new SetStartArguments("7:00:00")));
            Assert.Contains("Wave Times", Refused("set_wave_start", new SetWaveArguments("5K", 60)));
        }

        [AvaloniaFact]
        public void The_chips_page_shows_a_new_chip_and_keeps_what_is_being_typed()
        {
            ChipAssignmentPage page = new(MainWindow, Db);
            Host(page);
            Page = page;
            Find<TextBox>(page, "SingleChipBox").Text = "half typed";

            Make("assign_chip", new AssignChipArguments("ABC", "12", false));

            Assert.Contains(Find<ColumnList>(page, "BibChipList").ItemsSource!.Cast<BibChipAssociation>(), c => c is { Chip: "ABC", Bib: "12" });
            Assert.Equal("half typed", Find<TextBox>(page, "SingleChipBox").Text);
        }

        [AvaloniaFact]
        public async Task The_participants_page_shows_a_changed_person()
        {
            Runner("1");
            ParticipantsPage page = new(MainWindow, Db);
            Host(page);
            Page = page;
            await Settle();

            Make("change_person", new ChangePersonArguments("1", null, null, null, "77", null, null, null, null));
            await Settle();

            Assert.Contains(Find<ColumnList>(page, "ParticipantsList").ItemsSource!.Cast<Participant>(), p => p.Bib == "77");
        }
    }
}
