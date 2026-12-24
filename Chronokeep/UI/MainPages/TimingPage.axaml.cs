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
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Chronokeep.Constants;
using Chronokeep.Database;
using Chronokeep.Helpers;
using Chronokeep.Interfaces.Timing;
using Chronokeep.Interfaces.UI;
using Chronokeep.IO;
using Chronokeep.IO.HtmlTemplates;
using Chronokeep.Network.API;
using Chronokeep.Network.Remote;
using Chronokeep.Objects;
using Chronokeep.Timing;
using Chronokeep.Objects.ChronokeepRemote;
using Chronokeep.Objects.Notifications;
using Chronokeep.Timing.API;
using Chronokeep.Timing.Remote;
using Chronokeep.UI.API.Windows;
using Chronokeep.UI.Export;
using Chronokeep.UI.MainPages.Timing;
using Chronokeep.UI.Parts;
using Chronokeep.UI.Timing.Import;
using Chronokeep.UI.Timing.Notifications;
using Chronokeep.UI.Timing.Windows;
using Chronokeep.UI.Util;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using static Chronokeep.Helpers.Globals;

namespace Chronokeep.UI.MainPages;

public partial class TimingPage : UserControl, IMainPage, ITimingPage, IRemoteReadersChangeSubscriber
{
    private readonly IMainWindow mWindow;
    private readonly IdbInterface database;
    private ISubPage? subPage;

    private CancellationTokenSource? cts;

    private readonly Event? theEvent;
    private readonly List<TimingLocation>? locations;

    private DateTime startTime;
    private readonly DispatcherTimer timer = new();
    private bool timerStarted;
    private SetTimeWindow? timeWindow;
    private RewindWindow? rewindWindow;

    private static bool alreadyRecalculating;
    private const int UploadTimer = 1000;

    private readonly ObservableCollection<DistanceStat> stats = [];

    private int total, known;

    private const string IpFormat = "{0:D}.{1:D}.{2:D}.{3:D}";
    private readonly int[] baseIp = [0, 0, 0, 0];

    private readonly bool remoteApi;

    /// <summary>How often the Remote Status expander fetches the readers' latest heartbeats while it's showing.</summary>
    internal static readonly TimeSpan RemoteStatusRefresh = TimeSpan.FromSeconds(60);
    private readonly DispatcherTimer remoteStatusTimer = new() { Interval = RemoteStatusRefresh };
    // Counts each reader's "last seen" up between fetches. It's shown to the minute, so this needn't run often.
    private readonly DispatcherTimer remoteSeenTimer = new() { Interval = TimeSpan.FromSeconds(10) };
    // The readers the Remote Status expander was last filled in for, so it's fetched again when they change.
    private string remoteStatusReaders = "";
    private bool fetchingRemoteStatus;

    private readonly Dictionary<int, (long seconds, int milliseconds)> waveTimes = [];
    private readonly HashSet<int> waves = [];
    private int selectedWave = -1;
    private List<TimeRelativeWave> relativeToWaveList = [];

    [GeneratedRegex(@"[^\p{L}\p{M}\p{N}\-.]")]
    private static partial Regex FileSaveRegex();

    private readonly bool loaded;
    private bool settingReaders;

    public TimingPage(IMainWindow window, IdbInterface database)
    {
        InitializeComponent();
        StatsListView.Attach<DistanceStat>(new ListColumns(
        [
            new ListColumn<DistanceStat>("Distance", "Distance", "Distance", 80, s => s.DistanceName),
            new ListColumn<DistanceStat>("Dns", "DNS", "DNS", 42, s => s.Dns.ToString()),
            new ListColumn<DistanceStat>("Dnf", "DNF", "DNF", 42, s => s.Dnf.ToString()),
            new ListColumn<DistanceStat>("Finished", "Fin", "Finished", 42, s => s.Finished.ToString()),
            new ListColumn<DistanceStat>("Active", "Act", "Active", 42, s => s.Active.ToString()),
            new ListColumn<DistanceStat>("Total", "Tot", "Total", 42, s => s.Total.ToString()),
        ]));
        this.database = database;
        mWindow = window;
        theEvent = database.GetCurrentEvent();
        ViewOnlyBox.SelectedIndex = 0;
        SortBy.SelectedIndex = 0;
        loaded = true;

        if (theEvent == null || theEvent.Identifier == -1)
        {
            return;
        }

        remoteStatusTimer.Tick += async (_, _) => await UpdateRemoteStatus(refresh: true);
        remoteSeenTimer.Tick += (_, _) => UpdateRemoteSeen(DateTimeOffset.Now);

        // Set up the running clock.
        timer.Tick += Timer_Tick;
        timer.Interval = new TimeSpan(0, 0, 0, 0, 100);

        // The web server's address on the network, so other computers and tablets can reach it, or this computer's own.
        string webAddress = $"http://{LanAddress() ?? "localhost"}:{Network.HttpServer.DefaultPort}";
        WebBlock.Text = webAddress;
        WebButton.NavigateUri = new Uri(webAddress);
        // Check for default IP address to give to our reader boxes for connections
        foreach (NetworkInterface adapter in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (adapter.NetworkInterfaceType != NetworkInterfaceType.Ethernet ||
                adapter.OperationalStatus != OperationalStatus.Up) continue;
            if (adapter.GetIPProperties().GatewayAddresses.FirstOrDefault() == null) continue;
            foreach (UnicastIPAddressInformation ipinfo in adapter.GetIPProperties().UnicastAddresses)
            {
                if (ipinfo.Address.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork) continue;
                Log.D("UI.MainPages.TimingPage", $"IP Address :{ipinfo.Address}");
                Log.D("UI.MainPages.TimingPage", $"IPv4 Mask  :{ipinfo.IPv4Mask}");
                string[] ipParts = ipinfo.Address.ToString().Split('.');
                string[] maskParts = ipinfo.IPv4Mask.ToString().Split('.');
                if (ipParts.Length != 4 || maskParts.Length != 4) continue;
                for (int i = 0; i < 4; i++)
                {
                    int ip, mask;
                    try
                    {
                        ip = Convert.ToInt32(ipParts[i]);
                        mask = Convert.ToInt32(maskParts[i]);
                    }
                    catch
                    {
                        ip = 0;
                        mask = 0;
                    }
                    baseIp[i] = ip & mask;
                }
            }
        }

        // Check for multiple wave times, show an elapsed relative to box if so
        UpdateWaves();

        // Check if we've already started the event.  Show a clock if we have.
        if (theEvent is { StartSeconds: >= 0 })
        {
            StartTime.Text = Constants.Timing.ToTimeOfDay(theEvent.StartSeconds, theEvent.StartMilliseconds);
            UpdateStartTime();
        }

        // Populate the list of readers with connected readers (or at least 4 readers)
        ReadersBox.Items.Clear();
        locations = database.GetTimingLocations(theEvent!.Identifier);
        int locCount = locations.Count;
        if (!theEvent.CommonStartFinish)
        {
            locations.Insert(0, new TimingLocation(Constants.Timing.LOCATION_ANNOUNCER, theEvent.Identifier, "Announcer", 0, 0));
            locations.Insert(0, new TimingLocation(Constants.Timing.LOCATION_FINISH, theEvent.Identifier, "Finish", theEvent.FinishMaxOccurrences, theEvent.FinishIgnoreWithin));
            locations.Insert(0, new TimingLocation(Constants.Timing.LOCATION_START, theEvent.Identifier, "Start", 0, theEvent.StartWindow));
        }
        else
        {
            locations.Insert(0, new TimingLocation(Constants.Timing.LOCATION_ANNOUNCER, theEvent.Identifier, "Announcer", 0, 0));
            locations.Insert(0, new TimingLocation(Constants.Timing.LOCATION_FINISH, theEvent.Identifier, "Start/Finish", theEvent.FinishMaxOccurrences, theEvent.FinishIgnoreWithin));
        }

        LocationBox.Items.Clear();
        if (locCount > 0)
        {
            LocationBox.Items.Add(new ComboBoxItem()
            {
                Content = "All Locations"
            });
            foreach (TimingLocation loc in locations.Where(loc => !loc.Name.Equals("Announcer", StringComparison.OrdinalIgnoreCase)))
            {
                LocationBox.Items.Add(new ComboBoxItem()
                {
                    Content = loc.Name,
                });
            }
            LocationBox.SelectedIndex = 0;
            LocationBox.IsVisible = true;
        }
        else
        {
            LocationBox.IsVisible = false;
        }

        List<TimingSystem> systems = mWindow.GetConnectedSystems();
        // Blank rows are added after sorting, so they're always below the readers.
        systems.Sort(TimingSystem.CompareForList);
        int numSystems = systems.Count;
        string system;
        try
        {
            system = database.GetAppSetting(Settings.DEFAULT_TIMING_SYSTEM)!.Value;
        }
        catch
        {
            Log.D("UI.MainPages.TimingPage", "Error fetching default timing system information.");
            system = Readers.DEFAULT_TIMING_SYSTEM;
        }
        if (numSystems < 3)
        {
            Log.D("UI.MainPages.TimingPage", $"{systems.Count} systems found.");
            for (int i = 0; i < 3 - numSystems; i++)
            {
                systems.Add(new TimingSystem(string.Format(IpFormat, baseIp[0], baseIp[1], baseIp[2], baseIp[3]), system));
            }
        }
        systems.Add(new TimingSystem(string.Format(IpFormat, baseIp[0], baseIp[1], baseIp[2], baseIp[3]), system));
        known = 0;
        foreach (TimingSystem sys in systems)
        {
            ReadersBox.Items.Add(new ReaderPart(this, sys, locations));
            if (sys.IpAddress != string.Format(IpFormat, baseIp[0], baseIp[1], baseIp[2], baseIp[3]))
            {
                known++;
            }
        }
        total = ReadersBox.Items.Count;
        subPage = new TimingResultsPage(this, database);
        TimingFrame.Content = subPage;
        List<DistanceStat> inStats = database.GetDistanceStats(theEvent.Identifier, true);
        StatsListView.ItemsSource = stats;
        stats.Clear();
        foreach (DistanceStat s in inStats)
        {
            stats.Add(s);
        }

        if (Constants.Timing.EVENT_TYPE_TIME == theEvent.EventType)
        {
            DnfButton.Content = "Add Finished";
        }

        UpdateWebServerStatus();
        if (theEvent.ApiId > 0 && theEvent.ApiEventId.Length > 1)
        {
            ApiPanel.IsVisible = true;
        }
        else
        {
            ApiPanel.IsVisible = false;
        }
        if (mWindow.IsApiControllerRunning())
        {
            AutoApiButton.Content = "Stop Uploads";
            ManualApiButton.IsEnabled = false;
        }
        else
        {
            AutoApiButton.Content = "Auto Upload";
            ManualApiButton.IsEnabled = true;
        }

        RemoteReadsController.RemoteStatus rStatus = mWindow.IsRemoteRunning();
        switch (rStatus)
        {
            case RemoteReadsController.RemoteStatus.RUNNING:
                RemoteControllerSwitch.IsChecked = true;
                RemoteErrorsBlock.Text = mWindow.RemoteErrors() > 0 ? mWindow.RemoteErrors().ToString() : "";
                RemoteControllerSwitch.IsEnabled = true;
                break;
            case RemoteReadsController.RemoteStatus.STOPPED:
                RemoteControllerSwitch.IsChecked = false;
                RemoteControllerSwitch.IsEnabled = true;
                RemoteErrorsBlock.Text = "";
                break;
            case RemoteReadsController.RemoteStatus.UNKNOWN:
            default:
                break;
        }

        UpdateDnsButton();
        _ = UpdateRemoteStatus();

        // check if we have a remote api set up
        if (database.GetAllApi().Any(api => api.Type is ApiConstants.CHRONOKEEP_REMOTE_SELF or ApiConstants.CHRONOKEEP_REMOTE))
        {
            RemoteControllerSwitch?.IsVisible = true;
            RemoteReadersButton?.IsVisible = ReaderExpander.IsExpanded;
            remoteApi = true;
        }

        List<ReaderMessage> readerMsgs = GetReaderMessages();
        if (readerMsgs.Count > 0)
        {
            ReaderMessageButton.IsVisible = true;
            int count = readerMsgs.FindAll(x => !x.Notified).Count;
            ReaderMessageButton.Content = count.ToString();
            if (count > 0)
            {
                ReaderMessageButton.Background = (SolidColorBrush?)Resources["AlertColor"] ?? Brush.Parse("Orange");
            }
            else
            {
                ReaderMessageButton.Background = Brush.Parse("LightBlue");
            }
        }
        else
        {
            ReaderMessageButton.IsVisible = false;
            ReaderMessageButton.Content = 0.ToString();
        }
        RecalculateButton.Content = alreadyRecalculating ? "Working..." : "Recalculate";
    }

