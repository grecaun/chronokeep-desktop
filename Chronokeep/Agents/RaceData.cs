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

using Chronokeep.Constants;
using Chronokeep.Database.SQLite;
using Chronokeep.Helpers;
using Chronokeep.Objects;
using Chronokeep.Timing;
using System;
using System.Collections.Generic;
using System.Data.SQLite;
using System.Linq;

namespace Chronokeep.Agents
{
    /// <summary>
    /// One event as it was when the database was copied, with everything linked together the way scoring links it. People are
    /// known by the same identifier results have: Bib:12, or Chip:ABC for a chip that isn't anyone's.
    /// </summary>
    internal sealed class RaceData
    {
        // Reads this recent mean the race is still being timed.
        private static readonly TimeSpan StillRacing = TimeSpan.FromMinutes(30);

        /// <summary>A crossing on a distance's course: where it is, which crossing of its reader, and how far in when that's known.</summary>
        internal sealed record Point(string Name, int LocationId, int Occurrence, int SegmentId, int Loop, double? Meters);

        internal Event Event { get; }
        internal DateTime AsOf { get; }
        internal IReadOnlyDictionary<int, Distance> Distances { get; }
        internal IReadOnlyDictionary<int, TimingLocation> Locations { get; }
        internal List<Segment> Segments { get; }
        /// <summary>Everyone in the event, including people the registration system removed.</summary>
        internal List<Participant> People { get; }
        internal List<BibChipAssociation> Chips { get; }
        internal ILookup<string, string> ChipsByBib { get; }
        internal HashSet<string> IgnoredChips { get; }
        /// <summary>Every read in order. Announcer reads are left out, since they're never scored.</summary>
        internal List<ChipRead> Reads { get; }
        internal IReadOnlyDictionary<int, ChipRead> ReadById { get; }
        internal ILookup<string, ChipRead> ReadsOf { get; }
        internal List<TimeResult> Results { get; }
        internal ILookup<string, TimeResult> ResultsOf { get; }
        /// <summary>The course map each distance uses, by the distance's identifier.</summary>
        internal IReadOnlyDictionary<int, Course> Courses { get; }

        private readonly Dictionary<string, Participant> byBib = [];
        private readonly Dictionary<int, List<Point>> courses = [];

        internal RaceData(Event theEvent, SQLiteConnection connection, DateTime asOf)
        {
            Event = theEvent;
            // Times here are all the race's.
            AsOf = RaceClock.ToLocal(asOf.ToUniversalTime(), theEvent);
            int id = theEvent.Identifier;
            Distances = Database.SQLite.Distances.GetDistances(id, connection).ToDictionary(d => d.Identifier);
            Dictionary<int, TimingLocation> locations = TimingLocations.GetTimingLocations(id, connection).ToDictionary(l => l.Identifier);
            locations[Constants.Timing.LOCATION_FINISH] = new(Constants.Timing.LOCATION_FINISH, id, theEvent.CommonStartFinish ? "Start/Finish" : "Finish", theEvent.FinishMaxOccurrences, theEvent.FinishIgnoreWithin);
            if (!theEvent.CommonStartFinish)
            {
                // A repeat read at the start uses the finish's ignore time, see DistanceRoutine.
                locations[Constants.Timing.LOCATION_START] = new(Constants.Timing.LOCATION_START, id, "Start", theEvent.StartMaxOccurrences, theEvent.FinishIgnoreWithin);
            }
            Locations = locations;
            Segments = Database.SQLite.Segments.GetSegments(id, connection);
            People = Participants.GetParticipants(id, connection);
            // Someone removed may still hold a bib that's been given to someone else.
            foreach (Participant person in People.Where(p => p.Bib.Length > 0).OrderBy(p => p.EventSpecific.IsRemoved))
            {
                byBib.TryAdd(person.Bib, person);
            }
            Chips = BibChips.GetBibChips(id, connection);
            ChipsByBib = Chips.ToLookup(c => c.Bib, c => c.Chip);
            IgnoredChips = new(BibChips.GetBibChips(-1, connection).Select(c => c.Chip), ChipMatch.Comparer);
            Reads = [.. ChipReads.GetChipReads(id, theEvent, connection).Where(r => r.LocationId != Constants.Timing.LOCATION_ANNOUNCER).OrderBy(r => r.Time).ThenBy(r => r.ReadId)];
            // The database only finds the bibs of chips written exactly the same.
            Dictionary<string, string> bibOfChip = new(ChipMatch.Comparer);
            foreach (BibChipAssociation chip in Chips)
            {
                bibOfChip[chip.Chip] = chip.Bib;
            }
            foreach (ChipRead read in Reads)
            {
                read.ChipBib = bibOfChip.GetValueOrDefault(read.ChipNumber, Constants.Timing.CHIPREAD_DUMMYBIB);
            }
            ReadById = Reads.ToDictionary(r => r.ReadId);
            ReadsOf = Reads.ToLookup(Key);
            // Older versions scored chips without a bib.
            Results = [.. Database.SQLite.Results.GetTimingResults(id, connection).Where(r => r.UnknownId.StartsWith("Bib:", StringComparison.Ordinal)).OrderBy(r => r.SystemTime)];
            ResultsOf = Results.ToLookup(r => r.UnknownId);
            Courses = Database.SQLite.Courses.GetCourses(id, connection).ToDictionary(c => c.DistanceId);
        }

