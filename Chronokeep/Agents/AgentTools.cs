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

using Chronokeep.Helpers;
using Chronokeep.Maps;
using Chronokeep.Objects;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;

namespace Chronokeep.Agents
{
    /// <summary>
    /// What AI agents can ask for. Everything only reads, and answers are built field by field here so nothing is sent that isn't
    /// needed to check results: no birthdates, contact details, comments, or names of anonymous people.
    /// </summary>
    internal sealed class AgentTools(AgentDatabase database)
    {
        internal const int DEFAULT_LIMIT = 100;
        internal const int MAX_LIMIT = 500;
        // Reads in a row with the same status at the same place are shown as one once there are more than this many.
        private const int RUN = 3;

        private const string EventHelp = "The event's id from list_events. Leave it out for the event that's open in Chronokeep.";
        private const string LimitHelp = "The most to return, up to 500.";
        private const string OffsetHelp = "How many to skip, for getting the rest of a long list.";

        private static readonly JsonSerializerOptions Json = new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            // It's never put in a web page, and names are easier to read without escapes.
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        };

        private readonly Lock working = new();

        // Agents can ask for several things at once, but there's one copy of the database.
        private string Answer(Func<object> work)
        {
            lock (working)
            {
                return JsonSerializer.Serialize(work(), Json);
            }
        }

        [Description("Lists every event in Chronokeep with its id, date, how it's scored, and how many people, reads and results it has. Start here.")]
        internal string ListEvents() => Answer(() =>
        {
            int current = database.CurrentEvent();
            return new
            {
                AsOf = RaceData.TimeOfDay(database.CopiedAt),
                // Counted by the database, so an agent can list years of events without loading all of their reads.
                Events = database.Events().OrderByDescending(e => e.Date, StringComparer.Ordinal).Select(e => new
                {
                    Id = e.Identifier,
                    e.Name,
                    e.Date,
                    Scoring = e.EventTypeString,
                    OpenInChronokeep = e.Identifier == current,
                    Started = e.StartSeconds >= 0,
                    People = database.Count("eventspecific", e.Identifier),
                    Reads = database.Count("chipreads", e.Identifier),
                    Results = database.Count("time_results", e.Identifier),
                }).ToList(),
            };
        });

        [Description("Gets how an event is set up: start time, start window, how long repeat reads are ignored, time zone, distances, timing locations, each distance's course (segments and loops) in order, its course map and anything about the map that doesn't match, and what's been uploaded to the website and why the rest hasn't.")]
        internal string GetEvent([Description(EventHelp)] int? eventId = null) => Answer(() =>
        {
            RaceData race = database.Race(eventId);
            Event e = race.Event;
            return new
            {
                Id = e.Identifier,
                e.Name,
                e.Date,
                AsOf = RaceData.TimeOfDay(race.AsOf),
                race.InProgress,
                Scoring = e.EventTypeString,
                RankedBy = e.RankedBy switch { RankingType.Chip => "chip time", RankingType.Mixed => "clock time for the top three, then chip time", _ => "clock time" },
                StartTime = race.HasStarted ? RaceData.TimeOfDay(race.StartOf(null)) : null,
                StartWindowSeconds = e.StartWindow,
                SameStartAndFinishReader = e.CommonStartFinish,
                e.TimeZone,
                LastRead = race.LastRead is { } last ? RaceData.TimeOfDay(last) : null,
                Locations = race.Locations.Values.OrderBy(l => l.Identifier).Select(l => new
                {
                    l.Name,
                    MaxCrossings = l.MaxOccurrences,
                    IgnoreRepeatsSeconds = l.IgnoreWithin,
                    Reads = race.Reads.Count(r => r.LocationId == l.Identifier),
                }).ToList(),
                Distances = race.Distances.Values.OrderBy(d => d.Name, StringComparer.Ordinal).Select(d => DescribeDistance(race, d)).ToList(),
                Website = UploadStatus.Of(race),
            };
        });