    public void KeyboardCtrlA() { }

    public void KeyboardCtrlS() { }

    public void KeyboardCtrlZ() { }

    public static void UpdateDatabase() { }

    public void Closing()
    {
        List<TimingSystem> removedSystems = database.GetTimingSystems();
        List<TimingSystem> ourSystems = [];
        foreach (ReaderPart? box in ReadersBox.Items)
        {
            box?.UpdateReader();
            if (box != null && box.Reader.IpAddress != "0.0.0.0" && box.Reader.IpAddress.Length > 7 &&
                box.Reader.IpAddress != string.Format(IpFormat, baseIp[0], baseIp[1], baseIp[2], baseIp[3]))
            {
                ourSystems.Add(box.Reader);
            }
        }
        removedSystems.RemoveAll(ourSystems.Contains);
        foreach (TimingSystem sys in removedSystems)
        {
            database.RemoveTimingSystem(sys);
        }
        foreach (TimingSystem sys in ourSystems)
        {
            // Saved again from scratch, since its address may not be the one it was saved with.
            database.RemoveTimingSystem(sys.SystemIdentifier);
            database.AddTimingSystem(sys);
        }
        timer.Stop();
        remoteStatusTimer.Stop();
        remoteSeenTimer.Stop();
    }

    // Reader changes are only listened for while the page is showing, so a page that's been replaced (or never
    // closed properly) doesn't keep fetching heartbeats.
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        RemoteReadersNotifier.GetRemoteReadersNotifier().Subscribe(this);
        _ = UpdateRemoteStatus();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        RemoteReadersNotifier.GetRemoteReadersNotifier().Unsubscribe(this);
        remoteStatusTimer.Stop();
        remoteSeenTimer.Stop();
    }

    /// <summary>The readers set up to download changed in the Remote Readers window.</summary>
    void IRemoteReadersChangeSubscriber.NotifyRemoteReadersChange() =>
        Dispatcher.UIThread.Post(async () => await UpdateRemoteStatus());

    public void UpdateAlarms()
    {
        if (subPage is AlarmsPage page)
        {
            page.UpdateEnabled();
        }
    }

    public void UpdateView()
    {
        Log.D("UI.MainPages.TimingPage", "Updating timing information.");
        if (theEvent == null || theEvent.Identifier == -1)
        {
            // Something went wrong and this shouldn't be visible.
            return;
        }
        // A start time that's still being typed is left alone until they're done.
        if (timerStarted && !StartTime.IsKeyboardFocusWithin)
        {
            UpdateStartTime();
        }
        // The Wave Times window changes these while this page is open.
        UpdateWaves();

        // Update locations in the list of readers (and reader status)
        total = ReadersBox.Items.Count; known = 0;
        foreach (ReaderPart? read in ReadersBox.Items.Cast<ReaderPart?>())
        {
            read!.UpdateStatus();
            if (read.Reader.Status == SYSTEM_STATUS.DISCONNECTED)
            {
                if (timeWindow != null && timeWindow.IsTimingSystem(read.Reader))
                {
                    timeWindow.Close();
                    timeWindow = null;
                }
                if (rewindWindow != null && rewindWindow.IsTimingSystem(read.Reader))
                {
                    rewindWindow.Close();
                    rewindWindow = null;
                }
            }
            if (read.Reader.IpAddress != string.Format(IpFormat, baseIp[0], baseIp[1], baseIp[2], baseIp[3]))
            {
                known++;
            }
        }

        if (total < 4 || known >= total)
        {
            string system;
            try
            {
                system = database.GetAppSetting(Settings.DEFAULT_TIMING_SYSTEM)!.Value;
            }
            catch
            {
                Log.D("UI.MainPages.TimingPage", "Error fetching default timing system information.");
                system = Readers.DEFAULT_TIMING_SYSTEM;
            }
            for (int i = total; i < 3; i++)
            {
                ReadersBox.Items.Add(new ReaderPart(
                    this,
                    new TimingSystem(string.Format(IpFormat, baseIp[0], baseIp[1], baseIp[2], baseIp[3]),
                        system),
                        locations!));
            }
            ReadersBox.Items.Add(new ReaderPart(
                this,
                new TimingSystem(string.Format(IpFormat, baseIp[0], baseIp[1], baseIp[2], baseIp[3]),
                    system),
                    locations!));
        }
        List<DistanceStat> inStats = database.GetDistanceStats(theEvent.Identifier, CondenseSwitch.IsChecked == false);
        stats.Clear();
        foreach (DistanceStat s in inStats)
        {
            stats.Add(s);
        }
        UpdateWebServerStatus();
        if (theEvent.ApiId > 0 && theEvent.ApiEventId.Length > 1)
        {
            ApiPanel.IsVisible = true;
        }
        else
        {
            ApiPanel.IsVisible = false;
        }
        if (mWindow.IsApiControllerRunning())
        {
            AutoApiButton.Content = mWindow.ApiErrors() > 0 ? $"Stop Uploads ({mWindow.ApiErrors()})" : "Stop Uploads";
            ManualApiButton.IsEnabled = false;
        }
        else
        {
            AutoApiButton.Content = "Auto Upload";
            ManualApiButton.IsEnabled = true;
        }

        RemoteReadsController.RemoteStatus rStatus = mWindow.IsRemoteRunning();
        switch (rStatus)
        {
            case RemoteReadsController.RemoteStatus.RUNNING:
                RemoteControllerSwitch.IsChecked = true;
                RemoteControllerSwitch.IsEnabled = true;
                RemoteErrorsBlock.Text = mWindow.RemoteErrors() > 0 ? mWindow.RemoteErrors().ToString() : "";
                break;
            case RemoteReadsController.RemoteStatus.STOPPED:
                RemoteControllerSwitch.IsChecked = false;
                RemoteControllerSwitch.IsEnabled = true;
                RemoteErrorsBlock.Text = "";
                break;
        }

        UpdateDnsButton();
        _ = UpdateRemoteStatus();

        List<ReaderMessage> readerMsgs = GetReaderMessages();
        if (readerMsgs.Count > 0)
        {
            ReaderMessageButton.IsVisible = true;
            int count = readerMsgs.FindAll(x => !x.Notified).Count;
            ReaderMessageButton.Content = count.ToString();
            if (count > 0)
            {
                ReaderMessageButton.Background = (SolidColorBrush?)Resources["AlertColor"] ?? Brush.Parse("Orange");
            }
            else
            {
                ReaderMessageButton.Background = Brush.Parse("LightBlue");
            }
        }
        else
        {
            ReaderMessageButton.IsVisible = false;
            ReaderMessageButton.Content = 0.ToString();
        }
        UpdateSubView();
        RecalculateButton.Content = alreadyRecalculating ? "Working..." : "Recalculate";
    }

    /// <summary>
    /// Gets when each wave starts, for the clock, and fills in the box that picks which wave the clock is for.
    /// </summary>
    private void UpdateWaves()
    {
        waves.Clear();
        waveTimes.Clear();
        List<TimeRelativeWave> choices =
        [
            new TimeRelativeWave
            {
                Name = "Start Time",
                Wave = -1
            }
        ];
        foreach (Distance div in database.GetDistances(theEvent!.Identifier))
        {
            choices.Add(new TimeRelativeWave
            {
                Name = $"{div.Name} (Wave {div.Wave})",
                Wave = div.Wave
            });
            waveTimes[div.Wave] = (div.StartOffsetSeconds, div.StartOffsetMilliseconds);
            waves.Add(div.Wave);
        }
        // Only fill the box when the choices are different, or it would close while someone is picking from it.
        if (!choices.Select(x => (x.Name, x.Wave)).SequenceEqual(relativeToWaveList.Select(x => (x.Name, x.Wave))))
        {
            string selected = (ElapsedRelativeToBox.SelectedItem as TimeRelativeWave)?.Name ?? "";
            relativeToWaveList = choices;
            ElapsedRelativeToBox.ItemsSource = relativeToWaveList;
            // Keep the wave that was picked. It goes back to the start time if that wave is gone.
            ElapsedRelativeToBox.SelectedIndex = Math.Max(0, choices.FindIndex(x => x.Name == selected));
        }
        if (timerStarted)
        {
            ElapsedRelativeToBox.IsVisible = waves.Count > 1;
        }
    }

    public void UpdateSubView()
    {
        Log.D("UI.MainPages.TimingPage", "Updating sub view.");
        cts?.Cancel();
        cts = new CancellationTokenSource();
        try
        {
            subPage!.CancelableUpdateView(cts.Token);
            cts = null;
        }
        catch
        {
            Log.D("UI.MainPages.TimingPage", "Update cancelled.");
        }
    }

    public void DatasetChanged()
    {
        mWindow.NotifyTimingWorker();
    }

    /// <summary>
    /// This computer's IPv4 address on a network with a gateway, wired first, then Wi-Fi; null if it isn't on one.
    /// </summary>
    private static string? LanAddress()
    {
        return NetworkInterface.GetAllNetworkInterfaces()
            .Where(adapter => adapter.OperationalStatus == OperationalStatus.Up
                && adapter.NetworkInterfaceType is NetworkInterfaceType.Ethernet or NetworkInterfaceType.Wireless80211
                && adapter.GetIPProperties().GatewayAddresses.Count > 0)
            .OrderBy(adapter => adapter.NetworkInterfaceType == NetworkInterfaceType.Ethernet ? 0 : 1)
            .SelectMany(adapter => adapter.GetIPProperties().UnicastAddresses)
            .Select(ipinfo => ipinfo.Address)
            .FirstOrDefault(address => address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)
            ?.ToString();
    }

    private void Timer_Tick(object? sender, EventArgs e)
    {
        long unixElapsed = (RaceClock.Now.Ticks / TimeSpan.TicksPerMillisecond) - (startTime.Ticks / TimeSpan.TicksPerMillisecond);
        if (waveTimes.TryGetValue(selectedWave, out (long seconds, int milliseconds) value))
        {
            unixElapsed -= value.seconds * 1000;
            unixElapsed -= value.milliseconds;
        }
        ElapsedTime.Text = Constants.Timing.SecondsToTime(Math.Abs(unixElapsed / 1000));
    }

    /// <summary>
    /// Shows the Remote Status expander while reads are being downloaded automatically from a Chronokeep Remote, with
    /// the latest heartbeat of each reader set up to download. Heartbeats are only fetched while it shows: when the
    /// readers change, and every <see cref="RemoteStatusRefresh"/> (or when <paramref name="refresh"/> is set).
    /// </summary>
    internal async Task UpdateRemoteStatus(bool refresh = false)
    {
        if (theEvent == null || theEvent.Identifier < 0)
        {
            return;
        }
        if (TopLevel.GetTopLevel(this) == null)
        {
            remoteStatusTimer.Stop();
            remoteSeenTimer.Stop();
            return;
        }
        RemoteReadsController.RemoteStatus status = mWindow.IsRemoteRunning();
        if (status == RemoteReadsController.RemoteStatus.UNKNOWN)
        {
            // Couldn't tell right now; leave it as it is until the next check.
            return;
        }
        List<RemoteReader> readers = status == RemoteReadsController.RemoteStatus.RUNNING
            ? database.GetRemoteReaders(theEvent.Identifier)
            : [];
        if (readers.Count == 0)
        {
            remoteStatusTimer.Stop();
            remoteSeenTimer.Stop();
            RemoteStatusExpander.IsVisible = false;
            RemoteStatusList.Children.Clear();
            remoteStatusReaders = "";
            return;
        }
        RemoteStatusExpander.IsVisible = true;
        if (!remoteStatusTimer.IsEnabled)
        {
            remoteStatusTimer.Start();
        }
        if (!remoteSeenTimer.IsEnabled)
        {
            remoteSeenTimer.Start();
        }
        string readerKey = string.Join("\n", readers.Select(r => $"{r.ApiiDentifier}:{r.Name}").Order());
        if ((!refresh && readerKey == remoteStatusReaders) || fetchingRemoteStatus)
        {
            return;
        }
        fetchingRemoteStatus = true;
        try
        {
            List<RemoteReaderStatus> rows = await FetchRemoteStatus(readers);
            // The remote download may have stopped while fetching.
            if (!RemoteStatusExpander.IsVisible)
            {
                return;
            }
            RemoteStatusList.Children.Clear();
            RemoteStatusList.Children.AddRange(rows);
            remoteStatusReaders = readerKey;
        }
        catch (Exception ex)
        {
            Log.E("UI.MainPages.TimingPage", $"Error updating remote status: {ex.Message}");
        }
        finally
        {
            fetchingRemoteStatus = false;
        }
    }

    /// <summary>Counts each reader's "last seen" in the Remote Status expander up to <paramref name="now"/>.</summary>
    internal void UpdateRemoteSeen(DateTimeOffset now)
    {
        foreach (RemoteReaderStatus row in RemoteStatusList.Children.OfType<RemoteReaderStatus>())
        {
            row.UpdateSeen(now);
        }
    }

    /// <summary>Gets the latest heartbeats from each remote API with readers set up, one request per API.</summary>
    private async Task<List<RemoteReaderStatus>> FetchRemoteStatus(List<RemoteReader> readers)
    {
        Dictionary<int, ApiObject> apis = database.GetAllApi().ToDictionary(a => a.Identifier);
        List<RemoteReaderStatus> rows = [];
        DateTimeOffset now = DateTimeOffset.Now;
        foreach (IGrouping<int, RemoteReader> group in readers.GroupBy(r => r.ApiiDentifier))
        {
            if (!apis.TryGetValue(group.Key, out ApiObject? api))
            {
                continue;
            }
            Dictionary<string, ReaderHeartbeat>? beats = null;
            try
            {
                GetHeartbeatsResponse response = await RemoteHandlers.GetHeartbeats(api);
                beats = [];
                foreach (ReaderHeartbeat beat in response.Heartbeats ?? [])
                {
                    beats[beat.ReaderName] = beat;
                }
            }
            catch (ApiException ex)
            {
                Log.D("UI.MainPages.TimingPage", $"Unable to get heartbeats from {api.Nickname}: {ex.Message}");
            }
            foreach (RemoteReader reader in group)
            {
                ReaderStatus status = beats == null
                    ? HeartbeatStatus.Unreachable(api.Nickname)
                    : HeartbeatStatus.Describe(reader.Name, beats.GetValueOrDefault(reader.Name));
                rows.Add(new RemoteReaderStatus(reader.Name, status, now));
            }
        }
        return [.. rows.OrderBy(r => r.ReaderName, StringComparer.OrdinalIgnoreCase)];
    }

    public void NotifyTimingWorker()
    {
        mWindow.NotifyTimingWorker();
    }

    private void StartTimeChanged()
    {
        if (!UpdateStartTime()) return;
        long oldStartSeconds = theEvent!.StartSeconds;
        int oldStartMilliseconds = theEvent.StartMilliseconds;
        theEvent.StartSeconds = (startTime.Hour * 3600) + (startTime.Minute * 60) + startTime.Second;
        theEvent.StartMilliseconds = startTime.Millisecond;
        if (oldStartSeconds == theEvent.StartSeconds && oldStartMilliseconds == theEvent.StartMilliseconds) return;
        database.UpdateEvent(theEvent);
        database.UpdateStart(); // This is a MemStore specific database call that updates the Start value for ChipReads.
        database.ResetTimingResultsEvent(theEvent.Identifier);
        UpdateView();
        mWindow.NetworkClearResults();
        mWindow.NotifyTimingWorker();
    }

    /// <summary>
    /// Reads the start time typed in the box and starts the clock. Returns false, and puts back the start
    /// time that was saved, if what was typed isn't a time of day (such as 25:00:00.000).
    /// </summary>
    private bool UpdateStartTime()
    {
        string startTimeValue = StartTime.Text!.Replace('_', '0');
        if (!DateTime.TryParseExact(startTimeValue, "HH:mm:ss.fff", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime timeOfDay))
        {
            Log.D("UI.MainPages.TimingPage", $"Start time {startTimeValue} isn't a time of day.");
            StartTime.Text = theEvent is { StartSeconds: >= 0 } ? Constants.Timing.ToTimeOfDay(theEvent.StartSeconds, theEvent.StartMilliseconds) : "";
            DialogBox.AsyncShow("The start time isn't a valid time of day.");
            return false;
        }
        if (!timerStarted)
        {
            timerStarted = true;
            timer.Start();
        }
        StartRace.IsEnabled = false;
        ElapsedRelativeToBox.IsEnabled = true;
        ElapsedRelativeToBox.IsVisible = waves.Count > 1;
        StartTime.Text = startTimeValue;
        startTime = EventDates.Parse(theEvent!.Date).Add(timeOfDay.TimeOfDay);
        Log.D("UI.MainPages.TimingPage", $"Start time is {startTime:yyyy-MM-dd HH:mm:ss.fff}");
        return true;
    }

    public void NewMessage()
    {
        timeWindow?.UpdateTime();
    }

    public void OpenTimeWindow(TimingSystem system)
    {
        Log.D("UI.MainPages.TimingPage", "Opening Set Time Window.");
        timeWindow = new SetTimeWindow(this, system);
        timeWindow.ShowDialog((Window)mWindow);
    }

    public void CloseTimeWindow()
    {
        timeWindow = null;
    }

    public void OpenRewindWindow(TimingSystem system)
    {
        Log.D("UI.MainPages.TimingPage", "Opening Rewind Window.");
        rewindWindow = new RewindWindow(system, this);
        rewindWindow.ShowDialog((Window)mWindow);
    }

    public void CloseRewindWindow()
    {
        rewindWindow = null;
    }

    public void SetAllTimingSystemsToTime(DateTime time, bool now)
    {
        List<TimingSystem> systems = mWindow.GetConnectedSystems();
        foreach (TimingSystem sys in systems)
        {
            try
            {
                if (sys.Status != SYSTEM_STATUS.CONNECTED) continue;
                sys.SystemInterface?.SetTime(now ? DateTime.Now : time);
            }
            catch (Exception e)
            {
                Log.E("TimingPage", $"Error setting time on timing system via set all. {e.Message}");
            }
        }
    }

    public void RemoveSystem(TimingSystem sys)
    {
        database.RemoveTimingSystem(sys.SystemIdentifier);
        ReaderPart? removed = ReadersBox.Items.Cast<ReaderPart?>().FirstOrDefault(box => box!.Reader.SystemIdentifier == sys.SystemIdentifier && sys.Saved());
        ReadersBox.Items.Remove(removed);
        UpdateView();
    }

    public bool ConnectSystem(TimingSystem sys)
    {
        mWindow.ConnectTimingSystem(sys);
        return sys.Status != SYSTEM_STATUS.DISCONNECTED;
    }

    public bool DisconnectSystem(TimingSystem sys)
    {
        mWindow.DisconnectTimingSystem(sys);
        return sys.Status == SYSTEM_STATUS.DISCONNECTED;
    }

    public void LoadMainDisplay()
    {
        Log.D("UI.MainPages.TimingPage", "Going back to main display.");
        subPage = new TimingResultsPage(this, database);
        TimingFrame.Content = subPage;
    }

    public PeopleType GetPeopleType()
    {
        if (ViewOnlyBox.SelectedItem == null) return PeopleType.KNOWN;
        return ((ComboBoxItem)ViewOnlyBox.SelectedItem!).Content switch
        {
            "Show All" => PeopleType.ALL,
            "Show Only Starts" => PeopleType.STARTS,
            "Show Only Finishes" => PeopleType.FINISHES,
            "Show Only Unknown" => PeopleType.UNKNOWN,
            "Show Only Unknown Finishes" => PeopleType.UNKNOWN_FINISHES,
            "Show Only Unknown Starts" => PeopleType.UNKNOWN_STARTS,
            _ => PeopleType.KNOWN
        };
    }

    public SortType GetSortType()
    {
        if (SortBy.SelectedItem == null) return SortType.SYSTIME;
        return ((ComboBoxItem)SortBy.SelectedItem).Content switch
        {
            "Clock Time" => SortType.GUNTIME,
            "Bib" => SortType.BIB,
            "Distance" => SortType.DISTANCE,
            "Age Group" => SortType.AGEGROUP,
            "Gender" => SortType.GENDER,
            "Place" => SortType.PLACE,
            _ => SortType.SYSTIME
        };
    }

    public string GetSearchValue()
    {
        return SearchBox?.Text == null ? "" : SearchBox.Text.Trim();
    }

    public string GetLocation()
    {
        if (LocationBox.SelectedItem == null) return "";
        ComboBoxItem locItem = (ComboBoxItem)LocationBox.SelectedItem;
        return locItem.Content!.ToString()!;
    }

    /// <summary>A manual upload is running; the button shows its progress instead of a fixed label.</summary>
    private volatile bool manualUploading;

    private async void UploadResults()
    {
        try
        {
            // Get API to upload. Without a linked results API there is nothing to upload to.
            if (theEvent!.ApiId < 0 || theEvent.ApiEventId.Length < 1 || database.GetApi(theEvent.ApiId) is not ApiObject api)
            {
                return;
            }
            string[] eventIds = theEvent.ApiEventId.Split(',');
            if (eventIds.Length != 2)
            {
                return;
            }
            // Take down what's no longer a result first. Everything then goes up again.
            if (ApiController.GetUploadable(3000))
            {
                Event uploadEvent = theEvent;
                await Task.Run(() => Rescore.ClearOutOfDate(uploadEvent, api, eventIds, database));
            }
            // Get results to upload.
            List<TimeResult> results = database.GetNonUploadedResults(theEvent.Identifier);
            // Leave out results that are still waiting for a place.
            results.RemoveAll(x => !ApiController.IsReady(x));
            if (results.Count < 1)
            {
                Log.D("UI.MainPages.TimingPage", "Nothing to upload.");
                return;
            }
            // Upload results
            Log.D("UI.MainPages.TimingPage", $"Results count: {results.Count}");
            if (ApiController.GetUploadable(3000))
            {
                // Show how far along it is on the button, such as "250 / 1000".
                int count = results.Count;
                await ApiController.UploadResults(results, api, eventIds, database, null, null, theEvent,
                    done => Avalonia.Threading.Dispatcher.UIThread.Post(() => ManualApiButton.Content = $"{done} / {count}"));
            }
        }
        catch (Exception)
        {
            Log.D("UI.MainPages.TimingPage", "Error uploading results.");
        }
        finally
        {
            // Every way out, including errors and an unlinked event, puts the button back so it can be used again.
            manualUploading = false;
            Avalonia.Threading.Dispatcher.UIThread.Post(() => ManualApiButton.Content = "Manual Upload");
        }
    }

    private void UpdateDnsButton()
    {
        DnsMode.Content = mWindow.InDidNotStartMode() ? "Stop DNS Mode" : "Start DNS Mode";
    }

    public void SetReaders(string[] readers, bool visible)
    {
        ReaderSelectionBox.IsVisible = visible;
        if (ReaderSelectionBox.Items.Cast<string>().SequenceEqual(readers)) return;
        // The reader picked stays picked, and filling the box isn't picking one.
        string picked = GetReader();
        settingReaders = true;
        try
        {
            ReaderSelectionBox.Items.Clear();
            foreach (string reader in readers)
            {
                ReaderSelectionBox.Items.Add(reader);
            }
            ReaderSelectionBox.SelectedIndex = Math.Max(0, Array.IndexOf(readers, picked));
        }
        finally
        {
            settingReaders = false;
        }
    }

    public string GetReader()
    {
        return ReaderSelectionBox.SelectedItem != null ? ReaderSelectionBox.SelectedItem.ToString()! : "";
    }

    private void ElapsedRelativeToBox_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        Log.E("UI.MainPages.TimingPage", "ElapsedRelativeToBox selection changed.");
        selectedWave = -1;
        if (ElapsedRelativeToBox.SelectedIndex >= 0 && ElapsedRelativeToBox.SelectedItem is TimeRelativeWave wave)
        {
            selectedWave = wave.Wave;
        }
    }

    private void StartTimeKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Return) return;
        if (e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            Log.D("UI.MainPages.TimingPage", "User wants to reset start time value.");
            // -1 is an event that hasn't started, 0 is one that started at midnight.
            theEvent!.StartSeconds = -1;
            theEvent!.StartMilliseconds = 0;
            if (timerStarted)
            {
                timerStarted = false;
                timer.Stop();
            }
            database.UpdateEvent(theEvent);
            database.UpdateStart();
            database.ResetTimingResultsEvent(theEvent.Identifier);
            mWindow.NetworkClearResults();
            mWindow.NotifyTimingWorker();
            StartTime.Text = "";
            ElapsedTime.Text = "00:00:00";
            StartRace.IsEnabled = true;
            ElapsedRelativeToBox.IsEnabled = false;
            ElapsedRelativeToBox.IsVisible = false;
            return;
        }
        Log.D("UI.MainPages.TimingPage", "Start Time Box return key found.");
        // Save the start like leaving the box does, not just start the clock on screen.
        StartTimeChanged();
    }

    private async void StartRaceClick(object? sender, RoutedEventArgs e)
    {
        Log.D("UI.MainPages.TimingPage", "Starting race.");
        StartTime.Text = DateTime.Now.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture);
        StartRace.IsEnabled = false;
        ElapsedRelativeToBox.IsEnabled = true;
        ElapsedRelativeToBox.IsVisible = waves.Count > 1;
        // The clocks need to start as fast as possible, so they're all started at once, and the start is saved
        // without waiting on them. One that can't be reached takes a while to give up.
        List<Task> starting = [.. database.GetClocks().Where(clock => clock.Enabled).Select(StartClock)];
        StartTimeChanged();
        await Task.WhenAll(starting);
    }

    private static async Task StartClock(Chronoclock clock)
    {
        try
        {
            _ = await clock.StartCountUp();
        }
        catch
        {
            // It does not matter if the call fails (the clock is probably not connected to the same network)
            Log.D("UI.MainPages.TimingPage", "Error starting Count Up.");
        }
    }

    private void OpenClock_Click(object? sender, RoutedEventArgs e)
    {
        ClockControl clockWindow = ClockControl.CreateWindow(mWindow, database);
        mWindow.AddWindow(clockWindow);
        clockWindow.Show();
    }

    private void ChangeWaves(object? sender, RoutedEventArgs e)
    {
        Log.D("UI.MainPages.TimingPage", "Set Wave Times clicked.");
        WaveWindow waveWin = new(mWindow, database);
        mWindow.AddWindow(waveWin);
        waveWin.ShowDialog((Window)mWindow);
    }

    private void AlarmButton_Click(object? sender, RoutedEventArgs e)
    {
        Log.D("UI.MainPages.TimingPage", "Alarms selected.");
        subPage = new AlarmsPage(this, database);
        TimingFrame.Content = subPage;
    }

    private void AddDNF_Click(object? sender, RoutedEventArgs e)
    {
        Log.D("UI.MainPages.TimingPage", "Add DNF Entry clicked.");
        if (ManualEntryWindow.NewWindow(mWindow, database) is not { } manualEntryWindow) return;
        mWindow.AddWindow(manualEntryWindow);
        manualEntryWindow.ShowDialog((Window)mWindow);
    }

    private void ManualEntry(object? sender, RoutedEventArgs e)
    {
        Log.D("UI.MainPages.TimingPage", "Manual Entry selected.");
        ManualEntryWindow manualEntryWindow = ManualEntryWindow.NewWindow(mWindow, database, locations!);
        mWindow.AddWindow(manualEntryWindow);
        manualEntryWindow.ShowDialog((Window)mWindow);
    }

    private async void LoadLog(object? sender, RoutedEventArgs e)
    {
        try
        {
            Log.D("UI.MainPages.TimingPage", "Loading from log.");
            TopLevel? topLevel = TopLevel.GetTopLevel(this);
            if (topLevel == null) return;
            IStorageFolder? startingFolder;
            try
            {
                startingFolder = await topLevel.StorageProvider.TryGetFolderFromPathAsync(new Uri(database.GetAppSetting(Settings.DEFAULT_EXPORT_DIR)!.Value));
            }
            catch
            {
                startingFolder = null;
            }
            IReadOnlyList<IStorageFile> files = await topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                FileTypeFilter = [Utils.LogType, FilePickerFileTypes.All],
                AllowMultiple = false,
                SuggestedStartLocation = startingFolder,
            });
            if (files.Count <= 0) return;
            try
            {
                LogImporter importer = new(files[0].TryGetLocalPath()!);
                await Task.Run(importer.FindType);
                ImportLogWindow logWindow = ImportLogWindow.NewWindow(mWindow, importer, database);
                mWindow.AddWindow(logWindow);
                await logWindow.ShowDialog((Window)mWindow);
            }
            catch (Exception ex)
            {
                Log.E("UI.MainPages.TimingPage", "Something went wrong when trying to read the CSV file.");
                Log.E("UI.MainPages.TimingPage", ex.StackTrace!);
                DialogBox.AsyncShow("Unable to read the log.");
            }
        }
        catch (Exception)
        {
            Log.D("UI.MainPages.TimingPage", "Error loading logs.");
        }
    }

    private async void SaveLog(object? sender, RoutedEventArgs e)
    {
        try
        {
            Log.D("UI.MainPages.TimingPage", "Save Log clicked.");
            List<ChipRead> chipReads = database.GetChipReads(theEvent!.Identifier);
            if (chipReads.Count < 1)
            {
                DialogBox.AsyncShow("There aren't any reads to save.");
                return;
            }
            TopLevel? topLevel = TopLevel.GetTopLevel(this);
            if (topLevel == null) return;
            IStorageFolder? startingFolder;
            try
            {
                startingFolder = await topLevel.StorageProvider.TryGetFolderFromPathAsync(new Uri(database.GetAppSetting(Settings.DEFAULT_EXPORT_DIR)!.Value));
            }
            catch
            {
                startingFolder = null;
            }
            IStorageFile? file = await topLevel.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                FileTypeChoices = [Utils.CsvType],
                SuggestedFileName = $"{theEvent!.YearCode} {theEvent.Name} Log.csv",
                SuggestedStartLocation = startingFolder,
            });
            if (file is null) return;
            Dictionary<string, List<ChipRead>> locationReadDict = [];
            string[] headers =
            [
                "status",
                "chip_number",
                "seconds",
                "milliseconds",
                "time_seconds",
                "time_milliseconds",
                "antenna",
                "reader",
                "box",
                "log_index",
                "rssi",
                "is_rewind",
                "reader_time",
                "start_time",
                "read_bib",
                "type"
            ];
            foreach (ChipRead read in chipReads)
            {
                if (!locationReadDict.TryGetValue(read.LocationName, out List<ChipRead>? locChipReads))
                {
                    locChipReads = [];
                    locationReadDict[read.LocationName] = locChipReads;
                }

                locChipReads.Add(read);
            }
            if (locationReadDict.Keys.Count == 1)
            {
                List<object[]> data = [];
                data.AddRange(chipReads.Select(read => (object[])[read.Status, read.ChipNumber, read.Seconds, read.Milliseconds, read.TimeSeconds, read.TimeMilliseconds, read.Antenna, read.Reader, read.Box, read.LogId, read.Rssi, read.IsRewind, read.ReaderTime, read.StartTime, read.ReadBib, read.Type]));
                CsvExporter exporter = new();
                exporter.SetData(headers, data);
                exporter.ExportData(file.TryGetLocalPath()!);
            }
            // Multiple locations, save each individually.
            else
            {
                HashSet<string> used = [];
                foreach (string key in locationReadDict.Keys)
                {
                    List<object[]> data = [];
                    data.AddRange(locationReadDict[key].Select(read => (object[])[read.Status, read.ChipNumber, read.Seconds, read.Milliseconds, read.TimeSeconds, read.TimeMilliseconds, read.Antenna, read.Reader, read.Box, read.LogId, read.Rssi, read.IsRewind, read.ReaderTime, read.StartTime, read.ReadBib, read.Type]));
                    CsvExporter exporter = new();
                    exporter.SetData(headers, data);
                    string outFileName = LocationLogPath(file.TryGetLocalPath()!, key, used);
                    Log.D("UI.MainPages.TimingPage", $"Saving file to: {outFileName}");
                    exporter.ExportData(outFileName);
                }
            }
            DialogBox.AsyncShow("File saved.");
        }
        catch (Exception)
        {
            Log.D("UI.MainPages.TimingPage", "Error saving log.");
            DialogBox.AsyncShow("Unable to save the log.");
        }
    }

    /// <summary>
    /// Where a location's chip reads are saved when a log has more than one location.
    /// </summary>
    /// <param name="chosenPath">The file picked in the save window.</param>
    /// <param name="locationName">The location the reads are from.</param>
    /// <param name="used">The names already given to this log's other locations. The one returned is added.</param>
    /// <returns>A file in the same folder with the location's name added to the front of the file's name.</returns>
    internal static string LocationLogPath(string chosenPath, string locationName, HashSet<string> used)
    {
        // A name can't start with a period, which would hide the file.
        string name = FileSaveRegex().Replace(locationName.ToLowerInvariant(), "").TrimStart('.');
        if (name.Length < 1) name = "location";
        string location = name;
        for (int i = 2; !used.Add(location); i++)
        {
            location = $"{name}-{i}";
        }
        return Path.Combine(Path.GetDirectoryName(chosenPath) ?? "", $"{location}-{Path.GetFileName(chosenPath)}");
    }

    private void SearchBox_TextChanged(object? sender, TextChangedEventArgs e)
    {
        Log.D("UI.MainPages.TimingPage", "Search box text has changed");
        cts?.Cancel();
        cts = null;
        cts = new CancellationTokenSource();
        try
        {
            subPage!.Search(cts.Token);
            cts = null;
        }
        catch
        {
            Log.D("UI.MainPages.TimingPage", "Update cancelled.");
        }
    }

    private void ViewOnlyBox_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (!loaded) { return; }
        if (subPage == null)
        {
            return;
        }
        cts = null;
        cts = new CancellationTokenSource();
        try
        {
            subPage!.Search(cts.Token);
            cts = null;
        }
        catch
        {
            Log.D("UI.MainPages.TimingPage", "Update cancelled.");
        }
    }

    private void ReaderSelectionBox_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (!loaded || settingReaders) { return; }
        cts = null;
        cts = new CancellationTokenSource();
        try
        {
            subPage!.Search(cts.Token);
            cts = null;
        }
        catch
        {
            Log.D("UI.MainPages.TimingPage", "Update cancelled.");
        }
    }

    private void LocationBox_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (!loaded) { return; }
        if (subPage == null)
        {
            return;
        }
        cts = null;
        cts = new CancellationTokenSource();
        try
        {
            subPage!.Search(cts.Token);
            cts = null;
        }
        catch
        {
            Log.D("UI.MainPages.TimingPage", "Update cancelled.");
        }
    }

    private void SortBy_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (!loaded) { return; }
        cts = null;
        cts = new CancellationTokenSource();
        try
        {
            subPage!.Search(cts.Token);
            cts = null;
        }
        catch
        {
            Log.D("UI.MainPages.TimingPage", "Update cancelled.");
        }
    }

    private void StatsListView_MouseDoubleClick(object? sender, TappedEventArgs e)
    {
        if (StatsListView.SelectedItem is not DistanceStat selected)
        {
            return;
        }
        Log.D("UI.MainPages.TimingPage", $"Stats double clicked. Distance is {selected.DistanceName}");
        subPage = new DistanceStatsPage(this, mWindow, database, selected.DistanceId, selected.DistanceName, CondenseSwitch.IsChecked == false);
        TimingFrame.Content = subPage;
    }

    /// <summary>Lets results be uploaded again after recalculating.</summary>
    private static Task AllowUploads() => Task.Run(() =>
    {
        int counter = 0;
        while (!ApiController.SetUploadableTrue(UploadTimer))
        {
            counter++;
            if (counter > 5)
            {
                break;
            }
        }
    });

    private async void Recalculate_Click(object? sender, RoutedEventArgs e)
    {
        // Whether uploads are stopped and haven't been allowed again yet.
        bool stopped = false;
        try
        {
            Log.D("UI.MainPages.TimingPage", "Recalculate results clicked.");
            if ((string)RecalculateButton.Content! == "Working..." || alreadyRecalculating)
            {
                return;
            }
            RecalculateButton.Content = "Working...";
            alreadyRecalculating = true;
            if (ApiController.SetUploadableFalse(UploadTimer))
            {
                stopped = true;
                bool canRecalculate = await Task.Run(() =>
                {
                    int counter = 0;
                    while (true)
                    {
                        if (counter > 5)
                        {
                            return false;
                        }
                        if (!ApiController.IsUploading())
                        {
                            return true;
                        }
                        counter++;
                        //Log.D("UI.MainPages.TimingPage", $"APIController is uploading. Sleeping for 1 second. Counter is {counter.ToString()}");
                        Thread.Sleep(1000);
                    }
                });
                if (!canRecalculate)
                {
                    stopped = false;
                    await AllowUploads();
                    RecalculateButton.Content = "Recalculate";
                    alreadyRecalculating = false;
                    DialogBox.AsyncShow("Unable to recalculate results.");
                    return;
                }
            }
            else
            {
                RecalculateButton.Content = "Recalculate";
                alreadyRecalculating = false;
                return;
            }
            ApiObject? api = null;
            try
            {
                api = database.GetApi(theEvent!.ApiId);
                Log.D("UI.MainPages.TimingPage", "API found.");
            }
            catch
            {
                Log.D("UI.MainPages.TimingPage", "Error getting API while recalculating.");
            }
            // Get the event id values. Exit if not valid.
            string[] eventIds = theEvent!.ApiEventId.Split(',');
            bool cleared = false;
            Log.D("UI.MainPages.TimingPage", $"Event Id's found: {eventIds.Length} API is null? {api == null}");
            if (eventIds.Length == 2 && api != null)
            {
                try
                {
                    Log.D("UI.MainPages.TimingPage", "Deleting results from API.");
                    if (theEvent.UploadSpecific)
                    {
                        foreach (Distance d in database.GetDistances(theEvent.Identifier).Where(d => d is { Upload: true, LinkedDistance: Constants.Timing.DISTANCE_NO_LINKED_ID }))
                        {
                            await ApiController.DeleteResults(api, eventIds[0], eventIds[1], d.Name);
                        }
                    }
                    else
                    {
                        await ApiController.DeleteResults(api, eventIds[0], eventIds[1], null);
                    }
                    cleared = true;
                }
                catch (ApiException ex)
                {

                    DialogBox.AsyncShow(ex.Message);
                }
            }
            // We do this because we want to ensure we've reset all the results before we allow
            // the auto uploader to start uploading any more results so we don't upload
            // old results over our brand-new results.
            database.ResetTimingResultsEvent(theEvent.Identifier);
            if (cleared) Rescore.WebsiteCleared(theEvent.Identifier);
            stopped = false;
            await AllowUploads();
            RecalculateButton.Content = "Recalculate";
            alreadyRecalculating = false;
            UpdateSubView();
            mWindow.NetworkClearResults();
            mWindow.NotifyTimingWorker();
        }
        catch (Exception)
        {
            Log.D("UI.MainPages.TimingPage", "Error recalculating.");
            if (stopped) await AllowUploads();
            RecalculateButton.Content = "Recalculate";
            alreadyRecalculating = false;
            DialogBox.AsyncShow("Unable to recalculate results.");
        }
    }

    private void AutoAPI_Click(object? sender, RoutedEventArgs e)
    {
        Log.D("UI.MainPages.TimingPage", "Auto API clicked.");
        if ((string)AutoApiButton.Content! == "Auto Upload")
        {
            AutoApiButton.Content = "Starting...";
            mWindow.StartApiController();
        }
        else
        {
            AutoApiButton.Content = "Stopping...";
            mWindow.StopApiController();
        }
    }

    private async void ManualAPI_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            Log.D("UI.MainPages.TimingPage", "Manual API clicked.");
            if (!manualUploading)
            {
                Log.D("UI.MainPages.TimingPage", "Uploading data.");
                manualUploading = true;
                ManualApiButton.Content = "Uploading";
                await Task.Run(UploadResults);
                return;
            }
            Log.D("UI.MainPages.TimingPage", "Already uploading.");
        }
        catch (Exception)
        {
            Log.D("UI.MainPages.TimingPage", "Error on manual upload.");
        }
    }

    /// <summary>Downloads the list of people who don't want emails. Tests replace it.</summary>
    internal static Func<ApiObject?, Task<bool>> UpdateBannedEmails { get; set; } = GlobalVars.UpdateBannedEmails;

    /// <summary>
    /// Finds the result to email each person, the last one they finished. People who did not finish, did not
    /// start, or were removed from the event are left out.
    /// </summary>
    /// <param name="finishTimes">Every finish result in the event.</param>
    /// <returns>One result for each person.</returns>
    internal static List<TimeResult> GetEmailResults(List<TimeResult> finishTimes)
    {
        List<TimeResult> output = [.. finishTimes
            .Where(x => Constants.Timing.TIMERESULT_DUMMYPERSON != x.EventSpecificId && !x.IsDnf() && !x.IsDns() && !x.Removed)
            .GroupBy(x => x.EventSpecificId)
            .Select(x => x.MaxBy(y => y.Occurrence)!)];
        return output;
    }

    internal static string EmailsMessage(int sent, int failed)
    {
        string output = "There are no new emails to send.";
        if (failed > 0)
        {
            output = $"{sent} sent, {failed} unable to be sent.";
        }
        else if (sent > 0)
        {
            output = "Emails sent.";
        }
        return output;
    }

    private async void SendEmailsButton_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            Log.D("UI.MainPages.TimingPage", "Send Emails button clicked.");
            if ((string)SendEmailsButton.Content! != "Send Emails")
            {
                return;
            }
            SendEmailsButton.Content = "Sending...";
            string message = await Task.Run(async () =>
            {
                int sent = 0;
                int failed = 0;
                HashSet<int> sentIDs = [];
                List<int> idents = database.GetEmailAlerts(theEvent!.Identifier);
                foreach (int esId in idents)
                {
                    sentIDs.Add(esId);
                }
                List<TimeResult> finishTimes = GetEmailResults(database.GetFinishTimes(theEvent.Identifier));
                ApiObject api = database.GetApi(theEvent.ApiId)!;
                Dictionary<string, Participant> participantDictionary = [];
                foreach (Participant p in database.GetParticipants(theEvent.Identifier))
                {
                    participantDictionary[p.Identifier.ToString()] = p;
                }

                int distances = database.GetDistances(theEvent.Identifier).Count(d => Constants.Timing.DISTANCE_NO_LINKED_ID == d.LinkedDistance);
                MailgunCredentials credentials = MailgunCredentials.GetCredentials(database);
                if (!credentials.Valid())
                {
                    return "Emails not sent. Check the Mailgun settings.";
                }
                // Without the list we could send to people who have asked us not to.
                if (!await UpdateBannedEmails(GlobalVars.BlockedListApi(api, database.GetAllApi())) && GlobalVars.BannedEmails.Count < 1)
                {
                    return "Emails not sent. Unable to get the list of people who have unsubscribed.";
                }
                // One client for every email, so they share a connection, closed when it's disposed at the end.
                using HttpClient client = new() { Timeout = TimeSpan.FromSeconds(30) };
                string base64String = Convert.ToBase64String(Encoding.ASCII.GetBytes(
                    $"{credentials.Username}:{credentials.ApiKey}"));
                client.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue(@"Basic", base64String);
                foreach (TimeResult result in finishTimes)
                {
                    Participant? part = participantDictionary.GetValueOrDefault(result.ParticipantId);
                    if (part == null || result.EventSpecificId == Constants.Timing.EVENTSPECIFIC_UNKNOWN) continue;
                    if (part.Email.Length <= 0 || GlobalVars.BannedEmails.Contains(part.Email) ||
                        sentIDs.Contains(result.EventSpecificId)) continue;
                    using MultipartFormDataContent postData = new()
                    {
                        { new StringContent(credentials.From()), "from" },
                        { new StringContent(part.Email), "to" },
                        { new StringContent($"{theEvent.Year} {theEvent.Name}"), "subject" },
                        { new StringContent(new HtmlCertificateEmailTemplate(
                            theEvent,
                            result,
                            part.Email,
                            distances == 1,
                            api
                        ).TransformText()), "html" }
                    };
                    try
                    {
                        // Wait for each email, and only count it as sent once Mailgun takes it, so one that
                        // fails is sent again next time.
                        using HttpResponseMessage response = await client.PostAsync($"https://api.mailgun.net/v3/{credentials.Domain}/messages", postData);
                        if (!response.IsSuccessStatusCode)
                        {
                            Log.E("UI.MainPages.TimingPage", $"Error sending email: {(int)response.StatusCode} {response.ReasonPhrase}");
                            failed++;
                            continue;
                        }
                    }
                    catch (Exception ex)
                    {
                        Log.E("UI.MainPages.TimingPage", $"Error sending email: {ex.Message}");
                        failed++;
                        continue;
                    }
                    database.AddEmailAlert(theEvent.Identifier, result.EventSpecificId);
                    sentIDs.Add(result.EventSpecificId);
                    sent++;
                }
                Log.D("UI.MainPages.TimingPage", "Async operation to send emails finished.");
                return EmailsMessage(sent, failed);
            });
            Log.D("UI.MainPages.TimingPage", "Changing button back and sending dialog box.");
            DialogBox.AsyncShow(message);
            SendEmailsButton.Content = "Send Emails";
        }
        catch (Exception)
        {
            Log.D("UI.MainPages.TimingPage", "Error sending emails.");
            SendEmailsButton.Content = "Send Emails";
        }
    }

    private void ModifySMSButton_Click(object? sender, RoutedEventArgs e)
    {
        Log.D("UI.MainPages.TimingPage", "Modify SMS button clicked.");
        SmsWaveEnabledWindow smsWindow = new(mWindow, database);
        mWindow.AddWindow(smsWindow);
        smsWindow.Show();
    }

    private void DnsMode_Click(object? sender, RoutedEventArgs e)
    {
        bool worked;
        if (DnsMode.Content!.Equals("Start DNS Mode"))
        {
            Log.D("UI.MainPages.TimingPage", "Starting DNS Mode.");
            worked = mWindow.StartDidNotStartMode();
        }
        else
        {
            Log.D("UI.MainPages.TimingPage", "Stopping DNS Mode.");
            worked = mWindow.StopDidNotStartMode();
        }
        if (!worked)
        {
            DialogBox.AsyncShow("An error occurred entering DNS mode.");
        }
        UpdateDnsButton();
    }

    private void RawReads_Click(object? sender, RoutedEventArgs e)
    {
        Log.D("UI.MainPages.TimingPage", "Raw Reads selected.");
        // It updates by itself, so when it's already open it's left as it is.
        if (subPage is TimingRawReadsPage) return;
        subPage = new TimingRawReadsPage(this, database, mWindow);
        TimingFrame.Content = subPage;
    }

    private void HTMLServerButton_Click(object? sender, RoutedEventArgs e)
    {
        Log.D("UI.MainPages.TimingPage", "HTMLServerButton_Click");
        // Starting or stopping the web server starts or stops the announcer with it.
        if (!mWindow.HttpServerActive())
        {
            try
            {
                mWindow.StartHttpServer();
            }
            catch
            {
                mWindow.StopHttpServer();
                MainWindow.ShowHttpServerSetupHelp();
            }
        }
        else
        {
            mWindow.StopHttpServer();
        }
        UpdateWebServerStatus();
    }

    // Shows whether the web server is running, with its address when it is. The main window calls this too,
    // since the announcer button starts and stops the web server from outside this page.
    public void UpdateWebServerStatus()
    {
        bool running = mWindow.HttpServerActive();
        HttpServerButton.Content = running ? "Stop Web" : "Start Web";
        WebPanel.IsVisible = running;
    }

    private void WebSettings_Click(object? sender, RoutedEventArgs e)
    {
        Log.D("UI.MainPages.TimingPage", "HTMLServerButton_Click");
        PrintSettingsWindow printWin = new(database, mWindow);
        mWindow.AddWindow(printWin);
        printWin.Show();
    }

    private void Print_Click(object? sender, RoutedEventArgs e)
    {
        Log.D("UI.MainPages.TimingPage", "Print clicked.");
        subPage = new PrintPage(this, database);
        TimingFrame.Content = subPage;
    }

    private void Award_Click(object? sender, RoutedEventArgs e)
    {
        Log.D("UI.MainPages.TimingPage", "Awards clicked.");
        subPage = new AwardPage(this, database);
        TimingFrame.Content = subPage;
    }

    private async void CreateHTML_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            Log.D("UI.MainPages.TimingPage", "Create HTML clicked.");
            TopLevel? topLevel = TopLevel.GetTopLevel(this);
            if (topLevel == null) return;
            IStorageFolder? startingFolder;
            try
            {
                startingFolder = await topLevel.StorageProvider.TryGetFolderFromPathAsync(new Uri(database.GetAppSetting(Settings.DEFAULT_EXPORT_DIR)!.Value));
            }
            catch
            {
                startingFolder = null;
            }
            IStorageFile? file = await topLevel.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                FileTypeChoices = [Utils.HtmlType],
                SuggestedFileName = $"{theEvent!.YearCode} {theEvent.Name} Web.html",
                SuggestedStartLocation = startingFolder,
            });
            if (file is null) return;
            string htmlPath = file.TryGetLocalPath()!;
            await File.WriteAllTextAsync(htmlPath, ResultsHtml(database, theEvent!));
            // Let every user on the computer open or replace the file.
            ProgramFolders.ShareFile(htmlPath);
            DialogBox.AsyncShow("File saved.");
        }
        catch (Exception)
        {
            Log.D("UI.MainPages.TimingPage", "Error creating HTML.");
            DialogBox.AsyncShow("Unable to save the file.");
        }
    }

    /// <summary>The event's finish results as a standalone web page, as Create HTML saves it.</summary>
    internal static string ResultsHtml(IdbInterface database, Event theEvent) =>
        new HtmlResultsTemplate(theEvent, GetPageResults(theEvent, database.GetFinishTimes(theEvent.Identifier))).TransformText();

    // People removed from the event aren't shown, and events with laps only show the last one of each person.
    private static List<TimeResult> GetPageResults(Event theEvent, List<TimeResult> finishTimes)
    {
        List<TimeResult> output = [.. finishTimes.Where(x => !x.Removed)];
        if (Constants.Timing.EVENT_TYPE_DISTANCE != theEvent.EventType)
        {
            // In a mixed event only the people in distances with laps are cut down to their last one.
            output = [.. output.Where(x => Constants.Timing.EVENT_TYPE_DISTANCE == x.ScoringType),
                .. output
                .Where(x => Constants.Timing.EVENT_TYPE_DISTANCE != x.ScoringType)
                .GroupBy(x => (x.EventSpecificId, x.UnknownId))
                .Select(x => x.MaxBy(y => y.Occurrence)!)];
        }
        return output;
    }

    private void Export_Click(object? sender, RoutedEventArgs e)
    {
        Log.D("UI.MainPages.TimingPage", "Export clicked.");
        ExportResults exportResults = new(mWindow, database);
        if (exportResults.SetupError()) return;
        mWindow.AddWindow(exportResults);
        exportResults.ShowDialog((Window)mWindow);
    }

    private void Export_BAA_Click(object? sender, RoutedEventArgs e)
    {
        Log.D("UI.MainPages.TimingPage", "Export BAA Clicked.");
        if (theEvent!.EventType == Constants.Timing.EVENT_TYPE_TIME)
        {
            DialogBox.AsyncShow("Exporting time based events not supported.");
            return;
        }
        ExportDistanceResults exportBaa = new(mWindow, database);
        if (exportBaa.SetupError()) return;
        mWindow.AddWindow(exportBaa);
        exportBaa.ShowDialog((Window)mWindow);
    }

    private void Export_Abbott_Click(object? sender, RoutedEventArgs e)
    {
        Log.D("UI.MainPages.TimingPage", "Export Abbott Clicked.");
        ExportDistanceResults exportAbbott = new(mWindow, database, OutputType.Abbott);
        if (exportAbbott.SetupError()) return;
        mWindow.AddWindow(exportAbbott);
        exportAbbott.ShowDialog((Window)mWindow);
    }

    private void Export_US_Click(object? sender, RoutedEventArgs e)
    {
        Log.D("UI.MainPages.TimingPage", "Export UltraSignup Clicked.");
        ExportDistanceResults exportUs = new(mWindow, database, OutputType.UltraSignup);
        if (exportUs.SetupError()) return;
        mWindow.AddWindow(exportUs);
        exportUs.ShowDialog((Window)mWindow);
    }

    private void Export_RunSignup_Click(object? sender, RoutedEventArgs e)
    {
        Log.D("UI.MainPages.TimingPage", "Export RunSignup Clicked.");
        ExportDistanceResults exportRunSignup = new(mWindow, database, OutputType.RunSignup);
        if (exportRunSignup.SetupError()) return;
        mWindow.AddWindow(exportRunSignup);
        exportRunSignup.ShowDialog((Window)mWindow);
    }

    private void Expander_Expanded(object? sender, RoutedEventArgs e)
    {
        if (RemoteReadersButton == null) { return; }
        if (ReaderExpander.IsExpanded && remoteApi)
        {
            RemoteReadersButton.IsVisible = true;
        }
        else
        {
            RemoteReadersButton.IsVisible = false;
        }
    }

    private void RemoteReadersButton_Click(object? sender, RoutedEventArgs e)
    {
        Log.D("UI.MainPages.TimingPage", "Remote readers button clicked.");
        RemoteReadersWindow win = RemoteReadersWindow.CreateWindow(mWindow, database);
        mWindow.AddWindow(win);
        win.Show();
    }

    private async void RemoteControllerSwitch_Checked(object? sender, RoutedEventArgs e)
    {
        Log.D("UI.MainPages.TimingPage", "Remote toggle switch checked.");
        if (RemoteControllerSwitch.IsChecked == false)
        {
            RemoteControllerSwitch.IsEnabled = false;
            mWindow.StopRemote();
        }
        else
        {
            RemoteControllerSwitch.IsEnabled = false;
            mWindow.StartRemote();
        }
    }

    private void ReaderMessageButton_Click(object? sender, RoutedEventArgs e)
    {
        ReaderNotificationWindow notificationWindow = ReaderNotificationWindow.NewWindow(mWindow);
        mWindow.AddWindow(notificationWindow);
        notificationWindow.Show();
    }

    private void StartTime_LostFocus(object? sender, FocusChangedEventArgs e)
    {
        Log.D("UI.MainPages.TimingPage", $"Start Time Box has lost focus. {StartTime.Text}");
        if (StartTime.Text!.Any(char.IsDigit))
        {
            StartTimeChanged();
        }
    }

    private void CondenseSwitch_Checked(object? sender, RoutedEventArgs e)
    {
        List<DistanceStat> inStats = database.GetDistanceStats(theEvent!.Identifier, CondenseSwitch.IsChecked == false);
        stats.Clear();
        foreach (DistanceStat s in inStats)
        {
            stats.Add(s);
        }
    }

    private void StatsExpander_PropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (StatsExpander == null || CondenseSwitch == null) { return; }
        CondenseSwitch.IsVisible = StatsExpander.IsExpanded;
    }
}