        /// <summary>Who a read is for, the same way results say it, or "" when it has no bib or chip.</summary>
        internal static string Key(ChipRead read) =>
            read.Bib.Length > 0 ? TimeResult.BibToIdentifier(read.Bib)
            : read.ChipNumber.Length > 0 ? TimeResult.ChipToIdentifier(read.ChipNumber)
            : "";

        internal static string Key(Participant person) => TimeResult.BibToIdentifier(person.Bib);

        internal Participant? PersonWith(string bib) => byBib.GetValueOrDefault(bib);

        /// <summary>The person a key is for, or null for a chip or bib nobody has.</summary>
        internal Participant? PersonFor(string key) => key.StartsWith("Bib:", StringComparison.Ordinal) ? PersonWith(key[4..]) : null;

        internal Distance? DistanceOf(Participant? person) =>
            person == null ? null : Distances.GetValueOrDefault(person.EventSpecific.DistanceIdentifier);

        /// <summary>The distance whose course and finish are used: the one it's linked to, or itself.</summary>
        internal Distance MainOf(Distance distance) =>
            distance.LinkedDistance > 0 && Distances.TryGetValue(distance.LinkedDistance, out Distance? main) ? main : distance;

        internal int ScoringOf(Distance? distance) => Event.ScoringType(distance, id => Distances.GetValueOrDefault(id));

        internal string LocationName(int id) => Locations.TryGetValue(id, out TimingLocation? location) ? location.Name
            // Reads saved before the start and finish were combined.
            : id == Constants.Timing.LOCATION_START ? "Start" : $"Location {id}";

        internal bool HasStarted => Event.StartSeconds >= 0;

        /// <summary>When the gun went off for a distance, or for the event when it's null.</summary>
        internal DateTime StartOf(Distance? distance)
        {
            DateTime gun = EventDates.Parse(Event.Date).AddSeconds(Event.StartSeconds).AddMilliseconds(Event.StartMilliseconds);
            // A backyard ultra's offset is how long each loop has.
            return distance == null || Constants.Timing.EVENT_TYPE_BACKYARD_ULTRA == Event.EventType
                ? gun
                : gun.AddSeconds(distance.StartOffsetSeconds).AddMilliseconds(distance.StartOffsetMilliseconds);
        }

        /// <summary>When clock times are counted from. People in a late start are timed from the start of the distance it's linked to.</summary>
        internal DateTime ClockStartOf(Distance? distance) =>
            distance is { Type: Constants.Timing.DISTANCE_TYPE_LATE } && Constants.Timing.EVENT_TYPE_DISTANCE == ScoringOf(distance) ? StartOf(MainOf(distance)) : StartOf(distance);

        /// <summary>Whether a person's start can be read at a location.</summary>
        internal bool IsStartLine(int locationId) =>
            Constants.Timing.LOCATION_START == locationId || (Constants.Timing.LOCATION_FINISH == locationId && Event.CommonStartFinish);

        private List<Problem>? problems;

        /// <summary>Everything that looks wrong, see <see cref="ResultChecks"/>.</summary>
        internal List<Problem> Problems => problems ??= ResultChecks.Run(this);

        internal DateTime? LastRead => Reads.Count > 0 ? Reads[^1].Time : null;

        /// <summary>Whether reads were still coming in when the database was copied, so people without a finish may still be running.</summary>
        internal bool InProgress
        {
            get
            {
                return LastRead is { } last && (AsOf - last).Duration() < StillRacing;
            }
        }

