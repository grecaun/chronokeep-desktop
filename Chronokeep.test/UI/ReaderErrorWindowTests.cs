using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Chronokeep.Helpers;
using Chronokeep.Objects.ChronokeepPortal;
using Chronokeep.Objects.ChronokeepRemote;
using Chronokeep.Test.UI.Infrastructure;
using Chronokeep.Timing.Interfaces;
using Chronokeep.UI.Timing.Notifications;
using Chronokeep.UI.Util;
using System.Net.Sockets;

namespace Chronokeep.Test.UI
{
    /// <summary>The one box important reader messages (disconnects, shutdowns, low batteries) pop up in.</summary>
    public class ReaderErrorWindowTests : UiTestBase
    {
        private readonly TimeSpan timeToNotice = ReaderErrorWindow.TimeToNotice;

        public ReaderErrorWindowTests()
        {
            Globals.ClearReaderMessages();
            AllowDialogs();
        }

        public override void Dispose()
        {
            // Nothing left unseen, so closing the box doesn't open another.
            Globals.ClearReaderMessages();
            foreach (ReaderErrorWindow box in Boxes()) box.Close();
            Pump();
            ReaderErrorWindow.TimeToNotice = timeToNotice;
            base.Dispose();
        }

        private List<ReaderErrorWindow> Boxes() => [.. MainWindow.OwnedWindows.OfType<ReaderErrorWindow>().Where(w => w.IsVisible)];

        private static List<string> Readers(ReaderErrorWindow box) =>
            [.. Find<ItemsControl>(box, "MessageList").ItemsSource!.Cast<ReaderMessage>().Select(m => m.Who)];

        private static ReaderMessage Receive(string reader, string type = PortalNotification.READER_DISCONNECTED,
            ReaderMessage.SeverityLevel severity = ReaderMessage.SeverityLevel.High, bool alwaysPopUp = false)
        {
            ReaderMessage message = new()
            {
                SystemName = reader,
                Address = "10.0.0.5",
                Severity = severity,
                AlwaysPopUp = alwaysPopUp,
                Message = new RemoteNotification { Type = type, When = "2026-06-15 09:00:00" },
            };
            Globals.AddReaderMessage(message);
            ReaderErrorWindow.ShowUnseen();
            Pump();
            return message;
        }

        [AvaloniaFact]
        public void Messages_that_come_in_together_share_one_box()
        {
            Receive("Start");
            Receive("Finish");
            Receive("Finish", PortalNotification.SHUTTING_DOWN);

            ReaderErrorWindow box = Assert.Single(Boxes());
            Assert.Equal(["Start", "Finish", "Finish"], Readers(box));
            Assert.All(Globals.GetReaderMessages(), m => Assert.True(m.Notified));
        }

        [AvaloniaFact]
        public void The_box_leaves_the_main_window_usable_and_focused()
        {
            Receive("Start");

            ReaderErrorWindow box = Assert.Single(Boxes());
            // A dialog would disable the main window, and fight any other dialog for the focus.
            Assert.False(box.IsDialog);
            Assert.False(box.ShowActivated);
        }

        [AvaloniaFact]
        public void A_message_added_just_before_closing_is_shown_again()
        {
            ReaderErrorWindow.TimeToNotice = TimeSpan.FromMinutes(1);
            Receive("Start");
            Receive("Finish");

            Click(Find<Button>(Assert.Single(Boxes()), "DoneButton"));

            Assert.Equal(["Finish"], Readers(Assert.Single(Boxes())));
        }

        [AvaloniaFact]
        public void Messages_there_was_time_to_see_are_not_shown_again()
        {
            ReaderErrorWindow.TimeToNotice = TimeSpan.Zero;
            Receive("Start");
            Receive("Finish");

            Click(Find<Button>(Assert.Single(Boxes()), "DoneButton"));

            Assert.Empty(Boxes());
            // They can still be looked up.
            Assert.Equal(2, Globals.GetReaderMessages().Count);
        }

        [AvaloniaFact]
        public void Closing_right_after_the_box_opens_is_not_undone()
        {
            ReaderErrorWindow.TimeToNotice = TimeSpan.FromMinutes(1);
            Receive("Start");

            Click(Find<Button>(Assert.Single(Boxes()), "DoneButton"));

            Assert.Empty(Boxes());
        }

        [AvaloniaFact]
        public void A_message_after_closing_opens_a_new_box_with_only_that_message()
        {
            Receive("Start");
            Click(Find<Button>(Assert.Single(Boxes()), "DoneButton"));

            Receive("Finish");

            Assert.Equal(["Finish"], Readers(Assert.Single(Boxes())));
        }

