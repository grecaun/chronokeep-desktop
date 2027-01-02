using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Chronokeep.Helpers;
using Chronokeep.Objects;
using Chronokeep.Test.UI.Infrastructure;
using Chronokeep.UI.MainPages;
using Chronokeep.UI.MainPages.Timing;
using Chronokeep.UI.Participants;
using Chronokeep.UI.Parts;

namespace Chronokeep.Test.UI
{
    /// <summary>Selecting results on the Timing page and right-clicking them to edit people or change their distances.</summary>
    public class ResultsSelectionTests : UiTestBase
    {
        private Event race = new();
        private Distance fiveK = null!;
        private Distance early = null!;
        private TimingPage timing = null!;
        private Window host = null!;
        private ListBox list = null!;

        private async Task Open(int people, int unknown = 0)
        {
            ShowMainWindow();
            race = AddEvent(makeCurrent: true);
            fiveK = AddDistance(race.Identifier, "5K");
            early = AddDistance(race.Identifier, "5K Early");
            for (int i = 1; i <= people; i++)
            {
                AddParticipant(race.Identifier, i % 2 == 0 ? early : fiveK, i.ToString(), first: $"Person{i}");
            }
            Db.AddTimingResults([.. Db.GetParticipants(race.Identifier).SelectMany(p => new[] { Result(p.EventSpecific.Identifier, p.Bib, 1), Result(p.EventSpecific.Identifier, p.Bib, 2) }),
                .. Enumerable.Range(900, unknown).Select(i => Unknown(i.ToString()))]);
            timing = new TimingPage(MainWindow, Db);
            host = Host(timing);
            list = Find<ListBox>((TimingResultsPage)Find<ContentControl>(timing, "TimingFrame").Content!, "UpdateListView");
            ComboBox show = Find<ComboBox>(timing, "ViewOnlyBox");
            show.SelectedItem = show.Items.OfType<ComboBoxItem>().Single(i => (string)i.Content! == "Show All");
            await WaitUntil(() => Rows().Count == (people * 2) + unknown, because: "results to load");
            Pump();
        }

        private TimeResult Result(int person, string bib, int occurrence, int read = -1) => new(race.Identifier, read, person, Constants.Timing.LOCATION_FINISH,
            Constants.Timing.SEGMENT_NONE, occurrence, 1000 + (occurrence * 100), 0, TimeResult.BibToIdentifier(bib), 1000, 0,
            EventDates.Parse(race.Date).AddSeconds(30000 + (occurrence * 100)), bib, Constants.Timing.TIMERESULT_STATUS_NONE, "");

        // The bib of someone unknown comes from their read.
        private TimeResult Unknown(string bib) => Result(Constants.Timing.TIMERESULT_DUMMYPERSON, bib, 1,
            Db.AddChipRead(new ChipRead(race.Identifier, Constants.Timing.LOCATION_FINISH, bib, EventDates.Parse(race.Date).AddSeconds(30100), Constants.Timing.CHIPREAD_STATUS_USED)));

        private List<TimeResult> Rows() => [.. list.ItemsSource?.Cast<TimeResult>() ?? []];
        private List<string> SelectedBibs() => [.. list.SelectedItems!.Cast<TimeResult>().Select(r => r.Bib).Order()];

        private void Select(params string[] bibs)
        {
            foreach (TimeResult row in Rows().Where(r => bibs.Contains(r.Bib)))
            {
                list.SelectedItems!.Add(row);
            }
            Pump();
        }

        private void RightClick(string bib)
        {
            Control row = RowOf(list, Rows().First(r => r.Bib == bib));
            Point at = row.TranslatePoint(new Point(20, row.Bounds.Height / 2), host)!.Value;
            host.MouseDown(at, MouseButton.Right);
            host.MouseUp(at, MouseButton.Right);
            Pump();
        }

        private MenuItem EditItem => Assert.IsType<MenuItem>(Assert.Single(list.ContextMenu!.Items));

        private void ClickEdit()
        {
            Assert.True(list.ContextMenu!.IsOpen);
            EditItem.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
            list.ContextMenu.Close();
            Pump();
        }

