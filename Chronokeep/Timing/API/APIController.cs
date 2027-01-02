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
using Chronokeep.Interfaces.UI;
using Chronokeep.Network.API;
using Chronokeep.Objects;
using Chronokeep.Objects.ChronokeepAPI;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Chronokeep.Timing.API
{
    internal class ApiController(IMainWindow mainWindow, IdbInterface database)
    {
        private static readonly Lock ApiLock = new();
        private static readonly Semaphore Waiter = new(0, 1);
        private static bool canUpload = true;
        private static bool isUploading;
        private static bool running;
        private static bool keepAlive = true;

        public int Errors { get; private set; }

        private const int SleepSeconds = 30;

        /// <summary>
        /// Gets when the clock time of each distance is counted from.
        /// </summary>
        /// <param name="theEvent">The event.</param>
        /// <param name="distances">Every distance in the event.</param>
        /// <param name="start">When the event started.</param>
        /// <returns>The start time of each distance by name.</returns>
        internal static Dictionary<string, DateTime> GetStartTimes(Event theEvent, List<Distance> distances, DateTime start)
        {
            Dictionary<string, DateTime> output = [];
            foreach (Distance d in distances)
            {
                Distance counted = theEvent.ClockDistance(d, id => distances.Find(x => x.Identifier == id));
                // The start offset of a backyard ultra is its interval.
                output[d.Name] = Constants.Timing.EVENT_TYPE_BACKYARD_ULTRA == theEvent.EventType
                    ? start
                    : start.AddSeconds(counted.StartOffsetSeconds).AddMilliseconds(counted.StartOffsetMilliseconds);
            }
            return output;
        }

        /// <summary>
        /// Checks if a result is finished being worked out. Results get their place after they're saved, so one without
        /// a place is still waiting for it unless it never gets one.
        /// </summary>
        /// <param name="result">The result.</param>
        /// <returns>True if the result can be uploaded.</returns>
        internal static bool IsReady(TimeResult result) =>
            result.Place > 0
            || result.Status is Constants.Timing.TIMERESULT_STATUS_DNF or Constants.Timing.TIMERESULT_STATUS_DNS
            || Constants.Timing.SEGMENT_START == result.SegmentId
            // People in a not ranked distance never take a place.
            || (Constants.Timing.DISTANCE_TYPE_NOT_RANKED == result.Type && Constants.Timing.TIMERESULT_STATUS_NONE != result.Status);

        /// <summary>
        /// Checks if a result is a DNF from a backyard ultra. They're never uploaded, since multiples are generated and that
        /// info isn't useful to others.
        /// </summary>
        internal static bool IsUnusedDnf(Event theEvent, TimeResult result) =>
            Constants.Timing.EVENT_TYPE_BACKYARD_ULTRA == theEvent.EventType && Constants.Timing.TIMERESULT_STATUS_DNF == result.Status;

        /// <summary>
        /// Checks if a result is one we want on the website.
        /// </summary>
        /// <param name="theEvent">The event.</param>
        /// <param name="result">The result.</param>
        /// <param name="uploadDistances">The names of the distances to upload when the event only uploads specific distances.</param>
        /// <returns>True if the result should be uploaded.</returns>
        internal static bool ShouldUpload(Event theEvent, TimeResult result, HashSet<string> uploadDistances)
        {
            bool output = !theEvent.UploadSpecific || uploadDistances.Contains(result.DistanceName);
            if (IsUnusedDnf(theEvent, result))
            {
                output = false;
            }
            return output;
        }

        /// <summary>
        /// Checks a result against the website's rules. It leaves out ones that break them without saying which, and then
        /// none of the results sent along with it can be marked as uploaded.
        /// </summary>
        /// <returns>Why the website won't take it, or "" if it will.</returns>
        internal static string Refused(ApiResult result)
        {
            string output = "";
            if (string.IsNullOrEmpty(result.Bib))
            {
                output = "It doesn't have a bib.";
            }
            else if (string.IsNullOrEmpty(result.Location))
            {
                output = "It doesn't have a location.";
            }
            else if (result.Seconds < 0 || result.ChipSeconds < 0)
            {
                output = "Its time is before the start.";
            }
            else if (result.Occurrence < 0)
            {
                output = "Its occurrence is less than 0.";
            }
            return output;
        }

        /// <summary>
        /// Uploads results in batches. <paramref name="progress"/> is told how many of the results have
        /// been worked through after each batch, out of results.Count.
        /// </summary>
        /// <returns>True if the website was sent any, whether or not it answered. Some are never uploaded.</returns>
        public static async Task<bool> UploadResults(
            List<TimeResult> results,
            ApiObject api,
            string[] eventIds,
            IdbInterface database,
            ApiController? controller,
            IMainWindow? mainWindow,
            Event theEvent,
            Action<int>? progress = null
            )
        {
            // Results are shown by distance, so the website needs the current distances, segments and courses first.
            await CourseUpload.SendChanged(api, eventIds, database, theEvent);
            DateTime start = EventDates.Parse(theEvent.Date).AddSeconds(theEvent.StartSeconds).AddMilliseconds(theEvent.StartMilliseconds);
            List<Distance> distances = database.GetDistances(theEvent.Identifier);
            Dictionary<string, DateTime> waveStartTimes = GetStartTimes(theEvent, distances, start);
            HashSet<string> uploadDistances = [];
            foreach (Distance d in distances)
            {
                if (d is { Upload: true, LinkedDistance: Constants.Timing.DISTANCE_NO_LINKED_ID })
                {
                    uploadDistances.Add(d.Name);
                }
            }
            AppSetting uniqueId = database.GetAppSetting(Constants.Settings.PROGRAM_UNIQUE_MODIFIER)!;
            string uniquePad = uniqueId.Value;
            bool output = false;
            Log.D("API.APIController", $"Attempting to upload {results.Count} results.");
            if (ApiLock.TryEnter(3000))
            {
                try
                {
                    if (isUploading)
                    {
                        return output;
                    }
                    isUploading = true;
                }
                finally
                {
                    ApiLock.Exit();
                }
            }
            else
            {
                throw new Exception("error grabbing lock to signal start");
            }
            try
            {
                int total = 0;
                int loops = results.Count / Constants.Timing.API_LOOP_COUNT;
                AddResultsResponse? response;
                bool loopError = false;
                progress?.Invoke(0);
                for (int i = 0; i < loops; i += 1)
                {
                    Log.D("API.APIController", $"Loop {i}");
                    if (i > 0) progress?.Invoke(i * Constants.Timing.API_LOOP_COUNT);
                    // Change TimeResults to APIResults - breaking this up into chunks so we can
                    // properly update them with the UPLOADED field
                    List<ApiResult> upRes = [];
                    // Results actually sent; the rest are deliberately not uploaded (see below).
                    List<(TimeResult Result, string Values)> sent = [];
                    // People marked finished in a time based race, who have a DNF sent along with their laps.
                    HashSet<int> finished = [];
                    List<Rescore.SentResult> recorded = [];
                    List<TimeResult> uploaded = results.GetRange(i * Constants.Timing.API_LOOP_COUNT, Constants.Timing.API_LOOP_COUNT);
                    foreach (TimeResult tr in uploaded)
                    {
                        //tr.Uploaded = Constants.Timing.TIMERESULT_UPLOADED_TRUE;
                        DateTime trStart = waveStartTimes.GetValueOrDefault(tr.RealDistanceName, start);
                        if (ShouldUpload(theEvent, tr, uploadDistances))
                        {
                            ApiResult sending = new(theEvent, tr, trStart, uniquePad);
                            string refused = Refused(sending);
                            if (refused.Length > 0)
                            {
                                Log.E("API.APIController", $"Not uploading a result for bib '{sending.Bib}' at '{sending.Location}'. {refused}");
                                continue;
                            }
                            bool done = tr.Done;
                            upRes.Add(sending);
                            sent.Add((tr, SentValues(sending, done)));
                            recorded.AddRange(Rescore.ToSent(tr));
                            // Once is enough for each person.
                            if (done && finished.Add(tr.EventSpecificId))
                            {
                                upRes.Add(ApiResult.Finished(theEvent, tr, trStart, uniquePad));
                            }
                        }
                    }
                    if (upRes.Count == 0) continue;
                    output = true;
                    Rescore.RecordSent(theEvent.Identifier, recorded);
                    try
                    {
                        response = await ApiHandlers.UploadResults(api, eventIds[0], eventIds[1], upRes);
                    }
                    catch
                    {
                        // Error uploading due to network issues most likely. Keep tally of these errors but continue running.
                        Log.D("API.APIController", $"Unable to handle API response. Loop {i}");
                        loopError = true;
                        controller?.Errors += 1;
                        mainWindow?.UpdateTiming();
                        break;
                    }
                    total += response.Count;
                    Log.D("API.APIController", $"Total: {total} Count: {response.Count}");
                    // Compare with what was sent, not the batch size: skipped results would never match.
                    if (response.Count != upRes.Count) continue;
                    if (LinkChanged(theEvent, api, eventIds, database)) return output;
                    MarkSent(theEvent, database, sent, tr => new ApiResult(theEvent, tr, waveStartTimes.GetValueOrDefault(tr.RealDistanceName, start), uniquePad));
                }
                int leftovers = results.Count - (loops * Constants.Timing.API_LOOP_COUNT);
                if (leftovers > 0 && !loopError)
                {
                    if (loops > 0) progress?.Invoke(loops * Constants.Timing.API_LOOP_COUNT);
                    response = null;
                    // Change TimeResults to APIResults
                    List<ApiResult> upRes = [];
                    // Results actually sent; the rest are deliberately not uploaded (see below).
                    List<(TimeResult Result, string Values)> sent = [];
                    // People marked finished in a time based race, who have a DNF sent along with their laps.
                    HashSet<int> finished = [];
                    List<Rescore.SentResult> recorded = [];
                    List<TimeResult> uploaded = results.GetRange(loops * Constants.Timing.API_LOOP_COUNT, leftovers);
                    foreach (TimeResult tr in uploaded)
                    {
                        //tr.Uploaded = Constants.Timing.TIMERESULT_UPLOADED_TRUE;
                        DateTime trStart = waveStartTimes.GetValueOrDefault(tr.RealDistanceName, start);
                        if (ShouldUpload(theEvent, tr, uploadDistances))
                        {
                            ApiResult sending = new(theEvent, tr, trStart, uniquePad);
                            string refused = Refused(sending);
                            if (refused.Length > 0)
                            {
                                Log.E("API.APIController", $"Not uploading a result for bib '{sending.Bib}' at '{sending.Location}'. {refused}");
                                continue;
                            }
                            bool done = tr.Done;
                            upRes.Add(sending);
                            sent.Add((tr, SentValues(sending, done)));
                            recorded.AddRange(Rescore.ToSent(tr));
                            // Once is enough for each person.
                            if (done && finished.Add(tr.EventSpecificId))
                            {
                                upRes.Add(ApiResult.Finished(theEvent, tr, trStart, uniquePad));
                            }
                        }
                    }
                    Rescore.RecordSent(theEvent.Identifier, recorded);
                    try
                    {
                        if (upRes.Count > 0)
                        {
                            output = true;
                            response = await ApiHandlers.UploadResults(api, eventIds[0], eventIds[1], upRes);
                        }
                    }
                    catch
                    {
                        // Error uploading due to network issues most likely. Keep tally of these errors but continue running.
                        Log.D("API.APIController", "Unable to handle API response. Leftovers");
                        loopError = true;
                        controller?.Errors += 1;
                        mainWindow?.UpdateTiming();
                    }
                    if (response != null)
                    {
                        total += response.Count;
                        Log.D("API.APIController", $"Total: {total} Count: {response.Count}");
                        if (response.Count == upRes.Count && !LinkChanged(theEvent, api, eventIds, database))
                        {
                            MarkSent(theEvent, database, sent, tr => new ApiResult(theEvent, tr, waveStartTimes.GetValueOrDefault(tr.RealDistanceName, start), uniquePad));
                        }
                    }
                    Log.D("API.APIController", $"Upload finished. Count total: {total}");
                }
                if (!loopError) progress?.Invoke(results.Count);
                if (output && !loopError && controller != null)
                {
                    controller.Errors = 0;
                }
            }
            finally
            {
                // Always clear the flag, even if building or sending results throws,
                // or every later upload would return early.
                if (ApiLock.TryEnter(3000))
                {
                    try
                    {
                        isUploading = false;
                    }
                    finally
                    {
                        ApiLock.Exit();
                    }
                }
                else
                {
                    throw new Exception("error grabbing lock to signal completion");
                }
            }
            return output;
        }

        // What was sent for a result, to tell if it changed since. Being marked finished sends a DNF with it.
        private static string SentValues(ApiResult result, bool done) => $"{JsonSerializer.Serialize(result)} {done}";

        /// <summary>
        /// Marks results as uploaded, except any that changed while they were being sent. Scoring carries on during an upload,
        /// so someone's place can be different by the time the website answers, and then it has to go up again.
        /// </summary>
        private static void MarkSent(Event theEvent, IdbInterface database, List<(TimeResult Result, string Values)> sent, Func<TimeResult, ApiResult> toSend)
        {
            Dictionary<(int, int, int, string), string> values = [];
            foreach ((TimeResult result, string value) in sent)
            {
                values[Rescore.Key(result)] = value;
            }
            List<TimeResult> now = [.. database.GetTimingResults(theEvent.Identifier).Where(x => values.ContainsKey(Rescore.Key(x)))];
            foreach (TimeResult result in now)
            {
                // Marked before checking, so a change made in between still marks it as not uploaded.
                result.Uploaded = Constants.Timing.TIMERESULT_UPLOADED_TRUE;
                if (SentValues(toSend(result), result.Done) != values[Rescore.Key(result)])
                {
                    result.Uploaded = Constants.Timing.TIMERESULT_UPLOADED_FALSE;
                }
            }
            database.SetUploadedTimingResults(now);
            // Results can be scored again before the website has them, so what it was sent is checked once more.
            if (Rescore.HasGone(theEvent, database))
            {
                TimingWorker.Notify();
            }
        }

        // Whether the event was linked to something else since the upload started. What was just sent isn't on the new one.
        private static bool LinkChanged(Event theEvent, ApiObject api, string[] eventIds, IdbInterface database) =>
            database.GetEvent(theEvent.Identifier) is { } now
            && (now.ApiId != api.Identifier || now.ApiEventId != string.Join(',', eventIds));

        public static bool SetUploadableTrue(int millisecondsTimeout)
        {
            if (!ApiLock.TryEnter(millisecondsTimeout)) return false;
            try
            {
                canUpload = true;
            }
            finally
            {
                ApiLock.Exit();
            }
            return true;
        }

        public static bool SetUploadableFalse(int millisecondsTimeout)
        {
            if (!ApiLock.TryEnter(millisecondsTimeout)) return false;
            try
            {
                canUpload = false;
            }
            finally
            {
                ApiLock.Exit();
            }
            return true;
        }

        public static bool GetUploadable(int millisecondsTimeout)
        {
            bool output = false;
            if (!ApiLock.TryEnter(millisecondsTimeout)) return output;
            try
            {
                output = canUpload;
            }
            finally
            {
                ApiLock.Exit();
            }
            return output;
        }

        public static bool IsUploading()
        {
            bool output = true;
            if (!ApiLock.TryEnter(3000)) return output;
            try
            {
                output = isUploading;
            }
            finally
            {
                ApiLock.Exit();
            }
            return output;
        }

        public static bool IsRunning()
        {
            bool output = false;
            if (!ApiLock.TryEnter(6000)) return output;
            try
            {
                output = running;
            }
            finally
            {
                ApiLock.Exit();
            }
            return output;
        }

        public static void Shutdown()
        {
            if (!ApiLock.TryEnter(6000)) return;
            try
            {
                Log.D("API.APIController", "Shutting down API Auto Upload.");
                keepAlive = false;
                try
                {
                    Waiter.Release();
                }
                catch (SemaphoreFullException)
                {
                    Log.D("API.APIController", "Already told to shut down.");
                }
            }
            finally
            {
                ApiLock.Exit();
            }
        }

        public async void Run()
        {
            try
            {
                Log.D("API.APIController", "API Controller is now running.");
                if (ApiLock.TryEnter(6000))
                {
                    try
                    {
                        if (running)
                        {
                            Log.D("API.APIController", "API Controller thread is already running.");
                            return;
                        }
                        running = true;
                        keepAlive = true;
                    }
                    finally
                    {
                        ApiLock.Exit();
                    }
                }
                else
                {
                    Log.D("API.APIController", "Unable to acquire lock.");
                    return;
                }
                mainWindow.UpdateTiming();
                // keep looping until told to stop
                while (true)
                {
                    // One failed pass mustn't stop uploads for the rest of the race; count it and try again next time.
                    try
                    {
                        // Start upload of data to API.
                        Event? theEvent = database.GetCurrentEvent();
                        // Get API to upload. Exit if not found
                        if (theEvent == null || theEvent.ApiId < 0 || theEvent.ApiEventId.Length < 1)
                        {
                            Log.D("API.APIController", "Unable to find API information.");
                            keepAlive = false;
                            running = false;
                            mainWindow.UpdateTiming();
                            return;
                        }
                        ApiObject api;
                        try
                        {
                            api = database.GetApi(theEvent.ApiId) ?? throw new KeyNotFoundException();
                        }
                        catch
                        {
                            Log.D("API.APIController", "Database doesn't contain information about the specified API.");
                            keepAlive = false;
                            running = false;
                            mainWindow.UpdateTiming();
                            return;
                        }
                        // Get the event id values. Exit if not valid.
                        string[] eventIds = theEvent.ApiEventId.Split(',');
                        if (eventIds.Length != 2)
                        {
                            Log.D("API.APIController", "Event ID values for API upload not valid.");
                            keepAlive = false;
                            running = false;
                            mainWindow.UpdateTiming();
                            return;
                        }
                        // Distances, segments and courses edited while uploading go up on the next pass, even with no new results.
                        await CourseUpload.SendChanged(api, eventIds, database, theEvent);
                        // Take down what's no longer a result first. Everything then goes up again.
                        if (GetUploadable(3000))
                        {
                            await Rescore.ClearOutOfDate(theEvent, api, eventIds, database);
                        }
                        // Get results to upload.
                        List<TimeResult> results = database.GetNonUploadedResults(theEvent.Identifier);
                        // Leave out results that are still waiting for a place.
                        results.RemoveAll(x => !IsReady(x));
                        Log.D("API.APIController", $"Results count: {results.Count}");
                        bool upload = false;
                        if (ApiLock.TryEnter(3000))
                        {
                            try
                            {
                                upload = canUpload;
                            }
                            finally
                            {
                                ApiLock.Exit();
                            }
                        }
                        //Log.D("Timing.API.APIController", $"We are {(!upload ? "not " : "")}able to upload right now.");
                        bool sent = false;
                        if (results.Count > 0 && upload)
                        {
                            sent = await UploadResults(results, api, eventIds, database, this, mainWindow, theEvent);
                            mainWindow.UpdateTiming();
                        }
                        if (!sent) // KeepAlive check
                        {
                            try
                            {
                                bool healthy = await ApiHandlers.IsHealthy(api);
                                // clear errors if we don't get an exception
                                if (healthy)
                                {
                                    Errors = 0;
                                }
                            }
                            catch (Exception ex)
                            {
                                Log.D("API.APIController", ex.Message);
                                Errors += 1;
                                mainWindow.UpdateTiming();
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        Errors += 1;
                        Log.E("Timing.API.APIController", $"Error uploading results, will try again. {ex.Message}");
                        mainWindow.UpdateTiming();
                    }
                    // Block with timeout on a semaphore
                    // Use this to allow us to only send information every so often based upon a global
                    // interval set, or the SleepSeconds value if the global value isn't in the correct range.
                    // We could check for if we've been signaled, but we're only signaled if we're
                    // told to exit, so we can just check KeepAlive after.
                    Log.D("API.APIController", "Waiting to upload more results.");
                    int sleepFor = Globals.UploadInterval;
                    if (sleepFor is < 1 or > 60)
                    {
                        sleepFor = SleepSeconds;
                    }
                    Waiter.WaitOne(sleepFor * 1000);
                    // Check if we're supposed to exit the loop
                    if (ApiLock.TryEnter(6000))
                    {
                        try
                        {
                            Log.D("API.APIController", "Checking keep alive status.");
                            if (!keepAlive)
                            {
                                Log.D("API.APIController", "Exiting API thread.");
                                running = false;
                                mainWindow.UpdateTiming();
                                return;
                            }
                        }
                        finally
                        {
                            ApiLock.Exit();
                        }
                    }
                    else
                    {
                        Log.D("API.APIController", "Error with API lock.");
                        keepAlive = false;
                        running = false;
                        mainWindow.UpdateTiming();
                        return;
                    }
                }
            }
            catch (Exception)
            {
                Log.D("API.APIController", "Error running api controller.");
            }
        }
    }
}

