/*
Chronokeep Desktop - Race Scoring Software
Copyright (C) 2026 James Sentinella

This program is free software: you can redistribute it and/or modify
it under the terms of the GNU Affero General Public License as published by
the Free Software Foundation, either version 3 of the License, or
(at your option) any later version.

This program is distributed in the hope that it will be useful,
but WITHOUT ANY WARRANTY; without even the implied warranty of
MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
GNU Affero General Public License for more details.

You should have received a copy of the GNU Affero General Public License
along with this program.  If not, see <https://www.gnu.org/licenses/>.
 */

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Chronokeep.Agents.Changes;
using Chronokeep.Database;
using Chronokeep.Helpers;
using Chronokeep.Interfaces.UI;
using Chronokeep.Network;
using Chronokeep.Network.Registration;
using Chronokeep.Objects;
using Chronokeep.Objects.ChronokeepPortal;
using Chronokeep.Objects.ChronokeepRemote;
using Chronokeep.Timing;
using Chronokeep.Timing.Announcer;
using Chronokeep.Timing.API;
using Chronokeep.Timing.Remote;
using Chronokeep.UI.MainPages;
using Chronokeep.UI.Timing.Notifications;
using Chronokeep.UI.Util;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;

namespace Chronokeep.UI
{
    public partial class MainWindow : ChronokeepWindow, IMainWindow
    {
        internal static Window? MWindow;
        private IMainPage? currentPage;
        private static bool forceClose;

        private readonly MemStore.MemStore? database;
#if DEBUG
        internal const string DATABASE_FILE_NAME = "Chronokeep_test.sqlite";
#else
        internal const string DATABASE_FILE_NAME = "Chronokeep.sqlite";
#endif
        
        // Network objects
        private HttpServer? httpServer;

        // Zero Conf/Registration objects.
        private Thread? zConfThread;
        private ZeroConf? zConfServer;
        private Thread? registrationThread;
        private RegistrationWorker? registrationWorker;

        // Timing objects.
        private readonly TimingController? timingController;

        // API objects.
        private Thread? apiControllerThread;
        private ApiController? apiController;

        // Remote Reads objects
        private Thread? remoteThread;
        private RemoteReadsController? remoteController;

        private readonly List<Window> openWindows = [];

        // Makes the changes AI agents ask for while the program is open.
        private readonly ChangeListener? agentListener;

        // Setting to allow the user to enter a mode where we can record DNS chips.
        private bool didNotStartMode;
        // The event that was open the last time the status was updated.
        private int statusEventId = -1;
        private readonly Lock dnsLock = new();

        // Set up a timer for updating the view
        private readonly DispatcherTimer timingUpdater = new();

        private static bool WindowIsLoaded = false;

        public MainWindow() : this(null) { }

        /// <param name="loaded">The program's database, already opened (see <see cref="ProgramDatabase"/>).
        /// When null the window opens it itself, holding up the UI thread while it does.</param>
        internal MainWindow(MemStore.MemStore? loaded)
        {
            InitializeComponent();
            ChronokeepInitialize();
            MWindow = this;

            // The app checks that no other copy is running before this window is made (see SingleInstance).
            if (loaded == null)
            {
                ProgramDatabase.Opened opened = ProgramDatabase.Open();
                if (opened.Error != null)
                {
                    DialogBox.Show(opened.Error);
                    try
                    {
                        Close();
                    }
                    catch (Exception e)
                    {
                        Log.E("UI.MainWindow", $"Error trying to close the window on initialization. {e}");
                    }
                    return;
                }
                loaded = opened.Database!;
            }
            database = loaded;

            // Ensure Global values are set up.
            Globals.SetupValues(database);

            // Setup AgeGroup static variables
            Event? theEvent = database.GetCurrentEvent();

            currentPage = new DashboardPage(this, database);
            CurrentContent.Content = currentPage;

            UpdateStatus();

            // The Windows installer from the last update can't delete itself.
            if (OperatingSystem.IsWindows())
            {
                Updates.UpdatePackage.DeleteOldInstallers(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments));
            }

            // Check for updates.
            if (database.GetAppSetting(Constants.Settings.CHECK_UPDATES)!.Value == Constants.Settings.SETTING_TRUE)
            {
                Updates.Check.Do(this, database);
            }

            DataContext = this;

            // Set timing update to every two tenths of a second.
            timingUpdater.Tick += UpdateTimingTick;
            timingUpdater.Interval = new TimeSpan(0, 0, 0, 0, 200);
            timingUpdater.Start();

            // Set the global upload interval.
            if (!int.TryParse(database.GetAppSetting(Constants.Settings.UPLOAD_INTERVAL)!.Value, out Globals.UploadInterval))
            {
                DialogBox.AsyncShow("Something went wrong trying to update the upload interval.");
            }