        [AvaloniaFact]
        public async Task Right_clicking_several_people_switches_their_distances()
        {
            await Open(5, unknown: 1);
            Select("1", "2", "3", "900");

            RightClick("2");
            Assert.Equal(["1", "1", "2", "2", "3", "3", "900"], SelectedBibs());
            ClickEdit();

            ChangeMultiParticipantWindow window = AddedWindow<ChangeMultiParticipantWindow>();
            List<DistanceSwitchPart> rows = [.. Find<StackPanel>(window, "DistanceRows").Children.Cast<DistanceSwitchPart>()];
            // Each person has two results but is only counted once.
            Assert.Equal(["5K 2 people", "5K Early 1 person"], rows.Select(r => $"{Find<TextBlock>(r, "DistanceName").Text} {Find<TextBlock>(r, "PeopleCount").Text}"));
            Find<ComboBox>(rows[0], "DistanceBox").SelectedIndex = 1;
            Click(Find<Button>(window, "Change"));
            Pump();

            Assert.Equal(["5K Early", "5K Early", "5K Early", "5K Early", "5K"], SavedDb.GetParticipants(race.Identifier).OrderBy(p => p.Bib).Select(p => p.Distance));
            Assert.Empty(list.SelectedItems!);
        }

        [AvaloniaFact]
        public async Task Right_clicking_someone_who_isnt_selected_edits_only_them()
        {
            await Open(3);
            Select("1", "2");

            RightClick("3");
            ClickEdit();

            ModifyParticipantWindow editor = Assert.Single(host.OwnedWindows.OfType<ModifyParticipantWindow>());
            Assert.Equal("Person3", Find<TextBox>(editor, "FirstBox").Text);
            editor.Close();
        }

        [AvaloniaFact]
        public async Task Several_results_of_one_person_edit_that_person()
        {
            await Open(2);
            Select("2");

            RightClick("2");
            ClickEdit();

            ModifyParticipantWindow editor = Assert.Single(host.OwnedWindows.OfType<ModifyParticipantWindow>());
            Assert.Equal("Person2", Find<TextBox>(editor, "FirstBox").Text);
            editor.Close();
        }

        [AvaloniaFact]
        public async Task Several_bibs_nobody_has_cant_be_edited()
        {
            await Open(1, unknown: 2);
            Select("900", "901");

            RightClick("900");

            Assert.False(EditItem.IsEnabled);
            list.ContextMenu!.Close();
            list.SelectedItems!.Clear();
            RightClick("901");
            Assert.True(EditItem.IsEnabled);
            list.ContextMenu.Close();
        }

        [AvaloniaFact]
        public async Task New_results_keep_whats_selected_and_the_spot_in_the_list()
        {
            await Open(60);
            list.ScrollIntoView(0);
            Pump();
            Select("3", "4");
            ScrollViewer scroll = (ScrollViewer)list.Scroll!;
            scroll.Offset = new Vector(0, 40);
            Pump();

            // Everything is worked out again, so the list is empty for a moment and then has more in it.
            List<TimeResult> again = Rows();
            Db.ResetTimingResultsEvent(race.Identifier);
            timing.UpdateView();
            await WaitUntil(() => Rows().Count == 0, because: "the list to empty");
            Db.AddTimingResults([.. again.Select(r => Result(r.EventSpecificId, r.Bib, r.Occurrence)), Unknown("999")]);
            timing.UpdateView();
            await WaitUntil(() => Rows().Count == 121, because: "the results to come back");
            Pump();

            Assert.Equal(["3", "3", "4", "4"], SelectedBibs());
            Assert.True(scroll.Offset.Y < 200, $"The list moved to {scroll.Offset.Y}.");

            // With nothing selected it follows the newest results, as before.
            list.SelectedItems!.Clear();
            Db.AddTimingResults([Unknown("998")]);
            timing.UpdateView();
            await WaitUntil(() => Rows().Count == 122, because: "the new result");
            await WaitUntil(() => scroll.Offset.Y > 200, because: "the list to follow");
        }
    }
}
