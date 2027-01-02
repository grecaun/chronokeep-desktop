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
using Chronokeep.Maps;
using Chronokeep.Network.API;
using Chronokeep.Objects;
using Chronokeep.Objects.ChronokeepAPI;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;

namespace Chronokeep.Timing.API
{
    /// <summary>
    /// Sends an event's distances, segments and courses to the website. They go together and replace everything the
    /// website has for the event, so one that's renamed or removed here doesn't stay there.
    /// </summary>
    internal static class CourseUpload
    {
        // What was last sent to each event on each results API, so it's only sent again once something changes.
        private static readonly Dictionary<string, string> Sent = [];

        private static readonly Dictionary<int, string> DistanceUnits = new()
        {
            { Constants.Distances.FEET, "ft" },
            { Constants.Distances.KILOMETERS, "km" },
            { Constants.Distances.METERS, "m" },
            { Constants.Distances.YARDS, "yd" },
            { Constants.Distances.MILES, "mi" }
        };

        private static string SentKey(ApiObject api, string[] eventIds) => $"{api.Url}|{eventIds[0]}|{eventIds[1]}";

        /// <summary>
        /// Gets everything the website needs to know about an event's distances.
        /// </summary>
        /// <param name="database">The database the event is in.</param>
        /// <param name="theEvent">The event.</param>
        /// <param name="eventIds">The event's slug and year on the website.</param>
        internal static AddCoursesRequest ToSend(IdbInterface database, Event theEvent, string[] eventIds)
        {
            AddCoursesRequest output = new()
            {
                Slug = eventIds[0],
                Year = eventIds[1],
            };
            List<Distance> distances = [.. database.GetDistances(theEvent.Identifier).OrderBy(d => d.Name)];
            Dictionary<int, Distance> byId = [];
            // The website refuses everything if any of it doesn't have a name.
            distances.RemoveAll(d => string.IsNullOrWhiteSpace(d.Name));
            foreach (Distance d in distances)
            {
                byId[d.Identifier] = d;
                output.Distances.Add(new ApiDistance
                {
                    Name = d.Name.Trim(),
                    Certification = d.Certification.Trim(),
                    DistanceValue = Math.Max(0, d.DistanceValue),
                    DistanceUnit = DistanceUnits.GetValueOrDefault(d.DistanceUnit, ""),
                });
            }
            Dictionary<int, string> locations = [];
            List<TimingLocation> saved = database.GetTimingLocations(theEvent.Identifier);
            List<Segment> segments = database.GetSegments(theEvent.Identifier);
            foreach (TimingLocation l in saved)
            {
                locations[l.Identifier] = string.IsNullOrWhiteSpace(l.Name) ? "Unnamed" : l.Name;
            }
            locations[Constants.Timing.LOCATION_ANNOUNCER] = "Announcer";
            locations[Constants.Timing.LOCATION_FINISH] = "Finish";
            locations[Constants.Timing.LOCATION_START] = "Start";
            // Each time through a loop is its own segment on the website.
            foreach (List<Segment> course in CourseLayout.Course(theEvent, segments, distances).Values)
            {
                foreach (Segment seg in course)
                {
                    if (!locations.TryGetValue(seg.LocationId, out string? location)) continue;
                    if (!byId.TryGetValue(seg.DistanceId, out Distance? distance)) continue;
                    int scoringType = theEvent.ScoringType(distance);
                    // The last time through a loop that ends at the distance's finish is the finish, which is added below.
                    if (Constants.Timing.EVENT_TYPE_DISTANCE == scoringType && seg is { IsLoop: true, LocationId: Constants.Timing.LOCATION_FINISH }
                        && seg.LoopNumber == seg.LoopCount && seg.LoopEnd == distance.FinishOccurrence) continue;
                    // The website needs a name.
                    string name = seg.Name.Trim().Length > 0 ? seg.Name : location;
                    output.Segments.Add(new ApiSegment
                    {
                        Location = location,
                        DistanceName = distance.Name.Trim(),
                        Name = CourseLayout.NameOf(name, seg, seg.LoopNumber, seg.LoopEnd, distance, scoringType),
                        DistanceValue = seg.CumulativeDistance,
                        DistanceUnit = DistanceUnits.GetValueOrDefault(seg.DistanceUnit, "mi"),
                        Gps = seg.Gps,
                        MapLink = seg.MapLink,
                    });
                }
            }
            // Add the finish of each distance.
            foreach (Distance d in distances)
            {
                if (Constants.Timing.DISTANCE_NO_LINKED_ID == d.LinkedDistance && DistanceUnits.TryGetValue(d.DistanceUnit, out string? unit))
                {
                    output.Segments.Add(new ApiSegment
                    {
                        Location = "Finish",
                        DistanceName = d.Name.Trim(),
                        Name = "Finish",
                        DistanceValue = d.DistanceValue,
                        DistanceUnit = unit,
                    });
                }
            }
            // The website can't use a segment without a distance.
            output.Segments.RemoveAll(x => x.DistanceValue <= 0);
            foreach (Course course in database.GetCourses(theEvent.Identifier).OrderBy(c => c.DistanceId))
            {
                if (byId.TryGetValue(course.DistanceId, out Distance? distance) && course.Gpx.Length > 0)
                {
                    output.Courses.Add(new ApiCourse
                    {
                        DistanceName = distance.Name.Trim(),
                        // A map can have been saved without some of its segments, or before their distances were changed.
                        Gpx = CourseSegments.Fit(theEvent, distance, segments, saved, course.Gpx).Gpx,
                    });
                }
            }
            return output;
        }