            // Set the global download interval.
            if (!int.TryParse(database.GetAppSetting(Constants.Settings.DOWNLOAD_INTERVAL)!.Value, out Globals.DownloadInterval))
            {
                DialogBox.AsyncShow("Something went wrong trying to update the download interval.");
            }

            // Pull alarms from the database.
            if (theEvent != null && theEvent.Identifier != -1)
            {
                Alarm.AddAlarms(database.GetAlarms(theEvent.Identifier));
            }

            timingController = new TimingController(this, database);
            TimingWorker timingWorker1 = TimingWorker.NewWorker(this, database);
            Thread timingWorkerThread1 = new(timingWorker1.Run);
            timingWorkerThread1.Start();
            AgentChanges agentChanges = new(this, database, () => currentPage, OtherWindows);
            agentListener = new(ChangePipe.ForProgram, async request => await Dispatcher.UIThread.InvokeAsync(() => agentChanges.Make(request)));
            WindowIsLoaded = true;
        }

        public void UpdateTheme(string theme)
        {
            Application.Current?.RequestedThemeVariant = Utils.Theme(theme);
        }

        private void Window_Closing(object sender, WindowClosingEventArgs e)
        {
            if (!WindowIsLoaded)
            {
                return;
            }
            if (database == null)
            {
                return;
            }
            if (!forceClose && database.GetAppSetting(Constants.Settings.EXIT_NO_PROMPT)!.Value == Constants.Settings.SETTING_FALSE &&
                (BackgroundProcessesRunning()))
            {
                DialogBox.AsyncShow(
                    "Are you sure you wish to exit?",
                    "Yes",
                    "No",
                    () =>
                        {
                            forceClose = true;
                            MWindow?.Close();
                        }
                    );
                e.Cancel = true;
                return;
            }
            Log.D("UI.MainWindow", "Window is closing!");
            agentListener?.Dispose();
            try
            {
                StopTimingController();
            }
            catch
            {
                Log.D("UI.MainWindow", "Error stopping timing controller.");    
            }
            try
            {
                StopTimingWorker();
            }
            catch
            {
                Log.D("UI.MainWindow", "Error stopping timing worker.");    
            }
            try
            {
                StopApiController();
            }
            catch
            {
                Log.D("UI.MainWindow", "Error stopping api controller.");    
            }
            try
            {
                StopWebAndAnnouncer();
            }
            catch
            {
                Log.D("UI.MainWindow", "Error stopping announcer and web server.");    
            }
            StopRemote();
            try
            {
                StopRegistration();
            }
            catch
            {
                Log.D("UI.MainWindow", "Error stopping registration.");    
            }
            try
            {
                httpServer?.Stop();
            }
            catch
            {
                Log.D("UI.MainWindow", "Error stopping http server.");    
            }
            foreach (Window w in openWindows)
            {
                try
                {
                    w.Close();
                }
                catch
                {
                    Log.D("UI.MainWindow", "Oh well!");
                }
            }
            try
            {
                currentPage?.Closing();
            }
            catch
            {
                Log.D("UI.MainWindow", "Error closing current page.");    
            }
            try
            {
                timingUpdater.Stop();
            }
            catch
            {
                Log.D("UI.MainWindow", "Error stopping timing updater.");    
            }
        }

