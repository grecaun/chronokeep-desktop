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
using Chronokeep.Objects;
using Chronokeep.Objects.ChronokeepAPI;
using Chronokeep.Timing.API;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Chronokeep.Agents
{
    /// <summary>
    /// Says what an event has on the website and why the rest isn't there, by the same rules uploading uses. People and results
    /// are uploaded separately. Nothing is saved about when something was uploaded.
    /// </summary>
    internal static class UploadStatus
    {
        // Results someone starting over would want to look at.
        private const int LISTED = 20;

        internal static object Of(RaceData race)
        {
            Event theEvent = race.Event;
            if (theEvent.ApiId < 0 || theEvent.ApiEventId.Length < 1)
            {
                return new { Linked = false, Note = "The event isn't linked to a website, so nothing can be uploaded." };
            }
            HashSet<string> distances = [.. race.Distances.Values.Where(d => d is { Upload: true, LinkedDistance: Constants.Timing.DISTANCE_NO_LINKED_ID }).Select(d => d.Name)];
            List<(TimeResult Result, string Why)> staying = [];
            int waiting = 0;
            List<TimeResult> results = race.Results.FindAll(r => !r.IsUploaded());
            foreach (TimeResult result in results)
            {
                string why = WhyNot(race, result, distances);
                if (why.Length > 0)
                {
                    staying.Add((result, why));
                }
                else
                {
                    waiting++;
                }
            }
            List<Participant> people = race.People.FindAll(p => !p.EventSpecific.IsRemoved);
            return new
            {
                Linked = true,
                Results = new
                {
                    Uploaded = race.Results.Count - results.Count,
                    Waiting = waiting,
                    NotUploading = staying.GroupBy(s => s.Why).Select(g => new
                    {
                        Why = g.Key,
                        Count = g.Count(),
                        Bibs = g.Select(s => s.Result.Bib).Where(b => b.Length > 0).Distinct().Take(LISTED).ToList(),
                    }).ToList(),
                },
                People = new
                {
                    Uploaded = people.Count(p => p.EventSpecific is { IsOnWebsite: true, WasEdited: false }),
                    ChangedSince = people.Count(p => p.EventSpecific is { IsOnWebsite: true, WasEdited: true }),
                    NeverUploaded = people.Count(p => !p.EventSpecific.IsOnWebsite),
                },
                Note = "Results are marked as not uploaded when they're recalculated and something about them changed, so waiting doesn't mean the website never had them. They're sent by auto upload, or Manual Upload on the Timing page. "
                    + "People are only sent by uploading them on the Participants page, and the website shows results without that.",
            };
        }

        private static string WhyNot(RaceData race, TimeResult result, HashSet<string> distances)
        {
            if (result.Removed) return "They were removed in registration.";
            if (!ApiController.IsReady(result)) return "It doesn't have a place yet.";
            if (ApiController.IsUnusedDnf(race.Event, result)) return "DNFs in a backyard ultra aren't uploaded.";
            if (!ApiController.ShouldUpload(race.Event, result, distances)) return "Its distance is set to not be uploaded.";
            return ApiController.Refused(new ApiResult(race.Event, result, race.ClockStartOf(race.DistanceOf(race.PersonFor(result.UnknownId))), ""));
        }
    }
}
