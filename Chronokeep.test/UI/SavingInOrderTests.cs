using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Chronokeep.Objects;
using Chronokeep.UI.MainPages;
using Chronokeep.UI.Parts;
using TC = Chronokeep.Constants.Timing;

namespace Chronokeep.Test.UI
{
    /// <summary>Saving several changes that take each other's places, and removing one of two segments at the same place.</summary>
    public class SavingInOrderTests : SavingTestBase
    {
        private SegmentsPage OpenSegments(params string[] names)
        {
            Seed(e => e.FinishMaxOccurrences = 8);
            for (int i = 0; i < names.Length; i++)
            {
                Db.AddSegment(new Segment(Ev.Identifier, Dist.Identifier, TC.LOCATION_FINISH, i + 1, 0, i + 1, Constants.Distances.MILES, names[i], "", ""));
            }
            SegmentsPage output = new(MainWindow, Db);
            Host(output);
            return output;
        }

        private static SegmentPart Row(SegmentsPage page, string name) => Items<SegmentPart>(page, "SegmentsBox").Single(x => Find<TextBox>(x, "SegName").Text == name);

        private static void Pick(SegmentPart row, int occurrence)
        {
            ComboBox box = Find<ComboBox>(row, "Occurrence");
            box.SelectedItem = box.Items.OfType<ComboBoxItem>().Single(x => (string)x.Tag! == occurrence.ToString());
            Pump();
        }

        private void AssertSaved(string expected)
        {
            string Shown(List<Segment> segments) => string.Join(" ", segments.OrderBy(x => x.Occurrence).Select(x => $"{x.Name}@{x.Occurrence}"));
            Assert.Equal(expected, Shown(SavedDb.GetSegments(Ev.Identifier)));
            Assert.Equal(expected, Shown(Db.GetSegments(Ev.Identifier)));
        }

        [AvaloniaTheory]
        [InlineData(2, 3, 4, "A@2 B@3 C@4")]
        [InlineData(2, 1, 3, "B@1 A@2 C@3")]
        [InlineData(2, 3, 1, "C@1 A@2 B@3")]
        public void Segments_that_take_each_others_places_are_all_saved(int a, int b, int c, string saved)
        {
            SegmentsPage page = OpenSegments("A", "B", "C");
            Pick(Row(page, "A"), a);
            Pick(Row(page, "B"), b);
            Pick(Row(page, "C"), c);

            page.KeyboardCtrlS();
            Pump();

            AssertSaved(saved);
        }

        [AvaloniaFact]
        public void A_segment_added_where_another_moved_from_is_saved_when_leaving()
        {
            SegmentsPage page = OpenSegments("A");
            Pick(Row(page, "A"), 2);
            page.AddSegment(Dist.Identifier);
            Pump();
            SegmentPart added = Row(page, "");
            Find<TextBox>(added, "SegName").Text = "New";
            Pick(added, 1);

            page.Closing();
            Pump();

            AssertSaved("New@1 A@2");
        }

        [AvaloniaFact]
        public void A_segment_moved_onto_one_that_stays_isnt_saved()
        {
            SegmentsPage page = OpenSegments("A", "B");
            Pick(Row(page, "A"), 2);

            page.KeyboardCtrlS();
            Pump();

            AssertSaved("A@1 B@2");
        }

        [AvaloniaTheory]
        [InlineData(0)]
        [InlineData(1)]
        public void Removing_one_of_two_segments_at_the_same_place_removes_that_one(int removed)
        {
            SegmentsPage page = OpenSegments();
            page.AddSegment(Dist.Identifier);
            page.AddSegment(Dist.Identifier);
            Pump();
            SegmentPart[] rows = Items<SegmentPart>(page, "SegmentsBox");
            Find<TextBox>(rows[0], "SegName").Text = "First";
            Find<TextBox>(rows[1], "SegName").Text = "Second";

            Find<Button>(rows[removed], "RemoveButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Pump();

            SegmentPart left = Assert.Single(Items<SegmentPart>(page, "SegmentsBox"));
            Assert.Equal(0 == removed ? "Second" : "First", Find<TextBox>(left, "SegName").Text);
        }

        [AvaloniaFact]
        public void Two_distances_can_trade_names()
        {
            Seed();
            string first = Dist.Name;
            Distance other = AddDistance(Ev.Identifier, "Other");
            AddParticipant(Ev.Identifier, Dist, "1");
            DistancesPage page = new(MainWindow, Db);
            Host(page);
            DistancePart[] rows = Items<DistancePart>(page, "DistancesBox");
            rows.Single(x => x.GetDistance().Identifier == Dist.Identifier).DistanceName.Text = "Other";
            rows.Single(x => x.GetDistance().Identifier == other.Identifier).DistanceName.Text = first;

            page.KeyboardCtrlS();
            Pump();

            Assert.Equal(["Other", first], SavedDb.GetDistances(Ev.Identifier).OrderBy(x => x.Identifier).Select(x => x.Name));
            Assert.Equal(["Other", first], Db.GetDistances(Ev.Identifier).OrderBy(x => x.Identifier).Select(x => x.Name));
            Assert.Equal("Other", Assert.Single(Db.GetParticipants(Ev.Identifier)).Distance);
        }

        [AvaloniaFact]
        public void Two_locations_can_trade_names()
        {
            Seed();
            Db.AddTimingLocation(new TimingLocation(Ev.Identifier, "A"));
            Db.AddTimingLocation(new TimingLocation(Ev.Identifier, "B"));
            LocationsPage page = new(MainWindow, Db);
            Host(page);
            LocationPart[] rows = Items<LocationPart>(page, "LocationsBox");
            LocationPart a = rows.Single(x => x.MyLocation.Name == "A"), b = rows.Single(x => x.MyLocation.Name == "B");
            Find<TextBox>(a, "LocationName").Text = "B";
            Find<TextBox>(b, "LocationName").Text = "A";

            page.KeyboardCtrlS();
            Pump();

            Assert.Equal(["B", "A"], SavedDb.GetTimingLocations(Ev.Identifier).OrderBy(x => x.Identifier).Select(x => x.Name));
            Assert.Equal(["B", "A"], Db.GetTimingLocations(Ev.Identifier).OrderBy(x => x.Identifier).Select(x => x.Name));
        }
    }
}
