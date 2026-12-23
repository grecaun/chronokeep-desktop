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
using Chronokeep.IO.HtmlTemplates;
using Chronokeep.Maps;
using Chronokeep.Objects;
using Chronokeep.Objects.ChronoKeepAPI;
using Chronokeep.Timing.API;
using Chronokeep.Timing.Announcer;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Chronokeep.Network
{
    internal class HttpServer
    {
        // The port the app's web server (results and the announcer page) listens on.
        internal const int DefaultPort = 6933;

        // Shown when the server can't start: Windows needs to allow listening on the port, and the firewall
        // needs to let other computers in, since it doesn't ask for this kind of server.
        internal static string SetupMessage => OperatingSystem.IsWindows()
            ? "Unable to start the web server. Please type this command in an elevated command prompt. It lets the web server listen, and lets other computers and tablets on the network reach it:"
            : $"Unable to start the web server. Please make sure no other program is using port {DefaultPort}.";

        // The command that reserves the address the app listens on and opens the firewall for it, or null
        // where there's no netsh (macOS and Linux don't need a reservation to listen).
        internal static string? SetupCommand => OperatingSystem.IsWindows() ? SetupCommandFor(DefaultPort) : null;

        // The urlacl must match the prefix the app listens on exactly, so both are built from Prefix.
        internal static string SetupCommandFor(int port) =>
            $"netsh http add urlacl url={Prefix("*", port)} user=everyone & netsh advfirewall firewall add rule name=\"Chronokeep web\" dir=in action=allow protocol=TCP localport={port}";

        internal static string Prefix(string host, int port) => $"http://{host}:{port}/";

        private Thread? serverThread;
        private HttpListener? listener;
        private int port;
        private string host = "*";
        private IdbInterface? database;
        private Event? theEvent;
        private readonly List<TimeResult> finishResults = [];
        private readonly Dictionary<string, TimeResult> finishDictionary = [];
        private readonly Dictionary<string, List<TimeResult>> participantResults = [];

        // The results page's data, built once each time the results change.
        private byte[]? resultsDataCache;
        // When each distance's clock time is counted from, by name, for the time of each read on the results page.
        private Dictionary<string, DateTime> resultsStartTimes = [];
        // Goes up each time the results change. Open results pages are told when it does, so they fetch them again.
        private long resultsGeneration;
        private TaskCompletionSource resultsChanged = new(TaskCreationOptions.RunContinuationsAsynchronously);
        // How often an open results page is sent something when nothing has changed, so it knows it's still connected.
        internal static TimeSpan StreamPingInterval { get; set; } = TimeSpan.FromSeconds(30);
        // How long a page gets to take what it's sent. One that stops reading (a phone that left the network, say)
        // has its connection closed rather than kept open waiting for it.
        internal static TimeSpan WriteTimeout { get; set; } = TimeSpan.FromSeconds(30);
        private readonly Dictionary<string, byte[]> participantCache = [];
        private readonly Dictionary<string, byte[]> printableCache = [];
        private readonly Dictionary<string, byte[]> emailCache = [];

        private readonly Dictionary<string, Participant> participantDictionary = [];
        private readonly Dictionary<string, Participant> participantBibDictionary = [];
        private readonly Dictionary<string, Distance> distanceDictionary = [];
        // When each distance started, by identifier, for the announcer's clocks; empty until the race starts.
        private readonly Dictionary<int, DateTime> distanceStarts = [];
        private readonly Dictionary<int, ApiObject> apiDictionary = [];

        // The distances with a course, by name, with what a runner's page needs to show it.
        private readonly Dictionary<string, CourseInfo> courses = [];
        // The name of the distance people in each distance are shown under, by identifier. It's the main one for a linked distance.
        private readonly Dictionary<int, string> mainDistanceNames = [];
        // Null until there's a course to draw.
        private CoursePictures? pictures;
        private readonly MapData? mapData;

        /// <summary>A distance's course, how long it is, and the segments on it the way they're sent to the website.</summary>
        private record CourseInfo(CourseFile File, double Length, string Unit, string Type, List<ApiSegment> Segments);

        private readonly Dictionary<string, int> NumberOverallParticipants = [];
        private readonly Dictionary<(string, string), int> NumberGenderParticipants = [];
        private readonly Dictionary<(string, string, string), int> NumberAgeGroupParticipants = [];

        private readonly Lock infoLock = new();

        // The announcer list, built once and shared by every open announcer page. It's built again when the
        // results or the announcer reads change, or once it's a second old so runners leave the window on time.
        private readonly Dictionary<bool, (DateTime Built, long AnnouncerVersion, List<object> Runners)> announcerCache = [];
        private long announcerGeneration;
        private static readonly TimeSpan AnnouncerCacheAge = TimeSpan.FromSeconds(1);

        // Read by the listening thread and set by Stop on another, so it must not be cached.
        private volatile bool keepAlive = true;

        // host is "*" in the app (any address, which needs a URL reservation on Windows);
        // tests use "localhost", which doesn't. mapData is where course maps come from, or null for the ones in the settings.
        public HttpServer(IdbInterface database, int port, string host = "*", MapData? mapData = null)
        {
            this.host = host;
            this.mapData = mapData;
            Initialize(database, port);
        }

        public void UpdateInformation()
        {
            Log.D("Network.HttpServer", "Updating information for HttpServer.");
            if (!infoLock.TryEnter(3000))
            {
                Log.D("Network.HttpServer", "Unable to get lock.");
                return;
            }
            try
            {
                theEvent = database!.GetCurrentEvent();
                AnnouncerParticipant.TheEvent = theEvent;
                finishResults.Clear();
                finishDictionary.Clear();
                participantResults.Clear();
                distanceDictionary.Clear();
                distanceStarts.Clear();
                courses.Clear();
                mainDistanceNames.Clear();
                announcerCache.Clear();
                participantCache.Clear();
                printableCache.Clear();
                emailCache.Clear();
                NumberOverallParticipants.Clear();
                NumberGenderParticipants.Clear();
                NumberAgeGroupParticipants.Clear();
                participantDictionary.Clear();
                participantBibDictionary.Clear();
                resultsDataCache = null;
                announcerGeneration++;
                // With no event open (it was deleted, say) there's nothing to show.
                if (theEvent != null)
                {
                    LoadEventInformation(theEvent);
                }
                apiDictionary.Clear();
                foreach (ApiObject api in database.GetAllApi())
                {
                    apiDictionary[api.Identifier] = api;
                }
            }
            finally
            {
                infoLock.Exit();
            }
            // Tell open results pages to fetch the results again.
            Interlocked.Increment(ref resultsGeneration);
            Interlocked.Exchange(ref resultsChanged, new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously)).TrySetResult();
        }

        // Loads everyone, their results, and the distances of the event. Caller must hold infoLock and have cleared what was loaded before.
        private void LoadEventInformation(Event theEvent)
        {
            // People removed from the event aren't shown.
            foreach (TimeResult r in database!.GetTimingResults(theEvent.Identifier).Where(r => !r.Removed))
            {
                // With Display Placements off no page shows a place: results, participants or certificates.
                // These are the server's own copies, so the places are still saved for awards and printouts.
                if (!theEvent.DisplayPlacements)
                {
                    r.ClearPlaces();
                }
                if (!finishDictionary.TryGetValue(r.Bib, out TimeResult? finRes) || finRes.SystemTime.CompareTo(r.SystemTime) < 0)
                {
                    finishDictionary[r.Bib] = r;
                }
                if (!participantResults.TryGetValue(r.Bib, out List<TimeResult>? pResList))
                {
                    pResList = [];
                    participantResults[r.Bib] = pResList;
                }
                pResList.Add(r);
            }
            bool started = theEvent.StartSeconds >= 0 && EventDates.TryParse(theEvent.Date, out _);
            DateTime gun = started ? EventDates.Parse(theEvent.Date).Date.AddSeconds(theEvent.StartSeconds).AddMilliseconds(theEvent.StartMilliseconds) : default;
            List<Distance> distances = database!.GetDistances(theEvent.Identifier);
            foreach (Distance d in distances.Where(d => d.LinkedDistance == Constants.Timing.DISTANCE_NO_LINKED_ID))
            {
                distanceDictionary.Add(d.Name, d);
                if (started)
                {
                    // The start offset of a backyard ultra is its interval.
                    distanceStarts[d.Identifier] = Constants.Timing.EVENT_TYPE_BACKYARD_ULTRA == theEvent.EventType
                        ? gun
                        : gun.AddSeconds(d.StartOffsetSeconds).AddMilliseconds(d.StartOffsetMilliseconds);
                }
            }
            foreach (Distance d in distances)
            {
                mainDistanceNames[d.Identifier] = (distances.Find(x => x.Identifier == d.LinkedDistance) ?? d).Name;
            }
            LoadCourses(theEvent);
            finishResults.AddRange(finishDictionary.Values);
            finishResults.RemoveAll(r => string.IsNullOrEmpty(r.Bib));
            finishResults.RemoveAll(r => r.DistanceName.Length < 1);
            DateTime raceStart = DateTime.SpecifyKind(started ? gun : EventDates.TryParse(theEvent.Date, out DateTime day) ? day : DateTime.Today, DateTimeKind.Local);
            resultsStartTimes = ApiController.GetStartTimes(theEvent, distances, raceStart);
            foreach (Participant p in database!.GetParticipants(theEvent.Identifier).OrderBy(x => x.EventSpecific.IsRemoved))
            {
                participantDictionary[p.Identifier.ToString()] = p;
                participantBibDictionary.TryAdd(p.Bib, p);
                if (p.EventSpecific.IsRemoved) continue;
                // Results are grouped by the main distance, so people in a linked distance count toward it.
                Distance? personDistance = distances.Find(d => d.Identifier == p.EventSpecific.DistanceIdentifier);
                Distance? mainDistance = distances.Find(d => d.Identifier == personDistance?.LinkedDistance) ?? personDistance;
                string distanceName = mainDistance?.Name ?? p.Distance;
                if (!NumberOverallParticipants.TryGetValue(distanceName, out int ov))
                {
                    ov = 0;
                }
                NumberOverallParticipants[distanceName] = ov + 1;
                if (!NumberGenderParticipants.TryGetValue((distanceName, p.Gender), out int gnd))
                {
                    gnd = 0;
                }
                NumberGenderParticipants[(distanceName, p.Gender)] = gnd + 1;
                if (!NumberAgeGroupParticipants.TryGetValue((distanceName, p.Gender, p.EventSpecific.AgeGroupName), out int ag))
                {
                    ag = 0;
                }
                NumberAgeGroupParticipants[(distanceName, p.Gender, p.EventSpecific.AgeGroupName)] = ag + 1;
            }
        }

        // Loads the courses of the event's distances. Caller must hold infoLock.
        private void LoadCourses(Event theEvent)
        {
            // The same as what's sent to the website, so a course looks the same on both.
            AddCoursesRequest sent = CourseUpload.ToSend(database!, theEvent, ["", ""]);
            foreach (ApiCourse course in sent.Courses)
            {
                Distance? distance = distanceDictionary.Values.FirstOrDefault(d => d.Name.Trim() == course.DistanceName);
                ApiDistance? length = sent.Distances.Find(d => d.Name == course.DistanceName);
                if (distance == null || length == null)
                {
                    continue;
                }
                try
                {
                    CourseFile file = CourseFile.FromGpx(course.Gpx);
                    if (file.Track.Count < 2)
                    {
                        continue;
                    }
                    courses[distance.Name] = new CourseInfo(file, length.DistanceValue, length.DistanceUnit, Event.ApiType(theEvent.ScoringType(distance)),
                        sent.Segments.FindAll(s => s.DistanceName == course.DistanceName));
                    // Drawn now, so it's ready when someone opens a page.
                    pictures ??= new CoursePictures(mapData ?? MapData.FromSettings(database!));
                    pictures.Prepare(file.Track);
                }
                catch (Exception ex)
                {
                    Log.E("Network.HttpServer", $"Unable to read the course for {course.DistanceName}. {ex.Message}");
                }
            }
        }

        // The course someone is running, or null if their distance doesn't have one. Caller must hold infoLock.
        private CourseInfo? CourseFor(string bib)
        {
            string? name = DistanceNameFor(bib);
            // Unknown runners aren't on a course.
            return name == null || Constants.Timing.CHIPREAD_DUMMYBIB == bib ? null : courses.GetValueOrDefault(name);
        }

        // The distance someone is shown under, or null if it isn't known. Caller must hold infoLock.
        private Distance? DistanceFor(string bib)
        {
            string? name = DistanceNameFor(bib);
            return name == null ? null : distanceDictionary.GetValueOrDefault(name);
        }

        private string? DistanceNameFor(string bib)
        {
            string? name = null;
            if (participantResults.TryGetValue(bib, out List<TimeResult>? results) && results.Count > 0)
            {
                name = results[0].DistanceName;
            }
            else if (participantBibDictionary.TryGetValue(bib, out Participant? person))
            {
                name = mainDistanceNames.GetValueOrDefault(person.EventSpecific.DistanceIdentifier);
            }
            return name;
        }

        /// <summary>
        /// The course of someone's distance, with their results and what the map under it covers, for js/course.js to show.
        /// </summary>
        /// <returns>The data, or null if they aren't in the event or their distance doesn't have a course.</returns>
        private byte[]? CourseData(string bib)
        {
            byte[]? output = null;
            lock (infoLock)
            {
                if (theEvent is Event ev && InEvent(bib) && CourseFor(bib) is CourseInfo course)
                {
                    List<ApiResult> results = [];
                    foreach (TimeResult result in participantResults.GetValueOrDefault(bib) ?? [])
                    {
                        DateTime start = resultsStartTimes.GetValueOrDefault(result.RealDistanceName, resultsStartTimes.GetValueOrDefault(result.DistanceName));
                        results.Add(new ApiResult(ev, result, start, ""));
                    }
                    List<object> maps = [];
                    for (int i = 0; i < CoursePictures.SIZES.Length; i++)
                    {
                        (int width, int height) = CoursePictures.SIZES[i];
                        PictureArea area = PictureArea.Around(course.File.Track, width, height);
                        maps.Add(new
                        {
                            // The area is in the address, so a changed course isn't shown on the map of the old one.
                            url = $"/course/map/{i}/{Uri.EscapeDataString(bib)}?{HashCode.Combine(area.Left, area.Top, area.Right, area.Bottom):x}",
                            width,
                            height,
                            left = area.Left,
                            top = area.Top,
                            right = area.Right,
                            bottom = area.Bottom,
                        });
                    }
                    output = JsonSerializer.SerializeToUtf8Bytes(new
                    {
                        line = course.File.Track.Select(x => new[] { x.Longitude, x.Latitude }),
                        pins = course.File.Pins.Select(x => new
                        {
                            name = x.Name,
                            location = x.LocationId,
                            along = x.Along,
                            meters = x.Meters,
                            loop = x.Loop,
                            inLoop = x.InLoop,
                            start = x.Start,
                            times = x.Times,
                        }),
                        heights = course.File.Profile?.Heights,
                        length = course.Length,
                        unit = course.Unit,
                        type = course.Type,
                        segments = course.Segments,
                        results,
                        // Being marked finished in a time based race isn't a result, but they aren't running anymore.
                        done = Event.ApiType(Constants.Timing.EVENT_TYPE_TIME) == course.Type
                            && participantBibDictionary.TryGetValue(bib, out Participant? person)
                            && Constants.Timing.EVENTSPECIFIC_FINISHED == person.Status,
                        maps,
                        // The device's clock can be wrong, and where someone is depends on it.
                        now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                    });
                }
            }
            return output;
        }

        /// <summary>
        /// Sends the picture of the map under a course. Drawing it can take a while when it has to be downloaded, so it's
        /// waited for without keeping anyone else waiting.
        /// </summary>
        /// <param name="wanted">Which size of picture, then whose course, such as 0/12.</param>
        private async Task SendCourseMap(HttpListenerResponse response, string wanted)
        {
            try
            {
                Task<CoursePictures.Picture>? drawing = null;
                string[] parts = wanted.Split('/', 2);
                if (parts.Length == 2 && int.TryParse(parts[0], out int size) && size >= 0 && size < CoursePictures.SIZES.Length)
                {
                    lock (infoLock)
                    {
                        if (InEvent(parts[1]) && CourseFor(parts[1]) is CourseInfo course)
                        {
                            drawing = pictures?.Get(PictureArea.Around(course.File.Track, CoursePictures.SIZES[size].Width, CoursePictures.SIZES[size].Height));
                        }
                    }
                }
                CoursePictures.Picture? picture = drawing == null ? null : await drawing;
                byte[] message = picture?.Contents ?? [];
                response.StatusCode = (int)(message.Length > 0 ? HttpStatusCode.OK : HttpStatusCode.NotFound);
                response.ContentType = "image/webp";
                // One that's missing part of the map is asked for again, since the connection could be back.
                response.Headers["Cache-Control"] = picture is { Complete: true } ? "max-age=86400" : "no-store";
                response.ContentLength64 = message.Length;
                await response.OutputStream.WriteAsync(message).AsTask().WaitAsync(WriteTimeout);
                response.Close();
            }
            catch (Exception ex)
            {
                Log.D("Network.HttpServer", $"Unable to send a course's map. {ex.Message}");
                try
                {
                    response.Abort();
                }
                catch (Exception)
                {
                    // Already closed.
                }
            }
        }

        // The finish to show on a certificate or in an email. Someone who didn't finish doesn't have one. Events with laps
        // use the last one that was completed.
        private static TimeResult? GetPrintResult(Event theEvent, List<TimeResult> results)
        {
            TimeResult? output = results.Find(r => r.Finish && !r.IsDnf() && !r.IsDns());
            if (Constants.Timing.EVENT_TYPE_DISTANCE != (results.Count > 0 ? theEvent.ResultScoringType(results[0]) : theEvent.ScoringType(null)))
            {
                output = results.Where(r => r.Finish && !r.IsDnf() && !r.IsDns()).MaxBy(r => r.Occurrence);
            }
            return output;
        }

        public void Stop()
        {
            keepAlive = false;
            // Lets open results streams finish.
            resultsChanged.TrySetResult();
            listener?.Stop();
        }

        private void Listen()
        {
            // Loading everything can take a while for a big event, so it's done here rather than on the thread
            // that started the server (usually the UI). Requests wait for it, since they're only taken after.
            try
            {
                UpdateInformation();
            }
            catch (Exception ex)
            {
                Log.E("Network.HttpServer", $"Error loading information for the web server. {ex.Message}");
            }
            while (keepAlive)
            {
                try
                {
                    HttpListenerContext context = listener!.GetContext();
                    // Each request is answered on its own, so a slow page can't hold up everyone else's.
                    _ = Task.Run(() => Serve(context));
                }
                catch (Exception ex)
                {
                    Log.E("Network.HttpServer", $"Exception caught trying to serve something.\n{ex.Message}");
                }
            }
        }

        private void Serve(HttpListenerContext context)
        {
            try
            {
                Process(context);
            }
            catch (Exception ex)
            {
                Log.E("Network.HttpServer", $"Exception caught trying to serve something.\n{ex.Message}");
                // Otherwise the connection stays open with no answer coming.
                try
                {
                    context.Response.Abort();
                }
                catch (Exception)
                {
                    // Already closed.
                }
            }
        }

        // Whether someone in the event has a bib: they have results, or they're signed up and haven't been removed.
        // Caller must hold infoLock.
        private bool InEvent(string bib) =>
            participantResults.ContainsKey(bib) || (participantBibDictionary.TryGetValue(bib, out Participant? person) && !person.EventSpecific.IsRemoved);

        /// <summary>Whether a request came from this computer.</summary>
        internal static bool IsThisComputer(IPEndPoint? from) =>
            from != null && IPAddress.IsLoopback(from.Address.IsIPv4MappedToIPv6 ? from.Address.MapToIPv4() : from.Address);

        private void Process(HttpListenerContext context)
        {
            string filename = context.Request.Url!.AbsolutePath;
            Log.D("Network.HttpServer", $"'{filename}' requested.");
            // Links have bibs with characters such as spaces written another way.
            filename = Uri.UnescapeDataString(filename[1..]);
            string partBib = "";
            if (filename.StartsWith("part/", StringComparison.OrdinalIgnoreCase))
            {
                filename = filename[5..];
                partBib = filename;
            }
            string emailBib = "";
            if (filename.StartsWith("email/", StringComparison.OrdinalIgnoreCase))
            {
                filename = filename[6..];
                emailBib = filename;
            }
            string printable = "";
            if (filename.StartsWith("print/", StringComparison.OrdinalIgnoreCase))
            {
                printable = filename;
                filename = filename[6..];
            }

            byte[] message = Encoding.Default.GetBytes("");
            bool answer = false;
            // The certificate search's links are relative to /print/, so it's only shown there.
            if (filename.Equals("print", StringComparison.OrdinalIgnoreCase))
            {
                context.Response.Redirect("/print/");
                context.Response.Close();
                return;
            }
            if (filename.Equals("announcer", StringComparison.OrdinalIgnoreCase) || filename.Equals("announcer/", StringComparison.OrdinalIgnoreCase))
            {
                using Stream? stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Chronokeep.IO.HtmlTemplates.announcer.html");
                if (stream != null)
                {
                    answer = true;
                    message = new byte[stream.Length];
                    stream.ReadExactly(message);
                    context.Response.ContentType = "text/html";
                }
            }
            else if (filename.Equals("announcer/data", StringComparison.OrdinalIgnoreCase))
            {
                answer = true;
                message = Encoding.UTF8.GetBytes(AnnouncerJson(context.Request.QueryString["unknown"] == "1"));
                context.Response.ContentType = "application/json";
                context.Response.Headers["Cache-Control"] = "no-store";
            }
            else if (printable.Length == 0 && (string.IsNullOrEmpty(filename) || filename.Equals("results.htm", StringComparison.OrdinalIgnoreCase) || filename.Equals("results.html", StringComparison.OrdinalIgnoreCase)))
            {
                // The page fetches the results itself (results/data) and fetches them again when they change (results/stream).
                using Stream? stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Chronokeep.IO.HtmlTemplates.results.html");
                if (stream != null)
                {
                    answer = true;
                    message = new byte[stream.Length];
                    stream.ReadExactly(message);
                    context.Response.ContentType = "text/html";
                }
            }
            else if (filename.Equals("results/data", StringComparison.OrdinalIgnoreCase))
            {
                answer = true;
                message = ResultsData();
                context.Response.ContentType = "application/json";
                context.Response.Headers["Cache-Control"] = "no-store";
            }
            else if (filename.Equals("results/stream", StringComparison.OrdinalIgnoreCase))
            {
                // The stream stays open, so it's sent on its own and isn't answered below.
                StartResultsStream(context.Response);
                return;
            }
            else if (filename.StartsWith("course/data/", StringComparison.OrdinalIgnoreCase) && CourseData(filename[12..]) is byte[] courseData)
            {
                answer = true;
                message = courseData;
                context.Response.ContentType = "application/json";
                context.Response.Headers["Cache-Control"] = "no-store";
            }
            else if (filename.StartsWith("course/map/", StringComparison.OrdinalIgnoreCase))
            {
                // It's sent on its own and isn't answered below.
                _ = SendCourseMap(context.Response, filename[11..]);
                return;
            }
            else if (filename.StartsWith("css/", StringComparison.OrdinalIgnoreCase)
                || filename.StartsWith("js/", StringComparison.OrdinalIgnoreCase)
                || filename.StartsWith("fonts/", StringComparison.OrdinalIgnoreCase)
                || filename.StartsWith("images/", StringComparison.OrdinalIgnoreCase)
                )
            {
                Log.D("Network.HttpServer", $"Fetching {filename}");
                // Serve up the file requested, or a 404 if it isn't embedded.
                string newName = filename.Replace('/', '.');
                Log.D("Network.HttpServer", $"Newname is {newName}");
                using (Stream? stream = Assembly.GetExecutingAssembly().GetManifestResourceStream($"Chronokeep.IO.HtmlTemplates.{newName}"))
                {
                    if (stream != null)
                    {
                        answer = true;
                        message = new byte[stream.Length];
                        stream.ReadExactly(message);
                    }
                }
                if (filename.EndsWith(".css", StringComparison.OrdinalIgnoreCase))
                {
                    context.Response.ContentType = "text/css";
                }
                else if (filename.EndsWith(".js", StringComparison.OrdinalIgnoreCase))
                {
                    context.Response.ContentType = "text/javascript";
                }
                else if (filename.EndsWith(".html", StringComparison.OrdinalIgnoreCase) || filename.EndsWith(".html"))
                {
                    context.Response.ContentType = "text/html";
                }
                else if (filename.EndsWith(".ttf", StringComparison.OrdinalIgnoreCase))
                {
                    context.Response.ContentType = "font/ttf";
                }
                else if (filename.EndsWith(".svg", StringComparison.OrdinalIgnoreCase))
                {
                    context.Response.ContentType = "image/svg";
                }
                else if (filename.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
                {
                    context.Response.ContentType = "image/png";
                }
            }
            else if (printable.Length > 0)
            {
                answer = true;
                printable = printable[6..];
                // A bib's certificate (HtmlPrintableTemplate), or with no bib, the page to find someone's certificate.
                if (printable.Length > 0 && theEvent == null)
                {
                    answer = false;
                }
                else if (printable.Length > 0)
                {
                    if (!infoLock.TryEnter(3000))
                    {
                        Log.D("Network.HttpServer", $"Unable to get lock for outputting participant page for bib {partBib}.");
                        message = Encoding.Default.GetBytes("");
                    }
                    else
                    {
                        try
                        {
                            // Only pages for people in the event are made and kept, so asking for made up bibs can't fill memory.
                            List<TimeResult> resList = participantResults.GetValueOrDefault(printable) ?? [];
                            if (!InEvent(printable))
                            {
                                answer = false;
                            }
                            else
                            {
                                if (!printableCache.TryGetValue(printable, out byte[]? partCache))
                                {
                                    partCache = [];
                                    TimeResult? res = GetPrintResult(theEvent!, resList);
                                    if (res != null)
                                    {
                                        int numberOverall = NumberOverallParticipants.GetValueOrDefault(res.DistanceName, 0);
                                        int numberGender = NumberGenderParticipants.GetValueOrDefault((res.DistanceName, res.Gender), 0);
                                        int numberAgeGroup = NumberAgeGroupParticipants.GetValueOrDefault((res.DistanceName, res.Gender, res.AgeGroupName), 0);
                                        distanceDictionary.TryGetValue(res.DistanceName, out Distance? d);
                                        // Each loop of a backyard ultra has two occurrences, the odd one is its finish.
                                        int laps = res.ScoringType switch
                                        {
                                            Constants.Timing.EVENT_TYPE_BACKYARD_ULTRA => (res.Occurrence + 1) / 2,
                                            Constants.Timing.EVENT_TYPE_TIME => res.Lap,
                                            _ => 1,
                                        };
                                        HtmlPrintableTemplate print = new(res, numberOverall, numberGender, numberAgeGroup, d, laps);
                                        partCache = Encoding.Default.GetBytes(print.TransformText());
                                    }
                                    printableCache[printable] = partCache;
                                }
                                message = partCache;
                                context.Response.ContentType = "text/html";
                                Log.D("Network.HttpServer", $"Print html -- bib {printable}");
                            }
                        }
                        finally
                        {
                            infoLock.Exit();
                        }
                    }
                }
                else
                {
                    // It finds finishers itself (results/data) and keeps up with new ones (results/stream).
                    using Stream? stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Chronokeep.IO.HtmlTemplates.certificates.html");
                    if (stream != null)
                    {
                        message = new byte[stream.Length];
                        stream.ReadExactly(message);
                        context.Response.ContentType = "text/html";
                    }
                    else
                    {
                        answer = false;
                    }
                }
            }
            else if (partBib.Length > 0 && theEvent != null)
            {
                answer = true;
                // Serve up HtmlParticipantTemplate
                if (!infoLock.TryEnter(3000))
                {
                    Log.D("Network.HttpServer", $"Unable to get lock for outputting participant page for bib {partBib}.");
                    message = Encoding.Default.GetBytes("");
                }
                else
                {
                    try
                    {
                        // Only pages for people in the event are made and kept, so asking for made up bibs can't fill memory.
                        if (!InEvent(partBib))
                        {
                            answer = false;
                        }
                        else
                        {
                            if (!participantCache.TryGetValue(partBib, out byte[]? partCache))
                            {
                                HtmlParticipantTemplate results = new(theEvent!, participantResults.GetValueOrDefault(partBib) ?? [], CourseFor(partBib) == null ? "" : partBib, participantBibDictionary.GetValueOrDefault(partBib),
                                    DistanceFor(partBib));
                                partCache = Encoding.Default.GetBytes(results.TransformText());
                                participantCache[partBib] = partCache;
                            }
                            message = partCache;
                            context.Response.ContentType = "text/html";
                            Log.D("Network.HttpServer", "Participant html");
                        }
                    }
                    finally
                    {
                        infoLock.Exit();
                    }
                }
            }
            // The email is only a preview for whoever is timing, and it has the runner's email address in it, so
            // nobody else on the network gets it.
            else if (emailBib.Length > 0 && IsThisComputer(context.Request.RemoteEndPoint))
            {
                // Someone without a finish has no email, so there's nothing to show.
                answer = false;
                // Serve up the HtmlCertificateEmailTemplate
                if (!infoLock.TryEnter(3000))
                {
                    Log.D("Network.HttpServer", $"Unable to get lock for outputting email page for bib {partBib}.");
                    message = Encoding.Default.GetBytes("");
                }
                else
                {
                    try
                    {
                        message = Encoding.Default.GetBytes("");
                        TimeResult? finishResult = participantResults.TryGetValue(emailBib, out List<TimeResult>? emailResults) ? GetPrintResult(theEvent!, emailResults) : null;
                        if (finishResult != null && participantDictionary.TryGetValue(finishResult.ParticipantId, out Participant? finPart))
                        {
                            if (!emailCache.TryGetValue(emailBib, out byte[]? cachedEmail))
                            {
                                HtmlCertificateEmailTemplate email = new(
                                    theEvent!,
                                    finishResult,
                                    finPart.Email,
                                    distanceDictionary.Keys.Count == 1,
                                    apiDictionary.GetValueOrDefault(theEvent!.ApiId)
                                    );
                                cachedEmail = Encoding.Default.GetBytes(email.TransformText());
                                emailCache[emailBib] = cachedEmail;
                            }
                            Log.D("Network.HttpServer", "Email html");
                            message = cachedEmail;
                            context.Response.ContentType = "text/html";
                            answer = true;
                        }
                        Log.D("Network.HttpServer", "Email html");
                    }
                    finally
                    {
                        infoLock.Exit();
                    }
                }
            }
            if (answer)
            {
                context.Response.StatusCode = (int)HttpStatusCode.OK;
            }
            else
            {
                context.Response.StatusCode = (int)HttpStatusCode.NotFound;
            }
            context.Response.ContentLength64 = message.Length;
            try
            {
                Stream output = context.Response.OutputStream;
                if (!output.WriteAsync(message, 0, message.Length).Wait(WriteTimeout) || !output.FlushAsync().Wait(WriteTimeout))
                {
                    Log.D("Network.HttpServer", $"Page stopped reading '{filename}', closing its connection.");
                    context.Response.Abort();
                    return;
                }
            }
            catch (Exception ex)
            {
                Log.E("Network.HttpServer", $"Error attempting to write response.\n{ex.Message}");
            }
            // Off Windows, the response isn't finished until it's closed.
            context.Response.Close();
        }

        /// <summary>
        /// The results page's data: the event, and every result by distance, written the way the results API sends them
        /// so the page works the same as Chronokeep's results website.
        /// </summary>
        private byte[] ResultsData()
        {
            byte[]? output;
            lock (infoLock)
            {
                output = resultsDataCache;
                if (output == null)
                {
                    Event? ev = theEvent;
                    Dictionary<string, List<ApiResult>> results = [];
                    Dictionary<string, string> certifications = [];
                    if (ev != null)
                    {
                        foreach (TimeResult result in participantResults.Values.SelectMany(r => r))
                        {
                            // Unknown runners aren't shown. Backyard DNFs are sent so the page knows who dropped out; it doesn't show them.
                            if (Constants.Timing.CHIPREAD_DUMMYBIB == result.Bib
                                || result.DistanceName.Length < 1)
                            {
                                continue;
                            }
                            if (!results.TryGetValue(result.DistanceName, out List<ApiResult>? distanceResults))
                            {
                                distanceResults = [];
                                results[result.DistanceName] = distanceResults;
                            }
                            DateTime start = resultsStartTimes.GetValueOrDefault(result.RealDistanceName, resultsStartTimes.GetValueOrDefault(result.DistanceName));
                            distanceResults.Add(new ApiResult(ev, result, start, ""));
                        }
                        foreach (Distance d in distanceDictionary.Values.Where(d => d.Certification.Length > 0))
                        {
                            certifications[d.Name] = d.Certification;
                        }
                    }
                    object data = new
                    {
                        @event = ev == null ? null : new
                        {
                            name = ev.Name,
                            year = ev.YearCode,
                            date = ev.LongDate,
                            type = Event.ApiType(ev.EventType),
                            ranking = RankingType.Chip == ev.RankedBy ? "chip" : RankingType.Mixed == ev.RankedBy ? "mixed" : "gun",
                        },
                        certifications,
                        // How each distance is scored, so a mixed event shows each one the right way.
                        types = ev == null ? new Dictionary<string, string>() : distanceDictionary.Values.ToDictionary(d => d.Name, d => Event.ApiType(ev.ScoringType(d))),
                        results = results.OrderBy(r => r.Key, StringComparer.Ordinal).ToDictionary(r => r.Key, r => r.Value),
                    };
                    output = JsonSerializer.SerializeToUtf8Bytes(data);
                    resultsDataCache = output;
                }
            }
            return output;
        }

        /// <summary>
        /// Starts telling a results page when the results change. It's sent "ready" first, then "results" each time they
        /// change and "ping" when nothing has for a while, the same as Chronokeep's results website. The page keeps it open,
        /// so it's sent on its own task rather than the one taking requests.
        /// </summary>
        private void StartResultsStream(HttpListenerResponse response)
        {
            response.StatusCode = (int)HttpStatusCode.OK;
            response.ContentType = "text/event-stream";
            response.Headers["Cache-Control"] = "no-store";
            response.SendChunked = true;
            _ = Task.Run(() => StreamResults(response));
        }

        private async Task StreamResults(HttpListenerResponse response)
        {
            try
            {
                Stream output = response.OutputStream;
                long seen = Interlocked.Read(ref resultsGeneration);
                await WriteStreamEvent(output, "ready");
                while (keepAlive)
                {
                    // Taken before checking for a change, so a change made in between still wakes it.
                    Task changed = Volatile.Read(ref resultsChanged).Task;
                    if (Interlocked.Read(ref resultsGeneration) == seen)
                    {
                        await Task.WhenAny(changed, Task.Delay(StreamPingInterval));
                    }
                    if (!keepAlive)
                    {
                        break;
                    }
                    long now = Interlocked.Read(ref resultsGeneration);
                    if (now != seen)
                    {
                        seen = now;
                        await WriteStreamEvent(output, "results");
                    }
                    else
                    {
                        await WriteStreamEvent(output, "ping");
                    }
                }
            }
            catch (Exception ex)
            {
                // The page was closed or the server stopped.
                Log.D("Network.HttpServer", $"Results stream ended. {ex.Message}");
            }
            finally
            {
                try
                {
                    response.Abort();
                }
                catch (Exception)
                {
                    // Already closed.
                }
            }
        }

        private static async Task WriteStreamEvent(Stream output, string name)
        {
            byte[] message = Encoding.UTF8.GetBytes($"event: {name}\ndata: {{}}\n\n");
            // Throws when the page stops reading, which ends its stream.
            await output.WriteAsync(message).AsTask().WaitAsync(WriteTimeout);
            await output.FlushAsync().WaitAsync(WriteTimeout);
        }

        /// <summary>
        /// The announcer page's data: who to announce, newest first, and when each distance started so the
        /// page can run a clock for it. Times are milliseconds since 1970 by this computer's clock.
        /// </summary>
        private string AnnouncerJson(bool includeUnknown)
        {
            Event? ev;
            Dictionary<string, Participant>? byBib = null;
            List<object> clocks = [];
            List<object>? runners = null;
            long generation;
            long announcerVersion = AnnouncerWorker.Version;
            lock (infoLock)
            {
                ev = theEvent;
                generation = announcerGeneration;
                clocks.AddRange(distanceDictionary.Values.OrderBy(d => d.Name).Select(d => new
                {
                    distance = d.Name,
                    start = distanceStarts.TryGetValue(d.Identifier, out DateTime start) ? new DateTimeOffset(start).ToUnixTimeMilliseconds() : (long?)null,
                }));
                if (announcerCache.TryGetValue(includeUnknown, out var cached)
                    && cached.AnnouncerVersion == announcerVersion
                    && DateTime.Now - cached.Built < AnnouncerCacheAge)
                {
                    runners = cached.Runners;
                }
                else
                {
                    byBib = new(participantBibDictionary);
                }
            }
            if (runners == null)
            {
                runners = [];
                if (ev != null)
                {
                    runners.AddRange(BuildAnnouncerList(ev, byBib!, includeUnknown));
                }
                lock (infoLock)
                {
                    // Results may have changed while the list was built; leave it for the next request to build again.
                    if (generation == announcerGeneration)
                    {
                        announcerCache[includeUnknown] = (DateTime.Now, announcerVersion, runners);
                    }
                }
            }
            // The time is added for every request, since the page sets its clocks from it.
            return JsonSerializer.Serialize(new
            {
                @event = ev == null ? "" : $"{ev.YearCode} {ev.Name}".Trim(),
                now = DateTimeOffset.Now.ToUnixTimeMilliseconds(),
                runners,
                clocks,
            });
        }

        private IEnumerable<object> BuildAnnouncerList(Event ev, Dictionary<string, Participant> byBib, bool includeUnknown)
        {
            return AnnouncerParticipant.Merge(
                    AnnouncerWorker.GetList(),
                    database!.GetTimingResults(ev.Identifier),
                    byBib.GetValueOrDefault,
                    RaceClock.Now.AddSeconds(-1 * Globals.AnnouncerWindow),
                    Globals.SeenWindow,
                    includeUnknown
                    ).Select(a => new
                    {
                        time = a.FinishTime,
                        at = new DateTimeOffset(a.When).ToUnixTimeMilliseconds(),
                        distance = a.Distance,
                        bib = a.Bib,
                        name = a.ParticipantName,
                        cityState = a.CityState,
                        ageGender = a.AgeGender,
                        comments = a.Comments,
                    });
        }

        private void Initialize(IdbInterface iDatabase, int iPort)
        {
            database = iDatabase;
            port = iPort;
            keepAlive = true;

            // Test to ensure we can listen.
            listener = new HttpListener();
            listener.Prefixes.Add(Prefix(host, port));
            if (OperatingSystem.IsWindows())
            {
                // Don't wait long on a page that connects and doesn't finish asking, or leaves a connection idle.
                // Elsewhere HttpListener uses its own, which can't be changed.
                listener.TimeoutManager.HeaderWait = TimeSpan.FromSeconds(15);
                listener.TimeoutManager.EntityBody = TimeSpan.FromSeconds(15);
                listener.TimeoutManager.DrainEntityBody = TimeSpan.FromSeconds(15);
                listener.TimeoutManager.IdleConnection = TimeSpan.FromSeconds(30);
            }
            listener.Start();

            // A background thread, so a server that's still listening can't keep Chronokeep from exiting.
            serverThread = new Thread(Listen) { IsBackground = true, Name = "Chronokeep web server" };
            serverThread.Start();
        }
    }
}

