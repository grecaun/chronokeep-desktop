using Chronokeep.UI.Parts;
using Chronokeep.Objects;
using Chronokeep.Database;
using System.Data.SQLite;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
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
        public void Shows_only_the_icon_with_nothing_behind_it()
        {
            LoadingWindow loading = Show(new LoadingWindow());

            Assert.NotNull(Find<Image>(loading, "AppIcon").Source);
            Assert.NotNull(loading.Icon);
            Assert.DoesNotContain(loading.GetVisualDescendants().OfType<TextBlock>(), t => t.IsVisible && !string.IsNullOrEmpty(t.Text) && t.IsEffectivelyVisible);
            Assert.Equal(Colors.Transparent, Assert.IsAssignableFrom<ISolidColorBrush>(loading.Background).Color);
            Assert.Equal([WindowTransparencyLevel.Transparent], loading.TransparencyLevelHint);
            Assert.Equal(WindowDecorations.None, loading.WindowDecorations);
            Assert.Equal(WindowStartupLocation.CenterScreen, loading.WindowStartupLocation);
            Assert.False(loading.CanResize);
            Assert.True(loading.Width <= 400 && loading.Height <= 250);
        }

        [AvaloniaFact]
        public void The_spinner_turns()
        {
            LoadingWindow loading = Show(new LoadingWindow());
            byte[] Frame()
            {
                using MemoryStream drawn = new();
                loading.CaptureRenderedFrame()!.Save(drawn, PngBitmapEncoderOptions.Default);
                return drawn.ToArray();
            }

            byte[] first = Frame();
            Thread.Sleep(300);
            Assert.NotEqual(first, Frame());
        }

        [AvaloniaTheory]
        [InlineData(Constants.Settings.THEME_LIGHT, "Light")]
        [InlineData(Constants.Settings.THEME_DARK, "Dark")]
        [InlineData(Constants.Settings.THEME_SYSTEM, "Default")]
        public void The_theme_picked_in_settings_is_known_before_the_database_is_opened(string setting, string expected)
        {
            ProgramDatabase.Opened opened = ProgramDatabase.Open();
            opened.Database!.SetAppSetting(Constants.Settings.CURRENT_THEME, setting);

            Assert.Equal(expected, ProgramDatabase.ChosenTheme().Key);
        }

        [AvaloniaFact]
        public void The_theme_is_light_without_a_database_that_can_be_read()
        {
            string path = Path.Combine(data, global::Chronokeep.UI.MainWindow.DATABASE_FILE_NAME);

            Assert.Equal(ThemeVariant.Light, ProgramDatabase.ChosenTheme());
            // Looking for the theme doesn't make the database.
            Assert.False(File.Exists(path));

            File.WriteAllText(path, "not a database");
            Assert.Equal(ThemeVariant.Light, ProgramDatabase.ChosenTheme());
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

        /// <summary>Makes the program's database the way version 84 saved it, with a race that started at 8:00.</summary>
        private string MakeOlderDatabase()
        {
            string path = Path.Combine(data, global::Chronokeep.UI.MainWindow.DATABASE_FILE_NAME);
            SqLiteInterface db = new(path);
            db.Initialize();
            db.AddEvent(new Event { Name = "Old Race", Date = "2026/06/15", StartSeconds = 28800 });
            using SQLiteConnection connection = new($"Data Source={path};Version=3");
            connection.Open();
            using SQLiteCommand command = new("ALTER TABLE events DROP COLUMN event_time_zone; " +
                $"UPDATE settings SET value='84' WHERE setting='{Constants.Settings.DATABASE_VERSION}';", connection);
            command.ExecuteNonQuery();
            return path;
        }

        private static List<string> Backups(string folder) => [.. Directory.GetFiles(folder, "*-backup-*")];

        private async Task<UpdateWizard> StartWithOlderDatabase()
        {
            UpdateWizard? wizard = null;
            using IDisposable watching = Window.WindowOpenedEvent.AddClassHandler<UpdateWizard>((opened, _) => wizard = opened);
            Start();
            await WaitUntil(() => wizard != null, because: "the update wizard to open");
            madeWindows.Add(wizard!);
            return wizard!;
        }

        [AvaloniaFact]
        public async Task An_older_database_is_backed_up_and_updated_once_the_time_zones_are_picked()
        {
            string path = MakeOlderDatabase();
            UpdateWizard wizard = await StartWithOlderDatabase();
            Assert.Empty(Backups(data));
            ComboBox zones = Find<ComboBox>(wizard.GetVisualDescendants().OfType<TimeZoneQuestionPart>().Single(), "ZoneBox");
            zones.SelectedItem = zones.Items.OfType<TimeZones.Choice>().First(x => x.Id == "Asia/Tokyo");

            Click(Find<Button>(wizard.GetVisualDescendants().OfType<TimeZoneQuestionPart>().Single(), "SetButton"));
            Click(Find<Button>(wizard, "NextButton"));

            await WaitUntil(() => mainWindow != null, because: "the program window to open");
            Assert.IsType<MinWindow>(mainWindow);
            Event updated = Assert.Single(new SqLiteInterface(path).GetEvents());
            Assert.Equal(("Asia/Tokyo", 28800), (updated.TimeZone, updated.StartSeconds));
            string backup = Assert.Single(Backups(data));
            Assert.Equal("84", new SqLiteInterface(backup).GetAppSetting(Constants.Settings.DATABASE_VERSION)!.Value);
        }

        [AvaloniaFact]
        public async Task Canceling_the_update_changes_nothing_and_closes_the_program()
        {
            string path = MakeOlderDatabase();
            UpdateWizard wizard = await StartWithOlderDatabase();

            Click(Find<Button>(wizard, "CancelButton"));

            await WaitUntil(() => mainWindow != null, because: "the message to open");
            DialogBox message = Assert.IsType<DialogBox>(mainWindow);
            Assert.Contains("Nothing was changed.", DialogText(message));
            Assert.Equal("84", new SqLiteInterface(path).GetAppSetting(Constants.Settings.DATABASE_VERSION)!.Value);
            Assert.Empty(Backups(data));
            Click(Find<Button>(message, "RightButton"));
            Pump();
            Assert.Equal(1, shutdowns);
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
