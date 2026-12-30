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

using Chronokeep.Database;
using Chronokeep.Helpers;
using Chronokeep.Interfaces.Timing;
using Chronokeep.Interfaces.UI;
using Chronokeep.Objects;
using Chronokeep.Objects.ChronokeepRemote;
using Chronokeep.Timing.Announcer;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace Chronokeep.Timing.Remote
{
    public class RemoteReadsController(IMainWindow mainWindow, IdbInterface database) : IRemoteReadersChangeSubscriber
    {
        private static readonly Lock RemRLock = new();
        private static readonly Semaphore Waiter = new(0, 1);

        private static bool running;
        private static bool keepAlive = true;
        private static bool updateReaders = true;

        private const int SLEEP_SECONDS = 30;
        // Reads can get to the API after ones that were read later, so some time before the last one is asked for again.
        private const int OVERLAP_SECONDS = 300;
        // Races don't last this long, so an older event only gets today's reads.
        private const int MAX_DAYS = 14;

        public int Errors { get; private set; }
        // When each reader's last read was, in UTC. They're kept by what identifies a reader, since the readers are loaded again when one changes.
        private readonly Dictionary<(int, int, string, int), DateTime> lastReaderTime = [];
        // Reads already saved. They're asked for more than once, and one deleted since then shouldn't come back.
        private readonly HashSet<(int, string, int, string, string, long, int)> savedReads = [];
        // The last notification shown for each reader, by API and name, since the readers are loaded again when they change.
        private readonly Dictionary<(int, string), long> remoteNotificationDictionary = [];

        public enum RemoteStatus { UNKNOWN, RUNNING, STOPPED }

        public static RemoteStatus IsRunning()
        {
            RemoteStatus output = RemoteStatus.UNKNOWN;
            if (!RemRLock.TryEnter(100)) return output;
            try
            {
                output = running ? RemoteStatus.RUNNING : RemoteStatus.STOPPED;
            }
            finally
            {
                RemRLock.Exit();
            }
            return output;
        }

        public static void Shutdown()
        {
            if (!RemRLock.TryEnter(6000)) return;
            try
            {
                Log.D("API.RemoteReadsController", "Shutting down API Auto Upload.");
                keepAlive = false;
                try
                {
                    Waiter.Release();
                }
                catch (SemaphoreFullException)
                {
                    // A wake up is already waiting (e.g. left by stopping when it wasn't running); that one will do.
                }
            }
            catch (SemaphoreFullException)
            {
                Log.D("API.RemoteReadsController", "Already told to shut down.");
            }
            finally
            {
                RemRLock.Exit();
            }
        }

        /// <summary>
        /// Works out when to ask for a reader's reads from the first time: an hour before the first distance starts, once that's
        /// passed. Before then it's midnight, so reads from testing readers show up.
        /// </summary>
        /// <param name="theEvent">The event the reads are for.</param>
        /// <param name="distances">The event's distances.</param>
        /// <param name="now">The race's local time now.</param>
        /// <returns>The race's local time to start from.</returns>
        internal static DateTime FirstStart(Event? theEvent, List<Distance> distances, DateTime now)
        {
            DateTime output = now.Date;
            if (theEvent == null || !EventDates.TryParse(theEvent.Date, out DateTime date))
            {
                return output;
            }
            DateTime raceStart = date.Date;
            // -1 is a race whose start time isn't set.
            if (theEvent.StartSeconds >= 0)
            {
                // The offset of a backyard ultra's distance is how long each loop has.
                double offset = Constants.Timing.EVENT_TYPE_BACKYARD_ULTRA == theEvent.EventType ? 0
                    : distances.Select(x => x.StartOffsetSeconds + x.StartOffsetMilliseconds / 1000.0).DefaultIfEmpty(0).Min();
                raceStart = raceStart.AddSeconds(theEvent.StartSeconds + offset).AddMilliseconds(theEvent.StartMilliseconds).AddHours(-1);
            }
            if (raceStart <= now && raceStart > now.AddDays(-1 * MAX_DAYS))
            {
                output = raceStart;
            }
            return output;
        }

        public async void Run()
        {
            try
            {
                Log.D("API.RemoteReadsController", "RemoteReadsController is now running.");
                if (RemRLock.TryEnter(6000))
                {
                    try
                    {
                        if (running)
                        {
                            Log.D("API.RemoteReadsController", "RemoteReadsController is already running.");
                            return;
                        }
                        running = true;
                        keepAlive = true;
                        // Always load the reader list on start; the flag is static and a previous run cleared it.
                        updateReaders = true;
                    }
                    finally
                    {
                        RemRLock.Exit();
                    }
                }
                else
                {
                    Log.D("API.RemoteReadsController", "Unable to acquire lock.");
                    return;
                }
                mainWindow.UpdateTimingFromController();
                // keep looping until told to stop
                Dictionary<int, ApiObject> apiDictionary = [];
                List<RemoteReader> readers = [];
                // Subscribe to reader changes.
                RemoteReadersNotifier.GetRemoteReadersNotifier().Subscribe(this);
                while (true)
                {
                    bool apiError = false;
                    // check if we need to update our list of readers
                    if (RemRLock.TryEnter(3000))
                    {
                        try
                        {
                            if (updateReaders)
                            {
                                Log.D("API.RemoteReadsController", "Updating readers.");
                                Event theEvent = database.GetCurrentEvent()!;
                                readers = database.GetRemoteReaders(theEvent.Identifier);
                                apiDictionary.Clear();
                                foreach (ApiObject api in database.GetAllApi().Where(api => api.Type == Constants.ApiConstants.CHRONOKEEP_REMOTE || api.Type == Constants.ApiConstants.CHRONOKEEP_REMOTE_SELF))
                                {
                                    apiDictionary[api.Identifier] = api;
                                }
                                updateReaders = false;
                            }
                        }
                        catch (Exception ex)
                        {
                            // Try again the next time through.
                            Log.E("API.RemoteReadsController", $"Unable to update readers - {ex.Message}");
                            apiError = true;
                        }
                        finally
                        {
                            RemRLock.Exit();
                        }
                    }
                    // don't query if we just started
                    DateTime now = DateTime.Now;
                    // Past midnight, for readers whose clocks are ahead.
                    DateTime end = now.AddDays(1);
                    bool announcerNotify = false;
                    foreach (RemoteReader reader in readers)
                    {
                        if (reader.LocationId == Constants.Timing.LOCATION_ANNOUNCER)
                        {
                            announcerNotify = true;
                        }
                        // make sure we know how to check the api
                        if (!apiDictionary.TryGetValue(reader.ApiiDentifier, out ApiObject? api)) continue;
                        (int, int, string, int) readerKey = (reader.EventId, reader.ApiiDentifier, reader.Name, reader.LocationId);
                        List<ChipRead> reads = [];
                        try
                        {
                            // Everything is only asked for until there's a read to go from.
                            DateTime start = lastReaderTime.TryGetValue(readerKey, out DateTime lastTime)
                                ? lastTime.AddSeconds(-1 * OVERLAP_SECONDS)
                                : RaceClock.ToUtc(FirstStart(database.GetEvent(reader.EventId), database.GetDistances(reader.EventId), RaceClock.Now));
                            (reads, RemoteNotification? note) = await api.GetReads(reader, start, end);
                            if (note != null && !(remoteNotificationDictionary.TryGetValue((reader.ApiiDentifier, reader.Name), out long noteId)
                                  && noteId == note?.Id))
                            {
                                mainWindow.ShowNotificationDialog(reader.Name, "Remote", note!);
                                remoteNotificationDictionary[(reader.ApiiDentifier, reader.Name)] = note!.Id;
                            }
                        }
                        catch (Exception ex)
                        {
                            Log.E("API.RemoteReadsController", $"Unable to handle API response - {ex.Message}");
                            apiError = true;
                        }
                        // Save them before remembering them, so they're downloaded again if they couldn't be saved.
                        List<ChipRead> newReads = [];
                        try
                        {
                            newReads.AddRange(RemoveIgnored(reads, database).Where(read => !savedReads.Contains(Key(reader, read))));
                            if (newReads.Count > 0)
                            {
                                // Nothing comes back if the database was busy.
                                if (database.AddChipReads(newReads).Count < newReads.Count)
                                {
                                    throw new Exception("the database was busy");
                                }
                            }
                        }
                        catch (Exception ex)
                        {
                            Log.E("API.RemoteReadsController", $"Unable to save reads - {ex.Message}");
                            apiError = true;
                            continue;
                        }
                        foreach (ChipRead read in newReads)
                        {
                            savedReads.Add(Key(reader, read));
                        }
                        foreach (ChipRead read in reads)
                        {
                            // we want to keep track of the last reader the reader recorded so we don't request
                            // a time period we've already requested.
                            DateTime readTime = RaceClock.ToUtc(read.Time);
                            // A reader whose clock is ahead can't keep the reads after it from being asked for.
                            if (readTime > DateTime.UtcNow)
                            {
                                readTime = DateTime.UtcNow;
                            }
                            if (lastReaderTime.TryGetValue(readerKey, out DateTime lTime) && lTime >= readTime)
                                continue;
                            lastReaderTime[readerKey] = readTime;
                        }
                    }
                    if (announcerNotify)
                    {
                        AnnouncerWorker.Notify();
                    }
                    if (apiError)
                    {
                        Errors += 1;
                    }
                    else
                    {
                        Errors = 0;
                    }
                    mainWindow.UpdateTimingFromController();
                    // wait for our sleep period
                    Log.D("API.RemoteReadsController", "Waiting to download more reads.");
                    int sleepFor = Globals.DownloadInterval;
                    if (sleepFor is < 1 or > 60)
                    {
                        sleepFor = SLEEP_SECONDS;
                    }
                    // Block with timeout on a semaphore
                    // Use this to allow us to only send information every so often based upon a global
                    // interval set, or the SleepSeconds value if the global value isn't in the correct range.
                    // We could check for if we've been signaled, but we're only signaled if we're
                    // told to exit, so we can just check KeepAlive after.
                    Waiter.WaitOne(sleepFor * 1000);
                    // check if we should exit the loop
                    bool exit = false;
                    if (RemRLock.TryEnter(6000))
                    {
                        try
                        {
                            Log.D("API.RemoteReadsController", "Checking keep alive status.");
                            if (!keepAlive)
                            {
                                Log.D("API.RemoteReadsController", "Exiting RemoteReads thread.");
                                running = false;
                                exit = true;
                            }
                        }
                        finally
                        {
                            RemRLock.Exit();
                        }
                    }
                    else
                    {
                        Log.D("API.RemoteReadsController", "Error with RemoteReads lock.");
                        Stopped();
                        return;
                    }
                    if (exit)
                    {
                        // Only once the lock is let go: the Timing page reads whether we're running while it updates,
                        // and while we hold the lock it can't tell and leaves the switch turned off.
                        RemoteReadersNotifier.GetRemoteReadersNotifier().Unsubscribe(this);
                        mainWindow.UpdateTimingFromController();
                        return;
                    }
                }
            }
            catch (Exception ex)
            {
                Log.E("API.RemoteReadsController", $"Error running remote read fetcher. {ex}");
                // Otherwise it would look like it's still running, with nothing left to stop.
                Stopped();
            }
        }

        /// <summary>Marks the download stopped after it ended on its own, and lets the main window know.</summary>
        private void Stopped()
        {
            if (RemRLock.TryEnter(6000))
            {
                try
                {
                    keepAlive = false;
                    running = false;
                }
                finally
                {
                    RemRLock.Exit();
                }
            }
            else
            {
                // Not being able to get the lock is no reason to say it's still running.
                keepAlive = false;
                running = false;
            }
            RemoteReadersNotifier.GetRemoteReadersNotifier().Unsubscribe(this);
            try
            {
                mainWindow.UpdateTimingFromController();
            }
            catch (Exception ex)
            {
                Log.E("API.RemoteReadsController", $"Error updating the window after the remote download stopped. {ex}");
            }
        }

        /// <summary>
        /// Leaves out the reads of ignored chips.
        /// </summary>
        public static List<ChipRead> RemoveIgnored(List<ChipRead> reads, IdbInterface database)
        {
            HashSet<string> ignoredChips = new(database.GetBibChips(-1).Select(x => x.Chip), ChipMatch.Comparer);
            return [.. reads.Where(x => !ignoredChips.Contains(x.ChipNumber))];
        }

        private static (int, string, int, string, string, long, int) Key(RemoteReader reader, ChipRead read)
            => (reader.ApiiDentifier, reader.Name, reader.LocationId, read.ChipNumber, read.ReadBib, read.Seconds, read.Milliseconds);

        public void NotifyRemoteReadersChange()
        {
            if (!RemRLock.TryEnter(3000)) return;
            try
            {
                updateReaders = true;
            }
            finally
            {
                RemRLock.Exit();
            }
        }
    }
}

