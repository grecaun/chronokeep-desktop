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
using System;
using System.Collections.Generic;
using System.Linq;

namespace Chronokeep.Timing.Routines
{
    internal static class BackyardUltraRoutine
    {
        private const int DEFAULT_INTERVAL = 3600;
        private const int DEFAULT_MAX_INTERVALS = -1;

        /// <summary>
        /// Checks if a read was after a person's DNF entry.
        /// </summary>
        /// <param name="read">The read to check.</param>
        /// <param name="dnf">The person's DNF entry, or null if they don't have one.</param>
        /// <returns>True if there is a DNF entry and the read was after it.</returns>
        private static bool IsAfterDnf(ChipRead read, ChipRead? dnf)
        {
            bool output = false;
            if (dnf != null)
            {
                output = read.TimeSeconds > dnf.TimeSeconds
                    || (read.TimeSeconds == dnf.TimeSeconds && read.TimeMilliseconds > dnf.TimeMilliseconds);
            }
            return output;
        }

        /// <summary>
        /// Checks if a read is too soon after a person started the hour to be them finishing it.
        /// </summary>
        /// <param name="read">The read to check.</param>
        /// <param name="start">The person's start for the hour, or null if they don't have one.</param>
        /// <param name="hourSeconds">The seconds value of the start of the hour.</param>
        /// <param name="hourMilliseconds">The milliseconds value of the start of the hour.</param>
        /// <param name="ignoreWithin">The number of seconds after the start to ignore.</param>
        private static bool IsTooSoon(ChipRead read, TimeResult? start, long hourSeconds, int hourMilliseconds, int ignoreWithin)
        {
            if (start != null)
            {
                hourSeconds = Constants.Timing.RfidDateToEpoch(start.SystemTime);
                hourMilliseconds = start.SystemTime.Millisecond;
            }
            hourSeconds += ignoreWithin;
            return read.TimeSeconds < hourSeconds || (read.TimeSeconds == hourSeconds && read.TimeMilliseconds < hourMilliseconds);
        }

        /// <summary>
        /// Finds the first hour a person did not complete. This is the hour a DNF belongs to.
        /// </summary>
        /// <param name="results">The start and finish of each hour for every person.</param>
        /// <param name="identifier">The person to look for.</param>
        /// <returns>The hour, where 0 is the first.</returns>
        private static int FirstHourNotCompleted(Dictionary<(int, string), (TimeResult? start, TimeResult? end)> results, string identifier)
        {
            int output = 0;
            // A DNF is saved as the end of an hour, but that hour wasn't completed.
            while (results.TryGetValue((output, identifier), out (TimeResult? start, TimeResult? end) hour)
                && hour.end != null
                && Constants.Timing.TIMERESULT_STATUS_DNF != hour.end.Status)
            {
                output++;
            }
            return output;
        }

        /// <summary>
        /// Checks if the result for a DNF entry has been saved already.
        /// </summary>
        private static bool IsSavedDnf(Dictionary<(int, string), (TimeResult? start, TimeResult? end)> results, int hour, string identifier, ChipRead dnf)
        {
            return results.TryGetValue((hour, identifier), out (TimeResult? start, TimeResult? end) saved)
                && saved.end != null
                && Constants.Timing.TIMERESULT_STATUS_DNF == saved.end.Status
                && saved.end.ReadId == dnf.ReadId;
        }

