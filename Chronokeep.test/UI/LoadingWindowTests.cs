using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Chronokeep.Helpers;
using Chronokeep.Test.UI.Infrastructure;
using Chronokeep.Timing;
using Chronokeep.UI;
using Chronokeep.UI.Util;
using System.Reflection;

namespace Chronokeep.Test.UI
{
    /// <summary>
    /// The small loading window the program opens with: it shows right away, opens the database off
    /// the UI thread, then hands over to the main window (or to a message if starting failed).
    /// </summary>
    public class LoadingWindowTests : UiTestBase
    {
        private readonly string data = Directory.CreateTempSubdirectory("ck-loading-").FullName;
        private readonly List<Window> madeWindows = [];
        private Window? mainWindow;
        private int shutdowns;

        public LoadingWindowTests() => ProgramFolders.DataOverride = data;

        public override void Dispose()
        {
            if (mainWindow is MinWindow safe)
            {
                safe.StopTimingController();
                for (int i = 0; i < 100 && TimingController.IsRunning(); i++) Thread.Sleep(50);
            }
            foreach (Window window in madeWindows)
            {
                try { window.Close(); } catch { }
            }
            Pump();
            base.Dispose();
            ProgramFolders.DataOverride = null;
            // Opening the program sets up the shared memory store over its own database; forget it for the next test.
            typeof(global::Chronokeep.MemStore.MemStore).GetField("instance", BindingFlags.NonPublic | BindingFlags.Static)!.SetValue(null, null);
            if (mainWindow != null && global::Chronokeep.UI.MainWindow.MWindow == mainWindow) global::Chronokeep.UI.MainWindow.MWindow = null;
            try { Directory.Delete(data, true); } catch { }
        }

        /// <summary>Makes the program's first window, as startup does, and shows it.</summary>
        private Window Start(bool safeMode = true, Func<ProgramDatabase.Opened>? openDatabase = null)
        {
            Window first = App.FirstWindow(safeMode, alreadyRunning: false, () => shutdowns++, next =>
            {
                mainWindow = next;
                madeWindows.Add(next);
            }, openDatabase);
            madeWindows.Add(first);
            first.Show();
            Pump();
            return first;
        }

        [AvaloniaFact]
        public void Shows_the_icon_name_and_a_moving_progress_bar_in_a_small_borderless_window()
        {
            LoadingWindow loading = Show(new LoadingWindow());

            Assert.Equal("Chronokeep", Find<TextBlock>(loading, "AppName").Text);
            Assert.NotNull(Find<Image>(loading, "AppIcon").Source);
            Assert.NotNull(loading.Icon);
            Assert.True(Find<ProgressBar>(loading, "LoadingProgress").IsIndeterminate);
            Assert.Equal("Loading...", Find<TextBlock>(loading, "LoadingText").Text);
            Assert.Equal(WindowDecorations.None, loading.WindowDecorations);
            Assert.Equal(WindowStartupLocation.CenterScreen, loading.WindowStartupLocation);
            Assert.False(loading.CanResize);
            Assert.True(loading.Width <= 400 && loading.Height <= 250);
        }

        [AvaloniaFact]
        public async Task Shows_while_the_database_opens_off_the_UI_thread()
        {
            using ManualResetEventSlim letGo = new();
            bool? openedOnUiThread = null;

            Window first = Start(openDatabase: () =>
            {
                openedOnUiThread = Dispatcher.UIThread.CheckAccess();
                letGo.Wait(TimeSpan.FromSeconds(10));
                return new ProgramDatabase.Opened(null, "Stopped for the test.");
            });

            LoadingWindow loading = Assert.IsType<LoadingWindow>(first);
            await WaitUntil(() => openedOnUiThread != null, because: "the database to start opening");
            Assert.False(openedOnUiThread);
            // The UI thread is free while the database opens, so the window stays up and keeps drawing.
            Pump();
            Assert.True(loading.IsVisible);
            Assert.Null(mainWindow);

            letGo.Set();
            await WaitUntil(() => !loading.IsVisible, because: "the loading window to close");
        }

        [AvaloniaFact]
        public async Task Is_replaced_by_the_program_window_once_the_database_is_open()
        {
            Window first = Start(safeMode: true);

            await WaitUntil(() => mainWindow != null && !first.IsVisible, because: "the program window to replace the loading window");
            MinWindow safe = Assert.IsType<MinWindow>(mainWindow);
            Assert.True(safe.IsVisible);
            Assert.True(File.Exists(Path.Combine(data, global::Chronokeep.UI.MainWindow.DATABASE_FILE_NAME)));
            Assert.Equal(0, shutdowns);
        }

        [AvaloniaFact]
        public async Task A_database_problem_replaces_it_with_a_message_that_closes_the_program()
        {
            Window first = Start(openDatabase: () => new ProgramDatabase.Opened(null, "Database version greater than the max known by this client."));

            await WaitUntil(() => mainWindow != null && !first.IsVisible, because: "the message to replace the loading window");
            DialogBox message = Assert.IsType<DialogBox>(mainWindow);
            Assert.True(message.IsVisible);
            Assert.Equal("Database version greater than the max known by this client.", DialogText(message));

            Click(Find<Button>(message, "RightButton"));
            Pump();
            Assert.Equal(1, shutdowns);
        }

        [AvaloniaFact]
        public async Task An_error_while_starting_replaces_it_with_a_message_that_closes_the_program()
        {
            Window first = Start(openDatabase: () => throw new IOException("disk on fire"));

            await WaitUntil(() => mainWindow != null && !first.IsVisible, because: "the message to replace the loading window");
            DialogBox message = Assert.IsType<DialogBox>(mainWindow);
            Assert.Contains("unable to start", DialogText(message));
            Assert.Contains("disk on fire", DialogText(message));

            Click(Find<Button>(message, "RightButton"));
            Pump();
            Assert.Equal(1, shutdowns);
        }

        [AvaloniaFact]
        public void A_second_copy_skips_the_loading_window()
        {
            Window first = App.FirstWindow(safeMode: false, alreadyRunning: true, () => shutdowns++);
            madeWindows.Add(first);

            Assert.IsType<DialogBox>(first);
        }
    }
}
