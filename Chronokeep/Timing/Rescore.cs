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
using Chronokeep.Network.API;
using Chronokeep.Objects;
using Chronokeep.Timing.Routines;
using Chronokeep.Timing.API;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Chronokeep.Timing
{
    /// <summary>
    /// Scoring works through reads in the order they happened. When something arrives that changes what has
    /// already been scored, such as a late read from a remote reader, everything has to be scored again.
    /// </summary>
    internal static class Rescore
    {
        // What's been sent to the website for each event since it was last cleared, whether or not it has to go up again.
        private static readonly Dictionary<int, HashSet<SentResult>> Sent = [];
        // Events with something on the website that's no longer a result. It's cleared just before the next upload.
        private static readonly HashSet<int> OutOfDate = [];
        // Events with uploaded results that are under a distance or location's old name, with the old names of the
        // distances since results can be taken down by those. It's cleared just before they're uploaded again.
        private static readonly Dictionary<int, HashSet<string>> Renamed = [];
        // The website link each event had when it was unlinked, in case it's linked to the same one again.
        private static readonly Dictionary<int, (int ApiId, string ApiEventId)> OldLinks = [];
        private static readonly Lock UploadedLock = new();

        // What the website tells results apart by. Uploading replaces the rest, such as the time or place.
        internal readonly record struct SentResult(int EventSpecificId, string UnknownId, string Distance, int LocationId, string Segment, int Occurrence);

        /// <summary>
        /// Checks if the event needs to be scored again from the start.
        /// </summary>
        public static bool Needed(Event theEvent, IdbInterface database, TimingDictionary dictionary)
        {
            List<ChipRead> reads = database.GetUsefulChipReads(theEvent.Identifier);
            Dictionary<string, DateTime> lastScored = [];
            foreach (ChipRead read in reads)
            {
                if (read.Status is not (Constants.Timing.CHIPREAD_STATUS_USED or Constants.Timing.CHIPREAD_STATUS_STARTTIME or Constants.Timing.CHIPREAD_STATUS_AUTO_DNF)) continue;
                string person = Identifier(read);
                if (!lastScored.TryGetValue(person, out DateTime last) || last < read.Time)
                {
                    lastScored[person] = read.Time;
                }
            }
            // In a backyard ultra a DNF goes on the first hour someone didn't complete, so a read from before it can move it.
            if (Constants.Timing.EVENT_TYPE_BACKYARD_ULTRA == theEvent.EventType
                && reads.Exists(x => Constants.Timing.CHIPREAD_STATUS_DNF == x.Status))
            {
                HashSet<string> droppedOut = [.. database.GetTimingResults(theEvent.Identifier).Where(x => x.IsDnf()).Select(x => x.UnknownId)];
                foreach (ChipRead read in reads.Where(x => Constants.Timing.CHIPREAD_STATUS_DNF == x.Status))
                {
                    string person = Identifier(read);
                    if (droppedOut.Contains(person) && (!lastScored.TryGetValue(person, out DateTime last) || last < read.Time))
                    {
                        lastScored[person] = read.Time;
                    }
                }
            }
            Dictionary<string, ChipRead> dnfs = [];
            HashSet<string> dnss = [];
            foreach (ChipRead read in reads)
            {
                string person = Identifier(read);
                if (person.Length < 1) continue;
                switch (read.Status)
                {
                    // A read from before one that's already been scored, unless it's from before their start.
                    case Constants.Timing.CHIPREAD_STATUS_NONE:
                        if (lastScored.TryGetValue(person, out DateTime last) && read.Time < last
                            && !dictionary.DnsBibs.Contains(read.Bib) && !IsBeforeStart(theEvent, read, dictionary))
                        {
                            Log.D("Timing.Rescore", "Late read found.");
                            return true;
                        }
                        break;
                    case Constants.Timing.CHIPREAD_STATUS_DNF:
                        // Someone can be entered more than once. Scoring uses the last one, or the first when it's a time based distance.
                        bool first = Constants.Timing.EVENT_TYPE_TIME == ScoringFilter.TypeOf(theEvent, dictionary, read);
                        if (!dnfs.TryGetValue(person, out ChipRead? known) || (first ? read.Time < known.Time : read.Time > known.Time))
                        {
                            dnfs[person] = read;
                        }
                        break;
                    case Constants.Timing.CHIPREAD_STATUS_DNS:
                        if (dictionary.DnsBibs.Contains(read.Bib) || dictionary.DnsChips.Contains(read.ChipNumber))
                        {
                            dnss.Add(person);
                        }
                        break;
                }
            }
            if (dnfs.Count < 1 && dnss.Count < 1) return false;
            foreach (TimeResult result in database.GetTimingResults(theEvent.Identifier))
            {
                // Someone who did not start can't have any other result.
                if (dnss.Contains(result.UnknownId) && !result.IsDns())
                {
                    Log.D("Timing.Rescore", "DNS found for someone already scored.");
                    return true;
                }
                // Someone who did not finish can't have a finish, or anything from after they dropped.
                if (dnfs.TryGetValue(result.UnknownId, out ChipRead? dnf)
                    && !result.IsDnf() && Constants.Timing.SEGMENT_START != result.SegmentId
                    && (result.SystemTime > dnf.Time || (result.Finish && Constants.Timing.EVENT_TYPE_DISTANCE == ScoringFilter.TypeOf(theEvent, dictionary, result))))
                {
                    Log.D("Timing.Rescore", "DNF found for someone already scored.");
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Checks if there are DNF or DNS entries that haven't been scored. They're never marked as unprocessed, so
        /// otherwise they'd wait for the next read.
        /// </summary>
        public static bool Unscored(Event theEvent, IdbInterface database, TimingDictionary dictionary)
        {
            List<ChipRead> entries = [.. database.GetUsefulChipReads(theEvent.Identifier)
                .Where(x => x.Status is Constants.Timing.CHIPREAD_STATUS_DNF or Constants.Timing.CHIPREAD_STATUS_DNS)];
            if (entries.Count < 1) return false;
            HashSet<string> scored = [.. database.GetTimingResults(theEvent.Identifier).Where(x => x.IsDnf() || x.IsDns()).Select(x => x.UnknownId)];
            // Time based events don't have DNF results, but the participant is finished. Someone in a backyard ultra
            // who completed every loop doesn't have one either, but they have started.
            Dictionary<string, int> statuses = [];
            foreach (Participant person in database.GetParticipants(theEvent.Identifier).OrderByDescending(x => x.EventSpecific.IsRemoved))
            {
                statuses[person.Bib] = person.Status;
            }
            foreach (ChipRead entry in entries.Where(x => !scored.Contains(Identifier(x))))
            {
                int status = statuses.GetValueOrDefault(entry.Bib, -1);
                int scoringType = ScoringFilter.TypeOf(theEvent, dictionary, entry);
                bool dns = Constants.Timing.CHIPREAD_STATUS_DNS == entry.Status;
                // DNS takes over from DNF.
                if (dns ? dictionary.DnsBibs.Contains(entry.Bib) || dictionary.DnsChips.Contains(entry.ChipNumber)
                    : Constants.Timing.EVENT_TYPE_DISTANCE == scoringType ? Identifier(entry).Length > 0
                    : Constants.Timing.EVENT_TYPE_TIME == scoringType ? status is Constants.Timing.EVENTSPECIFIC_UNKNOWN or Constants.Timing.EVENTSPECIFIC_STARTED
                    : Constants.Timing.EVENTSPECIFIC_UNKNOWN == status)
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Gets the bib, and what scoring uses about everyone including their chips, to compare with after downloading people.
        /// </summary>
        public static Dictionary<int, (string Bib, string Details)> GetPeople(Event theEvent, IdbInterface database)
        {
            Dictionary<int, (string, string)> output = [];
            // A chip that's been given to someone, or taken away, changes whose reads are whose.
            Dictionary<string, string> chips = database.GetBibChips(theEvent.Identifier)
                .GroupBy(x => x.Bib).ToDictionary(x => x.Key, x => string.Join(',', x.Select(y => y.Chip).Order(StringComparer.Ordinal)));
            foreach (Participant person in database.GetParticipants(theEvent.Identifier))
            {
                output[person.EventSpecific.Identifier] = (person.Bib,
                    $"{person.Bib}\u001f{person.FirstName}\u001f{person.LastName}\u001f{person.Gender}\u001f{person.Birthdate}\u001f{person.EventSpecific.DistanceIdentifier}\u001f{person.EventSpecific.IsRemoved}\u001f{chips.GetValueOrDefault(person.Bib, "")}");
            }
            return output;
        }

        /// <summary>
        /// Checks if people with reads were added, changed, or removed, so their results have to be worked out again.
        /// </summary>
        /// <param name="theEvent">The event.</param>
        /// <param name="database">The database.</param>
        /// <param name="before">Everyone before the change, from <see cref="GetPeople"/>.</param>
        /// <returns>True if the event needs to be scored again.</returns>
        public static bool PeopleChanged(Event theEvent, IdbInterface database, Dictionary<int, (string Bib, string Details)> before)
        {
            Dictionary<int, (string Bib, string Details)> after = GetPeople(theEvent, database);
            HashSet<string> bibs = [];
            foreach (int id in before.Keys.Union(after.Keys))
            {
                bool was = before.TryGetValue(id, out (string Bib, string Details) old);
                bool still = after.TryGetValue(id, out (string Bib, string Details) now);
                if (was && still && old.Details == now.Details) continue;
                if (was) bibs.Add(old.Bib);
                if (still) bibs.Add(now.Bib);
            }
            bibs.Remove(Constants.Timing.CHIPREAD_DUMMYBIB);
            bibs.Remove("");
            return bibs.Count > 0 && database.GetChipReads(theEvent.Identifier).Exists(read => bibs.Contains(read.Bib));
        }

        private static string Identifier(ChipRead read)
        {
            string output = "";
            if (Constants.Timing.CHIPREAD_DUMMYBIB != read.Bib)
            {
                output = TimeResult.BibToIdentifier(read.Bib);
            }
            else if (Constants.Timing.CHIPREAD_DUMMYCHIP != read.ChipNumber)
            {
                output = TimeResult.ChipToIdentifier(read.ChipNumber);
            }
            return output;
        }

        private static bool IsBeforeStart(Event theEvent, ChipRead read, TimingDictionary dictionary)
        {
            (long Seconds, int Milliseconds) start = dictionary.DistanceStartDict[0];
            // The start offset of a backyard ultra is its interval, so everyone there starts with the event.
            if (Constants.Timing.EVENT_TYPE_BACKYARD_ULTRA != theEvent.EventType
                && dictionary.ParticipantBibDictionary.TryGetValue(read.Bib, out Participant? person)
                && dictionary.DistanceStartDict.TryGetValue(person.EventSpecific.DistanceIdentifier, out (long Seconds, int Milliseconds) distanceStart))
            {
                start = distanceStart;
            }
            return read.TimeSeconds < start.Seconds || (read.TimeSeconds == start.Seconds && read.TimeMilliseconds < start.Milliseconds);
        }

        internal static (int, int, int, string) Key(TimeResult result) => (result.EventSpecificId, result.LocationId, result.Occurrence, result.UnknownId);

        private static string Values(TimeResult result) =>
            $"{result.SegmentId} {result.Time} {result.ChipTime} {result.LapTime} {result.Place} {result.GenderPlace} {result.AgePlace} {result.DivisionPlace} {result.IsDnf()} {result.IsDns()} {result.Done}";

        /// <summary>
        /// Gets what has been uploaded, to compare with after scoring the event again.
        /// </summary>
        public static Dictionary<(int, int, int, string), string> GetUploaded(Event theEvent, IdbInterface database)
        {
            Dictionary<(int, int, int, string), string> output = [];
            foreach (TimeResult result in database.GetTimingResults(theEvent.Identifier).Where(x => x.IsUploaded()))
            {
                output[Key(result)] = Values(result);
            }
            return output;
        }

        /// <summary>
        /// Keeps uploaded results marked as uploaded if scoring the event again didn't change them.
        /// </summary>
        /// <param name="theEvent">The event that was scored again.</param>
        /// <param name="database">The database.</param>
        /// <param name="uploaded">What had been uploaded before it was.</param>
        public static void KeepUploaded(Event theEvent, IdbInterface database, Dictionary<(int, int, int, string), string> uploaded)
        {
            List<TimeResult> same = [.. database.GetTimingResults(theEvent.Identifier)
                .Where(x => uploaded.TryGetValue(Key(x), out string? old) && Values(x) == old)];
            foreach (TimeResult result in same)
            {
                result.Uploaded = Constants.Timing.TIMERESULT_UPLOADED_TRUE;
            }
            database.SetUploadedTimingResults(same);
        }

        /// <summary>
        /// Gets everything the website has for a result, since someone marked finished has a DNF go up with theirs.
        /// </summary>
        internal static List<SentResult> ToSent(TimeResult result)
        {
            List<SentResult> output = [new(result.EventSpecificId, result.UnknownId, result.DistanceName, result.LocationId, result.SegmentName, result.Occurrence)];
            if (result.Done)
            {
                output.Add(new(result.EventSpecificId, "", result.DistanceName, Constants.Timing.LOCATION_DUMMY, "DNF", 0));
            }
            return output;
        }

        /// <summary>
        /// Keeps track of the uploaded results that are about to be reset or removed. Ones uploaded before Chronokeep was last
        /// opened are only known from this.
        /// </summary>
        public static void Remember(int eventId, IEnumerable<TimeResult> results) =>
            RecordSent(eventId, results.Where(x => x.IsUploaded()).SelectMany(ToSent));

        /// <summary>
        /// Keeps track of what's being sent to the website. It could get there even if the upload fails.
        /// </summary>
        public static void RecordSent(int eventId, IEnumerable<SentResult> results)
        {
            List<SentResult> sending = [.. results];
            if (sending.Count < 1) return;
            lock (UploadedLock)
            {
                if (!Sent.TryGetValue(eventId, out HashSet<SentResult>? known))
                {
                    known = [];
                    Sent[eventId] = known;
                }
                known.UnionWith(sending);
            }
        }

        /// <summary>
        /// Checks if anything sent to the website is no longer a result that's uploaded.
        /// </summary>
        public static bool HasGone(Event theEvent, IdbInterface database)
        {
            HashSet<SentResult> sent;
            lock (UploadedLock)
            {
                if (!Sent.TryGetValue(theEvent.Identifier, out HashSet<SentResult>? known)) return false;
                sent = [.. known];
            }
            return !sent.IsSubsetOf(database.GetTimingResults(theEvent.Identifier)
                .Where(x => !x.Removed && !ApiController.IsUnusedDnf(theEvent, x)).SelectMany(ToSent));
        }

        /// <summary>
        /// Checks what's been sent to the website after results could have changed. If any of it is gone, the website is cleared
        /// just before the next upload, so it's never left empty with nothing about to replace it.
        /// </summary>
        public static void CheckSent(Event theEvent, IdbInterface database)
        {
            if (!HasGone(theEvent, database)) return;
            Log.D("Timing.Rescore", "Something uploaded is no longer a result.");
            ClearBeforeUpload(theEvent.Identifier);
        }

        /// <summary>
        /// Forgets what had been uploaded, for when the website has been cleared.
        /// </summary>
        public static void WebsiteCleared(int eventId)
        {
            lock (UploadedLock)
            {
                Sent.Remove(eventId);
                OutOfDate.Remove(eventId);
                Renamed.Remove(eventId);
            }
        }

        /// <summary>
        /// Gets the names of the distances with results on the website.
        /// </summary>
        public static HashSet<string> UploadedDistances(Event theEvent, IdbInterface database)
        {
            HashSet<string> output = [.. database.GetTimingResults(theEvent.Identifier).Where(x => x.IsUploaded()).Select(x => x.DistanceName)];
            lock (UploadedLock)
            {
                // Ones being worked out again aren't marked as uploaded anymore, but they're still there.
                output.UnionWith(Sent.GetValueOrDefault(theEvent.Identifier, []).Select(x => x.Distance));
            }
            return output;
        }

        /// <summary>
        /// Forgets that a removed distance's results were uploaded, so the website isn't cleared because they're gone.
        /// </summary>
        public static void ForgetDistances(int eventId, HashSet<string> names)
        {
            lock (UploadedLock)
            {
                if (Sent.TryGetValue(eventId, out HashSet<SentResult>? known))
                {
                    known.RemoveWhere(x => names.Contains(x.Distance));
                }
            }
        }

        /// <summary>
        /// Removes the results of distances that are gone just before the next upload, for when the website couldn't be reached.
        /// </summary>
        public static void RemoveBeforeUpload(int eventId, IEnumerable<string> names) => AddRenamed(eventId, names);

        /// <summary>
        /// Marks a distance's results as not uploaded after they're removed from the website, so they all go up if it's uploaded again.
        /// </summary>
        /// <param name="theEvent">The event.</param>
        /// <param name="database">The database.</param>
        /// <param name="names">The distance's name, and any other it was uploaded with.</param>
        public static void DistanceRemoved(Event theEvent, IdbInterface database, HashSet<string> names)
        {
            ForgetDistances(theEvent.Identifier, names);
            List<TimeResult> results = [.. database.GetTimingResults(theEvent.Identifier).Where(x => names.Contains(x.DistanceName))];
            foreach (TimeResult result in results)
            {
                result.Uploaded = Constants.Timing.TIMERESULT_UPLOADED_FALSE;
            }
            database.SetUploadedTimingResults(results);
        }

        /// <summary>
        /// Uploads results again after distances are renamed, since the website has them under the old names. It's cleared
        /// just before the next upload. Does nothing if none of their results were uploaded.
        /// </summary>
        /// <param name="theEvent">The event.</param>
        /// <param name="database">The database, with the new names saved.</param>
        /// <param name="renamed">The old and new name of each distance.</param>
        public static void DistancesRenamed(Event theEvent, IdbInterface database, List<(string Old, string New)> renamed)
        {
            Dictionary<string, string> names = [];
            foreach ((string oldName, string newName) in renamed)
            {
                names[oldName] = newName;
            }
            bool sent = false;
            lock (UploadedLock)
            {
                if (Sent.TryGetValue(theEvent.Identifier, out HashSet<SentResult>? known) && known.Any(x => names.ContainsKey(x.Distance)))
                {
                    sent = true;
                    // They're still results, so only the old name has to be cleared.
                    Sent[theEvent.Identifier] = [.. known.Select(x => x with { Distance = names.GetValueOrDefault(x.Distance, x.Distance) })];
                }
            }
            HashSet<string> newNames = [.. renamed.Select(x => x.New)];
            List<TimeResult> results = [.. database.GetTimingResults(theEvent.Identifier)
                .Where(x => x.IsUploaded() && newNames.Contains(x.DistanceName))];
            if (results.Count < 1 && !sent) return;
            AddRenamed(theEvent.Identifier, renamed.Select(x => x.Old));
            // Saved, so they still replace what's on the website if Chronokeep is closed before the next upload.
            foreach (TimeResult result in results)
            {
                result.Uploaded = Constants.Timing.TIMERESULT_UPLOADED_FALSE;
            }
            database.SetUploadedTimingResults(results);
        }

        /// <summary>
        /// Uploads results again after locations are renamed. The website tells results apart by location name, so the ones
        /// under the old name have to be cleared, which is done just before the next upload.
        /// </summary>
        /// <param name="theEvent">The event.</param>
        /// <param name="database">The database.</param>
        /// <param name="locations">The identifiers of the renamed locations.</param>
        public static void LocationsRenamed(Event theEvent, IdbInterface database, HashSet<int> locations)
        {
            List<TimeResult> results = [.. database.GetTimingResults(theEvent.Identifier).Where(x => locations.Contains(x.LocationId))];
            bool sent;
            lock (UploadedLock)
            {
                sent = Sent.TryGetValue(theEvent.Identifier, out HashSet<SentResult>? known) && known.Any(x => locations.Contains(x.LocationId));
            }
            // Ones being uploaded now could already have been sent with the old name.
            if (sent || results.Exists(x => x.IsUploaded()) || (results.Count > 0 && ApiController.IsUploading()))
            {
                AddRenamed(theEvent.Identifier, []);
            }
        }

        private static void AddRenamed(int eventId, IEnumerable<string> distances)
        {
            lock (UploadedLock)
            {
                if (!Renamed.TryGetValue(eventId, out HashSet<string>? names))
                {
                    names = [];
                    Renamed[eventId] = names;
                }
                names.UnionWith(distances);
            }
        }

        // Whether anything's been scored that can go up in place of what's on the website.
        private static bool HasReplacement(int eventId, IdbInterface database) =>
            database.GetTimingResults(eventId).Exists(x => Constants.Timing.SEGMENT_START != x.SegmentId && !x.Removed && ApiController.IsReady(x));

        /// <summary>
        /// Keeps the event's website link, for when it's about to be unlinked.
        /// </summary>
        public static void Unlinking(Event theEvent)
        {
            lock (UploadedLock)
            {
                OldLinks[theEvent.Identifier] = (theEvent.ApiId, theEvent.ApiEventId);
            }
        }

        /// <summary>
        /// Marks every result and participant as not uploaded after linking the event, since a different website doesn't have any of them.
        /// Does nothing if it was linked to the same one before.
        /// </summary>
        public static void Linked(Event theEvent, IdbInterface database)
        {
            lock (UploadedLock)
            {
                if (OldLinks.Remove(theEvent.Identifier, out (int ApiId, string ApiEventId) old)
                    && old == (theEvent.ApiId, theEvent.ApiEventId)) return;
            }
            MarkNotUploaded(theEvent, database);
            ChronokeepParticipantSource.WebsiteEmptied(database, theEvent.Identifier);
            // What was uploaded to the old website isn't on this one, so there's nothing to take down.
            WebsiteCleared(theEvent.Identifier);
        }

        /// <summary>
        /// Clears the website if it has something that's no longer a result or is under an old name, and marks everything to be uploaded again.
        /// Used right before uploading. Throws if the website can't be reached, and it's tried again at the next upload.
        /// </summary>
        public static async Task ClearOutOfDate(Event theEvent, ApiObject api, string[] eventIds, IdbInterface database)
        {
            bool renamed;
            lock (UploadedLock)
            {
                renamed = !OutOfDate.Contains(theEvent.Identifier);
                if (renamed && !Renamed.ContainsKey(theEvent.Identifier)) return;
            }
            // Results under an old name are better than none, so they're left up until there's something to replace them.
            if (renamed && !HasReplacement(theEvent.Identifier, database)) return;
            // An upload that's already going would put old results back, so it's left for the next one.
            if (ApiController.IsUploading()) return;
            await DeleteUploaded(theEvent, api, eventIds, database);
            MarkNotUploaded(theEvent, database);
            WebsiteCleared(theEvent.Identifier);
        }

        /// <summary>
        /// Clears the website just before the next upload, for when it couldn't be reached to clear it now or has something
        /// that's gone.
        /// </summary>
        public static void ClearBeforeUpload(int eventId)
        {
            lock (UploadedLock)
            {
                OutOfDate.Add(eventId);
            }
        }

        /// <summary>
        /// Deletes the event's results from the website, or only those of the distances being uploaded if it's set to upload
        /// specific ones. Includes the old names of renamed distances. Throws if the website can't be reached.
        /// </summary>
        internal static async Task DeleteUploaded(Event theEvent, ApiObject api, string[] eventIds, IdbInterface database)
        {
            if (theEvent.UploadSpecific)
            {
                HashSet<string> names = [.. database.GetDistances(theEvent.Identifier)
                    .Where(d => d is { Upload: true, LinkedDistance: Constants.Timing.DISTANCE_NO_LINKED_ID })
                    .Select(d => d.Name)];
                lock (UploadedLock)
                {
                    names.UnionWith(Renamed.GetValueOrDefault(theEvent.Identifier, []));
                }
                foreach (string name in names)
                {
                    await ApiHandlers.DeleteDistanceResults(api, eventIds[0], eventIds[1], name);
                }
            }
            else
            {
                await ApiHandlers.DeleteResults(api, eventIds[0], eventIds[1]);
            }
        }

        /// <summary>Marks every result of the event to be uploaded again, which replaces what the website has.</summary>
        internal static void MarkNotUploaded(Event theEvent, IdbInterface database)
        {
            List<TimeResult> results = database.GetTimingResults(theEvent.Identifier);
            foreach (TimeResult result in results)
            {
                result.Uploaded = Constants.Timing.TIMERESULT_UPLOADED_FALSE;
            }
            database.SetUploadedTimingResults(results);
        }
    }
}