        private static object DescribeDistance(RaceData race, Distance distance)
        {
            Distance main = race.MainOf(distance);
            bool linked = !ReferenceEquals(main, distance);
            int scoring = race.ScoringOf(distance);
            return new
            {
                distance.Name,
                LinkedTo = linked ? main.Name : null,
                Type = distance.Type switch
                {
                    Constants.Timing.DISTANCE_TYPE_EARLY => "early start",
                    Constants.Timing.DISTANCE_TYPE_LATE => "late start",
                    Constants.Timing.DISTANCE_TYPE_UNOFFICIAL => "unofficial",
                    Constants.Timing.DISTANCE_TYPE_VIRTUAL => "virtual",
                    Constants.Timing.DISTANCE_TYPE_DROP => "drop",
                    Constants.Timing.DISTANCE_TYPE_NOT_RANKED => "not ranked",
                    _ => null,
                },
                Length = Length(distance.DistanceValue, distance.DistanceUnit),
                LengthNote = RaceData.SetLengthOf(main) == null && RaceData.LengthOf(main) is { } named ? $"Not set. Paces use {(named / 1000).ToString("0.##", CultureInfo.InvariantCulture)} km, from its name." : null,
                Scoring = Scoring(scoring),
                Start = race.HasStarted ? RaceData.TimeOfDay(race.StartOf(distance)) : null,
                distance.Wave,
                // A linked distance uses the finish and course of the one it's linked to.
                FinishCrossing = linked ? (int?)null : main.FinishOccurrence,
                People = race.People.Count(p => p.EventSpecific.DistanceIdentifier == distance.Identifier && !p.EventSpecific.IsRemoved),
                Segments = linked ? null : race.Segments.Where(s => s.DistanceId == main.Identifier).Order().Select(s => new
                {
                    s.Name,
                    Type = s.IsLoop ? "loop" : s.IsSubSegment ? "point in a loop" : "point",
                    InLoop = race.Segments.Find(l => l.Identifier == s.ParentId)?.Name,
                    TimesThrough = s.IsLoop ? s.LoopCount : (int?)null,
                    Location = race.LocationName(s.LocationId),
                    Crossing = s.Occurrence,
                    LoopLength = s.IsLoop ? Length(s.SegmentDistance, s.DistanceUnit) : null,
                    DistanceIn = Length(s.CumulativeDistance, s.DistanceUnit),
                }).ToList(),
                Course = linked || Constants.Timing.EVENT_TYPE_DISTANCE != scoring ? null : race.CourseOf(main).Select(p => Course(race, p)).ToList(),
                Map = race.Courses.TryGetValue(distance.Identifier, out Course? course) ? DescribeMap(race, distance, course) : null,
            };
        }

        private static object DescribeMap(RaceData race, Distance distance, Course course)
        {
            CourseFile file;
            try
            {
                file = CourseFile.FromGpx(course.Gpx);
            }
            catch (FormatException)
            {
                return new { Problems = (string[])["The map can't be read."] };
            }
            // What changing the segments now would do to it.
            CourseSegments.Result fitted = CourseSegments.Fit(race.Event, distance, race.Segments, [.. race.Locations.Values.Where(l => l.Identifier > 0)], course.Gpx);
            List<string> problems = [.. fitted.Problems];
            if (fitted.Gpx != course.Gpx)
            {
                problems.Add("The map doesn't have the segments the way they are now. Saving the distance's segments or its course map updates it.");
            }
            return new
            {
                Segments = file.Pins.Where(p => p.Loop < 1).Select(p => new { p.Name, Location = PinLocation(race, p), Crossing = p.Occurrence, KmIn = Km(p.Meters), InLoop = file.Pins.Find(l => l.Loop > 0 && l.Loop == p.InLoop)?.Name }).ToList(),
                Loops = file.Pins.Where(p => p.Loop > 0).Select(p => new { p.Name, LengthKm = Km(p.Meters), TimesThrough = p.Times }).ToList(),
                Problems = problems.Count > 0 ? problems : null,
            };
        }

        // A copied event's locations have other ids, so the map keeps their names.
        private static string PinLocation(RaceData race, CourseFile.SavedPin pin) => pin.LocationName.Length > 0 ? pin.LocationName : race.LocationName(pin.LocationId);

        private static double Km(double meters) => Math.Round(meters / 1000, 2);