        internal Dictionary<int, int> MaxOccurrences => Locations.ToDictionary(l => l.Key, l => l.Value.MaxOccurrences);

        /// <summary>The checks the Segments page does on a distance's course.</summary>
        internal CourseLayout Layout(Distance main) => new(Segments.Where(s => s.DistanceId == main.Identifier), ScoringOf(main), main.FinishOccurrence,
            MaxOccurrences, LocationName, CourseLayout.StartReader(Event, main));

        /// <summary>
        /// The crossings someone in a distance based distance makes, with each time through a loop written out and the finish
        /// last. They're in order when every one says how far in it is. Crossings past the finish are left out, since nothing is
        /// scored there.
        /// </summary>
        internal List<Point> CourseOf(Distance distance)
        {
            Distance main = MainOf(distance);
            if (courses.TryGetValue(main.Identifier, out List<Point>? output))
            {
                return output;
            }
            // Expanded the same way scoring does it.
            output = [.. CourseLayout.Course(Event, Segments.Where(s => s.DistanceId == main.Identifier), Distances.Values)
                .GetValueOrDefault(main.Identifier, [])
                .Where(s => s.LocationId != Constants.Timing.LOCATION_FINISH || s.Occurrence < main.FinishOccurrence)
                .Select(s => new Point(CourseLayout.NameOf(s.Name, s, s.LoopNumber, s.LoopEnd, main, ScoringOf(main)), s.LocationId, s.Occurrence, s.Identifier, s.LoopNumber, ToMeters(s.CumulativeDistance, s.DistanceUnit)))
                .OrderBy(p => p.Meters ?? 0)];
            output.Add(new("Finish", Constants.Timing.LOCATION_FINISH, main.FinishOccurrence, Constants.Timing.SEGMENT_FINISH, 0, LengthOf(main)));
            courses[main.Identifier] = output;
            return output;
        }

        private static double? ToMeters(double value, int unit) => value > 0
            ? value * (Constants.Distances.Meters(unit) is > 0 and var meters ? meters : Constants.Distances.Meters(Constants.Distances.MILES))
            : null;

        /// <summary>How many meters a distance was set to, or what its name says when it wasn't set, or null when neither is known.</summary>
        internal static double? LengthOf(Distance main) => SetLengthOf(main) ?? Pace.MetersFromName(main.Name);

        /// <summary>How many meters a distance was set to, or null.</summary>
        internal static double? SetLengthOf(Distance main) => ToMeters(main.DistanceValue, main.DistanceUnit);

        /// <summary>The average pace to a result, or null when how far in it is isn't known.</summary>
        internal string? PaceOf(TimeResult result)
        {
            if (DistanceOf(PersonFor(result.UnknownId)) is not { } distance || Constants.Timing.EVENT_TYPE_DISTANCE != ScoringOf(distance) || result.IsDnf() || result.IsDns()) return null;
            return Pace.Text(CourseOf(distance).Find(p => p.LocationId == result.LocationId && p.Occurrence == result.Occurrence)?.Meters, SecondsOf(result));
        }

        /// <summary>Someone's time from their own start, or from the gun when they don't have one.</summary>
        internal static double SecondsOf(TimeResult result) => result.ChipSeconds + (result.ChipMilliseconds / 1000.0);

        /// <summary>What to call a point a result is at.</summary>
        internal string PointName(TimeResult result) =>
            result.SegmentName.Length > 0 ? result.SegmentName : $"{LocationName(result.LocationId)} crossing {result.Occurrence}";

        /// <summary>Where and when reads were, in a few words.</summary>
        internal string Places(IEnumerable<ChipRead> reads) =>
            string.Join(", ", reads.GroupBy(r => r.LocationId).Select(l => l.Count() == 1
                ? $"{LocationName(l.Key)} at {l.First().Time:HH:mm:ss}"
                : $"{LocationName(l.Key)} from {l.First().Time:HH:mm:ss} to {l.Last().Time:HH:mm:ss}"));

        internal static string TimeOfDay(DateTime time) => time.ToString("yyyy-MM-dd HH:mm:ss.fff", System.Globalization.CultureInfo.InvariantCulture);

        /// <summary>A length of time for people to read, such as 1:02:03 or 12s.</summary>
        internal static string Length(TimeSpan time)
        {
            time = time.Duration();
            return time.TotalMinutes < 1 ? $"{time.TotalSeconds:0.###}s" : $"{(int)time.TotalHours}:{time.Minutes:D2}:{time.Seconds:D2}";
        }
    }
}
