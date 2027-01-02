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
using Chronokeep.Objects;
using Chronokeep.Timing;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Chronokeep.Agents.Changes
{
    /// <summary>Changes to start times, locations, and how long distances are, saved the way their pages save them.</summary>
    internal sealed class EventChanges(Event theEvent, IdbInterface database, IMainWindow mainWindow)
    {
        private const int LONGEST_WINDOW = 99 * 3600;

        internal Change SetStart(SetStartArguments wanted)
        {
            TimeSpan time = ReadChanges.ParseLength(wanted.Time);
            if (time.TotalDays >= 1)
            {
                throw new AgentException("Nothing was changed, because a start time is a time of day, from 0:00:00 to 23:59:59.999.");
            }
            long seconds = (long)time.TotalSeconds;
            if (theEvent.StartSeconds == seconds && theEvent.StartMilliseconds == time.Milliseconds)
            {
                throw new AgentException("Nothing was changed, because that's already the start time.");
            }
            string before = theEvent.StartSeconds < 0 ? "not started" : Constants.Timing.ToTimeOfDay(theEvent.StartSeconds, theEvent.StartMilliseconds);
            return new($"Changed the start time from {before} to {Constants.Timing.ToTimeOfDay(seconds, time.Milliseconds)}.", () =>
            {
                theEvent.StartSeconds = seconds;
                theEvent.StartMilliseconds = time.Milliseconds;
                database.UpdateEvent(theEvent);
                database.UpdateStart();
                return "";
            })
            { Touches = [(HeldEdit.StartTime, 0)] };
        }

        internal Change SetWave(SetWaveArguments wanted)
        {
            if (Constants.Timing.EVENT_TYPE_BACKYARD_ULTRA == theEvent.EventType)
            {
                throw new AgentException("Nothing was changed, because a backyard ultra doesn't have waves.");
            }
            List<Distance> distances = database.GetDistances(theEvent.Identifier);
            Distance distance = AgentChanges.FindDistance(distances, wanted.Distance);
            long total = (long)Math.Round(wanted.Seconds * 1000);
            if (Math.Abs(wanted.Seconds) > LONGEST_WINDOW)
            {
                throw new AgentException("Nothing was changed, because that's more than 99 hours from the start time.");
            }
            long before = (distance.StartOffsetSeconds * 1000) + distance.StartOffsetMilliseconds;
            if (total == before)
            {
                throw new AgentException($"Nothing was changed, because {distance.Name} already starts then.");
            }
            // Distances in the same wave always start together.
            string names = string.Join(", ", distances.Where(d => d.Wave == distance.Wave).Select(d => d.Name));
            return new($"Changed when wave {distance.Wave} ({names}) starts from {FromGun(before)} to {FromGun(total)}.", () =>
            {
                database.SetWaveTimes(theEvent.Identifier, distance.Wave, total / 1000, (int)(total % 1000));
                mainWindow.UpdateTiming();
                return "";
            })
            { Touches = [(HeldEdit.WaveStarts, 0)] };
        }

        internal Change SetStartWindow(SetStartWindowArguments wanted)
        {
            CheckWindow(wanted.Seconds);
            if (theEvent.StartWindow == wanted.Seconds)
            {
                throw new AgentException("Nothing was changed, because the start window is already that long.");
            }
            return new($"Changed the start window from {Seconds(theEvent.StartWindow)} to {Seconds(wanted.Seconds)}.", () =>
            {
                theEvent.StartWindow = wanted.Seconds;
                database.SetStartOptions(theEvent);
                return "";
            })
            { Touches = [(HeldEdit.StartWindow, 0)] };
        }

        internal Change AddLocation(AddLocationArguments wanted)
        {
            string name = wanted.Name.Trim();
            CheckLocationName(name, null);
            CheckCrossings(wanted.MaxCrossings);
            CheckWindow(wanted.IgnoreRepeatsSeconds);
            return new($"Added the location {name}: {wanted.MaxCrossings} crossings at most, repeats ignored for {Seconds(wanted.IgnoreRepeatsSeconds)}.", () =>
            {
                database.AddTimingLocation(new(-1, theEvent.Identifier, name, wanted.MaxCrossings, wanted.IgnoreRepeatsSeconds));
                return ReopenNote;
            })
            { Touches = [(HeldEdit.Locations, 0)], Rescore = false };
        }

        private const string ReopenNote = "If the Timing page is open, its readers show this after the user leaves it and comes back.";

        internal Change ChangeLocation(ChangeLocationArguments wanted)
        {
            TimingLocation location = AgentChanges.FindLocation(AgentChanges.Locations(theEvent, database), wanted.Name);
            bool start = Constants.Timing.LOCATION_START == location.Identifier;
            bool finish = Constants.Timing.LOCATION_FINISH == location.Identifier;
            string name = wanted.NewName?.Trim() ?? location.Name;
            int crossings = wanted.MaxCrossings ?? location.MaxOccurrences;
            int ignore = wanted.IgnoreRepeatsSeconds ?? location.IgnoreWithin;
            bool renamed = name != location.Name;
            if (renamed && (start || finish))
            {
                throw new AgentException($"Nothing was changed, because {location.Name} can't be renamed.");
            }
            if (start && wanted.IgnoreRepeatsSeconds != null)
            {
                throw new AgentException("Nothing was changed. The start uses the finish's ignore time. To change how long starts are read for, use set_start_window.");
            }
            if (renamed)
            {
                CheckLocationName(name, location);
            }
            List<string> changes = [];
            if (renamed)
            {
                changes.Add($"name {location.Name} to {name}");
            }
            if (crossings != location.MaxOccurrences)
            {
                CheckCrossings(crossings);
                changes.Add($"most crossings {location.MaxOccurrences} to {crossings}");
            }
            if (ignore != location.IgnoreWithin)
            {
                CheckWindow(ignore);
                changes.Add($"repeats ignored for {Seconds(location.IgnoreWithin)} to {Seconds(ignore)}");
            }
            if (changes.Count < 1)
            {
                throw new AgentException($"Nothing was changed, because {location.Name} is already set up that way.");
            }
            return new($"Changed the location {location.Name}: {string.Join(", ", changes)}.", () =>
            {
                if (start)
                {
                    theEvent.StartMaxOccurrences = crossings;
                    database.SetStartOptions(theEvent);
                }
                else if (finish)
                {
                    theEvent.FinishMaxOccurrences = crossings;
                    theEvent.FinishIgnoreWithin = ignore;
                    database.SetFinishOptions(theEvent);
                }
                else
                {
                    database.UpdateTimingLocation(new(location.Identifier, theEvent.Identifier, name, crossings, ignore));
                }
                if (!renamed) return "";
                Rescore.LocationsRenamed(theEvent, database, [location.Identifier]);
                mainWindow.NetworkUpdateResults();
                return ReopenNote;
            })
            // A new name alone doesn't change any results.
            { Touches = [(HeldEdit.Locations, 0)], Rescore = crossings != location.MaxOccurrences || ignore != location.IgnoreWithin };
        }

        internal Change SetLength(SetLengthArguments wanted)
        {
            Distance distance = AgentChanges.FindDistance(database.GetDistances(theEvent.Identifier), wanted.Distance);
            int unit = AgentChanges.Unit(wanted.Unit);
            if (!double.IsFinite(wanted.Length) || wanted.Length <= 0 || wanted.Length * Constants.Distances.Meters(unit) > 10_000_000)
            {
                throw new AgentException("Nothing was changed, because a distance's length has to be more than 0 and not more than 10,000 km.");
            }
            if (distance.DistanceValue.Equals(wanted.Length) && distance.DistanceUnit == unit)
            {
                throw new AgentException($"Nothing was changed, because {distance.Name} is already that long.");
            }
            return new($"Changed how long {distance.Name} is from {(distance.DistanceValue > 0 ? Length(distance.DistanceValue, distance.DistanceUnit) : "not set")} to {Length(wanted.Length, unit)}.", () =>
            {
                distance.DistanceValue = wanted.Length;
                distance.DistanceUnit = unit;
                database.UpdateDistance(distance);
                return "";
            })
            { Touches = [(HeldEdit.Distances, 0)], DistancesChanged = true };
        }

        internal static string Length(double length, int unit) => $"{length.ToString("0.####", CultureInfo.InvariantCulture)} {Constants.Distances.Abbreviation(unit)}";

        private void CheckLocationName(string name, TimingLocation? except)
        {
            if (name.Length < 1)
            {
                throw new AgentException("Nothing was changed, because a location needs a name.");
            }
            if (Names.IsBuiltInLocation(name)
                || database.GetTimingLocations(theEvent.Identifier).Exists(l => l.Identifier != except?.Identifier && l.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
            {
                throw new AgentException($"Nothing was changed, because there's already a location named {name}.");
            }
        }

        private static void CheckCrossings(int crossings)
        {
            if (crossings is < 1 or > 1000)
            {
                throw new AgentException("Nothing was changed, because the most crossings has to be from 1 to 1000.");
            }
        }

        private static void CheckWindow(int seconds)
        {
            if (seconds is < 0 or > LONGEST_WINDOW)
            {
                throw new AgentException("Nothing was changed, because that has to be from 0 seconds to 99 hours.");
            }
        }

        private static string Seconds(int seconds) => RaceData.Length(TimeSpan.FromSeconds(Math.Max(0, seconds)));

        private static string FromGun(long milliseconds) => milliseconds == 0 ? "the start time"
            : $"{RaceData.Length(TimeSpan.FromMilliseconds(milliseconds))} {(milliseconds > 0 ? "after" : "before")} the start time";
    }
}