        private static string Course(RaceData race, RaceData.Point point) =>
            $"{point.Name}: crossing {point.Occurrence} of {race.LocationName(point.LocationId)}{(point.Meters is { } meters ? $", {(meters / 1000).ToString("0.##", CultureInfo.InvariantCulture)} km in" : "")}";

        private static string? Length(double value, int unit) =>
            value > 0 ? $"{value.ToString("0.###", CultureInfo.InvariantCulture)} {Constants.Distances.DistanceString(unit)}".Trim() : null;

        private static string Scoring(int type) => type switch
        {
            Constants.Timing.EVENT_TYPE_TIME => "time based (laps until time is up)",
            Constants.Timing.EVENT_TYPE_BACKYARD_ULTRA => "backyard ultra",
            _ => "distance based",
        };

        [Description("Checks an event for likely problems with its results, most serious first: people with no finish or no results, people who started late and had their start counted as their finish, paces nobody or nobody their age could run, times that are out of order, legs far quicker than the rest of a person's race, missed splits, laps that are too long or short, duplicate bibs, bibs that were read but nobody has (probably runners whose information is missing), bibs unlike the others in their distance, chips without a bib that were probably missed when chips were assigned, reads after a DNS or DNF, results that don't match their reads, and segment setup. "
            + "Each is a hint to look into, not proof. Use get_person for the reads behind one. While a race is in progress some problems fix themselves.")]
        internal string FindProblems(
            [Description(EventHelp)] int? eventId = null,
            [Description("Only this kind of problem, from counts in an earlier answer.")] string? kind = null,
            [Description("Only problems about this bib.")] string? bib = null,
            [Description(LimitHelp)] int limit = DEFAULT_LIMIT,
            [Description(OffsetHelp)] int offset = 0) => Answer(() =>
        {
            RaceData race = database.Race(eventId);
            List<Problem> all = race.Problems;
            List<Problem> matching = all.FindAll(p => (kind == null || p.Kind.Equals(kind.Trim(), StringComparison.OrdinalIgnoreCase)) && (bib == null || p.Bibs.Contains(Bibs.Normalize(bib.Trim()))));
            return new
            {
                Event = race.Event.Name,
                AsOf = RaceData.TimeOfDay(race.AsOf),
                race.InProgress,
                Counts = all.GroupBy(p => (p.Severity, p.Kind)).Select(g => new { Severity = Name(g.Key.Severity), g.Key.Kind, Count = g.Count() }).ToList(),
                Total = matching.Count,
                Problems = Page(matching, limit, offset).Select(Describe).ToList(),
            };
        });

        private static string Name(Severity severity) => severity.ToString().ToLowerInvariant();

        private static object Describe(Problem problem) => new
        {
            Severity = Name(problem.Severity),
            problem.Kind,
            problem.Message,
            Bibs = problem.Bibs.Count > 0 ? problem.Bibs : null,
            Chips = problem.Chips.Count > 0 ? problem.Chips.Take(MAX_LIMIT) : null,
            ReadIds = problem.Reads.Count > 0 ? problem.Reads : null,
        };

