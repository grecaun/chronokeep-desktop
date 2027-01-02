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
using Chronokeep.Interfaces.UI;
using Chronokeep.Maps;
using Chronokeep.Objects;
using Chronokeep.Timing;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Chronokeep.Agents.Changes
{
    /// <summary>Changes to a distance's segments and loops, saved the way the Segments page saves them.</summary>
    internal sealed class SegmentChanges(Event theEvent, IdbInterface database, IMainWindow mainWindow)
    {
        private readonly List<Distance> distances = database.GetDistances(theEvent.Identifier);
        private readonly List<TimingLocation> locations = AgentChanges.Locations(theEvent, database);

        internal Change Add(AddSegmentArguments wanted)
        {
            Distance distance = Main(wanted.Distance);
            List<Segment> course = CourseOf(distance);
            string name = wanted.Name.Trim();
            CheckName(name, course, null);
            bool isLoop = wanted.TimesThrough != null || wanted.LoopLength != null;
            if (isLoop && wanted.InLoop != null)
            {
                throw new AgentException("Nothing was changed, because a loop can't be inside another loop.");
            }
            Segment? loop = wanted.InLoop == null ? null : Find(course, wanted.InLoop, distance);
            if (loop is { IsLoop: false })
            {
                throw new AgentException($"Nothing was changed, because {loop.Name} isn't a loop.");
            }
            Segment added = new(theEvent.Identifier, distance.Identifier, AgentChanges.FindLocation(locations, wanted.Location).Identifier, wanted.Crossing,
                wanted.LoopLength ?? 0, wanted.DistanceIn ?? 0, wanted.Unit == null ? loop?.DistanceUnit ?? distance.DistanceUnit : AgentChanges.Unit(wanted.Unit), name, "", "");
            if (added.DistanceUnit == Constants.Distances.UNKNOWN)
            {
                added.DistanceUnit = Constants.Distances.MILES;
            }
            if (isLoop)
            {
                added.Type = Constants.Timing.SEGMENT_TYPE_LOOP;
                added.LoopCount = wanted.TimesThrough ?? 1;
                // It goes after the loops there already are.
                added.CumulativeDistance = course.Where(x => x.IsLoop).Select(x => x.CumulativeDistance).DefaultIfEmpty(0).Max();
            }
            if (loop != null)
            {
                added.ParentId = loop.Identifier;
            }
            CheckValues(added, course);
            return Save(distance, course, [.. course, added], $"Added {Describe(added, course)} to {distance.Name}.");
        }

        internal Change Change(ChangeSegmentArguments wanted)
        {
            Distance distance = Main(wanted.Distance);
            List<Segment> course = CourseOf(distance);
            Segment segment = Find(course, wanted.Name, distance);
            Segment changed = segment.Clone();
            if (segment.IsLoop && wanted.DistanceIn != null)
            {
                throw new AgentException("Nothing was changed. Chronokeep works out where a loop starts from the segments before it, so its distance can't be set.");
            }
            if (!segment.IsLoop && (wanted.LoopLength != null || wanted.TimesThrough != null))
            {
                throw new AgentException($"Nothing was changed, because {segment.Name} isn't a loop.");
            }
            if (wanted.NewName != null)
            {
                changed.Name = wanted.NewName.Trim();
                CheckName(changed.Name, course, segment);
            }
            if (wanted.Location != null)
            {
                changed.LocationId = AgentChanges.FindLocation(locations, wanted.Location).Identifier;
            }
            if (wanted.Unit != null && AgentChanges.Unit(wanted.Unit) is int unit && unit != segment.DistanceUnit)
            {
                // The same number in another unit would be somewhere else.
                if (segment.IsLoop ? wanted.LoopLength == null : wanted.DistanceIn == null)
                {
                    throw new AgentException("Nothing was changed. Give the distance along with a new unit.");
                }
                changed.DistanceUnit = unit;
            }
            changed.Occurrence = wanted.Crossing ?? segment.Occurrence;
            changed.CumulativeDistance = wanted.DistanceIn ?? segment.CumulativeDistance;
            changed.SegmentDistance = wanted.LoopLength ?? segment.SegmentDistance;
            changed.LoopCount = wanted.TimesThrough ?? segment.LoopCount;
            CheckValues(changed, course);
            string before = Describe(segment, course), after = Describe(changed, course);
            if (before == after)
            {
                throw new AgentException($"Nothing was changed, because {segment.Name} is already set up that way.");
            }
            return Save(distance, course, course.ConvertAll(x => ReferenceEquals(x, segment) ? changed : x), $"Changed a segment in {distance.Name} from {before} to {after}.");
        }

        internal Change Remove(RemoveSegmentArguments wanted)
        {
            Distance distance = Main(wanted.Distance);
            List<Segment> course = CourseOf(distance);
            Segment segment = Find(course, wanted.Name, distance);
            // A loop's points go with it.
            List<Segment> removed = [segment, .. segment.IsLoop ? course.Where(x => x.ParentId == segment.Identifier) : []];
            return Save(distance, course, course.FindAll(x => !removed.Contains(x, ReferenceEqualityComparer.Instance)), $"Removed {string.Join("; ", removed.Select(x => Describe(x, course)))} from {distance.Name}.");
        }

        // A linked distance uses the course of the one it's linked to.
        private Distance Main(string name)
        {
            Distance output = AgentChanges.FindDistance(distances, name);
            if (Constants.Timing.EVENT_TYPE_BACKYARD_ULTRA == theEvent.EventType)
            {
                throw new AgentException("Nothing was changed, because a backyard ultra doesn't use segments.");
            }
            return output.LinkedDistance > 0 && distances.Find(d => d.Identifier == output.LinkedDistance) is { } main
                ? throw new AgentException($"Nothing was changed. {output.Name} uses the segments of {main.Name}, so change those instead.")
                : output;
        }

        private List<Segment> CourseOf(Distance distance) => database.GetSegments(theEvent.Identifier).FindAll(x => x.DistanceId == distance.Identifier);

        private static Segment Find(List<Segment> course, string name, Distance distance)
        {
            List<Segment> found = course.FindAll(x => x.Name.Trim().Equals(name.Trim(), StringComparison.OrdinalIgnoreCase));
            return found.Count switch
            {
                1 => found[0],
                0 => throw new AgentException($"Nothing was changed, because {distance.Name} doesn't have a segment named {name.Trim()}. {(course.Count > 0 ? $"It has {string.Join(", ", course.Order().Select(x => x.Name))}." : "It doesn't have any.")}"),
                _ => throw new AgentException($"Nothing was changed, because {distance.Name} has {found.Count} segments named {name.Trim()}. The user can change them on the Segments page."),
            };
        }

        private static void CheckName(string name, List<Segment> course, Segment? except)
        {
            if (name.Length < 1)
            {
                throw new AgentException("Nothing was changed, because a segment needs a name.");
            }
            if (course.Exists(x => !ReferenceEquals(x, except) && x.Name.Trim().Equals(name, StringComparison.OrdinalIgnoreCase)))
            {
                throw new AgentException($"Nothing was changed, because there's already a segment named {name}.");
            }
        }

        private void CheckValues(Segment segment, List<Segment> course)
        {
            TimingLocation location = locations.Find(l => l.Identifier == segment.LocationId)!;
            bool canBeStart = !segment.IsLoop && !segment.IsSubSegment && segment.LocationId == (theEvent.CommonStartFinish ? Constants.Timing.LOCATION_FINISH : Constants.Timing.LOCATION_START);
            if (segment.Occurrence < (canBeStart ? 0 : 1) || segment.Occurrence > Math.Max(1, location.MaxOccurrences))
            {
                throw new AgentException($"Nothing was changed, because {location.Name} can be crossed from {(canBeStart ? 0 : 1)} to {Math.Max(1, location.MaxOccurrences)} times. Change the location first if it needs more.");
            }
            if (!double.IsFinite(segment.CumulativeDistance) || segment.CumulativeDistance < 0 || !double.IsFinite(segment.SegmentDistance) || segment.SegmentDistance < 0)
            {
                throw new AgentException("Nothing was changed, because a distance can't be less than 0.");
            }
            if (segment.IsLoop && segment.LoopCount is < 1 or > 1000)
            {
                throw new AgentException("Nothing was changed, because a loop is run from 1 to 1000 times.");
            }
            if (!segment.IsLoop && course.Find(x => !x.IsLoop && x.Identifier != segment.Identifier && x.LocationId == segment.LocationId && x.Occurrence == segment.Occurrence && x.ParentId == segment.ParentId) is { } other)
            {
                throw new AgentException($"Nothing was changed, because {other.Name} is already crossing {segment.Occurrence} of {location.Name}.");
            }
        }

        private Change Save(Distance distance, List<Segment> before, List<Segment> after, string summary)
        {
            HashSet<string> known = [.. Layout(distance, before).Errors];
            CourseLayout.PlaceLoops([.. after], Scoring(distance), distance.FinishOccurrence, MaxOccurrences, CourseLayout.StartReader(theEvent, distance));
            CourseLayout layout = Layout(distance, after);
            List<string> errors = layout.Errors.FindAll(x => !known.Contains(x));
            if (errors.Count > 0)
            {
                throw new AgentException($"Nothing was changed, because the course couldn't be scored that way: {string.Join(" ", errors)}");
            }
            List<string> notes = [.. layout.Warnings.Except(Layout(distance, before).Warnings)];
            return new(summary, () =>
            {
                List<Segment> removed = before.FindAll(x => !after.Exists(y => y.Identifier == x.Identifier));
                if (removed.Count > 0)
                {
                    database.RemoveSegments(removed);
                }
                // Moving the loops changes where they start, so everything that's still there is saved.
                List<Segment> kept = after.FindAll(x => x.Identifier > 0);
                if (kept.Count > 0)
                {
                    database.UpdateSegments(kept);
                }
                List<Segment> added = after.FindAll(x => x.Identifier < 1);
                if (added.Count > 0)
                {
                    database.AddSegments(added);
                }
                notes.AddRange(FitMap(distance));
                return string.Join(" ", notes);
            })
            { Touches = [(HeldEdit.Segments, 0)] };
        }

        private CourseLayout Layout(Distance distance, List<Segment> course) =>
            new(course, Scoring(distance), distance.FinishOccurrence, MaxOccurrences, id => locations.Find(l => l.Identifier == id)?.Name ?? "an unknown location", CourseLayout.StartReader(theEvent, distance));

        private int Scoring(Distance distance) => theEvent.ScoringType(distance, id => distances.Find(d => d.Identifier == id));

        private Dictionary<int, int> MaxOccurrences => locations.ToDictionary(l => l.Identifier, l => l.MaxOccurrences);

        // Changes the course map to match. One that another event uses is left for the user, since it would change there too.
        private List<string> FitMap(Distance distance)
        {
            if (database.GetCourses(theEvent.Identifier).Find(c => c.DistanceId == distance.Identifier) is not { } course) return [];
            CourseSegments.Result fitted = CourseSegments.Fit(theEvent, distance, database.GetSegments(theEvent.Identifier), database.GetTimingLocations(theEvent.Identifier), course.Gpx);
            List<string> output = fitted.Problems.ConvertAll(x => $"The course map doesn't match: {x}");
            if (fitted.Gpx == course.Gpx) return output;
            if (database.GetCourseEvents(course.Identifier).Exists(x => x != theEvent.Identifier))
            {
                output.Add("The course map wasn't changed to match, because another event uses it. The user can change it with Course Map on the Segments page.");
                return output;
            }
            database.SaveCourse(new(theEvent.Identifier, distance.Identifier, fitted.Gpx));
            mainWindow.NetworkUpdateResults();
            return output;
        }

        private string Describe(Segment segment, List<Segment> course)
        {
            string place = $"{locations.Find(l => l.Identifier == segment.LocationId)?.Name ?? "an unknown location"}";
            string unit(double length) => EventChanges.Length(length, segment.DistanceUnit);
            if (segment.IsLoop)
            {
                return $"{segment.Name} (a {unit(segment.SegmentDistance)} loop run {segment.LoopCount} times, {segment.Occurrence} crossings of {place} each time)";
            }
            string loop = segment.IsSubSegment ? $" of each {course.Find(x => x.Identifier == segment.ParentId)?.Name ?? "loop"}" : "";
            return $"{segment.Name} ({place} crossing {segment.Occurrence}{loop}, {unit(segment.CumulativeDistance)} in)";
        }
    }
}
