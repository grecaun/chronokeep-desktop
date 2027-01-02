using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using Chronokeep.Interfaces.UI;
using Chronokeep.Objects;
using Chronokeep.Test.UI.Infrastructure;
using Chronokeep.UI.MainPages;
using Chronokeep.UI.MainPages.Dashboard;
using Chronokeep.UI.MainPages.Timing;

namespace Chronokeep.Test.UI
{
    /// <summary>
    /// Every main page builds, renders, refreshes, and closes against a seeded event without throwing.
    /// These catch broken XAML, missing resources, and null handling before deeper behaviour is tested.
    /// </summary>
    public class MainPageSmokeTests : UiTestBase
    {
        public static TheoryData<string> MainPages =>
        [
            "About", "AgeGroups", "ChipAssignment", "Api", "Dashboard", "Distances",
            "Locations", "Participants", "Segments", "Settings", "Timing", "MinTiming",
        ];

        private Control CreatePage(string name) => name switch
        {
            "About" => new AboutPage(MainWindow, Db),
            "AgeGroups" => new AgeGroupsPage(MainWindow, Db),
            "ChipAssignment" => new ChipAssignmentPage(MainWindow, Db),
            "Api" => new ApiPage(MainWindow, Db),
            "Dashboard" => new DashboardPage(MainWindow, Db),
            "Distances" => new DistancesPage(MainWindow, Db),
            "Locations" => new LocationsPage(MainWindow, Db),
            "Participants" => new ParticipantsPage(MainWindow, Db),
            "Segments" => new SegmentsPage(MainWindow, Db),
            "Settings" => new SettingsPage(MainWindow, Db),
            "Timing" => new TimingPage(MainWindow, Db),
            "MinTiming" => new MinTimingPage(MainWindow, Db),
            _ => throw new ArgumentOutOfRangeException(nameof(name), name, null),
        };

        [AvaloniaTheory]
        [MemberData(nameof(MainPages))]
        public async Task Page_renders_refreshes_and_closes_with_a_seeded_event(string name)
        {
            SeedEvent();
            Control page = CreatePage(name);
            Window host = Host(page);
            IMainPage mainPage = Assert.IsAssignableFrom<IMainPage>(page);

            mainPage.UpdateView();
            await Settle();
            mainPage.KeyboardCtrlZ();
            await Settle();
            mainPage.Closing();
            Pump();

            Assert.True(host.IsVisible);
            Assert.True(page.IsMeasureValid, $"{name} page never completed layout.");
        }

        /// <summary>
        /// The space a page gets when its window is as small as it goes. The safe mode page has no side bar next to it.
        /// </summary>
        private static Size SmallestSize(string name) => "MinTiming" == name ? new(800, 500) : new(640, 568);

        [AvaloniaTheory]
        [MemberData(nameof(MainPages))]
        public async Task Everything_can_be_reached_in_the_smallest_window(string name)
        {
            (Event theEvent, Distance distance) = SeedEvent();
            theEvent.ApiId = Db.AddApi(new ApiObject(-1, Constants.ApiConstants.CHRONOKEEP_RESULTS, "https://results.example.test/", "Results", "key", ""));
            theEvent.ApiEventId = "harvest,2026";
            Db.UpdateEvent(theEvent);
            Db.AddSegment(new Segment(theEvent.Identifier, distance.Identifier, Constants.Timing.LOCATION_FINISH, 1, 1, 1, Constants.Distances.MILES, "Lap 1", "", ""));
            Size size = SmallestSize(name);
            Control page = CreatePage(name);
            Show(new Window { Width = size.Width, Height = size.Height, Content = page });
            await Settle();

            Control[] controls = [.. page.GetVisualDescendants().OfType<Control>().Where(x => x is Button or TextBox or ComboBox or ToggleSwitch && x.IsEffectivelyVisible && !ScrollsSideways(x))];
            Assert.NotEmpty(controls);
            Assert.All(controls, x =>
            {
                double left = x.TranslatePoint(new Point(0, 0), page)!.Value.X;
                Assert.True(0 <= left && left + x.Bounds.Width <= page.Bounds.Width, $"{x.Name ?? x.ToString()} goes from {left} to {left + x.Bounds.Width}, and the page is {page.Bounds.Width} wide.");
            });
        }

        private static bool ScrollsSideways(Control control) =>
            control.GetVisualAncestors().OfType<ScrollViewer>().Any(x => x.Extent.Width > x.Viewport.Width + 1);

        [AvaloniaTheory]
        [InlineData(640, false)]
        [InlineData(1160, true)]
        public void The_settings_switches_go_below_when_there_isnt_room_beside(double width, bool beside)
        {
            SettingsPage page = new(MainWindow, Db);
            Show(new Window { Width = width, Height = 568, Content = page });

            Rect settings = AreaOf(Find<StackPanel>(page, "SettingsPanel"));
            Rect switches = AreaOf(Find<StackPanel>(page, "SwitchesPanel"));

            Assert.Equal(beside, switches.Left >= settings.Right);
            Assert.Equal(!beside, switches.Top >= settings.Bottom);
            Assert.True(Find<TextBox>(page, "DefaultExportDirBox").Bounds.Width > 150);
        }

        public static TheoryData<string> PagesWithoutAnEvent => ["About", "Api", "Dashboard", "Settings"];

        [AvaloniaTheory]
        [MemberData(nameof(PagesWithoutAnEvent))]
        public async Task Page_renders_when_no_event_exists(string name)
        {
            Control page = CreatePage(name);
            Host(page);
            ((IMainPage)page).UpdateView();
            await Settle();
            Assert.True(page.IsMeasureValid);
        }

        public static TheoryData<string> TimingSubPages =>
            ["Alarms", "Award", "DistanceStats", "Print", "RawReads", "Results"];

        [AvaloniaTheory]
        [MemberData(nameof(TimingSubPages))]
        public async Task Timing_sub_page_renders_inside_the_timing_page(string name)
        {
            (_, Objects.Distance distance) = SeedEvent();
            TimingPage timing = new(MainWindow, Db);
            Host(timing);
            Control sub = name switch
            {
                "Alarms" => new AlarmsPage(timing, Db),
                "Award" => new AwardPage(timing, Db),
                "DistanceStats" => new DistanceStatsPage(timing, MainWindow, Db, distance.Identifier, distance.Name),
                "Print" => new PrintPage(timing, Db),
                "RawReads" => new TimingRawReadsPage(timing, Db, MainWindow),
                "Results" => new TimingResultsPage(timing, Db, MainWindow),
                _ => throw new ArgumentOutOfRangeException(nameof(name), name, null),
            };
            Host(sub);
            await Settle();
            Assert.True(sub.IsMeasureValid, $"{name} sub-page never completed layout.");
        }
    }
}