        [Description("Explains one person's results: their results, every chip read with why it did or didn't count, the course with the points they weren't timed at, and any problems found. Give a bib, a chip, or a name. A chip nobody has works too.")]
        internal string GetPerson(
            [Description(EventHelp)] int? eventId = null,
            [Description("The person's bib.")] string? bib = null,
            [Description("The chip's number, the same as it's shown in reads.")] string? chip = null,
            [Description("Part of the person's name. If several people match, they're listed instead.")] string? name = null) => Answer(() =>
        {
            RaceData race = database.Race(eventId);
            string key;
            if (!string.IsNullOrWhiteSpace(bib))
            {
                key = TimeResult.BibToIdentifier(bib.Trim());
            }
            else if (!string.IsNullOrWhiteSpace(chip))
            {
                // Results are found by the chip the way it was read.
                chip = race.Reads.Find(r => ChipMatch.Comparer.Equals(r.ChipNumber, chip.Trim()))?.ChipNumber ?? chip.Trim();
                key = race.Chips.Find(c => ChipMatch.Comparer.Equals(c.Chip, chip)) is { } assigned ? TimeResult.BibToIdentifier(assigned.Bib) : TimeResult.ChipToIdentifier(chip);
            }
            else if (!string.IsNullOrWhiteSpace(name))
            {
                List<Participant> found = race.People.FindAll(p => Matches(p, name));
                if (found.Count != 1 || found[0].Bib.Length < 1)
                {
                    return new { Event = race.Event.Name, Total = found.Count, People = Page(found, DEFAULT_LIMIT, 0).Select(p => Describe(race, p)).ToList() };
                }
                key = RaceData.Key(found[0]);
            }
            else
            {
                throw new AgentException("Give a bib, a chip, or a name.");
            }
            Participant? person = race.PersonFor(key);
            List<ChipRead> reads = [.. race.ReadsOf[key]];
            List<TimeResult> results = [.. race.ResultsOf[key]];
            string keyBib = key.StartsWith("Bib:", StringComparison.Ordinal) ? key[4..] : "";
            List<string> chips = keyBib.Length > 0 ? [.. race.ChipsByBib[keyBib]] : [];
            if (person == null && reads.Count < 1 && results.Count < 1 && chips.Count < 1)
            {
                throw new AgentException($"There's no {key.Replace(":", " ").ToLowerInvariant()} in {race.Event.Name}.");
            }
            Distance? distance = race.DistanceOf(person);
            Unfinished near = new(race);
            return new
            {
                Event = race.Event.Name,
                AsOf = RaceData.TimeOfDay(race.AsOf),
                race.InProgress,
                Person = person == null ? null : Describe(race, person),
                Note = person == null ? "Nobody in the event has this bib or chip." : null,
                // Someone's own chips are listed with them.
                Chips = person == null && chips.Count > 0 ? chips : null,
                DistanceStart = race.HasStarted ? RaceData.TimeOfDay(race.StartOf(distance)) : null,
                Results = results.Select(r => Describe(race, r, withPerson: false)).ToList(),
                Course = distance == null || Constants.Timing.EVENT_TYPE_DISTANCE != race.ScoringOf(distance) ? null : race.CourseOf(distance).Select(p => new
                {
                    Point = Course(race, p),
                    Time = results.Find(r => r.LocationId == p.LocationId && r.Occurrence == p.Occurrence) is { } at ? at.IsDnf() ? "DNF" : at.IsDns() ? "DNS" : RaceData.TimeOfDay(at.SystemTime) : "not timed",
                    Near = results.Find(r => r.LocationId == p.LocationId && r.Occurrence == p.Occurrence) is { } here ? near.Near(here) : null,
                }).ToList(),
                Reads = Runs(race, reads),
                Problems = race.Problems.Where(p => keyBib.Length > 0 ? p.Bibs.Contains(keyBib) : p.Chips.Any(c => TimeResult.ChipToIdentifier(c) == key)).Select(Describe).ToList(),
            };
        });

        // A chip left near a reader can be read thousands of times, and all but a few say the same thing.
        private static List<object> Runs(RaceData race, List<ChipRead> reads)
        {
            List<object> output = [];
            for (int i = 0; i < reads.Count;)
            {
                int end = i;
                while (end + 1 < reads.Count && reads[end + 1].Status == reads[i].Status && reads[end + 1].LocationId == reads[i].LocationId)
                {
                    end++;
                }
                if (end - i + 1 <= RUN)
                {
                    output.AddRange(reads[i..(end + 1)].Select(r => Describe(race, r, withPerson: false)));
                }
                else
                {
                    output.Add(Describe(race, reads[i], withPerson: false));
                    output.Add(new { More = end - i - 1, Status = reads[i].StatusName, Location = race.LocationName(reads[i].LocationId), Note = "The reads between these two are the same. list_reads has them." });
                    output.Add(Describe(race, reads[end], withPerson: false));
                }
                i = end + 1;
            }
            return output;
        }

        private static bool Matches(Participant person, string search) =>
            $"{person.FirstName} {person.LastName}".Contains(search.Trim(), StringComparison.OrdinalIgnoreCase);

