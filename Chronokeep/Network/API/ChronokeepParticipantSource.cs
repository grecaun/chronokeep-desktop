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
    /// when uploading ({program id}-{entry id}), and only people with a bib are updated. Someone who registered on the
    /// website has another id there too, so they can be in it twice.
    /// </summary>
    internal class ChronokeepParticipantSource(Event theEvent, string uniqueId, Dictionary<string, Distance> distances, HashSet<string> nameless) : MergeSource<ApiPerson>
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
            // Anonymous people are uploaded without a name, so theirs can't be told from another entry of theirs.
            HashSet<string> nameless = [];
            foreach (ApiPerson person in people)
            {
                person.Trim();
                person.FormatData();
                // A person must have a distance and a first or last name. Everything else is optional.
                if (person.Distance.Length < 1 || (person.First.Length < 1 && person.Last.Length < 1))
                {
                    nameless.Add(person.Identifier);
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
            MergeResult result = ParticipantMerger.Merge(database.GetParticipants(theEvent.Identifier), valid, new ChronokeepParticipantSource(theEvent, uniqueId, distances, nameless));
            AddOldBibs(database.GetParticipants(theEvent.Identifier), valid, result);
            // People left alone, such as those edited here since the last upload, still take a check-in
            // from results.
            foreach (ApiPerson person in valid)
            {
                if (!person.CheckedIn || !result.ByKey.TryGetValue(person.Identifier, out Participant? local)) continue;
                if (local.IsCheckedIn) continue;
                local.EventSpecific.CheckIn();
                if (!result.ToAdd.Contains(local) && !result.ToUpdate.Contains(local))
                {
                    result.ToUpdate.Add(local);
                }
            }
            // The website has everyone who was downloaded, so remember that for people it wasn't known for.
            foreach (Participant local in result.ByKey.Values.Where(x => !x.EventSpecific.IsOnWebsite).Distinct().ToList())
            {
                local.EventSpecific.MarkOnWebsite();
                if (!result.ToAdd.Contains(local) && !result.ToUpdate.Contains(local))
                {
                    result.ToUpdate.Add(local);
                }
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
        /// Someone whose bib was changed here keeps it, but could still be wearing the one the website has. The website can also
        /// have them twice with different bibs. A copy of them with the other bib is added, marked as removed, unless someone
        /// already has it.
        /// </summary>
        private static void AddOldBibs(List<Participant> existing, List<ApiPerson> people, MergeResult result)
        {
            HashSet<string> bibs = new(existing.Concat(result.ToAdd).Concat(result.ToUpdate).Select(x => x.Bib), StringComparer.OrdinalIgnoreCase);
            foreach (ApiPerson person in people)
            {
                if (person.Bib.Length < 1 || !result.ByKey.TryGetValue(person.Identifier, out Participant? local)) continue;
                if (local.Bib.Length < 1 || !bibs.Add(person.Bib)) continue;
                Participant old = BibChangedRow(local);
                old.EventSpecific.Bib = person.Bib;
                result.ToAdd.Add(old);
            }
        }

        /// <summary>Records that the website doesn't have anyone in the event, since they were deleted or it's linked to another one.</summary>
        public static void WebsiteEmptied(IdbInterface database, int eventId)
        {
            List<Participant> people = [.. database.GetParticipants(eventId).Where(x => x.EventSpecific.IsOnWebsite)];
            if (people.Count < 1) return;
            people.ForEach(x => x.EventSpecific.MarkNotOnWebsite());
            database.UpdateParticipants(people);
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

        // Someone whose name or distance was changed here still has the old one on the website if they registered there.
        public override Participant? FindSame(ApiPerson item, List<Participant> people)
        {
            if (item.Bib.Length < 1) return null;
            return people.Find(x => x.Bib.Equals(item.Bib, StringComparison.OrdinalIgnoreCase) && SameDetails(item, x) >= 2);
        }

        // How many of their first name, last name and birthdate are the same. Not having a birthdate doesn't count.
        private static int SameDetails(ApiPerson item, Participant local) =>
            (local.FirstName.Equals(item.First, StringComparison.OrdinalIgnoreCase) ? 1 : 0)
            + (local.LastName.Equals(item.Last, StringComparison.OrdinalIgnoreCase) ? 1 : 0)
            + (HasBirthdate(local) && local.Birthdate == item.Birthdate ? 1 : 0);

        private static bool HasBirthdate(Participant person) => person.Birthdate.Length > 0 && person.Birthdate != Birthdates.Default;

        // Without a birthdate, two people with the same name and different bibs could be a parent and child.
        public override bool IsRepeat(ApiPerson item, Participant matched) =>
            HasBirthdate(matched) || matched.Bib.Length < 1 || item.Bib.Length < 1
            || matched.Bib.Equals(item.Bib, StringComparison.OrdinalIgnoreCase);

        public override bool TakeBib(ApiPerson item, Participant matched)
        {
            if (matched.Bib.Length > 0 || item.Bib.Length < 1 || WasEditedLocally(matched)) return false;
            matched.EventSpecific.Bib = item.Bib;
            return true;
        }

        // Only update if a bib exists and it hasn't been changed in Chronokeep since it was uploaded. What was uploaded is
        // newer than another entry of theirs.
        public override bool CanUpdate(ApiPerson item, Participant local) =>
            item.Bib.Length > 0 && !WasEditedLocally(local) && (item.Identifier == LocalKey(local) || !nameless.Contains(LocalKey(local)));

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