        // Process chip reads
        public static List<TimeResult> ProcessRace(Event theEvent, IdbInterface database, TimingDictionary dictionary, IMainWindow window)
        {
            Log.D("Timing.Routines.BackyardUltraRoutine", "Processing chip reads for a backyard ultra.");
            int interval = DEFAULT_INTERVAL;
            int maxIntervals = DEFAULT_MAX_INTERVALS;
            // There should only be one distance. If there's more use the first with an interval set.
            Distance? loop = dictionary.DistanceDictionary.Values.OrderBy(x => x.Identifier).FirstOrDefault(x => x.StartOffsetSeconds > 0)
                ?? dictionary.DistanceDictionary.Values.OrderBy(x => x.Identifier).FirstOrDefault();
            if (loop != null)
            {
                if (loop.StartOffsetSeconds > 0)
                {
                    interval = loop.StartOffsetSeconds;
                }
                if (loop.EndSeconds > 0)
                {
                    maxIntervals = loop.EndSeconds / interval;
                }
            }
            // Don't let the ignore period get in the way of every finish.
            int finishIgnore = theEvent.FinishIgnoreWithin < interval ? theEvent.FinishIgnoreWithin : 0;
            Log.D("Timing.Routines.BackyardUltraRoutine", $"Interval - {interval} // MaxIntervals - {maxIntervals}");
            // Pre-process information we'll need to fully process chip reads
            // The occurrence each read was scored as, since it's not always possible to work it out again.
            Dictionary<int, int> savedOccurrences = [];
            // The hour each person who did not finish has their DNF on.
            Dictionary<string, int> savedDnfHours = [];
            foreach (TimeResult result in database.GetTimingResults(theEvent.Identifier))
            {
                savedOccurrences[result.ReadId] = result.Occurrence;
                if (result.IsDnf())
                {
                    savedDnfHours[result.Identifier] = result.Occurrence / 2;
                }
            }
            // Create a dictionary for hour starts and ends. (hour, identifier)
            Dictionary<(int, string), (TimeResult? start, TimeResult? end)> backyardResultDictionary = [];
            // The initial start times will always be hour 0 start times.
            foreach (TimeResult result in database.GetStartTimes(theEvent.Identifier))
            {
                // odd occurrences are going to be starts, divide by two to get the hour value
                backyardResultDictionary[(result.Occurrence / 2, result.Identifier)] = (start: result, end: null);
            }
            // Dictionary of time results for a specific identifier
            Dictionary<string, List<TimeResult>> finishTimes = [];
            // Keep track of the last LAP FINISH time for each person.
            Dictionary<string, TimeResult> bibLastLoopFinishDictionary = [];
            Dictionary<string, TimeResult> chipLastLoopFinishDictionary = [];
            // Keep track of the last completed hour per chip/bib
            Dictionary<string, int> bibLastFinishedHour = [];
            Dictionary<string, int> chipLastFinishedHour = [];
            List<TimeResult> toRemove = [];
            // Get the rest of the times.
            foreach (TimeResult result in database.GetFinishTimes(theEvent.Identifier))
            {
                // Keep track of all finish times based upon an identifier.
                if (!finishTimes.TryGetValue(result.Identifier, out List<TimeResult>? fTimes))
                {
                    fTimes = [];
                    finishTimes[result.Identifier] = fTimes;
                }
                fTimes.Add(result);
                // A DNF is on an hour that wasn't finished.
                if (!result.IsDnf() && result.Bib.Length > 0)
                {
                    if (!bibLastLoopFinishDictionary.TryGetValue(result.Bib, out TimeResult? res))
                    {
                        res = result;
                        bibLastLoopFinishDictionary[result.Bib] = res;
                    }
                    if (result.Occurrence > res.Occurrence)
                    {
                        bibLastLoopFinishDictionary[result.Bib] = result;
                    }
                    if (!bibLastFinishedHour.TryGetValue(result.Bib, out int hour) || hour < result.Occurrence / 2)
                    {
                        bibLastFinishedHour[result.Bib] = result.Occurrence / 2;
                    }
                }
                if (!result.IsDnf() && result.Chip.Length > 0)
                {
                    if (!chipLastLoopFinishDictionary.TryGetValue(result.Chip, out TimeResult? res))
                    {
                        res = result;
                        chipLastLoopFinishDictionary[result.Chip] = res;
                    }
                    if (result.Occurrence > res.Occurrence)
                    {
                        chipLastLoopFinishDictionary[result.Chip] = result;
                    }
                    if (!chipLastFinishedHour.TryGetValue(result.Chip, out int hour) || hour < result.Occurrence / 2)
                    {
                        chipLastFinishedHour[result.Chip] = result.Occurrence / 2;
                    }
                }
                // Pull out old results if they're in the dictionary already.
                if (!backyardResultDictionary.TryGetValue((result.Occurrence / 2, result.Identifier), out (TimeResult? start, TimeResult? end) tmpRes))
                {
                    tmpRes = (null, null);
                }
                switch (result.Occurrence % 2)
                {
                    // If start time
                    case 0:
                    {
                        if (tmpRes.start != null)
                        {
                            Log.D("Timing.Routines.BackyardUltraRoutine", "Found a duplicate start time for an hour.");
                            toRemove.Add(tmpRes.start);
                        }
                        tmpRes.start = result;
                        break;
                    }
                    // If end time
                    case 1 when tmpRes.end == null:
                        tmpRes.end = result;
                        break;
                    case 1:
                        Log.D("Timing.Routines.BackyardUltraRoutine", "Found a duplicate end time for an hour.");
                        toRemove.Add(result);
                        break;
                    // Modification 2 should result in either a 0 or a 1, this code should be unreachable.
                    default:
                        Log.E("Timing.Routines.BackyardUltraRoutine", "Made it to code that should be unreachable somehow.");
                        break;
                }
                // Update dictionary.
                backyardResultDictionary[(result.Occurrence / 2, result.Identifier)] = tmpRes;
            }
            // Get all the Chip Reads we find useful (Unprocessed, and those used as a result.)
            // and then sort them into groups based upon Bib, Chip, or put them in the ignore pile if
            // they have no bib or chip.
            Dictionary<string, List<ChipRead>> bibReadPairs = [];
            Dictionary<string, List<ChipRead>> chipReadPairs = [];
            // Make sure we keep track of the
            // last occurrence for a person at a specific location.
            // (Bib, Location), Last Chip Read
            Dictionary<(string, int), (ChipRead Read, int Occurrence)> bibLastReadDictionary = [];
            Dictionary<(string, int), (ChipRead Read, int Occurrence)> chipLastReadDictionary = [];
            // How many times a bib or chip has crossed each reader that isn't the start or finish in the hour, since the course starts over every hour.
            Dictionary<(string, int), (int Hour, int Count)> bibHourCrossings = [];
            Dictionary<(string, int), (int Hour, int Count)> chipHourCrossings = [];
            // Keep a list of DNF participants so we can mark them as DNF in results.
            // Keep a record of the DNF chip read so we can link it with the TimeResult.
            Dictionary<string, int> dnfHourDictionary = [];
            Dictionary<string, ChipRead> bibDnfDictionary = [];
            Dictionary<string, ChipRead> chipDnfDictionary = [];
            // Keep a list of DNS participants so we can mark them as DNS in results.
            // Keep a record of the DNS chip read so we can link it with the TimeResult
            Dictionary<string, ChipRead> bibDnsDictionary = [];
            Dictionary<string, ChipRead> chipDnsDictionary = [];

            // Get all useful chip reads.
            List<ChipRead> allChipReads = database.GetUsefulChipReads(theEvent.Identifier);
            allChipReads.Sort();
            List<ChipRead> setUnknown = [];

            // Get some variables to check if we need to sound an alarm.
            // Get a time value to check to ensure the chip read isn't too far in the past.
            DateTime before = RaceClock.Now.AddMinutes(-5);
            (Dictionary<string, Alarm> bibAlarms, Dictionary<string, Alarm> chipAlarms) = Alarm.GetAlarmDictionaries();

            // Sort chip reads into proper piles.
            foreach (ChipRead read in allChipReads)
            {
                // This is a start time for a loop
                // Calculate the hour for getting the correct occurrence.
                long startSeconds = dictionary.DistanceStartDict[0].Seconds;
                int startMilliseconds = dictionary.DistanceStartDict[0].Milliseconds;
                long secondsDiff = read.TimeSeconds - startSeconds;
                int millisecondsDiff = read.TimeMilliseconds - startMilliseconds;
                while (millisecondsDiff < 0)
                {
                    secondsDiff--;
                    millisecondsDiff += 1000;
                }
                while (millisecondsDiff >= 1000)
                {
                    secondsDiff++;
                    millisecondsDiff -= 1000;
                }
                int hour = (int)(secondsDiff / interval);
                // Check to set off an alarm.
                if (read.Time > before)
                {
                    // Bib set on the read, alarm exists, and it has not went off.
                    if (read.Bib != Constants.Timing.CHIPREAD_DUMMYBIB
                        && bibAlarms.TryGetValue(read.Bib, out Alarm? oAlarm)
                        && oAlarm.Enabled)
                    {
                        window.NotifyAlarm(read.Bib, "");
                    }
                    // Bib not set, chip is set, alarm exists, and it has not went off.
                    else if (read.ChipNumber != Constants.Timing.CHIPREAD_DUMMYCHIP
                        && chipAlarms.TryGetValue(read.ChipNumber, out Alarm? tAlarm)
                        && tAlarm.Enabled)
                    {
                        window.NotifyAlarm("", read.ChipNumber);
                    }
                }
                // Check if we're past the number of intervals (hours) the event is going to run for.
                // DNF and DNS entries aren't times, so they count no matter when they were entered.
                if (maxIntervals > 0 && maxIntervals <= hour
                    && Constants.Timing.CHIPREAD_STATUS_DNF != read.Status
                    && Constants.Timing.CHIPREAD_STATUS_DNS != read.Status)
                {
                    // if so, set to...
                    read.Status = Constants.Timing.CHIPREAD_STATUS_AFTER_FINISH;
                }
                // Process reads with known bib numbers.
                else if (read.Bib != Constants.Timing.CHIPREAD_DUMMYBIB)
                {
                    // Start by checking if we've got a record of the person not starting.
                    // If they are, we set them to AFTER_DNS.
                    // This status can be ignored later and won't be changed to DNS_IGNORE
                    // which would keep it as a DNS entry forever.
                    if (dictionary.DnsBibs.Contains(read.Bib))
                    {
                        if (read.Status != Constants.Timing.CHIPREAD_STATUS_DNS)
                        {
                            read.Status = Constants.Timing.CHIPREAD_STATUS_AFTER_DNS;
                        }
                        else
                        {
                            bibDnsDictionary.TryAdd(read.Bib, read);
                        }
                    }
                    else switch (read.Status)
                    {
                        // if we process all the used reads before putting them in the list
                        // we can ensure that all the reads we process are STATUS_NONE,
                        // and then we can verify that we aren't inserting results BEFORE
                        // results we've already calculated.
                        // Check if it's a read we've used for a finish read.
                        case Constants.Timing.CHIPREAD_STATUS_USED:
                        {
                            bibLastReadDictionary[(read.Bib, read.LocationId)] = (read, savedOccurrences.GetValueOrDefault(read.ReadId, (hour * 2) + 1));
                            if (Constants.Timing.LOCATION_FINISH != read.LocationId && Constants.Timing.LOCATION_START != read.LocationId)
                            {
                                CountInHour(bibHourCrossings, (read.Bib, read.LocationId), hour);
                            }
                            // Check if we know the last hour they finished, if we do not know it, or we do, and it's before this hour
                            // then update the hour value
                            // Reads from other locations are used too, but they don't finish the loop.
                            if (Constants.Timing.LOCATION_FINISH == read.LocationId
                                && (!bibLastFinishedHour.TryGetValue(read.Bib, out int lastHour) || lastHour < hour))
                            {
                                bibLastFinishedHour[read.Bib] = hour;
                            }

                            break;
                        }
                        // Otherwise if it's a start read at the proper location.
                        case Constants.Timing.CHIPREAD_STATUS_STARTTIME when
                            (Constants.Timing.LOCATION_START == read.LocationId ||
                             (Constants.Timing.LOCATION_FINISH == read.LocationId && theEvent.CommonStartFinish)):
                            // This is a start time for a loop
                            bibLastReadDictionary[(read.Bib, read.LocationId)] = (read, hour * 2);
                            break;
                        // If it's a DNF read
                        case Constants.Timing.CHIPREAD_STATUS_DNF:
                        case Constants.Timing.CHIPREAD_STATUS_AUTO_DNF:
                            // Nothing from that hour on counts, even if a DNF was entered for them later.
                            if (Constants.Timing.CHIPREAD_STATUS_AUTO_DNF == read.Status && savedDnfHours.TryGetValue(TimeResult.BibToIdentifier(read.Bib), out int dnfHour))
                            {
                                dnfHourDictionary[TimeResult.BibToIdentifier(read.Bib)] = dnfHour;
                            }
                            bibDnfDictionary[read.Bib] = read;
                            break;
                        default:
                        {
                            if (!bibReadPairs.TryGetValue(read.Bib, out List<ChipRead>? readPairs))
                            {
                                readPairs = [];
                                bibReadPairs[read.Bib] = readPairs;
                            }

                            readPairs.Add(read);
                            break;
                        }
                    }
                }
                // Process reads with unknown bib numbers but known chip numbers.
                else if (read.ChipNumber != Constants.Timing.CHIPREAD_DUMMYCHIP)
                {
                    // Start by checking if we've got a record of the person not starting.
                    // If they are, we set them to AFTER_DNS.
                    // This status can be ignored later and won't be changed to DNS_IGNORE
                    // which would keep it as a DNS entry forever.
                    if (dictionary.DnsChips.Contains(read.ChipNumber))
                    {
                        if (read.Status != Constants.Timing.CHIPREAD_STATUS_DNS)
                        {
                            read.Status = Constants.Timing.CHIPREAD_STATUS_AFTER_DNS;
                        }
                        else
                        {
                            chipDnsDictionary.TryAdd(read.ChipNumber, read);
                        }
                    }
                    else switch (read.Status)
                    {
                        // Otherwise check the status and everything as we did for Bib reads.
                        case Constants.Timing.CHIPREAD_STATUS_USED:
                        {
                            chipLastReadDictionary[(read.ChipNumber, read.LocationId)] = (read, savedOccurrences.GetValueOrDefault(read.ReadId, (hour * 2) + 1));
                            if (Constants.Timing.LOCATION_FINISH != read.LocationId && Constants.Timing.LOCATION_START != read.LocationId)
                            {
                                CountInHour(chipHourCrossings, (read.ChipNumber, read.LocationId), hour);
                            }
                            // Check if we know the last hour they finished, if we do not know it, or we do, and it's before this hour
                            // then update the hour value
                            // Reads from other locations are used too, but they don't finish the loop.
                            if (Constants.Timing.LOCATION_FINISH == read.LocationId
                                && (!chipLastFinishedHour.TryGetValue(read.ChipNumber, out int lastHour) || lastHour < hour))
                            {
                                chipLastFinishedHour[read.ChipNumber] = hour;
                            }
                            break;
                        }
                        case Constants.Timing.CHIPREAD_STATUS_STARTTIME when
                            (Constants.Timing.LOCATION_START == read.LocationId ||
                             (Constants.Timing.LOCATION_FINISH == read.LocationId && theEvent.CommonStartFinish)):
                            chipLastReadDictionary[(read.ChipNumber, read.LocationId)] = (read, hour * 2);
                            break;
                        case Constants.Timing.CHIPREAD_STATUS_DNF:
                        case Constants.Timing.CHIPREAD_STATUS_AUTO_DNF:
                            // Nothing from that hour on counts, even if a DNF was entered for them later.
                            if (Constants.Timing.CHIPREAD_STATUS_AUTO_DNF == read.Status && savedDnfHours.TryGetValue(TimeResult.ChipToIdentifier(read.ChipNumber), out int dnfHour))
                            {
                                dnfHourDictionary[TimeResult.ChipToIdentifier(read.ChipNumber)] = dnfHour;
                            }
                            chipDnfDictionary[read.ChipNumber] = read;
                            break;
                        default:
                        {
                            if (!chipReadPairs.TryGetValue(read.ChipNumber, out List<ChipRead>? readPairs))
                            {
                                readPairs = [];
                                chipReadPairs[read.ChipNumber] = readPairs;
                            }
                            readPairs.Add(read);
                            break;
                        }
                    }
                }
                // Set all other reads to unknown.
                else
                {
                    setUnknown.Add(read);
                }
            }

            // Go through each chip read for a single person.
            // This algorithm assumes it is processing every chip read in chronological order.
            // Reads not input into the system in the correct order will require 
            List<TimeResult> newResults = [];
            // Keep a list of participants to update.
            HashSet<Participant> updateParticipants = [];
            // Process reads that have a bib
            foreach (string bib in bibReadPairs.Keys)
            {
                Participant? part = dictionary.ParticipantBibDictionary.GetValueOrDefault(bib);
                // Go through each chip read
                foreach (ChipRead read in bibReadPairs[bib])
                {
                    // Calculate the hour for getting the correct occurrence.
                    long startSeconds = dictionary.DistanceStartDict[0].Seconds;
                    int startMilliseconds = dictionary.DistanceStartDict[0].Milliseconds;
                    long secondsDiff = read.TimeSeconds - startSeconds;
                    int millisecondsDiff = read.TimeMilliseconds - startMilliseconds;
                    while (millisecondsDiff < 0)
                    {
                        secondsDiff--;
                        millisecondsDiff += 1000;
                    }
                    while (millisecondsDiff >= 1000)
                    {
                        secondsDiff++;
                        millisecondsDiff -= 1000;
                    }
                    int hour = (int)(secondsDiff / interval);
                    // Check that we haven't processed the read yet
                    if (Constants.Timing.CHIPREAD_STATUS_NONE != read.Status) continue;
                    // Check if we're before the start time.
                    if (read.TimeSeconds < startSeconds || (read.TimeSeconds == startSeconds && read.TimeMilliseconds < startMilliseconds))
                    {
                        read.Status = Constants.Timing.CHIPREAD_STATUS_PRESTART;
                    }
                    else
                    {
                        long secondsNoHour = secondsDiff % interval;
                        // Check if we've already included them in the DNF pile, and we're past the hour when they DNF-ed
                        // or the read was after their DNF entry. Process the reads if this isn't the case.
                        if ((!dnfHourDictionary.TryGetValue(TimeResult.BibToIdentifier(bib), out int oHour) || oHour > hour)
                            && !IsAfterDnf(read, bibDnfDictionary.GetValueOrDefault(bib)))
                        {
                            // Check if we're at the starting point and within a starting window
                            if ((Constants.Timing.LOCATION_START == read.LocationId || (Constants.Timing.LOCATION_FINISH == read.LocationId && theEvent.CommonStartFinish))
                                && (secondsNoHour < theEvent.StartWindow || (secondsNoHour == theEvent.StartWindow && millisecondsDiff == 0)))
                            {
                                // check for a stored start chip read with the correct occurrence (hour start)
                                if (bibLastReadDictionary.TryGetValue((bib, read.LocationId), out (ChipRead Read, int Occurrence) oLastRead) && oLastRead.Occurrence == (hour * 2))
                                {
                                    oLastRead.Read.Status = Constants.Timing.CHIPREAD_STATUS_UNUSEDSTART;
                                }
                                // Update the last read we've seen at this location
                                bibLastReadDictionary[(bib, read.LocationId)] = (read, hour * 2);
                                // check for start results in our list that we're pushing to the database and remove it if it is there
                                TimeResult? startResult = null;
                                if (backyardResultDictionary.TryGetValue((hour, TimeResult.BibToIdentifier(bib)), out (TimeResult? start, TimeResult? end) hourRes))
                                {
                                    startResult = hourRes.start;
                                }
                                if (startResult != null && newResults.Contains(startResult))
                                {
                                    newResults.Remove(startResult);
                                }
                                long chipSecondsDiff = secondsNoHour;
                                int chipMillisecondsDiff = millisecondsDiff;
                                if (bibLastLoopFinishDictionary.TryGetValue(bib, out TimeResult? lastFin) && lastFin.Occurrence < (hour * 2))
                                {
                                    chipSecondsDiff += lastFin.ChipSeconds;
                                    chipMillisecondsDiff += lastFin.ChipMilliseconds;
                                }
                                if (chipMillisecondsDiff >= 1000)
                                {
                                    chipSecondsDiff++;
                                    chipMillisecondsDiff -= 1000;
                                }
                                // Create a result for the start value.
                                int lastHour = bibLastFinishedHour.GetValueOrDefault(bib, -1);
                                if (hour == 0 || lastHour == hour - 1)
                                {
                                    startResult = new TimeResult(theEvent.Identifier,
                                        read.ReadId,
                                        part == null ? Constants.Timing.TIMERESULT_DUMMYPERSON : part.EventSpecific.Identifier,
                                        read.LocationId,
                                        Constants.Timing.SEGMENT_START,
                                        hour * 2, // start reads are always set at their hour * 2 for occurrence (0, 2, 4, 6, etc.)
                                        secondsDiff,
                                        millisecondsDiff,
                                        TimeResult.BibToIdentifier(bib),
                                        chipSecondsDiff,
                                        chipMillisecondsDiff,
                                        read.Time,
                                        bib,
                                        Constants.Timing.TIMERESULT_STATUS_NONE,
                                        part == null ? "" : part.EventSpecific.Division
                                    );
                                    if (!backyardResultDictionary.TryGetValue((hour, startResult.Identifier), out (TimeResult? start, TimeResult? end) startRes))
                                    {
                                        startRes = (start: null, end: null);
                                    }
                                    startRes.start = startResult;
                                    backyardResultDictionary[(hour, startResult.Identifier)] = startRes;
                                    newResults.Add(startResult);
                                    // Check if we should update the status of the person.
                                    if (part is { Status: Constants.Timing.EVENTSPECIFIC_UNKNOWN }
                                        && !bibDnfDictionary.ContainsKey(bib))
                                    {
                                        part.Status = Constants.Timing.EVENTSPECIFIC_STARTED;
                                        updateParticipants.Add(part);
                                    }
                                    // Finally, set the chip read status to START TIME
                                    read.Status = Constants.Timing.CHIPREAD_STATUS_STARTTIME;
                                }
                                else
                                {
                                    // DNF
                                    TimeResult newResult = new(
                                        theEvent.Identifier,
                                        read.ReadId,
                                        part == null ? Constants.Timing.TIMERESULT_DUMMYPERSON : part.EventSpecific.Identifier,
                                        Constants.Timing.LOCATION_FINISH, // where a DNF that was entered goes, so there is only ever one
                                        Constants.Timing.SEGMENT_FINISH,
                                        (lastHour * 2) + 3,
                                        secondsDiff,
                                        millisecondsDiff,
                                        TimeResult.BibToIdentifier(bib),
                                        chipSecondsDiff,
                                        chipMillisecondsDiff,
                                        read.Time,
                                        bib,
                                        Constants.Timing.TIMERESULT_STATUS_DNF,
                                        part == null ? "" : part.EventSpecific.Division
                                    );
                                    newResults.Add(newResult);
                                    read.Status = Constants.Timing.CHIPREAD_STATUS_AUTO_DNF;
                                    if (part != null)
                                    {
                                        part.Status = Constants.Timing.EVENTSPECIFIC_DNF;
                                        updateParticipants.Add(part);
                                    }
                                    dnfHourDictionary[TimeResult.BibToIdentifier(bib)] = lastHour + 1;
                                    if (startResult != null)
                                    {
                                        toRemove.Add(startResult);
                                    }
                                }
                            }
                            // Possible reads at this point:
                            //      Reads at the start not within the StartWindow (IGNORE)
                            //      Finish Location reads past the StartWindow (Valid Reads)
                            //          These could be BEFORE or AFTER the last occurrence at this spot
                            //      Reads at any other location
                            else if (Constants.Timing.LOCATION_FINISH == read.LocationId)
                            {
                                // find the hour results
                                if (!backyardResultDictionary.TryGetValue((hour, TimeResult.BibToIdentifier(bib)), out (TimeResult? start, TimeResult? end) hourRes))
                                {
                                    hourRes = (null, null);
                                }
                                // Check if this person has already finished in this hour.
                                // Also check that it's not from too soon after they started the loop.
                                if (hourRes.end != null || IsTooSoon(read, hourRes.start, startSeconds + (hour * (long)interval), startMilliseconds, finishIgnore))
                                {
                                    read.Status = Constants.Timing.CHIPREAD_STATUS_WITHINIGN;
                                }
                                // Otherwise THIS is (potentially) a finish.
                                else
                                {
                                    long chipSecondsDiff = secondsNoHour;
                                    int chipMillisecondsDiff = millisecondsDiff;
                                    if (bibLastLoopFinishDictionary.TryGetValue(bib, out TimeResult? lastFin) && lastFin.Occurrence < (hour * 2))
                                    {
                                        chipSecondsDiff += lastFin.ChipSeconds;
                                        chipMillisecondsDiff += lastFin.ChipMilliseconds;
                                    }
                                    if (chipMillisecondsDiff >= 1000)
                                    {
                                        chipSecondsDiff++;
                                        chipMillisecondsDiff -= 1000;
                                    }
                                    // Check if they finished the last hour (or this is the first hour)
                                    int lastHour = bibLastFinishedHour.GetValueOrDefault(bib, -1);
                                    if (hour == 0 || lastHour == hour - 1)
                                    {
                                        bibLastFinishedHour[bib] = hour;
                                        bibLastReadDictionary[(bib, read.LocationId)] = (read, (hour * 2) + 1);
                                        TimeResult newResult = new(theEvent.Identifier,
                                            read.ReadId,
                                            part == null ? Constants.Timing.TIMERESULT_DUMMYPERSON : part.EventSpecific.Identifier,
                                            read.LocationId,
                                            Constants.Timing.SEGMENT_FINISH,
                                            (hour * 2) + 1,
                                            secondsDiff,
                                            millisecondsDiff,
                                            TimeResult.BibToIdentifier(bib),
                                            chipSecondsDiff,
                                            chipMillisecondsDiff,
                                            read.Time,
                                            bib,
                                            Constants.Timing.TIMERESULT_STATUS_NONE,
                                            part == null ? "" : part.EventSpecific.Division
                                        );
                                        hourRes.end = newResult;
                                        backyardResultDictionary[(hour, TimeResult.BibToIdentifier(bib))] = hourRes;
                                        // This is a finish time, so update the last loop finish time IF out last value was the value before this
                                        // (or this is the first value)
                                        if ((null == lastFin && 0 == hour) || (null != lastFin && lastFin.Occurrence + 1 == (hour * 2)))
                                        {
                                            bibLastLoopFinishDictionary[bib] = newResult;
                                        }
                                        newResults.Add(newResult);
                                        if (part != null)
                                        {
                                            // If they were marked as no show previously, mark them as started
                                            if (Constants.Timing.EVENTSPECIFIC_UNKNOWN == part.Status
                                                && !bibDnfDictionary.ContainsKey(bib))
                                            {
                                                part.Status = Constants.Timing.EVENTSPECIFIC_STARTED;
                                                updateParticipants.Add(part);
                                            }
                                        }
                                        read.Status = Constants.Timing.CHIPREAD_STATUS_USED;
                                    }
                                    else
                                    {
                                        // DNF
                                        TimeResult newResult = new(
                                            theEvent.Identifier,
                                            read.ReadId,
                                            part == null ? Constants.Timing.TIMERESULT_DUMMYPERSON : part.EventSpecific.Identifier,
                                            Constants.Timing.LOCATION_FINISH, // where a DNF that was entered goes, so there is only ever one
                                            Constants.Timing.SEGMENT_FINISH,
                                            (lastHour * 2) + 3,
                                            secondsDiff,
                                            millisecondsDiff,
                                            TimeResult.BibToIdentifier(bib),
                                            chipSecondsDiff,
                                            chipMillisecondsDiff,
                                            read.Time,
                                            bib,
                                            Constants.Timing.TIMERESULT_STATUS_DNF,
                                            part == null ? "" : part.EventSpecific.Division
                                        );
                                        newResults.Add(newResult);
                                        read.Status = Constants.Timing.CHIPREAD_STATUS_AUTO_DNF;
                                        if (part != null)
                                        {
                                            part.Status = Constants.Timing.EVENTSPECIFIC_DNF;
                                            updateParticipants.Add(part);
                                        }
                                        dnfHourDictionary[TimeResult.BibToIdentifier(bib)] = lastHour + 1;
                                    }
                                }
                            }
                            // Possible reads at this point:
                            //      Start location reads not within a start window...
                            //      Reads at any other location
                            else if (Constants.Timing.LOCATION_FINISH != read.LocationId && Constants.Timing.LOCATION_START != read.LocationId)
                            {
                                // find the hour results and check if they've already finished.
                                if (backyardResultDictionary.TryGetValue((hour, TimeResult.BibToIdentifier(bib)), out (TimeResult? start, TimeResult? end) hourRes)
                                    && hourRes.end != null)
                                {
                                    read.Status = Constants.Timing.CHIPREAD_STATUS_WITHINIGN;
                                }
                                // Otherwise assume this could be a result.
                                else
                                {
                                    int occurrence = 1;
                                    int ignoreWithin = 0;
                                    if (dictionary.LocationDictionary.TryGetValue(read.LocationId, out TimingLocation? loc))
                                    {
                                        ignoreWithin = loc.IgnoreWithin;
                                    }
                                    // Get the minimum number of seconds we want to enforce between sightings at a spot
                                    // Start with 0 because they may not have a start time for one reason or another
                                    long minSeconds = 0;
                                    long minMilliseconds = 0;
                                    if (bibLastReadDictionary.TryGetValue((bib, read.LocationId), out (ChipRead Read, int Occurrence) bLastRead))
                                    {
                                        occurrence = bLastRead.Occurrence + 1;
                                        minSeconds = bLastRead.Read.TimeSeconds + ignoreWithin;
                                        minMilliseconds = bLastRead.Read.TimeMilliseconds;
                                    }
                                    // Check if we're within the ignore period
                                    if (read.TimeSeconds < minSeconds || (read.TimeSeconds == minSeconds && read.TimeMilliseconds <= minMilliseconds))
                                    {
                                        // and set it to ignore it
                                        read.Status = Constants.Timing.CHIPREAD_STATUS_WITHINIGN;
                                    }
                                    else
                                    {
                                        // These are results that are NOT at the finish line and are NOT finish times.
                                        bibLastReadDictionary[(bib, read.LocationId)] = (read, occurrence);
                                        // Which point in the hour's loop this is.
                                        CourseLayout.Spot spot = dictionary.LayoutOf(part == null ? null : dictionary.DistanceDictionary.GetValueOrDefault(part.EventSpecific.DistanceIdentifier))
                                            .Locate(read.LocationId, CountInHour(bibHourCrossings, (bib, read.LocationId), hour));
                                        long chipSecondsDiff = secondsNoHour;
                                        int chipMillisecondsDiff = millisecondsDiff;
                                        if (bibLastLoopFinishDictionary.TryGetValue(bib, out TimeResult? lastFin) && lastFin.Occurrence < (hour * 2))
                                        {
                                            chipSecondsDiff += lastFin.ChipSeconds;
                                            chipMillisecondsDiff += lastFin.ChipMilliseconds;
                                        }
                                        if (chipMillisecondsDiff >= 1000)
                                        {
                                            chipSecondsDiff++;
                                            chipMillisecondsDiff -= 1000;
                                        }
                                        TimeResult newResult = new(theEvent.Identifier,
                                            read.ReadId,
                                            part == null ? Constants.Timing.TIMERESULT_DUMMYPERSON : part.EventSpecific.Identifier,
                                            read.LocationId,
                                            spot.SegmentId,
                                            occurrence,
                                            secondsDiff,
                                            millisecondsDiff,
                                            TimeResult.BibToIdentifier(bib),
                                            chipSecondsDiff,
                                            chipMillisecondsDiff,
                                            read.Time,
                                            bib,
                                            Constants.Timing.TIMERESULT_STATUS_NONE,
                                            part == null ? "" : part.EventSpecific.Division
                                        ) { Loop = hour + 1 };
                                        newResults.Add(newResult);
                                        if (part != null)
                                        {
                                            // If they were marked as no show previously, mark them as started
                                            if (Constants.Timing.EVENTSPECIFIC_UNKNOWN == part.Status
                                                && !bibDnfDictionary.ContainsKey(bib))
                                            {
                                                part.Status = Constants.Timing.EVENTSPECIFIC_STARTED;
                                                updateParticipants.Add(part);
                                            }
                                        }
                                        read.Status = Constants.Timing.CHIPREAD_STATUS_USED;
                                    }
                                }
                            }
                            // Possible reads at this point:
                            //      Start location reads not within a start window...
                            else
                            {
                                read.Status = Constants.Timing.CHIPREAD_STATUS_UNUSEDSTART;
                            }
                        }
                        // Otherwise just ignore the reads.
                        else
                        {
                            read.Status = Constants.Timing.CHIPREAD_STATUS_OVERMAX;
                        }
                    }
                }

            }
            // Process reads that don't have an associated bib but do have a chip.
            foreach (string chip in chipReadPairs.Keys)
            {
                foreach (ChipRead read in chipReadPairs[chip])
                {
                    // Calculate the hour for getting the correct occurrence.
                    long startSeconds = dictionary.DistanceStartDict[0].Seconds;
                    int startMilliseconds = dictionary.DistanceStartDict[0].Milliseconds;
                    long secondsDiff = read.TimeSeconds - startSeconds;
                    int millisecondsDiff = read.TimeMilliseconds - startMilliseconds;
                    while (millisecondsDiff < 0)
                    {
                        secondsDiff--;
                        millisecondsDiff += 1000;
                    }
                    while (millisecondsDiff >= 1000)
                    {
                        secondsDiff++;
                        millisecondsDiff -= 1000;
                    }
                    int hour = (int)(secondsDiff / interval);
                    // Check that we haven't processed the read yet
                    if (Constants.Timing.CHIPREAD_STATUS_NONE != read.Status) continue;
                    // Check if we're before the start time.
                    if (read.TimeSeconds < startSeconds || (read.TimeSeconds == startSeconds && read.TimeMilliseconds < startMilliseconds))
                    {
                        read.Status = Constants.Timing.CHIPREAD_STATUS_PRESTART;
                    }
                    else
                    {
                        long secondsNoHour = secondsDiff % interval;
                        // Check if we've already included them in the DNF pile, and we're past the hour when they DNF-ed
                        // or the read was after their DNF entry. Process the reads if this isn't the case.
                        if ((!dnfHourDictionary.TryGetValue(TimeResult.ChipToIdentifier(chip), out int dnfHr) || dnfHr > hour)
                            && !IsAfterDnf(read, chipDnfDictionary.GetValueOrDefault(chip)))
                        {
                            // Check if we're at the starting point and within a starting window
                            if ((Constants.Timing.LOCATION_START == read.LocationId || (Constants.Timing.LOCATION_FINISH == read.LocationId && theEvent.CommonStartFinish))
                                && (secondsNoHour < theEvent.StartWindow || (secondsNoHour == theEvent.StartWindow && millisecondsDiff == 0)))
                            {
                                // check for a stored start chip read with the correct occurrence (hour start)
                                if (chipLastReadDictionary.TryGetValue((chip, read.LocationId), out (ChipRead Read, int Occurrence) oLastRead) && oLastRead.Occurrence == (hour * 2))
                                {
                                    oLastRead.Read.Status = Constants.Timing.CHIPREAD_STATUS_UNUSEDSTART;
                                }
                                // Update the last read we've seen at this location
                                chipLastReadDictionary[(chip, read.LocationId)] = (Read: read, Occurrence: hour * 2);
                                // check for start results in our list that we're pushing to the database and remove it if it is there
                                if (backyardResultDictionary.TryGetValue((hour, TimeResult.ChipToIdentifier(chip)), out (TimeResult? start, TimeResult? end) known) && known.start != null && newResults.Contains(known.start))
                                {
                                    newResults.Remove(known.start);
                                }
                                long chipSecondsDiff = secondsNoHour;
                                int chipMillisecondsDiff = millisecondsDiff;
                                if (chipLastLoopFinishDictionary.TryGetValue(chip, out TimeResult? lastFin) && lastFin.Occurrence < (hour * 2))
                                {
                                    chipSecondsDiff += lastFin.ChipSeconds;
                                    chipMillisecondsDiff += lastFin.ChipMilliseconds;
                                }
                                if (chipMillisecondsDiff >= 1000)
                                {
                                    chipSecondsDiff++;
                                    chipMillisecondsDiff -= 1000;
                                }
                                // Create a result for the start value.
                                int lastHour = chipLastFinishedHour.GetValueOrDefault(chip, -1);
                                if (hour == 0 || lastHour == hour - 1)
                                {
                                    // Create a result for the start value.
                                    TimeResult startResult = new(theEvent.Identifier,
                                        read.ReadId,
                                        Constants.Timing.TIMERESULT_DUMMYPERSON,
                                        read.LocationId,
                                        Constants.Timing.SEGMENT_START,
                                        hour * 2, // start reads are always set at their hour * 2 for occurrence (0, 2, 4, 6, etc.)
                                        secondsDiff,
                                        millisecondsDiff,
                                        TimeResult.ChipToIdentifier(chip),
                                        chipSecondsDiff,
                                        chipMillisecondsDiff,
                                        read.Time,
                                        read.ChipBib == Constants.Timing.CHIPREAD_DUMMYBIB ? read.ReadBib : read.ChipBib,
                                        Constants.Timing.TIMERESULT_STATUS_NONE,
                                        ""
                                    );
                                    if (!backyardResultDictionary.TryGetValue((hour, startResult.Identifier), out (TimeResult? start, TimeResult? end) oPrevRes))
                                    {
                                        oPrevRes = (null, null);
                                    }
                                    oPrevRes.start = startResult;
                                    backyardResultDictionary[(hour, startResult.Identifier)] = oPrevRes;
                                    newResults.Add(startResult);
                                    // Finally, set the chip read status to START TIME
                                    read.Status = Constants.Timing.CHIPREAD_STATUS_STARTTIME;
                                }
                                else
                                {
                                    // DNF
                                    TimeResult newResult = new(
                                        theEvent.Identifier,
                                        read.ReadId,
                                        Constants.Timing.TIMERESULT_DUMMYPERSON,
                                        Constants.Timing.LOCATION_FINISH, // where a DNF that was entered goes, so there is only ever one
                                        Constants.Timing.SEGMENT_FINISH,
                                        (lastHour * 2) + 3,
                                        secondsDiff,
                                        millisecondsDiff,
                                        TimeResult.ChipToIdentifier(chip),
                                        chipSecondsDiff,
                                        chipMillisecondsDiff,
                                        read.Time,
                                        read.ChipBib == Constants.Timing.CHIPREAD_DUMMYBIB ? read.ReadBib : read.ChipBib,
                                        Constants.Timing.TIMERESULT_STATUS_DNF,
                                        ""
                                    );
                                    newResults.Add(newResult);
                                    read.Status = Constants.Timing.CHIPREAD_STATUS_AUTO_DNF;
                                    dnfHourDictionary[TimeResult.ChipToIdentifier(chip)] = lastHour + 1;
                                    if (known.start != null)
                                    {
                                        toRemove.Add(known.start);
                                    }
                                }
                            }
                            // Possible reads at this point:
                            //      Reads at the start not within the StartWindow (IGNORE)
                            //      Start/Finish Location reads past the StartWindow (Valid Reads)
                            //          These could be BEFORE or AFTER the last occurrence at this spot
                            //      Reads at any other location
                            else if (Constants.Timing.LOCATION_FINISH == read.LocationId)
                            {
                                // find the hour results && check if this person has already finished in this hour.
                                if (!backyardResultDictionary.TryGetValue((hour, TimeResult.ChipToIdentifier(chip)), out (TimeResult? start, TimeResult? end) oByRes))
                                {
                                    oByRes = (null, null);
                                }
                                // Also check that it's not from too soon after they started the loop.
                                if (oByRes.end != null || IsTooSoon(read, oByRes.start, startSeconds + (hour * (long)interval), startMilliseconds, finishIgnore))
                                {
                                    read.Status = Constants.Timing.CHIPREAD_STATUS_WITHINIGN;
                                }
                                else
                                {
                                    long chipSecondsDiff = secondsNoHour;
                                    int chipMillisecondsDiff = millisecondsDiff;
                                    // Verify if there was a finish time before this one
                                    if (chipLastLoopFinishDictionary.TryGetValue(chip, out TimeResult? lastFin) && lastFin.Occurrence < (hour * 2))
                                    {
                                        chipSecondsDiff += lastFin.ChipSeconds;
                                        chipMillisecondsDiff += lastFin.ChipMilliseconds;
                                    }
                                    if (chipMillisecondsDiff >= 1000)
                                    {
                                        chipSecondsDiff++;
                                        chipMillisecondsDiff -= 1000;
                                    }
                                    int lastHour = chipLastFinishedHour.GetValueOrDefault(chip, -1);
                                    if (hour == 0 || lastHour == hour - 1)
                                    {
                                        chipLastFinishedHour[chip] = hour;
                                        chipLastReadDictionary[(chip, read.LocationId)] = (read, (hour * 2) + 1);
                                        TimeResult newResult = new(theEvent.Identifier,
                                            read.ReadId,
                                            Constants.Timing.TIMERESULT_DUMMYPERSON,
                                            read.LocationId,
                                            Constants.Timing.SEGMENT_FINISH,
                                            (hour * 2) + 1,
                                            secondsDiff,
                                            millisecondsDiff,
                                            TimeResult.ChipToIdentifier(chip),
                                            chipSecondsDiff,
                                            chipMillisecondsDiff,
                                            read.Time,
                                            read.ChipBib == Constants.Timing.CHIPREAD_DUMMYBIB ? read.ReadBib : read.ChipBib,
                                            Constants.Timing.TIMERESULT_STATUS_NONE,
                                            ""
                                        );
                                        oByRes.end = newResult;
                                        backyardResultDictionary[(hour, TimeResult.ChipToIdentifier(chip))] = oByRes;
                                        // This is a finish time, so update the last loop finish time IF out last value was before this one
                                        // (or this is the first value)
                                        if ((null == lastFin && 0 == hour) || (null != lastFin && lastFin.Occurrence + 1 == (hour * 2)))
                                        {
                                            chipLastLoopFinishDictionary[chip] = newResult;
                                        }
                                        newResults.Add(newResult);
                                        read.Status = Constants.Timing.CHIPREAD_STATUS_USED;
                                    }
                                    else
                                    {
                                        // DNF
                                        TimeResult newResult = new(
                                            theEvent.Identifier,
                                            read.ReadId,
                                            Constants.Timing.TIMERESULT_DUMMYPERSON,
                                            Constants.Timing.LOCATION_FINISH, // where a DNF that was entered goes, so there is only ever one
                                            Constants.Timing.SEGMENT_FINISH,
                                            (lastHour * 2) + 3,
                                            secondsDiff,
                                            millisecondsDiff,
                                            TimeResult.ChipToIdentifier(chip),
                                            chipSecondsDiff,
                                            chipMillisecondsDiff,
                                            read.Time,
                                            read.ChipBib == Constants.Timing.CHIPREAD_DUMMYBIB ? read.ReadBib : read.ChipBib,
                                            Constants.Timing.TIMERESULT_STATUS_DNF,
                                            ""
                                        );
                                        newResults.Add(newResult);
                                        read.Status = Constants.Timing.CHIPREAD_STATUS_AUTO_DNF;
                                        dnfHourDictionary[TimeResult.ChipToIdentifier(chip)] = lastHour + 1;
                                    }
                                }
                            }
                            else if (Constants.Timing.LOCATION_FINISH != read.LocationId && Constants.Timing.LOCATION_START != read.LocationId)
                            {
                                // find the hour results && check if this person has already finished in this hour.
                                if (backyardResultDictionary.TryGetValue((hour, TimeResult.ChipToIdentifier(chip)), out (TimeResult? start, TimeResult? end) oByRes) && oByRes.end != null)
                                {
                                    read.Status = Constants.Timing.CHIPREAD_STATUS_WITHINIGN;
                                }
                                else
                                {
                                    int occurrence = 1;
                                    int ignoreWithin = 0;
                                    if (dictionary.LocationDictionary.TryGetValue(read.LocationId, out TimingLocation? loc))
                                    {
                                        ignoreWithin = loc.IgnoreWithin;
                                    }
                                    // Get the minimum number of seconds we want to enforce between start time for a loop and finish time
                                    // Start with 0 because they may not have a start time for one reason or another
                                    // Make sure to remove the hour portion of the last read chip time
                                    long minSeconds = 0;
                                    long minMilliseconds = 0;
                                    if (chipLastReadDictionary.TryGetValue((chip, read.LocationId), out (ChipRead Read, int Occurrence) oChipLast))
                                    {
                                        occurrence = oChipLast.Occurrence + 1;
                                        minSeconds = oChipLast.Read.TimeSeconds + ignoreWithin;
                                        minMilliseconds = oChipLast.Read.TimeMilliseconds;
                                    }
                                    // Check if we're within the ignore period
                                    if (read.TimeSeconds < minSeconds || (read.TimeSeconds == minSeconds && read.TimeMilliseconds <= minMilliseconds))
                                    {
                                        // and set it to ignore it
                                        read.Status = Constants.Timing.CHIPREAD_STATUS_WITHINIGN;
                                    }
                                    else
                                    {
                                        chipLastReadDictionary[(chip, read.LocationId)] = (read, occurrence);
                                        CourseLayout.Spot spot = dictionary.UnknownLayout.Locate(read.LocationId, CountInHour(chipHourCrossings, (chip, read.LocationId), hour));
                                        long chipSecondsDiff = secondsNoHour;
                                        int chipMillisecondsDiff = millisecondsDiff;
                                        if (chipLastLoopFinishDictionary.TryGetValue(chip, out TimeResult? lastFin) && lastFin.Occurrence < (hour * 2))
                                        {
                                            chipSecondsDiff += lastFin.ChipSeconds;
                                            chipMillisecondsDiff += lastFin.ChipMilliseconds;
                                        }
                                        if (chipMillisecondsDiff >= 1000)
                                        {
                                            chipSecondsDiff++;
                                            chipMillisecondsDiff -= 1000;
                                        }
                                        TimeResult newResult = new(theEvent.Identifier,
                                            read.ReadId,
                                            Constants.Timing.TIMERESULT_DUMMYPERSON,
                                            read.LocationId,
                                            spot.SegmentId,
                                            occurrence,
                                            secondsDiff,
                                            millisecondsDiff,
                                            TimeResult.ChipToIdentifier(chip),
                                            chipSecondsDiff,
                                            chipMillisecondsDiff,
                                            read.Time,
                                            read.ChipBib == Constants.Timing.CHIPREAD_DUMMYBIB ? read.ReadBib : read.ChipBib,
                                            Constants.Timing.TIMERESULT_STATUS_NONE,
                                            ""
                                        ) { Loop = hour + 1 };
                                        newResults.Add(newResult);
                                        read.Status = Constants.Timing.CHIPREAD_STATUS_USED;
                                    }
                                }
                            }
                            // Possible reads at this point:
                            //      Start location reads not within a start window...
                            else
                            {
                                read.Status = Constants.Timing.CHIPREAD_STATUS_UNUSEDSTART;
                            }
                        }
                        // Otherwise just ignore the reads.
                        else
                        {
                            read.Status = Constants.Timing.CHIPREAD_STATUS_OVERMAX;
                        }
                    }
                }
            }
            // Process the unknown DNF people. The DNF goes on the first hour they did not complete.
            foreach (string chip in chipDnfDictionary.Keys)
            {
                ChipRead read = chipDnfDictionary[chip];
                string identifier = TimeResult.ChipToIdentifier(chip);
                int hour = FirstHourNotCompleted(backyardResultDictionary, identifier);
                // Someone who completed every loop doesn't have one to mark as DNF.
                if (maxIntervals > 0 && maxIntervals <= hour) continue;
                // Leave the DNF alone if we've already saved it, otherwise it'd be uploaded again.
                if (IsSavedDnf(backyardResultDictionary, hour, identifier, read)) continue;
                newResults.Add(new TimeResult(theEvent.Identifier,
                    read.ReadId,
                    Constants.Timing.TIMERESULT_DUMMYPERSON,
                    Constants.Timing.LOCATION_FINISH,
                    Constants.Timing.SEGMENT_FINISH,
                    (hour * 2) + 1,
                    0,
                    0,
                    identifier,
                    0,
                    0,
                    read.Time,
                    read.ChipBib == Constants.Timing.CHIPREAD_DUMMYBIB ? read.ReadBib : read.ChipBib,
                    Constants.Timing.TIMERESULT_STATUS_DNF,
                    ""
                    ));
            }
            // Process the known DNF people. The DNF goes on the first hour they did not complete.
            foreach (string bib in bibDnfDictionary.Keys)
            {
                Participant? part = dictionary.ParticipantBibDictionary.GetValueOrDefault(bib);
                ChipRead read = bibDnfDictionary[bib];
                string identifier = TimeResult.BibToIdentifier(bib);
                int hour = FirstHourNotCompleted(backyardResultDictionary, identifier);
                // Someone who completed every loop doesn't have one to mark as DNF.
                if (maxIntervals > 0 && maxIntervals <= hour)
                {
                    if (part is { Status: Constants.Timing.EVENTSPECIFIC_UNKNOWN })
                    {
                        part.Status = Constants.Timing.EVENTSPECIFIC_STARTED;
                        updateParticipants.Add(part);
                    }
                    continue;
                }
                if (part != null)
                {
                    part.Status = Constants.Timing.EVENTSPECIFIC_DNF;
                    updateParticipants.Add(part);
                }
                // Leave the DNF alone if we've already saved it, otherwise it'd be uploaded again.
                if (IsSavedDnf(backyardResultDictionary, hour, identifier, read)) continue;
                newResults.Add(new TimeResult(theEvent.Identifier,
                    read.ReadId,
                    part == null ? Constants.Timing.TIMERESULT_DUMMYPERSON : part.EventSpecific.Identifier,
                    Constants.Timing.LOCATION_FINISH,
                    Constants.Timing.SEGMENT_FINISH,
                    (hour * 2) + 1,
                    0,
                    0,
                    identifier,
                    0,
                    0,
                    read.Time,
                    read.ChipBib == Constants.Timing.CHIPREAD_DUMMYBIB ? read.ReadBib : read.ChipBib,
                    Constants.Timing.TIMERESULT_STATUS_DNF,
                    part == null ? "" : part.EventSpecific.Division
                    ));
            }
            // Process the intersection of unknown DNS people and Finish results:
            foreach (string chip in chipDnsDictionary.Keys)
            {
                if (finishTimes.TryGetValue(TimeResult.ChipToIdentifier(chip), out List<TimeResult>? finResults))
                {
                    foreach (TimeResult finish in finResults)
                    {
                        finish.ReadId = chipDnsDictionary[chip].ReadId;
                        finish.Time = "DNS";
                        finish.ChipTime = "DNS";
                        finish.Status = Constants.Timing.TIMERESULT_STATUS_DNS;
                        finish.Occurrence = 0;
                        newResults.Add(finish);
                    }
                }
                else
                {
                    ChipRead tmpDns = chipDnsDictionary[chip];
                    newResults.Add(new TimeResult(theEvent.Identifier,
                        tmpDns.ReadId,
                        Constants.Timing.TIMERESULT_DUMMYPERSON,
                        Constants.Timing.LOCATION_FINISH,
                        Constants.Timing.SEGMENT_FINISH,
                        0,
                        0,
                        0,
                        TimeResult.ChipToIdentifier(chip),
                        0,
                        0,
                        tmpDns.Time,
                        tmpDns.ChipBib == Constants.Timing.CHIPREAD_DUMMYBIB ? tmpDns.ReadBib : tmpDns.ChipBib,
                        Constants.Timing.TIMERESULT_STATUS_DNS,
                        ""
                        ));
                }
            }
            // Process the intersection of known DNS people and Finish results:
            foreach (string bib in bibDnsDictionary.Keys)
            {
                Participant? part = dictionary.ParticipantBibDictionary.GetValueOrDefault(bib);
                if (part != null)
                {
                    part.Status = Constants.Timing.EVENTSPECIFIC_DNS;
                    updateParticipants.Add(part);
                }
                if (finishTimes.TryGetValue(TimeResult.BibToIdentifier(bib), out List<TimeResult>? finResults))
                {
                    foreach (TimeResult finish in finResults)
                    {
                        finish.ReadId = bibDnsDictionary[bib].ReadId;
                        finish.Time = "DNS";
                        finish.ChipTime = "DNS";
                        finish.Status = Constants.Timing.TIMERESULT_STATUS_DNS;
                        finish.Occurrence = 0;
                        newResults.Add(finish);
                    }
                }
                else
                {
                    ChipRead tmpDns = bibDnsDictionary[bib];
                    newResults.Add(new TimeResult(theEvent.Identifier,
                        tmpDns.ReadId,
                        part == null ? Constants.Timing.TIMERESULT_DUMMYPERSON : part.EventSpecific.Identifier,
                        Constants.Timing.LOCATION_FINISH,
                        Constants.Timing.SEGMENT_FINISH,
                        0,
                        0,
                        0,
                        TimeResult.BibToIdentifier(bib),
                        0,
                        0,
                        tmpDns.Time,
                        bib,
                        Constants.Timing.TIMERESULT_STATUS_DNS,
                        part == null ? "" : part.EventSpecific.Division
                        ));
                }
            }
            // Go through and process every result.
            // Separate results by identifier
            Dictionary<string, List<TimeResult>> resultDictionary = [];
            foreach (TimeResult res in newResults)
            {
                if (!resultDictionary.TryGetValue(res.Identifier, out List<TimeResult>? resultsList))
                {
                    resultsList = [];
                    resultDictionary[res.Identifier] = resultsList;
                }
                if (res.LocationId == Constants.Timing.LOCATION_FINISH)
                {
                    resultsList.Add(res);
                }
            }
            // process reads that need to be set to ignore
            foreach (ChipRead read in setUnknown)
            {
                read.Status = Constants.Timing.CHIPREAD_STATUS_UNKNOWN;
            }
            // Update database with information.
            foreach (TimeResult tRem in toRemove)
            {
                database.RemoveTimingResult(tRem);
            }
            database.AddTimingResults(newResults);
            database.SetChipReadStatuses(allChipReads);
            database.UpdateParticipants([.. updateParticipants]);
            return newResults;
        }