        private static object Describe(RaceData race, Participant person)
        {
            int age = person.GetAge(race.Event.Date);
            return new
            {
                Bib = person.Bib.Length > 0 ? person.Bib : null,
                Name = person.Anonymous ? "(anonymous)" : $"{person.FirstName} {person.LastName}".Trim(),
                person.Distance,
                Age = age >= 0 ? age : (int?)null,
                Gender = person.HasGender ? person.Gender : null,
                AgeGroup = person.EventSpecific.AgeGroupName.Length > 0 ? person.EventSpecific.AgeGroupName : null,
                Division = person.Division.Length > 0 ? person.Division : null,
                Status = person.EventSpecific.StatusStr,
                Chips = race.ChipsByBib[person.Bib].ToList(),
                Removed = person.EventSpecific.IsRemoved ? person.RemovedReason : null,
            };
        }

        private static object Describe(RaceData race, TimeResult result, bool withPerson)
        {
            Participant? person = race.PersonFor(result.UnknownId);
            return new
            {
                Bib = withPerson && result.Bib.Length > 0 ? result.Bib : null,
                Name = !withPerson ? null : person != null ? person.Anonymous ? "(anonymous)" : result.ParticipantName : "(unknown)",
                Distance = withPerson && result.RealDistanceName.Length > 0 ? result.RealDistanceName : null,
                Point = race.PointName(result),
                Location = race.LocationName(result.LocationId),
                Crossing = result.Occurrence,
                Loop = result.Loop > 0 ? result.Loop : (int?)null,
                TimeOfDay = RaceData.TimeOfDay(result.SystemTime),
                ClockTime = result.Time,
                ChipTime = result.SegmentId == Constants.Timing.SEGMENT_START ? null : result.ChipTime,
                AveragePace = race.PaceOf(result),
                LapTime = result.LapTime.Length > 0 ? result.LapTime : null,
                Place = Place(result.Place),
                GenderPlace = Place(result.GenderPlace),
                AgeGroupPlace = Place(result.AgePlace),
                DivisionPlace = Place(result.DivisionPlace),
                ReadId = result.ReadId > 0 ? result.ReadId : (int?)null,
            };
        }

        private static int? Place(int place) => place > 0 ? place : null;

        private static object Describe(RaceData race, ChipRead read, bool withPerson)
        {
            Participant? person = race.PersonFor(RaceData.Key(read));
            return new
            {
                Id = read.ReadId,
                Time = RaceData.TimeOfDay(read.Time),
                Location = race.LocationName(read.LocationId),
                Status = read.StatusName,
                Why = ReadReasons.Why(race, read),
                Bib = withPerson && read.Bib.Length > 0 ? read.Bib : null,
                Name = withPerson && person is { Anonymous: false } ? $"{person.FirstName} {person.LastName}".Trim() : null,
                Chip = read.ChipNumber.Length > 0 ? read.ChipNumber : null,
                Manual = Constants.Timing.CHIPREAD_TYPE_MANUAL == read.Type ? true : (bool?)null,
                Reader = read.Box.Length > 0 ? read.Box : null,
                Antenna = read.Antenna > 0 ? read.Antenna : (int?)null,
            };
        }

        [Description("Lists the people in an event with their bib, chips, distance, age, gender and status (Unknown means not seen yet).")]
        internal string ListPeople(
            [Description(EventHelp)] int? eventId = null,
            [Description("Only people whose name contains this, or whose bib is exactly this.")] string? search = null,
            [Description("Only people in this distance, by name.")] string? distance = null,
            [Description("Only people with this status: Unknown, Started, Finished, DNF or DNS.")] string? status = null,
            [Description(LimitHelp)] int limit = DEFAULT_LIMIT,
            [Description(OffsetHelp)] int offset = 0) => Answer(() =>
        {
            RaceData race = database.Race(eventId);
            HashSet<int>? distances = DistanceIds(race, distance);
            if (!string.IsNullOrWhiteSpace(status) && !Constants.Timing.EVENTSPECIFIC_STATUS_NAMES.Values.Contains(status.Trim(), StringComparer.OrdinalIgnoreCase))
            {
                throw new AgentException($"There's no status {status}. Use {string.Join(", ", Constants.Timing.EVENTSPECIFIC_STATUS_NAMES.Values)}.");
            }
            List<Participant> found = [.. race.People
                .Where(p => string.IsNullOrWhiteSpace(search) || p.Bib == Bibs.Normalize(search.Trim()) || Matches(p, search))
                .Where(p => distances == null || distances.Contains(p.EventSpecific.DistanceIdentifier))
                .Where(p => string.IsNullOrWhiteSpace(status) || p.EventSpecific.StatusStr.Equals(status.Trim(), StringComparison.OrdinalIgnoreCase))
                .Order(Comparer<Participant>.Create(Participant.CompareByBib))];
            return new { Event = race.Event.Name, AsOf = RaceData.TimeOfDay(race.AsOf), Total = found.Count, People = Page(found, limit, offset).Select(p => Describe(race, p)).ToList() };
        });