        private void Window_Loaded(object sender, RoutedEventArgs e)
        {
            if (!WindowIsLoaded)
            {
                DialogBox.Show("Chronokeep is already running.", "OK", () => {
                    try
                    {
                        MWindow?.Close();
                    }
                    catch (Exception e)
                    {
                        Log.E("UI.MainWindow", $"Error trying to close the window on initialization. {e}");
                    }
                });
                return;
            }
            TimingWorker.Notify();
            // Check for current theme color and apply it.
            AppSetting? themeColor = database!.GetAppSetting(Constants.Settings.CURRENT_THEME);
            if (themeColor != null)
            {
                UpdateTheme(themeColor.Value);
            }
            // Check for hardware changes.
            Log.D("UI.MainWindow", "Starting hardware checker.");
            HardwareChecker hwCheck = new(database);
            Thread hardwareThread = new(hwCheck.Run);
            hardwareThread.Start();
            UpdateTimingBadge();
            // Check last known program version
            Log.D("UI.MainWindow", "Checking if this version is new.");
            string gitVersion;
            using (Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Chronokeep.version.txt")!)
            {
                using StreamReader reader = new(stream);
                gitVersion = reader.ReadToEnd();
            }
            // Only the version, without how many changes have been made since.
            if (Updates.Version.TryParse(gitVersion, out Updates.Version runningVersion))
            {
                gitVersion = runningVersion.ToString();
            }
            gitVersion = gitVersion.Trim();
            AppSetting? programVersion = database.GetAppSetting(Constants.Settings.PROGRAM_VERSION);
            AppSetting? showChangelog = database.GetAppSetting(Constants.Settings.AUTO_SHOW_CHANGELOG);
            if (showChangelog is { Value: Constants.Settings.SETTING_TRUE } && IsNewVersion(gitVersion, programVersion?.Value))
            {
                DialogBox.AsyncShow(
                    $"Chronokeep {gitVersion} is installed. Do you want to see what's new?",
                    "See What's New",
                    "Not Now",
                    () => HelpPages.OpenPage(HelpPages.Changelog)
                    );
            }
            database.SetAppSetting(Constants.Settings.PROGRAM_VERSION, gitVersion);
        }

        /// <summary>
        /// Checks if this is the first time a version has been opened.
        /// </summary>
        /// <param name="running">The version that's running.</param>
        /// <param name="saved">The version that was opened last, or null if none has been.</param>
        /// <returns>True if the version running is newer than the last one opened.</returns>
        internal static bool IsNewVersion(string running, string? saved)
        {
            bool output = false;
            if (Updates.Version.TryParse(running, out Updates.Version current))
            {
                output = saved == null || !Updates.Version.TryParse(saved, out Updates.Version last) || current.Newer(last);
            }
            return output;
        }

        public void SwitchPage(Func<IMainPage> makePage)
        {
            // The page can ask to stay, then it leaves when the person says to.
            if (currentPage != null && !currentPage.ReadyToLeave(() => ChangePage(makePage)))
            {
                CheckPageButton();
                return;
            }
            ChangePage(makePage);
        }

        private void ChangePage(Func<IMainPage> makePage)
        {
            // Closing saves what was changed, which the next page shows, so that page is made after it.
            currentPage?.Closing();
            currentPage = makePage();
            CurrentContent.Content = currentPage;
            CheckPageButton();
        }

        private void DashboardButton_Click(object sender, RoutedEventArgs e)
        {
            Log.D("UI.MainWindow", "Dashboard button clicked.");
            UncheckAll();
            DashboardButton.IsChecked = true;
            if (currentPage is DashboardPage) return;
            SwitchPage(() => new DashboardPage(this, database!));
        }

        private void TimingButton_Click(object sender, RoutedEventArgs e)
        {
            Log.D("UI.MainWindow", "Timing button clicked.");
            UncheckAll();
            TimingButton.IsChecked = true;
            if (currentPage is TimingPage page)
            {
                page.LoadMainDisplay();
                return;
            }
            SwitchPage(() => new TimingPage(this, database!));
        }

        private void ParticipantsButton_Click(object sender, RoutedEventArgs e)
        {
            Log.D("UI.MainWindow", "Participants button clicked.");
            UncheckAll();
            ParticipantsButton.IsChecked = true;
            if (currentPage is ParticipantsPage) return;
            SwitchPage(() => new ParticipantsPage(this, database!));
        }

        private void ChipsButton_Click(object sender, RoutedEventArgs e)
        {
            Log.D("UI.MainWindow", "Chips button clicked.");
            UncheckAll();
            ChipsButton.IsChecked = true;
            if (currentPage is ChipAssignmentPage) return;
            SwitchPage(() => new ChipAssignmentPage(this, database!));
        }

        private void LocationsButton_Click(object sender, RoutedEventArgs e)
        {
            Log.D("UI.MainWindow", "Locations button clicked.");
            UncheckAll();
            LocationsButton.IsChecked = true;
            if (currentPage is LocationsPage) return;
            SwitchPage(() => new LocationsPage(this, database!));
        }
        private void DistancesButton_Click(object sender, RoutedEventArgs e)
        {
            Log.D("UI.MainWindow", "Distances button clicked.");
            UncheckAll();
            DistancesButton.IsChecked = true;
            if (currentPage is DistancesPage) return;
            SwitchPage(() => new DistancesPage(this, database!));
        }

        private void SegmentsButton_Click(object sender, RoutedEventArgs e)
        {
            Log.D("UI.MainWindow", "Segments button clicked.");
            UncheckAll();
            SegmentsButton.IsChecked = true;
            if (currentPage is SegmentsPage) return;
            SwitchPage(() => new SegmentsPage(this, database!));
        }

        private void AgeGroupsButton_Click(object sender, RoutedEventArgs e)
        {
            Log.D("UI.MainWindow", "Age Groups button clicked.");
            UncheckAll();
            AgeGroupsButton.IsChecked = true;
            if (currentPage is AgeGroupsPage) return;
            SwitchPage(() => new AgeGroupsPage(this, database!));
        }

        private void SettingsButton_Click(object sender, RoutedEventArgs e)
        {
            Log.D("UI.MainWindow", "Settings button clicked.");
            UncheckAll();
            SettingsButton.IsChecked = true;
            if (currentPage is SettingsPage) return;
            SwitchPage(() => new SettingsPage(this, database!));
        }

        private void AboutButton_Click(object sender, RoutedEventArgs e)
        {
            Log.D("UI.MainWindow", "About button clicked.");
            OpenAbout();
        }

        /// <summary>
        /// Opens the About page from the Mac menu bar, which can be used when the About button can't be.
        /// </summary>
        internal void ShowAbout()
        {
            // The page behind a dialog has to stay as it is until the dialog is finished with.
            if (!AboutButton.IsEnabled || OwnedWindows.Any(x => x.IsDialog)) return;
            if (WindowState == WindowState.Minimized)
            {
                WindowState = WindowState.Normal;
            }
            Activate();
            OpenAbout();
        }

        private void OpenAbout()
        {
            UncheckAll();
            AboutButton.IsChecked = true;
            if (currentPage is AboutPage) return;
            SwitchPage(() => new AboutPage(this, database!));
        }

        private void NavigationButton_Click(object sender, RoutedEventArgs e)
        {
            ParentSplitView.IsPaneOpen = !ParentSplitView.IsPaneOpen;
        }

        protected override void SetMaximizeIcon()
        {
            MaximizeIcon?.IsVisible = WindowState == WindowState.Normal;
            UnMaximizeIcon?.IsVisible = WindowState == WindowState.Maximized;        
        }

        protected override void Maximize()
        {
            WindowState = WindowState == WindowState.Normal ? WindowState.Maximized : WindowState.Normal;
        }

        protected override Border? TitleBar()
        {
            return ChronokeepToolBar;
        }

        private void UncheckAll()
        {
            DashboardButton.IsChecked = false;
            TimingButton.IsChecked = false;
            ParticipantsButton.IsChecked = false;
            DistancesButton.IsChecked = false;
            LocationsButton.IsChecked = false;
            ChipsButton.IsChecked = false;
            AgeGroupsButton.IsChecked = false;
            SegmentsButton.IsChecked = false;
            SettingsButton.IsChecked = false;
            AboutButton.IsChecked = false;
        }

        public bool IsRegistrationRunning()
        {
            return registrationWorker != null && registrationWorker.IsRunning();
        }

        public bool StopRegistration()
        {
            bool output = true;
            try
            {
                Log.D("UI.MainWindow", "Stopping zero conf.");
                zConfServer?.Stop();
            }
            catch
            {
                output = false;
            }
            try
            {
                Log.D("UI.MainWindow", "Stopping registration.");
                registrationWorker?.Stop();
            }
            catch
            {
                output = false;
            }
            return output;
        }

        // Waits on the servers from last time, so it isn't run on the UI thread.
        public bool StartRegistration()
        {
            if (IsRegistrationRunning()) return true;
            // One that was just stopped takes a moment to let go of its port.
            zConfThread?.Join(3000);
            registrationThread?.Join(3000);
            try
            {
                Log.D("UI.MainWindow", "Starting registration.");
                RegistrationWorker worker = new(database!, this);
                // Discovery gives the apps the registration port, so it's only started once that's open.
                if (!worker.Open()) return false;
                registrationWorker = worker;
                registrationThread = new Thread(worker.Run);
                registrationThread.Start();
                Log.D("UI.MainWindow", "Starting zero conf.");
                ZeroConf discovery = new(database!.GetAppSetting(Constants.Settings.SERVER_NAME)?.Value);
                if (!discovery.Open())
                {
                    StopRegistration();
                    return false;
                }
                zConfServer = discovery;
                zConfThread = new Thread(discovery.Run);
                zConfThread.Start();
                return true;
            }
            catch (Exception e)
            {
                Log.E("UI.MainWindow", $"Error starting registration. {e.Message}");
                StopRegistration();
                return false;
            }
        }

        public void UpdateRegistrationDistances()
        {
            registrationWorker?.UpdateDistances();
        }

        private static void StopTimingWorker()
        {
            try
            {
                Log.D("UI.MainWindow", "Stopping Timing Worker.");
                TimingWorker.Shutdown();
                TimingWorker.Notify();
            }
            catch
            {
                Log.D("UI.MainWindow", "Error stopping Timing Worker.");
            }
        }

        private void StopTimingController()
        {
            try
            {
                Log.D("UI.MainWindow", "Stopping Timing Controller.");
                timingController?.Shutdown();
            }
            catch
            {
                Log.D("UI.MainWindow", "Error stopping Timing Controller.");
            }
        }

        public bool StopApiController()
        {
            try
            {
                Log.D("UI.MainWindow", "Stopping API Controller");
                if (apiController != null)
                {
                    ApiController.Shutdown();
                }
                apiController = null;
            }
            catch
            {
                return false;
            }
            currentPage?.UpdateView();
            return true;
        }

        public async void StartApiController()
        {
            try
            {
                await Task.Run(() =>
                {
                    if (ApiController.IsRunning()) return;
                    apiController = new ApiController(this, database!);
                    apiControllerThread = new Thread(apiController.Run);
                    apiControllerThread.Start();
                });
            }
            catch (Exception)
            {
                Log.D("UI.MainWindow", "Error starting api controller.");
            }
        }

        public bool IsApiControllerRunning()
        {
            return apiController != null && ApiController.IsRunning();
        }

        public int ApiErrors()
        {
            return apiController?.Errors ?? 0;
        }

        public void UpdateParticipantsFromRegistration()
        {
            NotifyTimingWorker();
            Application.Current!.Dispatcher.Invoke(delegate
            {
                if (currentPage is ParticipantsPage)
                {
                    currentPage.UpdateView();
                }
            });
        }

        public void ShowRegistrationWarning(string message) => Avalonia.Threading.Dispatcher.UIThread.Post(() => DialogBox.AsyncShow(message));

        public void UpdateTimingFromController()
        {
            TimingWorker.ResetDictionaries();
            TimingWorker.Notify();
            Application.Current!.Dispatcher.Invoke(delegate
            {
                if (currentPage is TimingPage timingPage)
                {
                    timingPage.UpdateView();
                    timingPage.NewMessage();
                }
            });
        }

        public void StartRemote()
        {
            Task.Run(() =>
            {
                Log.D("UI.MainWindow", "Checking Remote Thread");
                if (RemoteReadsController.IsRunning() != RemoteReadsController.RemoteStatus.STOPPED) return;
                Log.D("UI.MainWindow", "Starting Remote Thread");
                remoteController = new RemoteReadsController(this, database!);
                // In the background so waiting to download again never keeps Chronokeep running after it's closed.
                remoteThread = new Thread(remoteController.Run) { IsBackground = true };
                remoteThread.Start();
            });
        }

        public void StopRemote()
        {
            Task.Run(() =>
            {
                Log.D("UI.MainWindow", "Stopping Remote Controller");
                RemoteReadsController.Shutdown();
                remoteController = null;
            });
        }

        public RemoteReadsController.RemoteStatus IsRemoteRunning()
        {
            return RemoteReadsController.IsRunning();
        }

        public int RemoteErrors()
        {
            return remoteController?.Errors ?? 0;
        }

        public void UpdateTiming()
        {
            // Let the timing page know that it has new information.
            Application.Current!.Dispatcher.Invoke(delegate
            {
                if (currentPage is TimingPage)
                {
                    currentPage.UpdateView();
                }
            });
        }

        private void UpdateTimingNonBlocking()
        {
            Log.D("UI.MainWindow", "UpdateTimingNonBlocking called.");
            // Queue the work for the UI thread without waiting on it. A thread blocked waiting on the UI
            // can never finish once the window has closed, and would keep Chronokeep running.
            Application.Current!.Dispatcher.Post(() =>
            {
                // Pop up any messages that are important enough to.
                ReaderErrorWindow.ShowUnseen();
                // Let the announcer window know that it has new information.
                if (currentPage is TimingPage)
                {
                    currentPage.UpdateView();
                }
            });
        }

        private void UpdateTimingTick(object? sender, EventArgs e)
        {
            if (!TimingWorker.NewResultsExist()) return;
            if (currentPage is TimingPage timingPage)
            {
                timingPage.UpdateSubView();
            }
        }

        private static IEnumerable<Window> OtherWindows() =>
            (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.Windows ?? [];

        public void AddWindow(Window w)
        {
            openWindows.Add(w);
        }

        public void UpdateStatus()
        {
            Event? theEvent = database!.GetCurrentEvent();
            // DNS mode is for the event it was started in. Left on, it would mark everyone read in the next one as DNS.
            int eventId = theEvent?.Identifier ?? -1;
            if (statusEventId != eventId)
            {
                StopDidNotStartMode();
                statusEventId = eventId;
            }
            Alarm.ClearAlarms();
            if (theEvent == null || theEvent.Identifier == -1)
            {
                ParticipantsButton.IsEnabled = false;
                ChipsButton.IsEnabled = false;
                DistancesButton.IsEnabled = false;
                LocationsButton.IsEnabled = false;
                SegmentsButton.IsEnabled = false;
                AgeGroupsButton.IsEnabled = false;
                TimingButton.IsEnabled = false;
                AnnouncerButton.IsEnabled = false;
            }
            else
            {
                ParticipantsButton.IsEnabled = true;
                ChipsButton.IsEnabled = true;
                DistancesButton.IsEnabled = true;
                LocationsButton.IsEnabled = true;
                SegmentsButton.IsEnabled = true;
                AgeGroupsButton.IsEnabled = true;
                TimingButton.IsEnabled = true;
                AnnouncerButton.IsEnabled = true;

                // Pull alarms from the database.
                Alarm.AddAlarms(database.GetAlarms(theEvent.Identifier));
            }
            CheckPageButton();
            UpdateTimingBadge();
        }

        // Checks the button for the page that's showing.
        private void CheckPageButton()
        {
            DashboardButton.IsChecked = currentPage is DashboardPage;
            TimingButton.IsChecked = currentPage is TimingPage;
            AnnouncerButton.IsChecked = AnnouncerOpen();
            // Starting the announcer starts the web server, and stopping the web server stops the announcer,
            // so the Timing page's web address has to follow along.
            (currentPage as TimingPage)?.UpdateWebServerStatus();
            ParticipantsButton.IsChecked = currentPage is ParticipantsPage;
            ChipsButton.IsChecked = currentPage is ChipAssignmentPage;
            LocationsButton.IsChecked = currentPage is LocationsPage;
            DistancesButton.IsChecked = currentPage is DistancesPage;
            SegmentsButton.IsChecked = currentPage is SegmentsPage;
            AgeGroupsButton.IsChecked = currentPage is AgeGroupsPage;
            SettingsButton.IsChecked = currentPage is SettingsPage;
            AboutButton.IsChecked = currentPage is AboutPage;
        }

        private void UpdateTimingBadge()
        {
            if (currentPage is TimingPage) return;
            List<ReaderMessage> messages = Globals.GetReaderMessages();
            messages.RemoveAll(x => x.Notified);
            if (messages.Count > 0)
            { }
        }

        public async void ConnectTimingSystem(TimingSystem system)
        {
            try
            {
                await Task.Run(() =>
                {
                    timingController!.ConnectTimingSystem(system);
                });
                UpdateTiming();
                timingController!.Start();
            }
            catch (Exception)
            {
                Log.D("UI.MainWindow", "Error starting timing system.");
            }
        }

        public async void DisconnectTimingSystem(TimingSystem system)
        {
            try
            {
                await Task.Run(() =>
                {
                    timingController!.DisconnectTimingSystem(system);
                });
                UpdateTiming();
            }
            catch (Exception)
            {
                Log.D("UI.MainWindow", "Error disconnecting from timing system.");
            }
        }

        public void ShutdownTimingController()
        {
            timingController!.Shutdown();
        }

        public List<TimingSystem> GetConnectedSystems()
        {
            List<TimingSystem> connected = timingController!.GetConnectedSystems();
            List<TimingSystem> saved = database!.GetTimingSystems();
            saved.RemoveAll(connected.Contains);
            saved.InsertRange(0, connected);
            return saved;
        }

        public void TimingSystemDisconnected(TimingSystem system)
        {
            try
            {
                Application.Current!.Dispatcher.Invoke(delegate
                {
                    if (system.SystemInterface != null)
                    {
                        if (!system.SystemInterface.WasShutdown())
                        {
                            ShowNotificationDialog(system.LocationName, system.IpAddress, new RemoteNotification
                            {
                                Type = PortalNotification.READER_DISCONNECTED,
                                When = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
                            });
                        }
                    }
                    try
                    {
                        system.Status = SYSTEM_STATUS.DISCONNECTED;
                        UpdateTiming();
                            }
                    catch (Exception e)
                    {
                        Log.E("UI.MainWindow", $"Exception thrown after Timing System disconnected. {e}");
                    }
                });
            }
            catch (TaskCanceledException) { }
            catch (Exception e)
            {
                Log.E("UI.MainWindow", $"Exception occurred trying to update disconnected timing system. {e}");
            }
        }

        public void NotifyTimingWorker()
        {
            Log.D("UI.MainWindow", "MainWindow notifying timer.");
            TimingWorker.ResetDictionaries();
            TimingWorker.Notify();
            // Let the AnnouncerWorker know there are new reads (potentially).
            AnnouncerWorker.Notify();
        }

        private async void Announcer_Click(object sender, RoutedEventArgs e)
        {
            Log.D("UI.MainWindow", "Announcer button clicked.");
            // Starting and stopping wait on locks and the web server, so none of it is done on the UI thread.
            AnnouncerButton.IsEnabled = false;
            try
            {
                bool running = HttpServerActive();
                WebStart result = await Task.Run(() =>
                {
                    if (running)
                    {
                        StopWebAndAnnouncer();
                        return WebStart.Started;
                    }
                    return StartWebAndAnnouncer();
                });
                ShowWebStartProblem(result);
            }
            catch (Exception ex)
            {
                Log.E("UI.MainWindow", $"Error turning the announcer on or off. {ex.Message}");
            }
            finally
            {
                AnnouncerButton.IsEnabled = true;
                UpdateStatus();
            }
        }

        public void NetworkUpdateResults()
        {
            httpServer?.UpdateInformation();
        }

        public void NetworkClearResults()
        {
            httpServer?.UpdateInformation();
        }

        // The web server and the announcer are one thing: the announcer is a page on the web server, so any
        // computer or tablet on the network can show it. Starting or stopping either starts or stops both.
        private enum WebStart { Started, ServerFailed, AnnouncerFailed }

        // Doesn't touch the UI, so it can run off the UI thread.
        private WebStart StartWebAndAnnouncer()
        {
            StopWebAndAnnouncer();
            try
            {
                httpServer = new HttpServer(database!, HttpServer.DefaultPort);
            }
            catch (Exception ex)
            {
                Log.E("UI.MainWindow", $"Unable to start the web server. {ex.Message}");
                return WebStart.ServerFailed;
            }
            if (!AnnouncerWorker.Start(database!))
            {
                StopWebAndAnnouncer();
                return WebStart.AnnouncerFailed;
            }
            return WebStart.Started;
        }

        // Doesn't touch the UI, so it can run off the UI thread or while closing.
        private void StopWebAndAnnouncer()
        {
            // httpServer is null if it isn't running or starting it failed (for example, no URL reservation on Windows).
            httpServer?.Stop();
            httpServer = null;
            AnnouncerWorker.Shutdown();
            AnnouncerWorker.Notify();
        }

        private static void ShowWebStartProblem(WebStart result)
        {
            if (result == WebStart.ServerFailed)
            {
                ShowHttpServerSetupHelp();
            }
            else if (result == WebStart.AnnouncerFailed)
            {
                DialogBox.AsyncShow("Something went wrong trying to start the announcer, so the web server wasn't started either.");
            }
        }

        // Starts the web server and the announcer. Throws if the web server can't listen, so the caller can explain how to fix it.
        public void StartHttpServer()
        {
            WebStart result = StartWebAndAnnouncer();
            UpdateStatus();
            if (result == WebStart.ServerFailed)
            {
                throw new InvalidOperationException("Unable to start the web server.");
            }
            ShowWebStartProblem(result);
        }

        // Stops the web server and the announcer.
        public void StopHttpServer()
        {
            StopWebAndAnnouncer();
            UpdateStatus();
        }

        // Explains why the web server didn't start, with the command that fixes it where there is one.
        public static void ShowHttpServerSetupHelp()
        {
            if (HttpServer.SetupCommand is string command)
            {
                DialogBox.AsyncShow(HttpServer.SetupMessage, command);
            }
            else
            {
                DialogBox.AsyncShow(HttpServer.SetupMessage);
            }
        }

        public bool HttpServerActive()
        {
            return httpServer != null;
        }

        // The announcer runs exactly when the web server does.
        public bool AnnouncerOpen()
        {
            return HttpServerActive();
        }

        // Stops the announcer and the web server it's a page on.
        public void StopAnnouncer()
        {
            StopHttpServer();
        }

        public bool InDidNotStartMode()
        {
            bool output = false;
            if (dnsLock.TryEnter(3000))
            {
                try
                {
                    output = didNotStartMode;
                }
                finally
                {
                    dnsLock.Exit();
                }
            }
            else
            {
                Log.D("UI.MainWindow", "Error getting DNS Lock.");
            }
            return output;
        }

        public bool BackgroundProcessesRunning()
        {
            return TimingController.IsRunning() || AnnouncerOpen() || IsRegistrationRunning() || IsApiControllerRunning() || IsRemoteRunning() == RemoteReadsController.RemoteStatus.RUNNING;
        }

        public void StopBackgroundProcesses()
        {
            try
            {
                StopTimingController();
            }
            catch
            {
                Log.D("UI.MainWindow", "Error stopping Timing Controller.");
            }
            try
            {
                StopAnnouncer();
            }
            catch
            {
                Log.D("UI.MainWindow", "Error stopping announcer.");
            }
            try
            {
                StopRegistration();
            }
            catch
            {
                Log.D("UI.MainWindow", "Error stopping registration.");
            }
            try
            {
                StopApiController();
            }
            catch
            {
                Log.D("UI.MainWindow", "Error stopping api controller.");
            }
            try
            {
                StopRemote();
            }
            catch
            {
                Log.D("UI.MainWindow", "Error stopping remote.");
            }
        }

        public bool StartDidNotStartMode()
        {
            if (!dnsLock.TryEnter(3000)) return false;
            try
            {
                didNotStartMode = true;
                return true;
            }
            finally
            {
                dnsLock.Exit();
            }
        }

        public bool StopDidNotStartMode()
        {
            if (!dnsLock.TryEnter(3000)) return false;
            try
            {
                didNotStartMode = false;
                return true;
            }
            finally
            {
                dnsLock.Exit();
            }
        }

        public void NotifyAlarm(string bib, string chip)
        {
            Event? theEvent = database!.GetCurrentEvent();
            Application.Current!.Dispatcher.Invoke(delegate
            {
                Alarm? alarm = null;
                if (bib.Length > 0)
                {
                    alarm = Alarm.GetAlarmByBib(bib);
                }
                else if (chip.Length > 0)
                {
                    alarm = Alarm.GetAlarmByChip(chip);
                }
                if (alarm is { Enabled: true })
                {
                    alarm.Enabled = false;
                    Alarm.SaveAlarm(theEvent!.Identifier, database, alarm);
                    int sound = alarm.AlarmSound;
                    // Any value not between 1-10 (inclusive both) is defined to be the default sound.
                    if (sound is < 1 or > 11)
                    {
                        sound = DefaultAlarmSound();
                    }
                    else
                    {
                        sound -= 1; // Sound in the 1-11 range is off by 1.
                    }
                    // Not waited for, so scoring carries on while it plays.
                    _ = PlayAlarm(sound, bib.Length > 0 ? $"bib {bib}" : $"chip {chip}");
                }
                if (currentPage is TimingPage page)
                {
                    page.UpdateAlarms();
                }
            });
        }

        public void NotifyWinnerAlarm(List<string> bibs)
        {
            Application.Current!.Dispatcher.Invoke(() =>
            {
                _ = PlayAlarm(DefaultAlarmSound(), $"{(bibs.Count > 1 ? "bibs" : "bib")} {string.Join(", ", bibs)}");
            });
        }

        // If for some reason we can't parse the value into integer, it's the first sound.
        private int DefaultAlarmSound() =>
            int.TryParse(database!.GetAppSetting(Constants.Settings.ALARM_SOUND)!.Value, out int sound) ? sound : 0;

        /// <summary>
        /// Plays an alarm's sound. The alarm has already turned itself off, so if the sound can't be played the user is shown
        /// who it was for.
        /// </summary>
        private static async Task PlayAlarm(int sound, string who)
        {
            try
            {
                await AudioPlaybackEngine.PlaySound(sound);
            }
            catch (Exception e)
            {
                Log.E("UI.MainWindow", $"Error playing an alarm sound. {e.Message}");
                DialogBox.AsyncShow($"The alarm for {who} went off, but its sound couldn't be played.");
            }
        }

        public void ShowNotificationDialog(string readerName, string address, RemoteNotification notification, bool alwaysPopUp = false)
        {
            Log.D("UI.MainWindow", $"Show Notification Dialog called. When '{notification.When}' - Type '{notification.Type}' - ReaderName '{readerName}' - Address '{address}'");
            ReaderMessage msg = new()
            {
                Message = notification,
                SystemName = readerName,
                Address = address,
                AlwaysPopUp = alwaysPopUp,
                Severity = notification.Type switch
                {
                    // All the portal errors should display a dialog box
                    // with information about what happened
                    PortalError.TOO_MANY_REMOTE_API or
                    PortalError.TOO_MANY_CONNECTIONS or
                    PortalError.SERVER_ERROR or
                    PortalError.DATABASE_ERROR or
                    PortalError.INVALID_READER_TYPE or
                    PortalError.READER_CONNECTION or
                    PortalError.NOT_FOUND or
                    PortalError.INVALID_SETTING or
                    PortalError.INVALID_API_TYPE or
                    PortalError.ALREADY_SUBSCRIBED or
                    PortalError.ALREADY_RUNNING or
                    PortalError.NOT_RUNNING or
                    PortalError.NO_REMOTE_API or
                    PortalError.STARTING_UP or
                    PortalError.INVALID_READ or
                    PortalError.NOT_ALLOWED or
                    PortalNotification.UPS_DISCONNECTED or
                    PortalNotification.UPS_ON_BATTERY or
                    PortalNotification.UPS_LOW_BATTERY or
                    PortalNotification.SHUTTING_DOWN or
                    PortalNotification.BATTERY_LOW or
                    PortalNotification.BATTERY_CRITICAL or
                    PortalNotification.READS_NOT_SAVED or
                    PortalNotification.READER_DISCONNECTED => ReaderMessage.SeverityLevel.High,
                    PortalNotification.MAX_TEMP => ReaderMessage.SeverityLevel.Moderate,
                    _ => ReaderMessage.SeverityLevel.Low,
                }
            };
            Globals.AddReaderMessage(msg);
            UpdateTimingNonBlocking();
        }

        public void Exit()
        {
            Close();
        }

        public void WindowFinalize()
        {
            currentPage?.UpdateView();
            UpdateStatus();
        }
    }
}
