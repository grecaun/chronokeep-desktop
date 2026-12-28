using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using Chronokeep.Helpers;
using Chronokeep.IO.HtmlTemplates;
using Chronokeep.Objects;

using Chronokeep.Objects.ChronokeepPortal;
using Chronokeep.Objects.ChronokeepRemote;
using Chronokeep.Test.UI.Infrastructure;
using Chronokeep.Timing.Readers;
using Chronokeep.UI.MainPages;
using Chronokeep.UI.MainPages.Timing;
using Chronokeep.UI.Parts;
using Chronokeep.UI.Timing.Notifications;
using Chronokeep.UI.Timing.Windows;
using Chronokeep.UI.Util;
using System.Reflection;
using Readers = Chronokeep.Constants.Readers;
using TimingConstants = Chronokeep.Constants.Timing;

namespace Chronokeep.Test.UI
{
    public class WebServerSetupTests : UiTestBase
    {
        [AvaloniaFact]
        public async Task The_web_server_failure_message_shows_the_setup_command()
        {
            AllowDialogs();

            Chronokeep.UI.MainWindow.ShowHttpServerSetupHelp();

            DialogBox message = await WaitForDialog("Unable to start the web server");
            TextBox copy = Find<TextBox>(message, "CopyBox");
            Assert.Equal(OperatingSystem.IsWindows(), copy.IsVisible);
            if (OperatingSystem.IsWindows())
            {
                Assert.Equal(Chronokeep.Network.HttpServer.SetupCommand, copy.Text);
            }
        }
    }

    /// <summary>The list of notifications readers have sent (power, UPS, and the like).</summary>
    public class ReaderNotificationWindowTests : UiTestBase
    {
        public ReaderNotificationWindowTests() => Globals.ClearReaderMessages();

        public override void Dispose()
        {
            Globals.ClearReaderMessages();
            base.Dispose();
        }

        private static ReaderMessage Message(string reader, string type, string when, ReaderMessage.SeverityLevel severity = ReaderMessage.SeverityLevel.Low) =>
            new()
            {
                SystemName = reader,
                Address = "10.0.0.5",
                Severity = severity,
                Message = new RemoteNotification { Type = type, When = when },
            };

        private ReaderNotificationWindow Open() => Show(ReaderNotificationWindow.NewWindow(MainWindow));

        private static List<ReaderMessage> Listed(ReaderNotificationWindow window) =>
            [.. Find<ListBox>(window, "NotificationsList").ItemsSource!.Cast<ReaderMessage>()];

        [AvaloniaFact]
        public void Lists_notifications_oldest_first()
        {
            Globals.AddReaderMessage(Message("Finish", PortalNotification.UPS_ON_BATTERY, "2026-06-15 09:00:00", ReaderMessage.SeverityLevel.High));
            Globals.AddReaderMessage(Message("Start", PortalNotification.UPS_CONNECTED, "2026-06-15 08:00:00"));

            ReaderNotificationWindow window = Open();

            Assert.Equal(["Start", "Finish"], Listed(window).Select(m => m.Who));
            Assert.Equal("High", Listed(window)[1].SeverityString);
        }

        [AvaloniaFact]
        public void Opening_marks_every_notification_as_seen()
        {
            Globals.AddReaderMessage(Message("Finish", PortalNotification.UPS_ON_BATTERY, "2026-06-15 09:00:00"));

            Open();

            Assert.All(Globals.GetReaderMessages(), m => Assert.True(m.Notified));
        }

        [AvaloniaFact]
        public void Shows_an_empty_list_without_notifications()
        {
            Assert.Empty(Listed(Open()));
        }

        [AvaloniaFact]
        public void Closing_tells_the_main_window()
        {
            ReaderNotificationWindow window = Open();

            Click(Find<Button>(window, "CancelButton"));

            Assert.False(window.IsVisible);
            Assert.Equal(1, MainWindow.WindowFinalizeCalls);
        }

        [AvaloniaFact]
        public async Task Timing_page_notifications_button_opens_it_with_the_main_window()
        {
            AddEvent(makeCurrent: true);
            TimingPage page = new(MainWindow, Db);
            Host(page);
            await Settle();

            Click(Find<Button>(page, "ReaderMessageButton"));

            Assert.True(AddedWindow<ReaderNotificationWindow>().IsVisible);
        }
    }

    /// <summary>The About page: version, help link, the changelog it opens, and fitting in a small window.</summary>
    public class AboutPageTests : UiTestBase
    {
        private AboutPage Open()
        {
            AboutPage page = new(MainWindow, Db);
            Host(page);
            return page;
        }