        [Description("Lists people who started a distance based race and don't have a finish, including DNFs: where they were last timed and read, the points they missed before that, who was just ahead of and behind them and whether those people finished, and a hint when they crossed the start with another distance. Also counts how many people were timed at each point, to tell a reader that missed people from people who dropped out.")]
        internal string ListUnfinished(
            [Description(EventHelp)] int? eventId = null,
            [Description("Only people in this distance, by name. Includes distances linked to it.")] string? distance = null,
            [Description(LimitHelp)] int limit = DEFAULT_LIMIT,
            [Description(OffsetHelp)] int offset = 0) => Answer(() =>
        {
            RaceData race = database.Race(eventId);
            HashSet<int>? distances = DistanceIds(race, distance);
            Unfinished unfinished = new(race);
            List<Unfinished.Runner> runners = unfinished.Runners(distances);
            return new
            {
                Event = race.Event.Name,
                AsOf = RaceData.TimeOfDay(race.AsOf),
                race.InProgress,
                Distances = race.Distances.Values
                    .Where(d => ReferenceEquals(race.MainOf(d), d) && Constants.Timing.EVENT_TYPE_DISTANCE == race.ScoringOf(d) && (distances == null || distances.Contains(d.Identifier)))
                    .OrderBy(d => d.Name, StringComparer.Ordinal).Select(d => unfinished.Table(d, runners)).ToList(),
                Total = runners.Count,
                People = Page(runners.OrderBy(r => r.Main.Name, StringComparer.Ordinal).ThenBy(r => r.Person, Comparer<Participant>.Create(Participant.CompareByBib)), limit, offset).Select(unfinished.Describe).ToList(),
            };
        });

        [Description("Lists an event's results in finishing order, with clock and chip times and places. Splits and starts are included only when asked for with point.")]
        internal string ListResults(
            [Description(EventHelp)] int? eventId = null,
            [Description("Only results in this distance, by name. Includes distances linked to it.")] string? distance = null,
            [Description("Finish (the default), Start, All, or the name of a segment.")] string? point = null,
            [Description(LimitHelp)] int limit = DEFAULT_LIMIT,
            [Description(OffsetHelp)] int offset = 0) => Answer(() =>
        {
            RaceData race = database.Race(eventId);
            HashSet<int>? distances = DistanceIds(race, distance);
            string at = string.IsNullOrWhiteSpace(point) ? "Finish" : point.Trim();
            bool Is(string value) => at.Equals(value, StringComparison.OrdinalIgnoreCase);
            HashSet<int> segments = [.. race.Segments.Where(s => Is(s.Name)).Select(s => s.Identifier)];
            if (Is("Finish"))
            {
                segments.Add(Constants.Timing.SEGMENT_FINISH);
            }
            else if (Is("Start"))
            {
                segments.Add(Constants.Timing.SEGMENT_START);
            }
            else if (!Is("All") && segments.Count < 1)
            {
                throw new AgentException($"There's no segment {at}. Use Finish, Start, All{string.Concat(race.Segments.Select(s => s.Name).Distinct().Select(n => $", {n}"))}.");
            }
            List<TimeResult> found = [.. race.Results
                .Where(r => Is("All") || segments.Contains(r.SegmentId))
                .Where(r => distances == null || (race.DistanceOf(race.PersonFor(r.UnknownId)) is { } d && distances.Contains(d.Identifier)))
                .OrderBy(r => r.DistanceName, StringComparer.Ordinal).ThenBy(r => r.Place > 0 ? r.Place : int.MaxValue).ThenBy(r => r.SystemTime)];
            return new { Event = race.Event.Name, AsOf = RaceData.TimeOfDay(race.AsOf), Total = found.Count, Results = Page(found, limit, offset).Select(r => Describe(race, r, withPerson: true)).ToList() };
        });

