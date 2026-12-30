using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using Chronokeep.Objects;
using Chronokeep.Test.UI.Infrastructure;
using Chronokeep.UI.MainPages;
using Chronokeep.UI.Parts;
using AppWindow = Chronokeep.UI.MainWindow;

namespace Chronokeep.Test.UI
{
    /// <summary>Leaving a page saves it, and the page opened next shows what was saved.</summary>
    public class PageOrderTests : UiTestBase
    {
        private AppWindow Open()
        {
            Db.SetAppSetting(Constants.Settings.CHECK_UPDATES, Constants.Settings.SETTING_FALSE);
            Db.SetAppSetting(Constants.Settings.AUTO_SHOW_CHANGELOG, Constants.Settings.SETTING_FALSE);
            Db.SetAppSetting(Constants.Settings.EXIT_NO_PROMPT, Constants.Settings.SETTING_TRUE);
            return Show(new AppWindow(Db));
        }

        private static T Page<T>(AppWindow window) where T : class => Assert.IsType<T>(Find<ContentControl>(window, "CurrentContent").Content);

        private static void Go(AppWindow window, string button) => Click(Find<Button>(window, button));

        // Everything shown, and everything that can be picked.
        private static List<string> Shown(Control root) =>
        [
            .. root.GetVisualDescendants().OfType<ComboBox>().SelectMany(x => x.Items.OfType<ComboBoxItem>()).Select(x => x.Content?.ToString() ?? ""),
            .. root.GetVisualDescendants().OfType<TextBlock>().Select(x => x.Text ?? ""),
        ];

        // Opens the Locations page and gets the row of a location that was just added.
        private LocationPart AddedLocation(AppWindow window, Event e)
        {
            Db.AddTimingLocation(new TimingLocation(e.Identifier, "Old Spot"));
            Go(window, "LocationsButton");
            return Page<LocationsPage>(window).GetVisualDescendants().OfType<LocationPart>().Single(x => x.MyLocation.Name == "Old Spot");
        }

        [AvaloniaTheory]
        [InlineData("SegmentsButton")]
        [InlineData("AgeGroupsButton")]
        [InlineData("ParticipantsButton")]
        public async Task A_renamed_distance_has_its_new_name_on_the_next_page(string button)
        {
            (Event e, Distance distance) = SeedEvent();
            e.CommonAgeGroups = false;
            Db.UpdateEvent(e);
            AppWindow window = Open();
            Go(window, "DistancesButton");
            DistancePart part = Page<DistancesPage>(window).GetVisualDescendants().OfType<DistancePart>().First();

            Find<TextBox>(part, "DistanceName").Text = "Renamed";
            Go(window, button);
            await Settle();

            Assert.Contains("Renamed", Shown(window));
            Assert.DoesNotContain(distance.Name, Shown(window));
        }

        [AvaloniaFact]
        public async Task A_renamed_location_can_be_picked_on_the_timing_page_to_see_its_reads()
        {
            (Event e, _) = SeedEvent();
            AppWindow window = Open();
            LocationPart part = AddedLocation(window, e);
            Db.AddChipReads([new ChipRead(e.Identifier, part.MyLocation.Identifier, "100", new DateTime(2026, 6, 15, 9, 0, 0), Constants.Timing.CHIPREAD_STATUS_NONE)]);

            Find<TextBox>(part, "LocationName").Text = "New Spot";
            Go(window, "TimingButton");
            TimingPage page = Page<TimingPage>(window);
            Click(Find<Button>(page, "RawButton"));
            ComboBox box = Find<ComboBox>(page, "LocationBox");
            box.SelectedIndex = box.Items.Count - 1;
            await Settle();

            Assert.Equal("New Spot", ((ComboBoxItem)box.SelectedItem!).Content);
            Assert.Single(page.GetVisualDescendants().OfType<ListBox>().SelectMany(x => x.Items.OfType<ChipRead>()));
        }

        [AvaloniaFact]
        public async Task A_raised_maximum_can_be_picked_on_the_segments_page()
        {
            (Event e, Distance distance) = SeedEvent();
            AppWindow window = Open();
            LocationPart part = AddedLocation(window, e);
            Db.AddSegment(new Segment(e.Identifier, distance.Identifier, part.MyLocation.Identifier, 1, 1, 1, Constants.Distances.MILES, "Mile 1", "", ""));

            Find<TextBox>(part, "MaxOccurrences").Text = "7";
            Go(window, "SegmentsButton");
            await Settle();

            Assert.Equal(7, Find<ComboBox>(window.GetVisualDescendants().OfType<SegmentPart>().Single(), "Occurrence").Items.Count);
        }
    }
}
