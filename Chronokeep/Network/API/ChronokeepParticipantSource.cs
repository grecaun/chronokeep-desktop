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
using Chronokeep.Objects;
using Chronokeep.Objects.ChronokeepAPI;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Chronokeep.Network.API
{
    /// <summary>
    /// People downloaded from Chronokeep Results. They are matched on the id this computer gave them
    /// when uploading ({program id}-{entry id}), and only people with a bib are updated.
    /// </summary>
    internal class ChronokeepParticipantSource(Event theEvent, string uniqueId, Dictionary<string, Distance> distances) : MergeSource<ApiPerson>
    {
        private const int PAGE_SIZE = 50;

        /// <summary>
        /// Saves the downloaded people into the event, adding any distance they name that the event
        /// doesn't have yet.
        /// </summary>
        public static MergeResult Download(IdbInterface database, Event theEvent, List<ApiPerson> people)
        {
            string uniqueId = database.GetAppSetting(Constants.Settings.PROGRAM_UNIQUE_MODIFIER) is AppSetting programId ? $"{programId.Value}-" : "";
            Dictionary<string, Distance> distances = [];
            foreach (Distance d in database.GetDistances(theEvent.Identifier))
            {
                distances[d.Name.ToLower()] = d;
            }
            // A backyard ultra only has one distance, so everyone goes in it.
            Distance? onlyDistance = Constants.Timing.EVENT_TYPE_BACKYARD_ULTRA == theEvent.EventType
                ? distances.Values.Where(d => d.LinkedDistance == Constants.Timing.DISTANCE_NO_LINKED_ID).MinBy(d => d.Identifier)
                : null;
            List<ApiPerson> valid = [];
            foreach (ApiPerson person in people)
            {
                person.Trim();
                person.FormatData();
                // A person must have a distance and a first or last name. Everything else is optional.
                if (person.Distance.Length < 1 || (person.First.Length < 1 && person.Last.Length < 1))
                {
                    continue;
                }
                if (!distances.ContainsKey(person.Distance.ToLower()))
                {
                    if (onlyDistance != null)
                    {
                        person.Distance = onlyDistance.Name;
                    }
                    else
                    {
                        Distance newDistance = new(person.Distance, theEvent.Identifier) { ScoringType = theEvent.ScoringType(null) };
                        newDistance.Identifier = database.AddDistance(newDistance);
                        distances[newDistance.Name.ToLower()] = newDistance;
                        if (Constants.Timing.EVENT_TYPE_BACKYARD_ULTRA == theEvent.EventType) onlyDistance = newDistance;
                    }
                }
                valid.Add(person);
            }
            MergeResult result = ParticipantMerger.Merge(database.GetParticipants(theEvent.Identifier), valid, new ChronokeepParticipantSource(theEvent, uniqueId, distances));
            AddOldBibs(database.GetParticipants(theEvent.Identifier), valid, result);
            // People left alone, such as those edited here since the last upload, still take a check-in
            // from results.
            foreach (ApiPerson person in valid)
            {
                if (!person.CheckedIn || !result.ByKey.TryGetValue(person.Identifier, out Participant? local)) continue;
                if (local.IsCheckedIn || result.ToAdd.Contains(local) || result.ToUpdate.Contains(local)) continue;
                local.EventSpecific.CheckIn();
                result.ToUpdate.Add(local);
            }
            if (result.ToUpdate.Count > 0)
            {
                database.UpdateParticipants(result.ToUpdate);
            }
            if (result.ToAdd.Count > 0)
            {
                database.AddParticipants(result.ToAdd);
            }
            return result;
        }

        /// <summary>
        /// Someone whose bib was changed here keeps it, but could still be wearing the one the website has. A copy of them
        /// with that bib is added, marked as removed, unless someone already has it.
        /// </summary>
        private static void AddOldBibs(List<Participant> existing, List<ApiPerson> people, MergeResult result)
        {
            HashSet<string> bibs = new(existing.Concat(result.ToAdd).Concat(result.ToUpdate).Select(x => x.Bib), StringComparer.OrdinalIgnoreCase);
            foreach (ApiPerson person in people)
            {
                if (person.Bib.Length < 1 || !result.ByKey.TryGetValue(person.Identifier, out Participant? local)) continue;
                if (local.Bib.Length < 1 || !WasEditedLocally(local) || !bibs.Add(person.Bib)) continue;
                Participant old = BibChangedRow(local);
                old.EventSpecific.Bib = person.Bib;
                result.ToAdd.Add(old);
            }
        }

        /// <summary>Gets everyone the website has for an event.</summary>
        /// <param name="onPage">Runs with the number of each page before it's downloaded.</param>
        /// <exception cref="ApiException">The website couldn't be reached.</exception>
        public static async Task<List<ApiPerson>> GetWebsitePeople(ApiObject api, string[] eventIds, Action<int>? onPage = null)
        {
            List<ApiPerson> output = [];
            int page = 1;
            int count;
            do
            {
                onPage?.Invoke(page);
                GetParticipantsResponse response = await ApiHandlers.GetParticipants(api, eventIds[0], eventIds[1], PAGE_SIZE, page);
                count = response.Participants?.Count ?? 0;
                output.AddRange(response.Participants ?? []);
                page++;
            } while (count == PAGE_SIZE);
            Log.D("Network.API.ChronokeepParticipantSource", $"{output.Count} total participants downloaded.");
            return output;
        }

        /// <summary>
        /// Finds who still has a different bib on the website after uploading. It doesn't change the bib of someone it already has.
        /// </summary>
        /// <returns>Their ids on the website.</returns>
        public static HashSet<string> KeptOldBibs(List<ApiPerson> sent, List<ApiPerson> website)
        {
            Dictionary<string, string> bibs = [];
            foreach (ApiPerson person in website)
            {
                bibs[person.Identifier] = person.Bib.Trim();
            }
            // Someone without a bib here can still be given the one from the website.
            return [.. sent.Where(x => x.Bib.Length > 0 && bibs.TryGetValue(x.Identifier, out string? bib) && bib.Length > 0
                && !bib.Equals(x.Bib, StringComparison.OrdinalIgnoreCase)).Select(x => x.Identifier)];
        }

        private Distance DistanceOf(ApiPerson person) => distances[person.Distance.ToLower()];

        public override string LocalKey(Participant local) => $"{uniqueId}{local.EventSpecific.Identifier}";

        public override string Key(ApiPerson item) => item.Identifier;

        public override (string First, string Last, string Birthdate, string Distance) BasicKey(ApiPerson item) =>
            (item.First, item.Last, item.Birthdate, item.Distance);

        // A row kept for an old bib isn't who they are anymore.
        public override bool CanMatchByName(Participant local) =>
            Constants.Registration.Removed(Constants.Registration.BIB_CHANGED) != local.EventSpecific.Removed;

        public override bool IsSamePerson(ApiPerson item, Participant local) => local.IsSimilar(item);

        // Only update if a bib exists and it hasn't been changed in Chronokeep since it was uploaded.
        public override bool CanUpdate(ApiPerson item, Participant local) => item.Bib.Length > 0 && !WasEditedLocally(local);

        public override Participant Updated(ApiPerson person, Participant old) => new(
            old.Identifier,
            person.First.Length > 0 ? person.First : old.FirstName,
            person.Last.Length > 0 ? person.Last : old.LastName,
            old.Street,
            old.City,
            old.State,
            old.Zip,
            person.Birthdate,
            new EventSpecific(
                old.EventSpecific.Identifier,
                theEvent.Identifier,
                DistanceOf(person).Identifier,
                DistanceOf(person).Name,
                person.Bib,
                // checked in here or on results
                old.EventSpecific.CheckedIn == 1 || person.CheckedIn ? 1 : 0,
                old.EventSpecific.Comments,
                old.EventSpecific.Owes,
                old.EventSpecific.Other,
                old.EventSpecific.Status,
                old.EventSpecific.AgeGroupName,
                old.EventSpecific.AgeGroupId,
                person.Anonymous,
                person.Apparel,
                old.EventSpecific.Division,
                old.EventSpecific.Version,
                old.EventSpecific.UploadedVersion
            )
            {
                RegistrationDate = old.EventSpecific.RegistrationDate,
                ExternalId = old.EventSpecific.ExternalId,
                Removed = old.EventSpecific.Removed,
            },
            old.Email,
            old.Phone,
            person.Mobile.Length > 0 ? person.Mobile : old.Mobile,
            old.Parent,
            old.Country,
            old.Street2,
            person.Gender,
            old.EcName,
            old.EcPhone
        );

        public override Participant Created(ApiPerson person) => new(
            person.First,
            person.Last,
            "",
            "",
            "",
            "",
            person.Birthdate,
            new EventSpecific(
                theEvent.Identifier,
                DistanceOf(person).Identifier,
                DistanceOf(person).Name,
                person.Bib,
                person.CheckedIn ? 1 : 0,
                "",
                "",
                "",
                person.Anonymous,
                person.Apparel,
                ""
            ),
            "",
            "",
            person.Mobile,
            "",
            "",
            "",
            person.Gender,
            "",
            ""
        );
    }
}