        [Description("Lists raw chip reads in the order they happened, with their status and why each did or didn't count. Narrow it down, since a race can have many thousands.")]
        internal string ListReads(
            [Description(EventHelp)] int? eventId = null,
            [Description("Only reads for this bib.")] string? bib = null,
            [Description("Only reads of this chip.")] string? chip = null,
            [Description("Only reads at this timing location, by name.")] string? location = null,
            [Description("Only reads with this status, as it's shown in reads, such as Too Soon, Extra, Used or Before Start.")] string? status = null,
            [Description("Only reads at or after this time of day on the event's date (HH:mm:ss), or a date and time.")] string? from = null,
            [Description("Only reads at or before this time.")] string? to = null,
            [Description("Only the reads with these ids.")] int[]? readIds = null,
            [Description(LimitHelp)] int limit = DEFAULT_LIMIT,
            [Description(OffsetHelp)] int offset = 0) => Answer(() =>
        {
            RaceData race = database.Race(eventId);
            HashSet<int>? locations = null;
            if (!string.IsNullOrWhiteSpace(location))
            {
                locations = [.. race.Locations.Values.Where(l => l.Name.Equals(location.Trim(), StringComparison.OrdinalIgnoreCase)).Select(l => l.Identifier)];
                if (locations.Count < 1)
                {
                    throw new AgentException($"There's no location {location}. Use {string.Join(", ", race.Locations.Values.Select(l => l.Name))}.");
                }
            }
            DateTime? first = Time(race, from), last = Time(race, to);
            List<ChipRead> found = race.Reads.FindAll(r =>
                (string.IsNullOrWhiteSpace(bib) || r.Bib == Bibs.Normalize(bib.Trim()))
                && (string.IsNullOrWhiteSpace(chip) || ChipMatch.Comparer.Equals(r.ChipNumber, chip.Trim()))
                && (locations == null || locations.Contains(r.LocationId))
                && (string.IsNullOrWhiteSpace(status) || r.StatusName.Equals(status.Trim(), StringComparison.OrdinalIgnoreCase))
                && (first == null || r.Time >= first) && (last == null || r.Time <= last)
                && (readIds == null || readIds.Length < 1 || readIds.Contains(r.ReadId)));
            return new { Event = race.Event.Name, AsOf = RaceData.TimeOfDay(race.AsOf), Total = found.Count, Reads = Page(found, limit, offset).Select(r => Describe(race, r, withPerson: true)).ToList() };
        });

        private static DateTime? Time(RaceData race, string? value)
        {
            if (string.IsNullOrWhiteSpace(value)) return null;
            if (TimeSpan.TryParse(value.Trim(), CultureInfo.InvariantCulture, out TimeSpan time) && value.Contains(':'))
            {
                return Helpers.EventDates.Parse(race.Event.Date).Date + time;
            }
            return DateTime.TryParse(value.Trim(), CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime date)
                ? date
                : throw new AgentException($"{value} isn't a time. Use HH:mm:ss or yyyy-MM-dd HH:mm:ss.");
        }

        private static HashSet<int>? DistanceIds(RaceData race, string? name)
        {
            if (string.IsNullOrWhiteSpace(name)) return null;
            HashSet<int> output = [.. race.Distances.Values
                .Where(d => d.Name.Equals(name.Trim(), StringComparison.OrdinalIgnoreCase) || race.MainOf(d).Name.Equals(name.Trim(), StringComparison.OrdinalIgnoreCase))
                .Select(d => d.Identifier)];
            return output.Count > 0 ? output : throw new AgentException($"There's no distance {name}. Use {string.Join(", ", race.Distances.Values.Select(d => d.Name))}.");
        }

        private static IEnumerable<T> Page<T>(IEnumerable<T> items, int limit, int offset) =>
            items.Skip(Math.Max(0, offset)).Take(Math.Clamp(limit, 1, MAX_LIMIT));
    }
}