        [AvaloniaFact]
        public void Only_important_messages_pop_up_unless_asked_to()
        {
            Receive("Start", PortalNotification.UPS_ONLINE, ReaderMessage.SeverityLevel.Low);
            Assert.Empty(Boxes());

            Receive("Finish", PortalNotification.UPS_ONLINE, ReaderMessage.SeverityLevel.Low, alwaysPopUp: true);
            Assert.Equal(["Finish"], Readers(Assert.Single(Boxes())));
        }

        [AvaloniaFact]
        public void Messages_stay_unseen_without_a_window_to_show_them_over()
        {
            global::Chronokeep.UI.MainWindow.MWindow = null;

            ReaderMessage message = Receive("Start");
            Assert.False(message.Notified);

            global::Chronokeep.UI.MainWindow.MWindow = MainWindow;
            ReaderErrorWindow.ShowUnseen();
            Pump();
            Assert.Equal(["Start"], Readers(Assert.Single(Boxes())));
        }

        [AvaloniaFact]
        public void All_messages_opens_the_full_list_in_place_of_the_box()
        {
            ReaderErrorWindow.TimeToNotice = TimeSpan.FromMinutes(1);
            Receive("Earlier", PortalNotification.UPS_ONLINE, ReaderMessage.SeverityLevel.Low);
            Receive("Start");
            Receive("Finish");

            Click(Find<Button>(Assert.Single(Boxes()), "AllMessagesButton"));

            Assert.Empty(Boxes());
            ReaderNotificationWindow list = AddedWindow<ReaderNotificationWindow>();
            Assert.Equal(3, Find<ListBox>(list, "NotificationsList").ItemCount);
        }

        [AvaloniaFact]
        public void The_open_list_adds_new_messages_instead_of_popping_them_up()
        {
            ReaderNotificationWindow list = Show(ReaderNotificationWindow.NewWindow(MainWindow));
            ReaderMessage message = new()
            {
                SystemName = "Start",
                Severity = ReaderMessage.SeverityLevel.High,
                Message = new RemoteNotification { Type = PortalNotification.SHUTTING_DOWN, When = "2026-06-15 09:00:00" },
            };

            // The way the main window does it: the pop up is queued after the message is added.
            Globals.AddReaderMessage(message);
            Avalonia.Threading.Dispatcher.UIThread.Post(ReaderErrorWindow.ShowUnseen);
            Pump();

            Assert.Equal(1, Find<ListBox>(list, "NotificationsList").ItemCount);
            Assert.Empty(Boxes());
        }

        [AvaloniaFact]
        public void Disconnects_say_which_reader()
        {
            ReaderMessage message = Receive("Finish");

            Assert.Equal("Reader at Finish has unexpectedly disconnected. IP Address was 10.0.0.5.", message.DialogBoxString);
            Assert.Equal("Reader unexpectedly disconnected.", message.Information);
        }

        [AvaloniaFact]
        public void Portal_notifications_go_to_the_main_window_instead_of_their_own_boxes()
        {
            SeedEvent();
            ChronokeepInterface portal = new(Db, Constants.Timing.LOCATION_FINISH, MainWindow);
            using Socket socket = new(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);

            portal.ParseMessages("""{"command":"notification","kind":"SHUTTING_DOWN","time":"2026-06-15 09:00:00"}""" + "\n", socket);
            Pump();

            (RemoteNotification notification, bool alwaysPopUp) = Assert.Single(MainWindow.Notifications);
            Assert.Equal(PortalNotification.SHUTTING_DOWN, notification.Type);
            Assert.True(alwaysPopUp);
            Assert.Empty(OpenDialogs());
        }

        [AvaloniaFact]
        public async Task Plain_messages_share_a_box_and_questions_get_their_own()
        {
            DialogBox.AsyncShow("First problem.");
            DialogBox.AsyncShow("Second problem.");
            DialogBox.AsyncShow("Second problem.");
            DialogBox.AsyncShow("Are you sure?", "Yes", "No", () => { });

            DialogBox message = await WaitForDialog("First problem.");
            Assert.Equal("First problem.\n\nSecond problem.", DialogText(message));
            Assert.Equal(2, OpenDialogs().Count);

            message.Close();
            DialogBox.AsyncShow("Third problem.");
            Assert.Equal("Third problem.", DialogText(await WaitForDialog("Third problem.")));
        }
    }
}