        private static string BuiltVersion()
        {
            using Stream stream = typeof(AboutPage).Assembly.GetManifestResourceStream("Chronokeep.version.txt")!;
            return new StreamReader(stream).ReadToEnd().Trim();
        }

        [AvaloniaFact]
        public void Shows_the_built_version()
        {
            AboutPage page = Open();

            Assert.False(string.IsNullOrWhiteSpace(BuiltVersion()));
            Assert.Equal(BuiltVersion(), Find<TextBlock>(page, "VersionLabel").Text);
        }

        [AvaloniaFact]
        public void Buttons_and_links_line_up()
        {
            AboutPage page = SmallPage();
            Rect Area(Control x) => new(x.TranslatePoint(new Point(0, 0), page)!.Value, x.Bounds.Size);
            Rect[] buttons = [.. new[] { "License", "Notices", "Update", "Changelog" }.Select(x => Area(Find<Button>(page, x)))];
            Assert.Equal((buttons[0].Y, buttons[2].Y, buttons[0].X, buttons[1].X), (buttons[1].Y, buttons[3].Y, buttons[2].X, buttons[3].X));
            Assert.True(buttons[0].Right < buttons[1].X && buttons[0].Bottom < buttons[2].Y);

            Rect links = Area(Find<HyperlinkButton>(page, "ProjectGithubBtn")), folders = Area(Find<StackPanel>(page, "FoldersPanel"));
            Assert.True(folders.X > links.Right && folders.Y < links.Y && folders.Bottom > links.Y);

            Rect[] opens = [.. Find<StackPanel>(page, "FoldersPanel").GetVisualDescendants().OfType<Button>().Select(Area)];
            Assert.Equal(3, opens.Length);
            Assert.Equal((links.Y, links.Y, Area(Find<HyperlinkButton>(page, "LatestReleaseBtn")).Y), (opens[0].Y, opens[1].Y, opens[2].Y));
            Assert.Equal(opens[0].X, opens[2].X);

            Rect[] libraries = [.. Find<WrapPanel>(page, "LibraryLinks").Children.Select(Area)];
            Assert.All(libraries.GroupBy(x => x.Y), row => Assert.Equal(4, row.Count()));
            Assert.Equal(4, libraries.Select(x => x.X).Distinct().Count());
        }

        [AvaloniaFact]
        public void Help_link_points_at_the_bundled_help()
        {
            AboutPage page = Open();

            Uri help = Find<HyperlinkButton>(page, "HelpDocsButton").NavigateUri!;
            Assert.Equal(Path.Combine(AppContext.BaseDirectory, "help", "index.html"), help.LocalPath);
        }

        [AvaloniaFact]
        public void Whats_new_opens_the_changelog_page()
        {
            AboutPage page = Open();

            Click(Find<Button>(page, "Changelog"));

            Uri opened = Assert.Single(OpenedPages);
            Assert.Equal(Path.Combine(AppContext.BaseDirectory, "help", "changelog.html"), opened.LocalPath);
            Assert.True(File.Exists(opened.LocalPath));
            Assert.Empty(MainWindow.AddedWindows);
        }

        [AvaloniaTheory]
        [InlineData("v2.0.0", null, true)]
        [InlineData("v2.0.0", "v1.9.10", true)]
        [InlineData("v2.0.1", "v2.0.0", true)]
        [InlineData("v2.0.0", "v2.0.0", false)]
        [InlineData("v2.0.0", "v2.0.0-rc.1", true)]
        [InlineData("v1.9.10", "v2.0.0", false)]
        [InlineData("v2.0.0", "not a version", true)]
        [InlineData("not a version", "v2.0.0", false)]
        public void Whats_new_is_offered_the_first_time_a_version_is_opened(string running, string? saved, bool offered)
        {
            Assert.Equal(offered, global::Chronokeep.UI.MainWindow.IsNewVersion(running, saved));
        }

        /// <summary>
        /// The About page in about the space it gets when the main window is as small as it goes.
        /// </summary>
        private AboutPage SmallPage()
        {
            AboutPage page = new(MainWindow, Db);
            Show(new Window { Width = 640, Height = 400, Content = page });
            return page;
        }

        [AvaloniaFact]
        public void The_bottom_of_the_page_can_be_scrolled_to()
        {
            AboutPage page = SmallPage();
            Control last = Find<WrapPanel>(page, "LibraryLinks").Children[^1];
            Assert.True(BottomOf(last, page) > page.Bounds.Height);

            Find<ScrollViewer>(page, "PageScroll").ScrollToEnd();
            Pump();

            Assert.True(BottomOf(last, page) <= page.Bounds.Height);
        }