        /// <summary>
        /// Sends the event's distances, segments and courses.
        /// </summary>
        /// <returns>False if the event has courses but the website is too old to take them. The rest was still sent.</returns>
        /// <exception cref="ApiException">The website didn't take them.</exception>
        public static async Task<bool> Send(ApiObject api, string[] eventIds, IdbInterface database, Event theEvent)
        {
            AddCoursesRequest sending = ToSend(database, theEvent, eventIds);
            return await Send(api, eventIds, sending, JsonSerializer.Serialize(sending));
        }

        private static async Task<bool> Send(ApiObject api, string[] eventIds, AddCoursesRequest sending, string written)
        {
            bool output = true;
            Log.D("API.CourseUpload", $"Sending {sending.Distances.Count} distances, {sending.Segments.Count} segments and {sending.Courses.Count} courses.");
            if (!await ApiHandlers.AddCourses(api, sending))
            {
                await SendSeparately(api, eventIds, sending);
                output = sending.Courses.Count < 1;
            }
            lock (Sent)
            {
                Sent[SentKey(api, eventIds)] = written;
            }
            return output;
        }

        /// <summary>
        /// Sends the distances and segments the way websites from before courses take them.
        /// </summary>
        private static async Task SendSeparately(ApiObject api, string[] eventIds, AddCoursesRequest sending)
        {
            Log.D("API.CourseUpload", "The website doesn't take courses. Sending distances and segments separately.");
            // They only take distances with a certification.
            List<ApiDistance> certified = sending.Distances.FindAll(d => d.Certification.Length > 0);
            if (certified.Count > 0)
            {
                GetDistancesResponse response = await ApiHandlers.AddDistances(api, eventIds[0], eventIds[1], certified);
                if (response.Distances.Count != certified.Count)
                {
                    throw new ApiException("Error uploading distances. Uploaded count doesn't match.");
                }
            }
            if (sending.Segments.Count > 0)
            {
                AddSegmentsResponse response = await ApiHandlers.AddSegments(api, eventIds[0], eventIds[1], sending.Segments);
                if (response.Segments.Count != sending.Segments.Count)
                {
                    throw new ApiException("Error uploading segments. Uploaded count doesn't match.");
                }
            }
        }

        /// <summary>
        /// Sends the event's distances, segments and courses if any changed since they were last sent. A failure is only
        /// logged, so it never stops results from going up; they're tried again next time.
        /// </summary>
        /// <returns>Whether they were sent, or null if sending them failed.</returns>
        public static async Task<bool?> SendChanged(ApiObject api, string[] eventIds, IdbInterface database, Event theEvent)
        {
            try
            {
                AddCoursesRequest sending = ToSend(database, theEvent, eventIds);
                string written = JsonSerializer.Serialize(sending);
                // An event without distances has nothing to show, so what's on the website is left alone.
                bool changed = sending.Distances.Count > 0;
                lock (Sent)
                {
                    if (Sent.TryGetValue(SentKey(api, eventIds), out string? sent) && sent == written)
                    {
                        changed = false;
                    }
                }
                if (changed)
                {
                    await Send(api, eventIds, sending, written);
                }
                return changed;
            }
            catch (Exception ex)
            {
                Log.E("API.CourseUpload", $"Error sending distances, segments and courses, will try again. {ex.Message}");
                return null;
            }
        }

        /// <summary>
        /// Removes the event's distances, segments and courses from the website. The next upload sends them again.
        /// </summary>
        /// <exception cref="ApiException">The website didn't remove them.</exception>
        public static async Task Delete(ApiObject api, string[] eventIds)
        {
            // Part of them could be gone even if this fails.
            Forget(api, eventIds);
            if (!await ApiHandlers.DeleteCourses(api, eventIds[0], eventIds[1]))
            {
                await ApiHandlers.DeleteDistances(api, eventIds[0], eventIds[1]);
                await ApiHandlers.DeleteSegments(api, eventIds[0], eventIds[1]);
            }
        }

        /// <summary>Forgets what was sent to an event, so it's sent again.</summary>
        internal static void Forget(ApiObject api, string[] eventIds)
        {
            lock (Sent)
            {
                Sent.Remove(SentKey(api, eventIds));
            }
        }
    }
}
