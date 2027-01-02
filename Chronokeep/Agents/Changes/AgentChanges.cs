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
using Chronokeep.Database;
using Chronokeep.Helpers;
using Chronokeep.Interfaces.UI;
using Chronokeep.Objects;
using Chronokeep.Timing;
using Chronokeep.UI.MainPages;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace Chronokeep.Agents.Changes
{
    /// <summary>
    /// Makes the changes AI agents ask for, in the program that's open and the way its own pages do. Everything's checked before
    /// anything's saved, every change is logged first, and the page that's showing is brought up to date after.
    /// </summary>
    /// <param name="page">The page that's showing.</param>
    /// <param name="windows">Every other window that's open.</param>
    internal sealed class AgentChanges(IMainWindow mainWindow, IdbInterface database, Func<object?> page, Func<IEnumerable<object>> windows)
    {
        /// <summary>Makes one change. Only call this from the UI thread, which is where the pages make theirs.</summary>
        /// <exception cref="AgentException">It wasn't made, and why.</exception>
        internal ChangeAnswer Make(ChangeRequest request)
        {
            CheckAllowed();
            Event? theEvent = database.GetCurrentEvent();
            if (theEvent == null || theEvent.Identifier < 0)
            {
                throw new AgentException("Nothing was changed, because no event is open in Chronokeep. Ask the user to open it.");
            }
            if (theEvent.Identifier != request.EventId)
            {
                throw new AgentException($"Nothing was changed, because {theEvent.Name} (event {theEvent.Identifier}) is the event that's open in Chronokeep, not event {request.EventId}. Only the open event can be changed.");
            }
            Change change = Prepare(theEvent, request);
            CheckNotHeld(change);
            ChangeLog.Write(theEvent.Name, request.Agent, change.Summary);
            string note;
            try
            {
                note = change.Save();
            }
            catch (Exception e)
            {
                Log.E("Agents.AgentChanges", $"Unable to save a change from an AI agent. {e}");
                TryLogFailure(theEvent, request);
                Refresh(theEvent, change);
                if (e is AgentException) throw;
                throw new AgentException("Chronokeep couldn't save the change. Look at the event before trying again.");
            }
            Refresh(theEvent, change);
            if (note.Length > 0)
            {
                note = $" {note}";
            }
            if (change.Rescore)
            {
                note += " Results are being worked out again, which takes a moment.";
                note += mainWindow.IsApiControllerRunning() ? " Auto upload is on, so results that change go to the website too." : "";
            }
            return new(true, $"{change.Summary}{note}");
        }

        private void CheckAllowed()
        {
            bool On(string setting) => database.GetAppSetting(setting)?.Value == Settings.SETTING_TRUE;
            if (!On(Settings.AI_AGENTS) || !On(Settings.AI_CHANGES))
            {
                throw new AgentException(AgentDatabase.CHANGES_OFF);
            }
        }

        private Change Prepare(Event theEvent, ChangeRequest request)
        {
            PeopleChanges people = new(theEvent, database);
            ReadChanges reads = new(theEvent, database);
            EventChanges setup = new(theEvent, database, mainWindow);
            SegmentChanges segments = new(theEvent, database, mainWindow);
            return request.Action switch
            {
                "add_person" => people.Add(Arguments<AddPersonArguments>(request)),
                "change_person" => people.Change(Arguments<ChangePersonArguments>(request)),
                "change_distance" => people.ChangeDistance(Arguments<ChangeDistanceArguments>(request)),
                "assign_chip" => people.AssignChip(Arguments<AssignChipArguments>(request)),
                "remove_chip" => people.RemoveChip(Arguments<RemoveChipArguments>(request)),
                "add_time" => reads.AddTime(Arguments<AddTimeArguments>(request)),
                "mark_dnf" => reads.MarkDnf(Arguments<MarkDnfArguments>(request)),
                "mark_dns" => reads.MarkDns(Arguments<MarkDnsArguments>(request)),
                "ignore_reads" => reads.Ignore(Arguments<IgnoreReadsArguments>(request)),
                "shift_reads" => reads.Shift(Arguments<ShiftReadsArguments>(request)),
                "set_start_time" => setup.SetStart(Arguments<SetStartArguments>(request)),
                "set_wave_start" => setup.SetWave(Arguments<SetWaveArguments>(request)),
                "set_start_window" => setup.SetStartWindow(Arguments<SetStartWindowArguments>(request)),
                "add_location" => setup.AddLocation(Arguments<AddLocationArguments>(request)),
                "change_location" => setup.ChangeLocation(Arguments<ChangeLocationArguments>(request)),
                "set_distance_length" => setup.SetLength(Arguments<SetLengthArguments>(request)),
                "add_segment" => segments.Add(Arguments<AddSegmentArguments>(request)),
                "change_segment" => segments.Change(Arguments<ChangeSegmentArguments>(request)),
                "remove_segment" => segments.Remove(Arguments<RemoveSegmentArguments>(request)),
                "recalculate" => Recalculate(theEvent),
                _ => throw new AgentException($"This version of Chronokeep can't do {request.Action}."),
            };
        }

        private static Change Recalculate(Event theEvent) => new("Recalculated the results.", () =>
        {
            if (theEvent.ApiId < 0 || theEvent.ApiEventId.Split(',').Length != 2) return "";
            // The next upload clears the website first, so nothing old is left there.
            Rescore.ClearBeforeUpload(theEvent.Identifier);
            return "The website is cleared and sent everything again at the next upload.";
        });

        private static T Arguments<T>(ChangeRequest request) =>
            request.Arguments.Deserialize<T>() ?? throw new JsonException("No arguments were sent.");

        // A page or window that saves everything it shows would put back what was there before.
        private void CheckNotHeld(Change change)
        {
            foreach (IHoldsEdits open in windows().Prepend(page()).OfType<IHoldsEdits>())
            {
                if (change.Touches.Exists(t => open.Holds(t.Edit, t.Id)))
                {
                    throw new AgentException($"Nothing was changed, because the user may be changing the same thing in Chronokeep. Ask them to {open.HowToLetGo}, then try again.");
                }
            }
        }

        private static void TryLogFailure(Event theEvent, ChangeRequest request)
        {
            try
            {
                ChangeLog.Write(theEvent.Name, request.Agent, "The change before this one couldn't be saved.");
            }
            catch (AgentException)
            {
                // It's already in the error log.
            }
        }

        private void Refresh(Event theEvent, Change change)
        {
            if (change.Rescore)
            {
                TimingWorker.Recalculate(database, theEvent.Identifier);
                mainWindow.NetworkClearResults();
                mainWindow.NotifyTimingWorker();
            }
            if (change.DistancesChanged)
            {
                mainWindow.UpdateRegistrationDistances();
            }
            switch (page())
            {
                case TimingPage timing:
                    timing.ShowSavedStart();
                    timing.UpdateView();
                    break;
                case ParticipantsPage people:
                    people.UpdateView();
                    break;
                case ChipAssignmentPage chips:
                    // Only the lists, so a chip that's being typed is left alone.
                    chips.ShowChips();
                    break;
            }
        }

        /// <summary>Finds a distance by its name, however it's capitalized.</summary>
        internal static Distance FindDistance(List<Distance> distances, string name) =>
            distances.Find(d => d.Name.Equals(name.Trim(), StringComparison.OrdinalIgnoreCase))
            ?? throw new AgentException($"There's no distance {name.Trim()}. Use {string.Join(", ", distances.Select(d => d.Name))}.");

        /// <summary>Gets every location in the event, with the start and finish, which aren't saved with the others.</summary>
        internal static List<TimingLocation> Locations(Event theEvent, IdbInterface database)
        {
            List<TimingLocation> output =
            [
                new(Constants.Timing.LOCATION_FINISH, theEvent.Identifier, theEvent.CommonStartFinish ? "Start/Finish" : "Finish", theEvent.FinishMaxOccurrences, theEvent.FinishIgnoreWithin),
                .. database.GetTimingLocations(theEvent.Identifier).Where(l => l.Identifier > 0),
            ];
            if (!theEvent.CommonStartFinish)
            {
                output.Insert(0, new(Constants.Timing.LOCATION_START, theEvent.Identifier, "Start", theEvent.StartMaxOccurrences, theEvent.StartWindow));
            }
            return output;
        }

        internal static TimingLocation FindLocation(List<TimingLocation> locations, string name)
        {
            string wanted = name.Trim();
            bool Is(string text) => wanted.Equals(text, StringComparison.OrdinalIgnoreCase);
            TimingLocation? output = locations.Find(l => Is(l.Name));
            // With one reader for both, either name is fine.
            if (output == null && (Is("Start") || Is("Finish")))
            {
                output = locations.Find(l => l.Identifier == Constants.Timing.LOCATION_FINISH);
            }
            return output ?? throw new AgentException($"There's no location {wanted}. Use {string.Join(", ", locations.Select(l => l.Name))}.");
        }

        internal static int Unit(string unit) => unit.Trim().ToLowerInvariant() switch
        {
            "mi" or "mile" or "miles" => Distances.MILES,
            "km" or "k" or "kilometer" or "kilometers" => Distances.KILOMETERS,
            "m" or "meter" or "meters" => Distances.METERS,
            "yd" or "yard" or "yards" => Distances.YARDS,
            "ft" or "foot" or "feet" => Distances.FEET,
            _ => throw new AgentException($"{unit} isn't a unit. Use miles, kilometers, meters, yards, or feet."),
        };
    }
}