        [AvaloniaFact]
        public void Nothing_goes_off_the_right_side()
        {
            AboutPage page = SmallPage();

            Control[] items = [.. page.GetVisualDescendants().OfType<Control>().Where(x => x is TextBlock or Button && x.IsEffectivelyVisible)];
            Assert.NotEmpty(items);
            // Text without wrapping is cut to the space it's given, so check what it asked for.
            Assert.All(items.OfType<TextBlock>(), x => Assert.True(x.TextLayout.Width <= x.Bounds.Width + 1, $"\"{x.Text}\" is cut off."));
            Assert.All(items, x => Assert.True(x.TranslatePoint(new Point(x.Bounds.Width, 0), page)!.Value.X <= page.Bounds.Width, $"{x} goes off the side."));
        }

        private static double BottomOf(Control control, Control page) =>
            control.TranslatePoint(new Point(0, control.Bounds.Height), page)!.Value.Y;
    }

    /// <summary>The safe mode timing page: reader rows over the raw reads list.</summary>
    public class MinTimingPageTests : ReaderUiTestBase
    {
        private MinTimingPage OpenPage()
        {
            MinTimingPage page = new(MainWindow, Db);
            Host(page);
            return page;
        }

        private static List<ReaderPart> Rows(MinTimingPage page) =>
            [.. Find<ListBox>(page, "ReadersBox").Items.Cast<ReaderPart>()];

        [AvaloniaFact]
        public async Task Readers_are_listed_connected_first_then_by_address_with_blank_rows_last()
        {
            TimingSystem Saved(int id, string ip) => new(id, ip, 23, TimingConstants.LOCATION_FINISH, Readers.SYSTEM_RFID);
            TimingSystem working = Saved(1, "250.0.0.200");
            working.Status = SYSTEM_STATUS.WORKING;
            // As text, .10 comes before .9. Two or fewer readers get extra blank rows.
            MainWindow.ConnectedSystems.AddRange([Saved(2, "250.0.0.10"), working]);
            MinTimingPage page = new(MainWindow, Db);
            Host(page);
            await Settle();

            List<string> shown = [.. Find<ListBox>(page, "ReadersBox").Items.Cast<ReaderPart>().Select(row => row.Reader.IpAddress)];
            Assert.Equal(["250.0.0.200", "250.0.0.10"], shown.Take(2));
            Assert.Equal(4, shown.Count);

            MainWindow.ConnectedSystems.Add(Saved(3, "250.0.0.9"));
            MinTimingPage again = new(MainWindow, Db);
            Host(again);
            await Settle();

            shown = [.. Find<ListBox>(again, "ReadersBox").Items.Cast<ReaderPart>().Select(row => row.Reader.IpAddress)];
            Assert.Equal(["250.0.0.200", "250.0.0.9", "250.0.0.10"], shown.Take(3));
            Assert.Equal(4, shown.Count);
        }

        private static List<string> LocationNames(ReaderPart row) =>
            [.. Find<ComboBox>(row, "ReaderLocation").Items.Cast<ComboBoxItem>().Select(i => i.Content!.ToString()!)];

        [AvaloniaFact]
        public void Without_an_event_there_are_no_readers_or_reads()
        {
            Db.SetCurrentEvent(-1);

            MinTimingPage page = OpenPage();

            Assert.Empty(Rows(page));
            Assert.Null(Find<ContentControl>(page, "TimingFrame").Content);
        }

        [AvaloniaFact]
        public void Opens_with_four_reader_rows_over_the_raw_reads()
        {
            MinTimingPage page = OpenPage();

            Assert.Equal(4, Rows(page).Count);
            Assert.IsType<TimingRawReadsPage>(Find<ContentControl>(page, "TimingFrame").Content);
        }

        [AvaloniaFact]
        public void Rows_offer_the_events_locations()
        {
            Event theEvent = Db.GetCurrentEvent()!;
            theEvent.CommonStartFinish = false;
            Db.UpdateEvent(theEvent);
            Db.AddTimingLocation(new TimingLocation(theEvent.Identifier, "Mile 3"));

            MinTimingPage page = OpenPage();

            Assert.Equal(["Start", "Finish", "Announcer", "Mile 3"], LocationNames(Rows(page)[0]));
        }

        [AvaloniaFact]
        public void New_locations_reach_the_rows_on_update()
        {
            MinTimingPage page = OpenPage();
            Event theEvent = Db.GetCurrentEvent()!;

            Db.AddTimingLocation(new TimingLocation(theEvent.Identifier, "Mile 3"));
            page.UpdateView();

            Assert.Contains("Mile 3", LocationNames(Rows(page)[0]));
        }

        [AvaloniaFact]
        public void Connected_readers_are_listed_first()
        {
            TimingSystem system = Ultra().System;
            MainWindow.ConnectedSystems.Add(system);

            MinTimingPage page = OpenPage();

            Assert.Same(system, Rows(page)[0].Reader);
        }

