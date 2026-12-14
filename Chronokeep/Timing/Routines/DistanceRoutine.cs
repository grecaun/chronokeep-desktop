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
    internal static class DistanceRoutine
    {
        public static List<TimeResult> ProcessRace(Event theEvent, IdbInterface database, TimingDictionary dictionary, IMainWindow window)
        {
            Log.D("Timing.Routines.DistanceRoutine", "Processing chip reads for a distance based event.");
            // Check if there's anything to process.
            // Pre-process information we'll need to fully process chip reads
            // Get start TimeResults
            Dictionary<string, TimeResult> startTimes = [];
            foreach (TimeResult result in ScoringFilter.Only(theEvent, dictionary, database.GetStartTimes(theEvent.Identifier), Constants.Timing.EVENT_TYPE_DISTANCE))
            {
                startTimes[result.Identifier] = result;
            }
            // Get finish TimeResults
            Dictionary<string, TimeResult> finishTimes = [];
            foreach (TimeResult result in ScoringFilter.Only(theEvent, dictionary, database.GetFinishTimes(theEvent.Identifier), Constants.Timing.EVENT_TYPE_DISTANCE))
            {
                finishTimes[result.Identifier] = result;
            }
            // Get the last known time we've seen each participant
            Dictionary<int, TimeResult> lastSeen = [];
            // The occurrence each read was scored as. It can't be counted, since missed reads are skipped over.
            Dictionary<int, int> savedOccurrences = [];
            foreach (TimeResult result in ScoringFilter.Only(theEvent, dictionary, database.GetTimingResults(theEvent.Identifier), Constants.Timing.EVENT_TYPE_DISTANCE))
            {
                savedOccurrences[result.ReadId] = result.Occurrence;
                // if there is no time result,
                // or we've seen the person but our time is BEFORE the one we're looking at
                // set the last seen as this result
                if (!lastSeen.TryGetValue(result.EventSpecificId, out TimeResult? lastSee)
                    || lastSee.SystemTime < result.SystemTime)
                {
                    lastSeen[result.EventSpecificId] = result;
                }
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
            // Keep a list of DNF participants so we can mark them as DNF in results.
            // Keep a record of the DNF chip read so we can link it with the TimeResult
            Dictionary<string, ChipRead> bibDnfDictionary = [];
            Dictionary<string, ChipRead> chipDnfDictionary = [];
            // Keep a list of DNS participants so we can mark them as DNS in results.
            // Keep a record of the DNS chip read so we can link it with the TimeResult
            Dictionary<string, ChipRead> bibDnsDictionary = [];
            Dictionary<string, ChipRead> chipDnsDictionary = [];

            List<ChipRead> allChipReads = ScoringFilter.Only(theEvent, dictionary, database.GetUsefulChipReads(theEvent.Identifier), Constants.Timing.EVENT_TYPE_DISTANCE);
            allChipReads.Sort();
            List<ChipRead> setUnknown = [];

            // Create a dictionary for keeping track of all of our chip reads.
            Dictionary<int, ChipRead> chipReadDict = [];

            // Get some variables to check if we need to sound an alarm.
            // Get a time value to check to ensure the chip read isn't too far in the past.
            DateTime? before = RaceClock.Now.AddMinutes(-5);
            (Dictionary<string, Alarm> bibAlarms, Dictionary<string, Alarm> chipAlarms) = Alarm.GetAlarmDictionaries();

            foreach (ChipRead read in allChipReads)
            {
                chipReadDict[read.ReadId] = read;
                // Check to set off an alarm.
                if (read.Time > before)
                {
                    // Bib set on the read, alarm exists, and it has not went off.
                    if (read.Bib.Length > 0 && read.Bib != Constants.Timing.CHIPREAD_DUMMYBIB
                                            && bibAlarms.TryGetValue(read.Bib, out Alarm? alarm1) && alarm1.Enabled)
                    {
                        window.NotifyAlarm(read.Bib, "");
                    }
                    // Bib not set, chip is set, alarm exists, and it has not went off.
                    else if (read.ChipNumber != Constants.Timing.CHIPREAD_DUMMYCHIP
                        && chipAlarms.TryGetValue(read.ChipNumber, out Alarm? alarm2) && alarm2.Enabled)
                    {
                        window.NotifyAlarm("", read.ChipNumber);
                    }
                }
                if (read.Bib != Constants.Timing.CHIPREAD_DUMMYBIB)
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
                        // results we've already calculated
                        case Constants.Timing.CHIPREAD_STATUS_USED:
                        {
                            if (!bibLastReadDictionary.TryGetValue((read.Bib, read.LocationId), out (ChipRead Read, int Occurrence) bLastReads))
                            {
                                bLastReads = (read, 0);
                            }
                            // Someone who crossed the finish but did not finish has no result for it, so nothing after it counts either.
                            int occurrence = Constants.Timing.LOCATION_FINISH == read.LocationId
                                && dictionary.ParticipantBibDictionary.TryGetValue(read.Bib, out Participant? finisher)
                                && dictionary.DistanceDictionary.TryGetValue(finisher.EventSpecific.DistanceIdentifier, out Distance? finished)
                                ? FinishOccurrence(finished, dictionary)
                                : bLastReads.Occurrence + 1;
                            bibLastReadDictionary[(read.Bib, read.LocationId)] = (read, savedOccurrences.GetValueOrDefault(read.ReadId, occurrence));
                            break;
                        }
                        case Constants.Timing.CHIPREAD_STATUS_STARTTIME when
                            (Constants.Timing.LOCATION_START == read.LocationId ||
                             (Constants.Timing.LOCATION_FINISH == read.LocationId && theEvent.CommonStartFinish)):
                            // If we haven't found anything, let us know what our start time was
                            bibLastReadDictionary.TryAdd((read.Bib, read.LocationId), (read, 0));
                            break;
                        case Constants.Timing.CHIPREAD_STATUS_DNF:
                            bibDnfDictionary[read.Bib] = read;
                            break;
                        default:
                        {
                            if (!bibReadPairs.TryGetValue(read.Bib, out List<ChipRead>? bibReads))
                            {
                                bibReads = [];
                                bibReadPairs[read.Bib] = bibReads;
                            }
                            bibReads.Add(read);
                            break;
                        }
                    }
                }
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
                            if (!chipLastReadDictionary.TryGetValue((read.ChipNumber, read.LocationId), out (ChipRead Read, int Occurrence) cLastReads))
                            {
                                cLastReads = (read, 0);
                            }
                            chipLastReadDictionary[(read.ChipNumber, read.LocationId)] = (read, savedOccurrences.GetValueOrDefault(read.ReadId, cLastReads.Occurrence + 1));
                            break;
                        }
                        case Constants.Timing.CHIPREAD_STATUS_STARTTIME when
                            (Constants.Timing.LOCATION_START == read.LocationId ||
                             (Constants.Timing.LOCATION_FINISH == read.LocationId && theEvent.CommonStartFinish)):
                            // If we haven't found anything, let us know what our start time was
                            chipLastReadDictionary.TryAdd((read.ChipNumber, read.LocationId), (read, 0));
                            break;
                        case Constants.Timing.CHIPREAD_STATUS_DNF:
                            chipDnfDictionary[read.ChipNumber] = read;
                            break;
                        case Constants.Timing.CHIPREAD_STATUS_DNS:
                            dictionary.DnsChips.Add(read.ChipNumber);
                            break;
                        default:
                        {
                            if (!chipReadPairs.TryGetValue(read.ChipNumber, out List<ChipRead>? chipReads))
                            {
                                chipReads = [];
                                chipReadPairs[read.ChipNumber] = chipReads;
                            }
                            chipReads.Add(read);
                            break;
                        }
                    }
                }
                else
                {
                    setUnknown.Add(read);
                }
            }
            // Go through each chip read for a single person.
            List<TimeResult> newResults = [];
            // Keep a list of participants to update.
            HashSet<Participant> updateParticipants = [];
            // process reads that have a bib
            foreach (string bib in bibReadPairs.Keys)
            {
                Participant? part = dictionary.ParticipantBibDictionary.GetValueOrDefault(bib);
                Distance? d = part != null ? dictionary.DistanceDictionary[part.EventSpecific.DistanceIdentifier] : null;
                long startSeconds;
                int startMilliseconds;
                TimeResult? startResult = startTimes.GetValueOrDefault(TimeResult.BibToIdentifier(bib));
                if (d == null || !dictionary.DistanceStartDict.TryGetValue(d.Identifier, out (long Seconds, int Milliseconds) timeValue))
                {
                    startSeconds = dictionary.DistanceStartDict[0].Seconds;
                    startMilliseconds = dictionary.DistanceStartDict[0].Milliseconds;
                }
                else
                { // HERE WE WORK
                    startSeconds = timeValue.Seconds;
                    startMilliseconds = timeValue.Milliseconds;
                }
                // Linked distances use the finish occurrence of the distance they're linked to.
                int finishOccurrence = FinishOccurrence(d, dictionary);
                long maxStartSeconds = startSeconds + theEvent.StartWindow;
                foreach (ChipRead read in bibReadPairs[bib].Where(read => Constants.Timing.CHIPREAD_STATUS_NONE == read.Status))
                {
                    // Check if we're before the start time.
                    if (read.TimeSeconds < startSeconds || (read.TimeSeconds == startSeconds && read.TimeMilliseconds < startMilliseconds))
                    {
                        read.Status = Constants.Timing.CHIPREAD_STATUS_PRESTART;
                    }
                    else
                    {
                        // If we're within the start period
                        // And the location is the Start, or we've got a combined start finish location
                        if ((read.TimeSeconds < maxStartSeconds || (read.TimeSeconds == maxStartSeconds && read.TimeMilliseconds <= startMilliseconds))
                            && (Constants.Timing.LOCATION_START == read.LocationId || (Constants.Timing.LOCATION_FINISH == read.LocationId && theEvent.CommonStartFinish)))
                        {
                            // check if we've stored a chip read as the start chip read, update it to unused if so
                            if (bibLastReadDictionary.TryGetValue((bib, read.LocationId), out (ChipRead Read, int Occurrence) bLastReads))
                            {
                                bLastReads.Read.Status = Constants.Timing.CHIPREAD_STATUS_UNUSEDSTART;
                            }
                            // Update the last read we've seen at this location
                            bibLastReadDictionary[(bib, read.LocationId)] = (read, 0);
                            // Check if we previously had a TimeResult for the start.
                            if (startResult != null && newResults.Contains(startResult))
                            {
                                // Remove it if so.
                                newResults.Remove(startResult);
                            }
                            // Create a result for the start value.
                            long secondsDiff = read.TimeSeconds - startSeconds;
                            int millisecondsDiff = read.TimeMilliseconds - startMilliseconds;
                            // If the distance is linked as a late distance, use the linked distance's start time as the gun time.
                            if (d is { Type: Constants.Timing.DISTANCE_TYPE_LATE }
                                && d.LinkedDistance != Constants.Timing.DISTANCE_DUMMYIDENTIFIER
                                && dictionary.DistanceStartDict.TryGetValue(d.LinkedDistance, out (long sec, int mill) linkedStart))
                            {
                                secondsDiff = read.TimeSeconds - linkedStart.sec;
                                millisecondsDiff = read.TimeMilliseconds - linkedStart.mill;
                            }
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
                            startResult = new TimeResult(theEvent.Identifier,
                                read.ReadId,
                                part == null ? Constants.Timing.TIMERESULT_DUMMYPERSON : part.EventSpecific.Identifier,
                                read.LocationId,
                                Constants.Timing.SEGMENT_START,
                                0, // start reads are not an occurrence at the start line
                                secondsDiff,
                                millisecondsDiff,
                                TimeResult.BibToIdentifier(bib),
                                0,
                                0,
                                read.Time,
                                bib,
                                Constants.Timing.TIMERESULT_STATUS_NONE,
                                part == null ? "" : part.EventSpecific.Division
                            );
                            startTimes[startResult.Identifier] = startResult;
                            newResults.Add(startResult);
                            if (part != null)
                            {
                                // Anywhere they were read before this was before they started.
                                lastSeen[part.EventSpecific.Identifier] = startResult;
                            }
                            if (part is { Status: Constants.Timing.EVENTSPECIFIC_UNKNOWN }
                                && !bibDnfDictionary.ContainsKey(bib))
                            {
                                part.Status = Constants.Timing.EVENTSPECIFIC_STARTED;
                                updateParticipants.Add(part);
                            }
                            // Finally, set the chip read status to START TIME.
                            read.Status = Constants.Timing.CHIPREAD_STATUS_STARTTIME;
                        }
                        // Possible reads at this point:
                        //      Start Location reads past the StartWindow
                        //      Start/Finish Location reads past the StartWindow (Valid reads)
                        //          These could be BEFORE or AFTER the last occurrence at this spot
                        //      Reads at any other location
                        else
                        {
                            int maxOccurrences = 0;
                            switch (read.LocationId)
                            {
                                case Constants.Timing.LOCATION_FINISH:
                                    maxOccurrences = theEvent.FinishMaxOccurrences;
                                    break;
                                case Constants.Timing.LOCATION_START:
                                    maxOccurrences = theEvent.StartMaxOccurrences - 1;
                                    break;
                                default:
                                {
                                    if (dictionary.LocationDictionary.TryGetValue(read.LocationId, out TimingLocation? locationValue))
                                    {
                                        maxOccurrences = locationValue.MaxOccurrences;
                                    }
                                    else
                                    {
                                        Log.E("Timing.Routines.DistanceRoutine", "Somehow the location was not found.");
                                    }

                                    break;
                                }
                            }
                            int occurrence = 1;
                            int occursWithin = 0;
                            // Use the finish location ignore within parameter for redundant start reads since it's normal value is the start window.
                            if (read.LocationId is Constants.Timing.LOCATION_FINISH or Constants.Timing.LOCATION_START)
                            {
                                occursWithin = theEvent.FinishIgnoreWithin;
                            }
                            else if (dictionary.LocationDictionary.TryGetValue(read.LocationId, out TimingLocation? loc))
                            {
                                occursWithin = loc.IgnoreWithin;
                            }
                            // Minimum Time Value required to actually create a result
                            long minSeconds = startSeconds;
                            int minMilliseconds = startMilliseconds;
                            // Check if there's a previous read at this location.
                            if (bibLastReadDictionary.TryGetValue((bib, read.LocationId), out (ChipRead Read, int Occurrence) bLastReads))
                            {
                                occurrence = bLastReads.Occurrence + 1;
                                minSeconds = bLastReads.Read.TimeSeconds + occursWithin;
                                minMilliseconds = bLastReads.Read.TimeMilliseconds;
                            }
                            // Ensure when there's separate start finish lines that there is no finish within the ignore period after a start.
                            else if (!theEvent.CommonStartFinish && Constants.Timing.LOCATION_FINISH == read.LocationId && startResult != null)
                            {
                                // A late distance's times are counted from when the distance it's linked to started.
                                if (d is { Type: Constants.Timing.DISTANCE_TYPE_LATE }
                                    && d.LinkedDistance != Constants.Timing.DISTANCE_DUMMYIDENTIFIER
                                    && dictionary.DistanceStartDict.TryGetValue(d.LinkedDistance, out (long sec, int mill) gun))
                                {
                                    minSeconds = gun.sec;
                                    minMilliseconds = gun.mill;
                                }
                                minSeconds += startResult.Seconds + occursWithin;
                                minMilliseconds += startResult.Milliseconds;
                                if (minMilliseconds >= 1000)
                                {
                                    minSeconds += 1;
                                    minMilliseconds -= 1000;
                                }
                            }
                            // Ensure that there are no reads within the StartWindow or the IgnoreWithin period after the start of a race.
                            else if (read.LocationId is Constants.Timing.LOCATION_FINISH or Constants.Timing.LOCATION_START)
                            {
                                // If no previous entry at this location, ensure we don't let a time pop up 
                                minSeconds += occursWithin;
                            }
                            // Verify we know which occurrence we're supposed to be at
                            if (part != null && d != null)
                            {
                                // The distanceId is either the participant's current distance
                                int distanceId = d.Identifier;
                                // or the main (linked) distance for the person's distance
                                if (dictionary.LinkedDistanceIdentifierDictionary.TryGetValue(distanceId, out int linkedDistance))
                                {
                                    distanceId = linkedDistance;
                                }
                                // Check if we know the last time the person was seen
                                if (lastSeen.TryGetValue(part.EventSpecific.Identifier, out TimeResult? lastResult)
                                    && dictionary.DistanceSegmentOrder.TryGetValue(distanceId, out List<Segment>? distanceSegments)
                                    // A point in a loop is in the list once for each time through, so find the time they were last seen on.
                                    && (distanceSegments.FirstOrDefault(seg => seg.Identifier == lastResult.SegmentId && seg.LocationId == lastResult.LocationId && seg.Occurrence == lastResult.Occurrence)
                                        ?? dictionary.SegmentByIdDictionary.GetValueOrDefault(lastResult.SegmentId)) is { } otherSeg
                                    // Last seen here, the count of crossings here is already right.
                                    && otherSeg.LocationId != read.LocationId)
                                {
                                    // The next crossing here is the lowest occurrence past where they were last seen. Taking the
                                    // first segment by distance instead skips a lap when one segment's distance is in a
                                    // different unit than the rest, which sorts it out of place.
                                    int next = distanceSegments
                                        .Where(seg => seg.LocationId == read.LocationId && seg.SortDistance > otherSeg.SortDistance)
                                        .Select(seg => seg.Occurrence)
                                        .DefaultIfEmpty(0)
                                        .Min();
                                    // if we are set to set the occurrence too low, set it properly
                                    if (occurrence < next)
                                    {
                                        occurrence = next;
                                    }
                                }
                            }
                            // Check if we're past the max occurrences allowed for this spot.
                            // Also check if we've passed the finish occurrence for the finish line and that distance
                            // which requires an active distance and the person's information
                            if (occurrence > maxOccurrences ||
                                (d != null && Constants.Timing.LOCATION_FINISH == read.LocationId && occurrence > finishOccurrence))
                            {
                                read.Status = Constants.Timing.CHIPREAD_STATUS_OVERMAX;
                            }
                            // occurrence is in [1,maxOccurrences], but can't be used because it's in the
                            // ignore period
                            else if (read.TimeSeconds < minSeconds || (read.TimeSeconds == minSeconds && read.TimeMilliseconds <= minMilliseconds))
                            {
                                read.Status = Constants.Timing.CHIPREAD_STATUS_WITHINIGN;
                            }
                            // Check if part of the DNF list
                            // And if the read is AFTER they were marked as DNF
                            else if (bibDnfDictionary.TryGetValue(bib, out ChipRead? dnfRead)
                                     && (dnfRead.TimeSeconds < read.TimeSeconds ||
                                         (dnfRead.TimeSeconds == read.TimeSeconds && dnfRead.TimeMilliseconds < read.TimeMilliseconds)))
                            {
                                Log.D("Timing.Routines.DistanceRoutine", $"bibDNFDictionary contains DNF for bib {bib}");
                                read.Status = Constants.Timing.CHIPREAD_STATUS_OVERMAX;
                            }
                            // occurrence is in [1, maxOccurrences] but not in the ignore period
                            else
                            {
                                bibLastReadDictionary[(bib, read.LocationId)] = (read, occurrence);
                                // Find if there's a segment associated with this combination
                                int segId = Constants.Timing.SEGMENT_NONE;
                                // The time through a loop, when the segment is in one.
                                int loop = 0;
                                // With linked distances we want to ensure we use the Finish Occurrence and Segments from the linked
                                // distance instead of the actual distance since those aren't set.
                                int distanceId = d?.Identifier ?? 0;
                                if (d is { LinkedDistance: > 0 })
                                {
                                    distanceId = d.LinkedDistance;
                                }
                                // Check if it's the finish first, so a segment another distance has at the finish doesn't replace it.
                                // Obviously this doesn't work if we can't find the distance.
                                if (d != null && occurrence == finishOccurrence && Constants.Timing.LOCATION_FINISH == read.LocationId)
                                {
                                    segId = Constants.Timing.SEGMENT_FINISH;
                                }
                                // Then check if we can find a segment
                                else if (d != null && dictionary.SegmentDictionary.TryGetValue((distanceId, read.LocationId, occurrence), out Segment? dSeg))
                                {
                                    segId = dSeg.Identifier;
                                    loop = dSeg.LoopNumber;
                                }
                                string identifier = TimeResult.BibToIdentifier(bib);
                                // Create a result for the start value.
                                long secondsDiff = read.TimeSeconds - startSeconds;
                                int millisecondsDiff = read.TimeMilliseconds - startMilliseconds;
                                // If the distance is linked as a late distance, use the linked distance's start time as the gun time.
                                if (d is { Type: Constants.Timing.DISTANCE_TYPE_LATE }
                                    && d.LinkedDistance != Constants.Timing.DISTANCE_DUMMYIDENTIFIER
                                    && dictionary.DistanceStartDict.TryGetValue(d.LinkedDistance, out (long sec, int mill) linkedStart))
                                {
                                    secondsDiff = read.TimeSeconds - linkedStart.sec;
                                    millisecondsDiff = read.TimeMilliseconds - linkedStart.mill;
                                }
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
                                bool startResExists = startTimes.TryGetValue(identifier, out TimeResult? startRes);
                                long chipSecondsDiff = read.TimeSeconds - (startResExists ? Constants.Timing.RfidDateToEpoch(startRes!.SystemTime) : startSeconds);
                                int chipMillisecondsDiff = read.TimeMilliseconds - (startResExists ? startRes!.SystemTime.Millisecond : startMilliseconds);
                                while (chipMillisecondsDiff < 0)
                                {
                                    chipSecondsDiff--;
                                    chipMillisecondsDiff += 1000;
                                }
                                while (chipMillisecondsDiff >= 1000)
                                {
                                    chipSecondsDiff++;
                                    chipMillisecondsDiff -= 1000;
                                }
                                // Check that we're not adding a finish time for a DNF person, we can use any other times
                                // for information for that person.
                                if (Constants.Timing.SEGMENT_FINISH != segId || !bibDnfDictionary.ContainsKey(bib))
                                {
                                    TimeResult newResult = new(theEvent.Identifier,
                                        read.ReadId,
                                        part == null ? Constants.Timing.TIMERESULT_DUMMYPERSON : part.EventSpecific.Identifier,
                                        read.LocationId,
                                        segId,
                                        occurrence,
                                        secondsDiff,
                                        millisecondsDiff,
                                        identifier,
                                        chipSecondsDiff,
                                        chipMillisecondsDiff,
                                        read.Time,
                                        bib,
                                        Constants.Timing.TIMERESULT_STATUS_NONE,
                                        part == null ? "" : part.EventSpecific.Division
                                    ) { Loop = loop };
                                    newResults.Add(newResult);
                                    if (Constants.Timing.SEGMENT_FINISH == segId)
                                    {
                                        finishTimes[identifier] = newResult;
                                    }
                                    if (part != null)
                                    {
                                        lastSeen[part.EventSpecific.Identifier] = newResult;
                                        // If they've finished, mark them as such.
                                        if (Constants.Timing.SEGMENT_FINISH == segId
                                            && !bibDnfDictionary.ContainsKey(bib))
                                        {
                                            part.Status = Constants.Timing.EVENTSPECIFIC_FINISHED;
                                            updateParticipants.Add(part);
                                        }
                                        // If they were marked as no show previously, mark them as started
                                        else if (Constants.Timing.EVENTSPECIFIC_UNKNOWN == part.Status
                                                 && !bibDnfDictionary.ContainsKey(bib))
                                        {
                                            part.Status = Constants.Timing.EVENTSPECIFIC_STARTED;
                                            updateParticipants.Add(part);
                                        }
                                    }
                                }
                                read.Status = Constants.Timing.CHIPREAD_STATUS_USED;
                            }
                        }
                    }
                }
            }
            // process reads that have a chip
            foreach (string chip in chipReadPairs.Keys)
            {
                (long startSeconds, int startMilliseconds) = dictionary.DistanceStartDict[0];
                long maxStartSeconds = startSeconds + theEvent.StartWindow;
                TimeResult? startResult = startTimes.GetValueOrDefault(TimeResult.ChipToIdentifier(chip));
                foreach (ChipRead read in chipReadPairs[chip].Where(read => Constants.Timing.CHIPREAD_STATUS_NONE == read.Status))
                {
                    // Check if we're before the start time.
                    if (read.TimeSeconds < startSeconds || (read.TimeSeconds == startSeconds && read.TimeMilliseconds < startMilliseconds))
                    {
                        read.Status = Constants.Timing.CHIPREAD_STATUS_PRESTART;
                    }
                    else
                    {
                        // If we're within the start period
                        // And the location is the Start, or we've got a combined start finish location
                        if ((read.TimeSeconds < maxStartSeconds || (read.TimeSeconds == maxStartSeconds && read.TimeMilliseconds <= startMilliseconds)) &&
                            (Constants.Timing.LOCATION_START == read.LocationId
                             || (Constants.Timing.LOCATION_FINISH == read.LocationId
                                 && theEvent.CommonStartFinish)))
                        {
                            // check if we've stored a chip read as the start chip read, update it to unused if so
                            if (chipLastReadDictionary.TryGetValue((chip, read.LocationId), out (ChipRead Read, int Occurrence) cLastReads))
                            {
                                cLastReads.Read.Status = Constants.Timing.CHIPREAD_STATUS_UNUSEDSTART;
                            }
                            // Update the last read we've seen at this location
                            chipLastReadDictionary[(chip, read.LocationId)] = (read, 0);
                            // Check if we previously had a TimeResult for the start.
                            if (startResult != null)
                            {
                                // Remove it if so.
                                newResults.Remove(startResult);
                            }
                            string identifier = TimeResult.ChipToIdentifier(chip);
                            // Create a result for the start value.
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
                            startResult = new TimeResult(theEvent.Identifier,
                                read.ReadId,
                                Constants.Timing.TIMERESULT_DUMMYPERSON,
                                read.LocationId,
                                Constants.Timing.SEGMENT_START,
                                0, // start reads are not an occurrence at the start line
                                secondsDiff,
                                millisecondsDiff,
                                identifier,
                                0,
                                0,
                                read.Time,
                                read.ChipBib == Constants.Timing.CHIPREAD_DUMMYBIB ? read.ReadBib : read.ChipBib,
                                Constants.Timing.TIMERESULT_STATUS_NONE,
                                ""
                            );
                            newResults.Add(startResult);
                            startTimes[startResult.Identifier] = startResult;
                            // Finally, set the chip read status to START TIME.
                            read.Status = Constants.Timing.CHIPREAD_STATUS_STARTTIME;
                        }
                        // Possible reads at this point:
                        //      Start Location reads past the StartWindow
                        //      Start/Finish Location reads past the StartWindow (Valid reads)
                        //      Reads at any other location
                        else
                        {
                            int maxOccurrences = 0;
                            switch (read.LocationId)
                            {
                                case Constants.Timing.LOCATION_FINISH:
                                    maxOccurrences = theEvent.FinishMaxOccurrences;
                                    break;
                                case Constants.Timing.LOCATION_START:
                                    maxOccurrences = theEvent.StartMaxOccurrences - 1;
                                    break;
                                default:
                                {
                                    if (!dictionary.LocationDictionary.TryGetValue(read.LocationId, out TimingLocation? oLoc))
                                    {
                                        Log.E("Timing.Routines.DistanceRoutine", "Somehow the location was not found.");
                                    }
                                    else
                                    {
                                        maxOccurrences = oLoc.MaxOccurrences;
                                    }

                                    break;
                                }
                            }
                            int occurrence = 1;
                            int occursWithin = 0;
                            if (read.LocationId is Constants.Timing.LOCATION_FINISH or Constants.Timing.LOCATION_START)
                            {
                                occursWithin = theEvent.FinishIgnoreWithin;
                            }
                            else if (dictionary.LocationDictionary.TryGetValue(read.LocationId, out TimingLocation? tLoc))
                            {
                                occursWithin = tLoc.IgnoreWithin;
                            }
                            // Minimum Time Value required to actually create a result
                            long minSeconds = startSeconds;
                            int minMilliseconds = startMilliseconds;
                            // Check if there's a previous read at this location.
                            if (chipLastReadDictionary.TryGetValue((chip, read.LocationId), out (ChipRead Read, int Occurrence) cLastReads))
                            {
                                occurrence = cLastReads.Occurrence + 1;
                                minSeconds = cLastReads.Read.TimeSeconds + occursWithin;
                                minMilliseconds = cLastReads.Read.TimeMilliseconds;
                            }
                            // Ensure when there's separate start finish lines that there is no finish within the ignore period after a start.
                            else if (!theEvent.CommonStartFinish && Constants.Timing.LOCATION_FINISH == read.LocationId && startResult != null)
                            {
                                minSeconds += startResult.Seconds + occursWithin;
                                minMilliseconds += startResult.Milliseconds;
                                if (minMilliseconds >= 1000)
                                {
                                    minSeconds += 1;
                                    minMilliseconds -= 1000;
                                }
                            }
                            // Ensure that there are no reads within the StartWindow or the IgnoreWithin period after the start of a race.
                            else if (read.LocationId is Constants.Timing.LOCATION_FINISH or Constants.Timing.LOCATION_START)
                            {
                                // If no previous entry at this location, ensure we don't let a time pop up 
                                minSeconds += occursWithin;
                            }
                            // Check if we're past the max occurrences allowed for this spot.
                            if (occurrence > maxOccurrences)
                            {
                                read.Status = Constants.Timing.CHIPREAD_STATUS_OVERMAX;
                            }
                            // occurrence is in [1,maxOccurrences], but can't be used because it's in the
                            // ignore period
                            else if (read.TimeSeconds < minSeconds || (read.TimeSeconds == minSeconds && read.TimeMilliseconds < minMilliseconds))
                            {
                                read.Status = Constants.Timing.CHIPREAD_STATUS_WITHINIGN;
                            }
                            // Check if part of the DNF list
                            // And if the read is AFTER they were marked as DNF
                            else if (chipDnfDictionary.TryGetValue(chip, out ChipRead? dnfRead)
                                     && (dnfRead.TimeSeconds < read.TimeSeconds ||
                                         (dnfRead.TimeSeconds == read.TimeSeconds && dnfRead.TimeMilliseconds < read.TimeMilliseconds)))
                            {
                                Log.D("Timing.Routines.DistanceRoutine", $"chipDNFDictionary contains DNF for chip {chip}");
                                read.Status = Constants.Timing.CHIPREAD_STATUS_OVERMAX;
                            }
                            // occurrence is in [1, maxOccurrences] but not in the ignore period
                            else
                            {
                                chipLastReadDictionary[(chip, read.LocationId)] = (read, occurrence);
                                // Find if there's a segment associated with this combination
                                int segId = Constants.Timing.SEGMENT_NONE;
                                int loop = 0;
                                if (dictionary.SegmentDictionary.TryGetValue((dictionary.UnknownDistance, read.LocationId, occurrence), out Segment? oSeg))
                                {
                                    segId = oSeg.Identifier;
                                    loop = oSeg.LoopNumber;
                                }
                                string identifier = TimeResult.ChipToIdentifier(chip);
                                // Create a result for the start value.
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
                                bool startResExists = startTimes.TryGetValue(identifier, out TimeResult? oStartRes);
                                long chipSecondsDiff = read.TimeSeconds - (startResExists ? Constants.Timing.RfidDateToEpoch(oStartRes!.SystemTime) : startSeconds);
                                int chipMillisecondsDiff = read.TimeMilliseconds - (startResExists ? oStartRes!.SystemTime.Millisecond : startMilliseconds);
                                while (chipMillisecondsDiff < 0)
                                {
                                    chipSecondsDiff--;
                                    chipMillisecondsDiff += 1000;
                                }
                                while (chipMillisecondsDiff >= 1000)
                                {
                                    chipSecondsDiff++;
                                    chipMillisecondsDiff -= 1000;
                                }
                                // Check that we're not adding a finish time for a DNF person, we can use any other times
                                // for information for that person.
                                if (Constants.Timing.SEGMENT_FINISH == segId && chipDnfDictionary.ContainsKey(chip))
                                    continue;
                                TimeResult newResult = new(theEvent.Identifier,
                                    read.ReadId,
                                    Constants.Timing.TIMERESULT_DUMMYPERSON,
                                    read.LocationId,
                                    segId,
                                    occurrence,
                                    secondsDiff,
                                    millisecondsDiff,
                                    identifier,
                                    chipSecondsDiff,
                                    chipMillisecondsDiff,
                                    read.Time,
                                    read.ChipBib == Constants.Timing.CHIPREAD_DUMMYBIB ? read.ReadBib : read.ChipBib,
                                    Constants.Timing.TIMERESULT_STATUS_NONE,
                                    ""
                                ) { Loop = loop };
                                read.Status = Constants.Timing.CHIPREAD_STATUS_USED;
                                newResults.Add(newResult);
                                if (Constants.Timing.SEGMENT_FINISH == segId)
                                {
                                    finishTimes[identifier] = newResult;
                                }
                            }
                        }
                    }
                }
            }
            // Process the intersection of unknown DNF people and Finish results:
            foreach (string chip in chipDnfDictionary.Keys)
            {
                if (finishTimes.TryGetValue(TimeResult.ChipToIdentifier(chip), out TimeResult? finish))
                {
                    finish.ReadId = chipDnfDictionary[chip].ReadId;
                    finish.LocationId = chipDnfDictionary[chip].LocationId;
                    finish.Status = Constants.Timing.TIMERESULT_STATUS_DNF;
                    finish.Occurrence = DnfOccurrence(chipDnfDictionary[chip], theEvent.FinishMaxOccurrences, dictionary);
                }
                else
                {
                    ChipRead dnfRead = chipDnfDictionary[chip];
                    finish = new TimeResult(theEvent.Identifier,
                        dnfRead.ReadId,
                        Constants.Timing.TIMERESULT_DUMMYPERSON,
                        dnfRead.LocationId,
                        Constants.Timing.SEGMENT_FINISH,
                        DnfOccurrence(dnfRead, chipLastReadDictionary.TryGetValue((chip, Constants.Timing.LOCATION_FINISH), out (ChipRead Read, int Occurrence) chipLastReads) ? chipLastReads.Occurrence + 1 : 1, dictionary),
                        0,
                        0,
                        TimeResult.ChipToIdentifier(chip),
                        0,
                        0,
                        dnfRead.Time,
                        dnfRead.ChipBib == Constants.Timing.CHIPREAD_DUMMYBIB ? dnfRead.ReadBib : dnfRead.ChipBib,
                        Constants.Timing.TIMERESULT_STATUS_DNF,
                        ""
                        );
                }
                finishTimes[TimeResult.ChipToIdentifier(chip)] = finish;
                newResults.Add(finish);
            }
            // Process the intersection of known DNF people and Finish results:
            foreach (string bib in bibDnfDictionary.Keys)
            {
                Participant? part = dictionary.ParticipantBibDictionary.GetValueOrDefault(bib);
                if (part != null)
                {
                    part.Status = Constants.Timing.EVENTSPECIFIC_DNF;
                    updateParticipants.Add(part);
                }
                int occurrence = part == null ? 1 : FinishOccurrence(dictionary.DistanceDictionary.GetValueOrDefault(part.EventSpecific.DistanceIdentifier), dictionary);
                occurrence = DnfOccurrence(bibDnfDictionary[bib], occurrence, dictionary);
                if (finishTimes.TryGetValue(TimeResult.BibToIdentifier(bib), out TimeResult? finish))
                {
                    finish.ReadId = bibDnfDictionary[bib].ReadId;
                    finish.LocationId = bibDnfDictionary[bib].LocationId;
                    finish.Status = Constants.Timing.TIMERESULT_STATUS_DNF;
                    finish.Occurrence = occurrence;
                }
                else
                {
                    ChipRead bibDns = bibDnfDictionary[bib];
                    finish = new TimeResult(theEvent.Identifier,
                        bibDns.ReadId,
                        part == null ? Constants.Timing.TIMERESULT_DUMMYPERSON : part.EventSpecific.Identifier,
                        bibDns.LocationId,
                        Constants.Timing.SEGMENT_FINISH,
                        occurrence,
                        0,
                        0,
                        TimeResult.BibToIdentifier(bib),
                        0,
                        0,
                        bibDns.Time,
                        bib,
                        Constants.Timing.TIMERESULT_STATUS_DNF,
                        part == null ? "" : part.EventSpecific.Division
                        );
                }
                finishTimes[TimeResult.BibToIdentifier(bib)] = finish;
                newResults.Add(finish);
            }
            // Process the intersection of unknown DNS people and Finish results:
            foreach (string chip in chipDnsDictionary.Keys)
            {
                if (finishTimes.TryGetValue(TimeResult.ChipToIdentifier(chip), out TimeResult? finish))
                {
                    finish.ReadId = chipDnsDictionary[chip].ReadId;
                    finish.Status = Constants.Timing.TIMERESULT_STATUS_DNS;
                    finish.Occurrence = theEvent.FinishMaxOccurrences;
                }
                else
                {
                    ChipRead chipDns = chipDnsDictionary[chip];
                    finish = new TimeResult(theEvent.Identifier,
                        chipDns.ReadId,
                        Constants.Timing.TIMERESULT_DUMMYPERSON,
                        Constants.Timing.LOCATION_FINISH,
                        Constants.Timing.SEGMENT_FINISH,
                        chipLastReadDictionary.TryGetValue((chip, Constants.Timing.LOCATION_FINISH), out (ChipRead Read, int Occurrence) cLastReads) ? cLastReads.Occurrence + 1 : 1,
                        0,
                        0,
                        TimeResult.ChipToIdentifier(chip),
                        0,
                        0,
                        chipDns.Time,
                        chipDns.ChipBib == Constants.Timing.CHIPREAD_DUMMYBIB ? chipDns.ReadBib : chipDns.ChipBib,
                        Constants.Timing.TIMERESULT_STATUS_DNS,
                        ""
                        );
                }
                finishTimes[TimeResult.ChipToIdentifier(chip)] = finish;
                newResults.Add(finish);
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
                int occurrence = part == null ? 1 : FinishOccurrence(dictionary.DistanceDictionary.GetValueOrDefault(part.EventSpecific.DistanceIdentifier), dictionary);
                if (finishTimes.TryGetValue(TimeResult.BibToIdentifier(bib), out TimeResult? finish))
                {
                    finish.ReadId = bibDnsDictionary[bib].ReadId;
                    finish.Status = Constants.Timing.TIMERESULT_STATUS_DNS;
                    finish.Occurrence = occurrence;
                }
                else
                {
                    ChipRead bibDns = bibDnsDictionary[bib];
                    finish = new TimeResult(theEvent.Identifier,
                        bibDns.ReadId,
                        part == null ? Constants.Timing.TIMERESULT_DUMMYPERSON : part.EventSpecific.Identifier,
                        Constants.Timing.LOCATION_FINISH,
                        Constants.Timing.SEGMENT_FINISH,
                        occurrence,
                        0,
                        0,
                        TimeResult.BibToIdentifier(bib),
                        0,
                        0,
                        bibDns.Time,
                        bib,
                        Constants.Timing.TIMERESULT_STATUS_DNS,
                        part == null ? "" : part.EventSpecific.Division
                        );
                }
                finishTimes[TimeResult.BibToIdentifier(bib)] = finish;
                newResults.Add(finish);
            }
            // process reads that need to be set to ignore
            foreach (ChipRead read in setUnknown)
            {
                read.Status = Constants.Timing.CHIPREAD_STATUS_UNKNOWN;
            }
            // remove any results past the finish time
            List<TimeResult> toRemove = [];
            foreach (TimeResult res in newResults)
            {
                // Set all results that come after the finish to be removed -- Use SystemTime because DNF results set seconds to 0
                if (!finishTimes.TryGetValue(res.UnknownId, out TimeResult? finish)
                    || finish.SystemTime >= res.SystemTime) continue;
                toRemove.Add(res);
                if (chipReadDict.TryGetValue(res.ReadId, out ChipRead? oldRead))
                {
                    oldRead.Status = Constants.Timing.CHIPREAD_STATUS_AFTER_FINISH;
                }
            }
            newResults.RemoveAll(toRemove.Contains);
            // Update database with information.
            database.AddTimingResults(newResults);
            database.SetChipReadStatuses(allChipReads);
            database.UpdateParticipants([.. updateParticipants]);
            return newResults;
        }

        // Process timing placements for a distance based event.
        public static List<TimeResult> ProcessPlacements(Event theEvent, IdbInterface database, TimingDictionary dictionary)
        {
            List<TimeResult> output = [];
            List<TimeResult> allResults = ScoringFilter.Only(theEvent, dictionary, database.GetTimingResults(theEvent.Identifier), Constants.Timing.EVENT_TYPE_DISTANCE);
            // Keep track of the places everyone has so we can check if they've changed.
            SavedPlaces savedPlaces = new(allResults);
            // Get a list of all segments
            List<Segment> segments = database.GetSegments(theEvent.Identifier);
            Dictionary<int, List<TimeResult>> segmentDictionary = [];
            foreach (TimeResult result in allResults)
            {
                if (!segmentDictionary.TryGetValue(result.SegmentId, out List<TimeResult>? oSegList))
                {
                    oSegList = [];
                    segmentDictionary[result.SegmentId] = oSegList;
                }

                oSegList.Add(result);
            }
            // process results based upon the segment they're in
            foreach (Segment segment in segments)
            {
                Log.D("Timing.Routines.DistanceRoutine", $"Processing segment {segment.Name}");
                if (segmentDictionary.TryGetValue(segment.Identifier, out List<TimeResult>? oSegResults))
                {
                    // Each time through a loop is placed on its own.
                    foreach (IGrouping<int, TimeResult> loop in oSegResults.GroupBy(result => result.Loop))
                    {
                        output.AddRange(ProcessSegmentPlacements(theEvent, [.. loop], dictionary));
                    }
                }
            }
            Log.D("Timing.Routines.DistanceRoutine", "Processing finish results");
            if (segmentDictionary.TryGetValue(Constants.Timing.SEGMENT_FINISH, out List<TimeResult>? tSegResults))
            {
                output.AddRange(ProcessSegmentPlacements(theEvent, tSegResults, dictionary));
            }
            // Check if we should be re-uploading results because placements have changed.
            List<TimeResult> reUpload = savedPlaces.MarkChanged();
            database.AddTimingResults(output);
            database.SetUploadedTimingResults(reUpload);
            return output;
        }

        // Process segment placements.
        private static List<TimeResult> ProcessSegmentPlacements(Event theEvent,
            List<TimeResult> segmentResults,
            TimingDictionary dictionary)
        {
            // Clock and Mixed share the top three in each category but chip and mixed (sort of) share all the other rankings.
            if (theEvent.RankedBy != RankingType.Chip)
            {
                segmentResults.Sort((x1, x2) =>
                {
                    return CompareByClockTime(x1, x2, dictionary);
                });
            }
            else
            {
                segmentResults.Sort((x1, x2) =>
                {
                    return CompareByChipTime(x1, x2, dictionary);
                });
            }
            // DNFs, DNSs, and runners removed from registration keep their results but take no place, so
            // clear every place they may have had from an earlier pass.
            List<TimeResult> dnfResults = segmentResults.FindAll(x => x.IsDnf() || x.IsDns() || x.Removed);
            foreach (TimeResult res in dnfResults)
            {
                res.ClearPlaces();
            }
            int removed = segmentResults.RemoveAll(x => x.IsDnf() || x.IsDns() || x.Removed);
            // People in a not ranked distance keep their results in order but take no place.
            List<TimeResult> notRankedResults = segmentResults.FindAll(x => Constants.Timing.DISTANCE_TYPE_NOT_RANKED == x.Type);
            foreach (TimeResult res in notRankedResults)
            {
                res.ClearPlaces();
                res.Status = Constants.Timing.TIMERESULT_STATUS_PROCESSED;
            }
            segmentResults.RemoveAll(x => Constants.Timing.DISTANCE_TYPE_NOT_RANKED == x.Type);
            Log.D("Timing.Routines.DistanceRoutine", $"{dnfResults.Count} Result(s) in DNFResults - {removed} Result(s) removed from segmentResults");
            // Get Dictionaries for storing ranked results (division, age group, gender, overall)
            // The key is as follows: (Distance ID, Division)
            Dictionary<(int, string), List<TimeResult>> divisionPlaceDictionary = [];
            // The key is as follows: (Distance ID, Age Group ID, Gender)
            Dictionary<(int, int, string), List<TimeResult>> ageGroupPlaceDictionary = [];
            // The key is as follows: (Distance ID, Gender)
            Dictionary<(int, string), List<TimeResult>> genderPlaceDictionary = [];
            // The key is as follows: (Distance ID)
            Dictionary<int, List<TimeResult>> placeDictionary = [];
            // The same groups, for handing out places.
            Dictionary<(int, string), Places> divisionPlaces = [];
            Dictionary<(int, int, string), Places> ageGroupPlaces = [];
            Dictionary<(int, string), Places> genderPlaces = [];
            Dictionary<int, Places> overallPlaces = [];
            bool byClock = theEvent.RankedBy != RankingType.Chip;
            bool Tied(TimeResult one, TimeResult two) => IsTied(one, two, byClock, dictionary);
            foreach (TimeResult result in segmentResults)
            {
                // Check if we know who the person is. Can't rank them if we don't know
                // what distance they're in, their age, or their gender
                if (dictionary.ParticipantEventSpecificDictionary.TryGetValue(result.EventSpecificId, out Participant? person))
                {
                    // Use a linked distance ID for ranking instead of a specific distance id.
                    if (!dictionary.LinkedDistanceIdentifierDictionary.TryGetValue(person.EventSpecific.DistanceIdentifier, out int distanceId))
                    {
                        distanceId = person.EventSpecific.DistanceIdentifier;
                    }
                    string gender = person.Gender.ToLower();
                    int ageGroupId = dictionary.GetAgeGroupId(theEvent, person, distanceId);
                    // Results are sorted before the start. If no value found in the dictionary then none exist.
                    if (!placeDictionary.TryGetValue(distanceId, out List<TimeResult>? overallRankingList))
                    {
                        overallRankingList = [];
                    }
                    result.Place = Places.Next(overallPlaces, distanceId, result, Tied);
                    overallRankingList.Add(result);
                    placeDictionary[distanceId] = overallRankingList;
                    // People whose gender isn't specified get no gender or age group place, since age groups are ranked by gender.
                    result.GenderPlace = Constants.Timing.TIMERESULT_DUMMYPLACE;
                    if (person.HasGender)
                    {
                        if (!genderPlaceDictionary.TryGetValue((distanceId, gender), out List<TimeResult>? genderRankingList))
                        {
                            genderRankingList = [];
                        }
                        result.GenderPlace = Places.Next(genderPlaces, (distanceId, gender), result, Tied);
                        genderRankingList.Add(result);
                        genderPlaceDictionary[(distanceId, gender)] = genderRankingList;
                    }
                    result.AgePlace = -1;
                    if (person.HasGender && ageGroupId != Constants.Timing.TIMERESULT_DUMMYAGEGROUP)
                    {
                        if (!ageGroupPlaceDictionary.TryGetValue((distanceId, ageGroupId, gender), out List<TimeResult>? ageRankingList))
                        {
                            ageRankingList = [];
                        }
                        result.AgePlace = Places.Next(ageGroupPlaces, (distanceId, ageGroupId, gender), result, Tied);
                        ageRankingList.Add(result);
                        ageGroupPlaceDictionary[(distanceId, ageGroupId, gender)] = ageRankingList;
                    }
                    string division = person.EventSpecific.Division.ToLower();
                    if (division.Length > 0)
                    {
                        if (!divisionPlaceDictionary.TryGetValue((distanceId, division), out List<TimeResult>? divisionRankingList))
                        {
                            divisionRankingList = [];
                        }
                        result.DivisionPlace = Places.Next(divisionPlaces, (distanceId, division), result, Tied);
                        divisionRankingList.Add(result);
                        divisionPlaceDictionary[(distanceId, division)] = divisionRankingList;
                    }
                }
                result.Status = Constants.Timing.TIMERESULT_STATUS_PROCESSED;
            }
            // Check if mixed type ranking -- if so shove the top three down as long as they're not the fastest by clock time
            if (theEvent.RankedBy == RankingType.Mixed)
            {
                foreach (List<TimeResult> results in placeDictionary.Values)
                {
                    RankRestByChip(results, dictionary, x => x.Place, (x, place) => x.Place = place);
                }
                foreach (List<TimeResult> results in genderPlaceDictionary.Values)
                {
                    RankRestByChip(results, dictionary, x => x.GenderPlace, (x, place) => x.GenderPlace = place);
                }
                foreach (List<TimeResult> results in ageGroupPlaceDictionary.Values)
                {
                    RankRestByChip(results, dictionary, x => x.AgePlace, (x, place) => x.AgePlace = place);
                }
                foreach (List<TimeResult> results in divisionPlaceDictionary.Values)
                {
                    RankRestByChip(results, dictionary, x => x.DivisionPlace, (x, place) => x.DivisionPlace = place);
                }
            }
            segmentResults.AddRange(notRankedResults);
            segmentResults.AddRange(dnfResults);
            return segmentResults;
        }

        /// <summary>
        /// Ranks everyone outside of the top three of a group by chip time.
        /// </summary>
        /// <param name="results">Everyone in the group, placed by clock time.</param>
        /// <param name="dictionary">The dictionary with information about linked distances.</param>
        /// <param name="getPlace">Gets a result's place in the group.</param>
        /// <param name="setPlace">Sets a result's place in the group.</param>
        private static void RankRestByChip(List<TimeResult> results, TimingDictionary dictionary, Func<TimeResult, int> getPlace, Action<TimeResult, int> setPlace)
        {
            // Rankings don't change for the top three. There can be more than three if there's a tie.
            List<TimeResult> rest = results.FindAll(x => getPlace(x) > 3);
            int top = results.Count - rest.Count;
            rest.Sort((x1, x2) =>
            {
                return CompareByChipTime(x1, x2, dictionary);
            });
            Places places = new();
            foreach (TimeResult res in rest)
            {
                setPlace(res, top + places.Next(res, (one, two) => IsTied(one, two, false, dictionary)));
            }
        }

        /// <summary>
        /// Checks if two results are a tie. They are if the times they're ranked by are identical and their distances
        /// have the same rank priority.
        /// </summary>
        private static bool IsTied(TimeResult one, TimeResult two, bool byClock, TimingDictionary dictionary)
        {
            int rank1 = dictionary.LinkedDistanceDictionary.TryGetValue(one.RealDistanceName, out (Distance, int) oneDistance) ? oneDistance.Item2 : 0;
            int rank2 = dictionary.LinkedDistanceDictionary.TryGetValue(two.RealDistanceName, out (Distance, int) twoDistance) ? twoDistance.Item2 : 0;
            return rank1 == rank2 && (byClock ? Places.SameClock(one, two) : Places.SameChip(one, two));
        }

        /// <summary>
        /// Gets which crossing of the finish line is the finish. Linked distances use the distance they're linked to.
        /// </summary>
        private static int FinishOccurrence(Distance? distance, TimingDictionary dictionary)
        {
            int output = 1;
            if (distance != null)
            {
                output = distance.LinkedDistance > 0 && dictionary.DistanceDictionary.TryGetValue(distance.LinkedDistance, out Distance? linked)
                    ? linked.FinishOccurrence
                    : distance.FinishOccurrence;
            }
            return output;
        }

        /// <summary>
        /// Gets the occurrence of a DNF. At other locations it's one more than there can be, so it's never the same as a split there.
        /// </summary>
        private static int DnfOccurrence(ChipRead dnf, int finishOccurrence, TimingDictionary dictionary)
        {
            return Constants.Timing.LOCATION_FINISH != dnf.LocationId && dictionary.LocationDictionary.TryGetValue(dnf.LocationId, out TimingLocation? location)
                ? location.MaxOccurrences + 1
                : finishOccurrence;
        }

        public static int CompareByChipTime(TimeResult one, TimeResult two, TimingDictionary dictionary)
        {
            Distance? distance1 = null, distance2 = null;
            int rank1 = 0, rank2 = 0;
            // Get *linked* distances. (Could be that specific distance)
            if (dictionary.LinkedDistanceDictionary.TryGetValue(one.RealDistanceName, out (Distance, int) oneDistance))
            {
                (distance1, rank1) = oneDistance;
            }
            if (dictionary.LinkedDistanceDictionary.TryGetValue(two.RealDistanceName, out (Distance, int) twoDistance))
            {
                (distance2, rank2) = twoDistance;
            }
            // Check if they're in the same distance or a linked distance.
            if (distance1 == null || distance2 == null || distance1.Identifier != distance2.Identifier)
                return string.Compare(one.DistanceName, two.DistanceName, StringComparison.Ordinal);
            // Sort based on rank.  This is the linked distance new sorting item.
            if (rank1 != rank2) return rank1.CompareTo(rank2);
            return one.CompareChip(two);
        }

        public static int CompareByClockTime(TimeResult one, TimeResult two, TimingDictionary dictionary)
        {
            Distance? distance1 = null, distance2 = null;
            int rank1 = 0, rank2 = 0;
            // Get *linked* distances. (Could be that specific distance)
            if (dictionary.LinkedDistanceDictionary.TryGetValue(one.RealDistanceName, out (Distance, int) oneDistance))
            {
                (distance1, rank1) = oneDistance;
            }
            if (dictionary.LinkedDistanceDictionary.TryGetValue(two.RealDistanceName, out (Distance, int) twoDistance))
            {
                (distance2, rank2) = twoDistance;
            }
            // Check if they're in the same distance or a linked distance.
            if (distance1 == null || distance2 == null || distance1.Identifier != distance2.Identifier)
                return string.Compare(one.DistanceName, two.DistanceName, StringComparison.Ordinal);
            // Sort based on rank.  This is the linked distance new sorting item.
            if (rank1 != rank2) return rank1.CompareTo(rank2);
            return one.CompareClock(two);
        }
    }
}