        public static List<TimeResult> ProcessPlacements(Event theEvent, IdbInterface database, TimingDictionary dictionary)
        {
            // Get results to process.
            List<TimeResult> output = database.GetTimingResults(theEvent.Identifier);
            Dictionary<string, TimeResult> lastResult = [];
            // Keep track of the places everyone has so we can check if they've changed.
            SavedPlaces savedPlaces = new(output);
            // This should sort so lower occurrences are first.
            output.Sort(TimeResult.CompareByOccurrence);
            foreach (TimeResult res in output.Where(res => Constants.Timing.SEGMENT_FINISH == res.SegmentId && !res.IsDnf()))
            {
                // DNSs keep their results but take no place.
                if (res.IsDns())
                {
                    res.ClearPlaces();
                    continue;
                }
                lastResult[res.Identifier] = res;
            }
            List<TimeResult> lastResultList = [.. lastResult.Values];
            // RankedBy.Clock is assumed to be rank by elapsed time
            // !RankedBy.Clock is rank by cumulative
            if (theEvent.RankedBy != RankingType.Clock)
            {
                lastResultList.Sort(TimeResult.CompareForBackyardCumulative);
            }
            else
            {
                lastResultList.Sort(TimeResult.CompareForBackyardElapsed);
            }
            // Get Dictionaries for storing the last known place (age group, gender)
            // The key is as follows: Division
            Dictionary<string, Places> divisionPlaceDictionary = [];
            // The key is as follows: (Age Group ID, Gender)
            Dictionary<(int, string), Places> ageGroupPlaceDictionary = [];
            // The key is as follows: Gender
            Dictionary<string, Places> genderPlaceDictionary = [];
            Places places = new();
            // People are tied if they've done the same number of loops in identical times.
            bool Tied(TimeResult one, TimeResult two) => one.Occurrence == two.Occurrence
                && (RankingType.Clock == theEvent.RankedBy ? Places.SameClock(one, two) : Places.SameChip(one, two));
            // Use the sorted list of results to calculate placements
            foreach (TimeResult result in lastResultList)
            {
                if (!dictionary.ParticipantEventSpecificDictionary.TryGetValue(result.EventSpecificId,
                        out Participant? person)) continue;
                // Runners removed from registration keep their loops but take no place.
                if (person.EventSpecific.IsRemoved)
                {
                    result.Place = Constants.Timing.TIMERESULT_DUMMYPLACE;
                    result.GenderPlace = Constants.Timing.TIMERESULT_DUMMYPLACE;
                    result.AgePlace = Constants.Timing.TIMERESULT_DUMMYPLACE;
                    result.DivisionPlace = Constants.Timing.TIMERESULT_DUMMYPLACE;
                    continue;
                }
                string gender = person.Gender.ToLower();
                result.Place = places.Next(result, Tied);
                // People whose gender isn't specified get no gender or age group place, since age groups are ranked by gender.
                result.GenderPlace = person.HasGender
                    ? Places.Next(genderPlaceDictionary, gender, result, Tied)
                    : Constants.Timing.TIMERESULT_DUMMYPLACE;
                int ageGroupId = person.EventSpecific.AgeGroupId;
                result.AgePlace = Constants.Timing.TIMERESULT_DUMMYPLACE;
                if (person.HasGender && ageGroupId != Constants.Timing.TIMERESULT_DUMMYAGEGROUP)
                {
                    result.AgePlace = Places.Next(ageGroupPlaceDictionary, (ageGroupId, gender), result, Tied);
                }
                string division = person.EventSpecific.Division.ToLower();
                if (division.Length <= 0) continue;
                result.DivisionPlace = Places.Next(divisionPlaceDictionary, division, result, Tied);
            }
            // Update every result we're outputting with calculated places.
            foreach (TimeResult result in output)
            {
                if (lastResult.TryGetValue(result.Identifier, out TimeResult? placeResult))
                {
                    result.Place = placeResult.Place;
                    result.GenderPlace = placeResult.GenderPlace;
                    result.AgePlace = placeResult.AgePlace;
                    result.DivisionPlace = placeResult.DivisionPlace;
                }
                // Change any TIMERESULT_STATUS_NONE to TIMERESULT_STATUS_PROCESSED
                if (Constants.Timing.TIMERESULT_STATUS_NONE == result.Status)
                {
                    result.Status = Constants.Timing.TIMERESULT_STATUS_PROCESSED;
                }
            }
            // Check if we should be re-uploading results because placements have changed.
            List<TimeResult> reUpload = savedPlaces.MarkChanged();
            database.AddTimingResults(output);
            database.SetUploadedTimingResults(reUpload);
            return output;
        }

        /// <summary>Counts a crossing of a reader in an hour, and gives which crossing of it in that hour it is.</summary>
        private static int CountInHour(Dictionary<(string, int), (int Hour, int Count)> counts, (string, int) key, int hour)
        {
            int count = counts.TryGetValue(key, out (int Hour, int Count) last) && last.Hour == hour ? last.Count + 1 : 1;
            counts[key] = (hour, count);
            return count;
        }
    }
}