        [AvaloniaFact]
        public void Connecting_every_row_adds_another()
        {
            MinTimingPage page = OpenPage();
            List<ReaderPart> rows = Rows(page);

            for (int i = 0; i < rows.Count; i++)
            {
                Find<TextBox>(rows[i], "ReaderIp").Text = $"10.0.0.{i + 1}";
                Click(Find<Button>(rows[i], "ConnectButton"));
            }

            Assert.Equal(4, MainWindow.ConnectRequests.Count);
            Assert.Equal(5, Rows(page).Count);
        }

        [AvaloniaFact]
        public void Remove_deletes_the_saved_reader_and_its_row()
        {
            Db.AddTimingSystem(new TimingSystem("192.168.1.50", Readers.SYSTEM_RFID));
            TimingSystem stored = Assert.Single(Db.GetTimingSystems());
            MainWindow.ConnectedSystems.Add(stored);
            MinTimingPage page = OpenPage();
            ReaderPart row = Rows(page).Single(r => r.Reader == stored);

            Click(Find<Button>(row, "RemoveButton"));

            Assert.Empty(Db.GetTimingSystems());
            Assert.DoesNotContain(row, Rows(page));
            Assert.Equal(4, Rows(page).Count);
        }

        [AvaloniaFact]
        public void Set_all_only_sets_connected_readers()
        {
            TimingSystem connected = Ultra().System;
            using Timing.SocketPair otherPair = new();
            TimingSystem saved = new("10.0.0.9", Readers.SYSTEM_RFID) { Status = SYSTEM_STATUS.DISCONNECTED };
            RfidUltraInterface savedUltra = new(Db, TimingConstants.LOCATION_FINISH, MainWindow);
            savedUltra.SetMainSocket(otherPair.Client);
            saved.SystemInterface = savedUltra;
            MainWindow.ConnectedSystems.AddRange([connected, saved]);
            MinTimingPage page = OpenPage();

            page.SetAllTimingSystemsToTime(new DateTime(2026, 6, 15, 8, 30, 5), false);

            Assert.Equal("t 08:30:05 15-06-2026\n", Pair.Line());
            Assert.True(otherPair.NothingSent());
        }

        [AvaloniaFact]
        public void Set_all_keeps_going_past_a_reader_that_fails()
        {
            TimingSystem broken = new("10.0.0.8", Readers.SYSTEM_RFID) { Status = SYSTEM_STATUS.CONNECTED };
            // A reader whose connection has gone away throws when sent anything.
            broken.SystemInterface = new RfidUltraInterface(Db, TimingConstants.LOCATION_FINISH, MainWindow);
            TimingSystem working = Ultra().System;
            MainWindow.ConnectedSystems.AddRange([broken, working]);
            MinTimingPage page = OpenPage();

            page.SetAllTimingSystemsToTime(new DateTime(2026, 6, 15, 8, 30, 5), false);

            Assert.Equal("t 08:30:05 15-06-2026\n", Pair.Line());
        }

        [AvaloniaFact]
        public void Clock_opens_set_time_and_reader_answers_show_in_it()
        {
            ShowMainWindow();
            TimingSystem system = Ultra().System;
            MainWindow.ConnectedSystems.Add(system);
            MinTimingPage page = OpenPage();

            Click(Find<Button>(Rows(page)[0], "ClockButton"));
            SetTimeWindow window = MainWindow.OwnedWindows.OfType<SetTimeWindow>().Single();
            system.SystemTime = "15 Jun 2026 08:30:05";
            page.NewMessage();

            Assert.Equal("Reader time is 15 Jun 2026 08:30:05", Find<TextBlock>(window, "TimeLabel").Text);
            window.Close();
        }

        [AvaloniaFact]
        public void Reader_dropping_closes_its_rewind_window()
        {
            ShowMainWindow();
            TimingSystem system = Ultra().System;
            MainWindow.ConnectedSystems.Add(system);
            MinTimingPage page = OpenPage();
            Click(Find<Button>(Rows(page)[0], "RewindButton"));
            RewindWindow window = MainWindow.OwnedWindows.OfType<RewindWindow>().Single();

            system.Status = SYSTEM_STATUS.DISCONNECTED;
            page.UpdateView();
            Pump();

            Assert.False(window.IsVisible);
        }

        [AvaloniaFact]
        public void Losing_the_event_hides_the_reads()
        {
            MinTimingPage page = OpenPage();

            Db.SetCurrentEvent(-1);
            page.UpdateView();

            Assert.False(Find<ContentControl>(page, "TimingFrame").IsVisible);
        }
    }
}
