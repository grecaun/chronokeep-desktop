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
using Chronokeep.Objects;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Chronokeep.MemStore
{
    internal partial class MemStore
    {
        /**
         * Participant Functions
         */

        // People in a linked distance use the age groups of the distance it's linked to.
        private static int AgeGroupDistance(Participant person)
        {
            int output = person.EventSpecific.DistanceIdentifier;
            if (distances.TryGetValue(output, out Distance? distance) && distance.LinkedDistance > 0
                && ageGroups.ContainsKey(distance.LinkedDistance))
            {
                output = distance.LinkedDistance;
            }
            return output;
        }

        // Works the same way the participant and age group pages do. People older than the last age group
        // are in it, and people without an age aren't in any. Caller must hold memStoreLock.
        private static void AssignAgeGroup(Participant person)
        {
            if (theEvent == null || person.EventIdentifier != theEvent.Identifier) return;
            int distanceId = theEvent.CommonAgeGroups ? Constants.Timing.COMMON_AGEGROUPS_DISTANCEID : AgeGroupDistance(person);
            int age = person.GetAge(theEvent.Date);
            AgeGroup? group = null;
            if (age >= 0 && !currentAgeGroups.TryGetValue((distanceId, age), out group))
            {
                lastAgeGroup.TryGetValue(distanceId, out group);
            }
            person.EventSpecific.AgeGroupId = group?.GroupId ?? Constants.Timing.TIMERESULT_DUMMYAGEGROUP;
            person.EventSpecific.AgeGroupName = group?.PrettyName() ?? "";
        }

        // The database replaces an entry for the same person, distance, and bib, so do the same here.
        // Caller must hold memStoreLock.
        private static void RemoveReplacedEntries(Participant person)
        {
            foreach (int id in (from p in participants.Values
                                where p.Identifier == person.Identifier
                                    && p.EventSpecific.Identifier != person.EventSpecific.Identifier
                                    && p.EventSpecific.DistanceIdentifier == person.EventSpecific.DistanceIdentifier
                                    && p.Bib == person.Bib
                                select p.EventSpecific.Identifier).ToList())
            {
                participants.Remove(id);
            }
        }

        // Adds or updates the cached person. Caller must hold memStoreLock.
        private static void CacheParticipant(Participant person)
        {
            if (theEvent == null || person.EventIdentifier != theEvent.Identifier || person.EventSpecific.Identifier <= 0) return;
            RemoveReplacedEntries(person);
            if (participants.TryGetValue(person.EventSpecific.Identifier, out Participant? known))
            {
                known.CopyFrom(person);
            }
            else
            {
                participants[person.EventSpecific.Identifier] = person;
                known = person;
            }
            if (distances.TryGetValue(known.EventSpecific.DistanceIdentifier, out Distance? dist))
            {
                known.EventSpecific.DistanceName = dist.Name;
            }
        }

        // Removes people's entries along with their results. Caller must hold memStoreLock.
        private static void RemoveCachedEntry(int eventSpecificId)
        {
            participants.Remove(eventSpecificId);
            foreach ((int, int, int, string) key in timingResults.Keys.Where(key => key.Item1 == eventSpecificId).ToList())
            {
                if (timingResults.Remove(key, out TimeResult? removed) && theEvent != null)
                {
                    Timing.Rescore.Remember(theEvent.Identifier, [removed]);
                }
            }
        }

        public Participant? AddParticipant(Participant person)
        {
            Log.D("MemStore", "AddParticipant");
            Participant? output = null;
            try
            {
                memStoreLock.Enter();
                try
                {
                    AssignAgeGroup(person);
                    output = database.AddParticipant(person);
                    if (output != null)
                    {
                        CacheParticipant(output);
                    }
                    Dictionary<string, string> bibParticipantsList = [];
                    Dictionary<string, string> chipParticipantsList = [];
                    // The person in the race is put in last so they win a bib someone removed still holds.
                    foreach (Participant part in participants.Values.Where(part => part.Bib.Length > 0).OrderByDescending(part => part.EventSpecific.IsRemoved))
                    {
                        if (bibToChipAssociations.TryGetValue(part.Bib, out Dictionary<string, BibChipAssociation>? chipList))
                        {
                            foreach (BibChipAssociation bc in chipList.Values)
                            {
                                chipParticipantsList[bc.Chip] = $"{part.FirstName} {part.LastName}".Trim();
                            }
                        }
                        bibParticipantsList[part.Bib] = $"{part.FirstName} {part.LastName}".Trim();
                    }
                    foreach (ChipRead read in chipReads.Values)
                    {
                        if (bibParticipantsList.TryGetValue(read.Bib, out string? bibName))
                        {
                            read.Name = bibName;
                        }
                        else if (chipParticipantsList.TryGetValue(read.ChipNumber, out string? chipName))
                        {
                            read.Name = chipName;
                        }
                        else
                        {
                            read.Name = "";
                        }
                    }
                }
                finally
                {
                    memStoreLock.Exit();
                }
            }
            catch (Exception e)
            {
                Log.D("MemStore", $"Exception acquiring memStoreLock. {e.Message}");
                throw new ChronokeepLockException($"memStoreLock {e.Message}");
            }
            return output;
            
        }

        public List<Participant> AddParticipants(List<Participant> people)
        {
            Log.D("MemStore", "AddParticipants");
            List<Participant> output = [];
            try
            {
                memStoreLock.Enter();
                try
                {
                    foreach (Participant person in people)
                    {
                        AssignAgeGroup(person);
                    }
                    output.AddRange(database.AddParticipants(people));
                    foreach (Participant person in output)
                    {
                        CacheParticipant(person);
                    }
                    Dictionary<string, string> bibParticipantsList = [];
                    Dictionary<string, string> chipParticipantsList = [];
                    // The person in the race is put in last so they win a bib someone removed still holds.
                    foreach (Participant part in participants.Values.Where(part => part.Bib.Length > 0).OrderByDescending(part => part.EventSpecific.IsRemoved))
                    {
                        if (bibToChipAssociations.TryGetValue(part.Bib, out Dictionary<string, BibChipAssociation>? chipList))
                        {
                            foreach (BibChipAssociation bc in chipList.Values)
                            {
                                chipParticipantsList[bc.Chip] = $"{part.FirstName} {part.LastName}".Trim();
                            }
                        }
                        bibParticipantsList[part.Bib] = $"{part.FirstName} {part.LastName}".Trim();
                    }
                    foreach (ChipRead read in chipReads.Values)
                    {
                        if (bibParticipantsList.TryGetValue(read.Bib, out string? bibName))
                        {
                            read.Name = bibName;
                        }
                        else if (chipParticipantsList.TryGetValue(read.ChipNumber, out string? chipName))
                        {
                            read.Name = chipName;
                        }
                        else
                        {
                            read.Name = "";
                        }
                    }
                }
                finally
                {
                    memStoreLock.Exit();
                }
            }
            catch (Exception e)
            {
                Log.D("MemStore", $"Exception acquiring memStoreLock. {e.Message}");
                throw new ChronokeepLockException($"memStoreLock {e.Message}");
            }
            return output;
        }

        public Participant? GetParticipant(int eventId, int identifier)
        {
            Log.D("MemStore", "GetParticipant");
            Participant? output = null;
            try
            {
                if (!memStoreLock.TryEnter(LockTimeout)) return output;
                try
                {
                    if (theEvent != null && theEvent.Identifier == eventId)
                    {
                        foreach (Participant person in participants.Values.Where(person => person.Identifier == identifier))
                        {
                            output = person;
                            break;
                        }
                    }
                }
                finally
                {
                    memStoreLock.Exit();
                }
            }
            catch (Exception e)
            {
                Log.D("MemStore", $"Exception acquiring memStoreLock. {e.Message}");
                throw new ChronokeepLockException($"memStoreLock {e.Message}");
            }
            return output;
        }

        public Participant? GetParticipant(int eventId, Participant unknown)
        {
            Log.D("MemStore", "GetParticipant");
            Participant? output = null;
            try
            {
                if (!memStoreLock.TryEnter(LockTimeout)) return output;
                try
                {
                    if (theEvent != null && theEvent.Identifier == eventId)
                    {
                        foreach (Participant person in participants.Values.Where(person => unknown.FirstName.Equals(person.FirstName, StringComparison.OrdinalIgnoreCase)
                                     && unknown.LastName.Equals(person.LastName, StringComparison.OrdinalIgnoreCase)
                                     && unknown.Street.Equals(person.Street, StringComparison.OrdinalIgnoreCase)
                                     && unknown.City.Equals(person.City, StringComparison.OrdinalIgnoreCase)
                                     && unknown.State.Equals(person.State, StringComparison.OrdinalIgnoreCase)
                                     && unknown.Zip.Equals(person.Zip, StringComparison.OrdinalIgnoreCase)
                                     && unknown.Birthdate.Equals(person.Birthdate, StringComparison.OrdinalIgnoreCase)))
                        {
                            output = person;
                            break;
                        }
                    }
                }
                finally
                {
                    memStoreLock.Exit();
                }
            }
            catch (Exception e)
            {
                Log.D("MemStore", $"Exception acquiring memStoreLock. {e.Message}");
                throw new ChronokeepLockException($"memStoreLock {e.Message}");
            }
            return output;
        }

        public Participant? GetParticipantBib(int eventId, string bib)
        {
            Log.D("MemStore", "GetParticipantBib");
            Participant? output = null;
            try
            {
                if (!memStoreLock.TryEnter(LockTimeout)) return output;
                try
                {
                    if (theEvent != null && theEvent.Identifier == eventId)
                    {
                        foreach (Participant person in participants.Values.Where(person => person.Bib.Equals(bib, StringComparison.OrdinalIgnoreCase)))
                        {
                            output = person;
                            break;
                        }
                    }
                }
                finally
                {
                    memStoreLock.Exit();
                }
            }
            catch (Exception e)
            {
                Log.D("MemStore", $"Exception acquiring memStoreLock. {e.Message}");
                throw new ChronokeepLockException($"memStoreLock {e.Message}");
            }
            return output;
        }

        public Participant? GetParticipantChip(int eventId, string chip)
        {
            Log.D("MemStore", "GetParticipantBib");
            Participant? output = null;
            try
            {
                if (!memStoreLock.TryEnter(LockTimeout)) return output;
                try
                {
                    if (theEvent != null && theEvent.Identifier == eventId)
                    {
                        if (chipToBibAssociations.TryGetValue(chip, out BibChipAssociation? assoc))
                        {
                            foreach (Participant person in participants.Values.Where(person => person.Bib.Equals(assoc.Bib, StringComparison.OrdinalIgnoreCase)))
                            {
                                output = person;
                                break;
                            }
                        }
                    }
                }
                finally
                {
                    memStoreLock.Exit();
                }
            }
            catch (Exception e)
            {
                Log.D("MemStore", $"Exception acquiring memStoreLock. {e.Message}");
                throw new ChronokeepLockException($"memStoreLock {e.Message}");
            }
            return output;
        }

        public Participant? GetParticipantEventSpecific(int eventId, int eventSpecificId)
        {
            Log.D("MemStore", "GetParticipantEventSpecific");
            Participant? output = null;
            try
            {
                if (!memStoreLock.TryEnter(LockTimeout)) return output;
                try
                {
                    if (theEvent != null && theEvent.Identifier == eventId)
                    {
                        foreach (Participant person in participants.Values.Where(person => person.EventSpecific.Identifier == eventSpecificId))
                        {
                            output = person;
                            break;
                        }
                    }
                }
                finally
                {
                    memStoreLock.Exit();
                }
            }
            catch (Exception e)
            {
                Log.D("MemStore", $"Exception acquiring memStoreLock. {e.Message}");
                throw new ChronokeepLockException($"memStoreLock {e.Message}");
            }
            return output;
        }

        public int GetParticipantId(Participant person)
        {
            Log.D("MemStore", "GetParticipantID");
            int output = -1;
            try
            {
                if (!memStoreLock.TryEnter(LockTimeout)) return output;
                try
                {
                    foreach (Participant p in participants.Values.Where(p => p.FirstName.Equals(person.FirstName, StringComparison.OrdinalIgnoreCase)
                                                                             && p.LastName.Equals(person.LastName, StringComparison.OrdinalIgnoreCase)
                                                                             && p.Street.Equals(person.Street, StringComparison.OrdinalIgnoreCase)
                                                                             && p.City.Equals(person.City, StringComparison.OrdinalIgnoreCase)
                                                                             && p.State.Equals(person.State, StringComparison.OrdinalIgnoreCase)
                                                                             && p.Zip.Equals(person.Zip, StringComparison.OrdinalIgnoreCase)
                                                                             && p.Birthdate.Equals(person.Birthdate, StringComparison.OrdinalIgnoreCase)))
                    {
                        output = p.Identifier;
                        break;
                    }
                }
                finally
                {
                    memStoreLock.Exit();
                }
            }
            catch (Exception e)
            {
                Log.D("MemStore", $"Exception acquiring memStoreLock. {e.Message}");
                throw new ChronokeepLockException($"memStoreLock {e.Message}");
            }
            return output;
        }

        public List<Participant> GetParticipants()
        {
            Log.D("MemStore", "GetParticipants");
            List<Participant> output = [];
            try
            {
                if (!memStoreLock.TryEnter(LockTimeout)) return output;
                try
                {
                    output.AddRange(participants.Values);
                }
                finally
                {
                    memStoreLock.Exit();
                }
            }
            catch (Exception e)
            {
                Log.D("MemStore", $"Exception acquiring memStoreLock. {e.Message}");
                throw new ChronokeepLockException($"memStoreLock {e.Message}");
            }
            return output;
        }

        public List<Participant> GetParticipants(int eventId)
        {
            Log.D("MemStore", "GetParticipants");
            List<Participant> output = [];
            try
            {
                if (!memStoreLock.TryEnter(LockTimeout)) return output;
                try
                {
                    if (theEvent != null && theEvent.Identifier == eventId)
                    {
                        output.AddRange(participants.Values);
                    }
                    else
                    {
                        output.AddRange(database.GetParticipants(eventId));
                    }
                }
                finally
                {
                    memStoreLock.Exit();
                }
            }
            catch (Exception e)
            {
                Log.D("MemStore", $"Exception acquiring memStoreLock. {e.Message}");
                throw new ChronokeepLockException($"memStoreLock {e.Message}");
            }
            return output;
        }

        public List<Participant> GetParticipants(int eventId, int distanceId)
        {
            Log.D("MemStore", "GetParticipants");
            List<Participant> output = [];
            try
            {
                if (!memStoreLock.TryEnter(LockTimeout)) return output;
                try
                {
                    if (theEvent != null && theEvent.Identifier == eventId)
                    {
                        output.AddRange(participants.Values.Where(person => person.EventSpecific.DistanceIdentifier == distanceId));
                    }
                    else
                    {
                        output.AddRange(database.GetParticipants(eventId, distanceId));
                    }
                }
                finally
                {
                    memStoreLock.Exit();
                }
            }
            catch (Exception e)
            {
                Log.D("MemStore", $"Exception acquiring memStoreLock. {e.Message}");
                throw new ChronokeepLockException($"memStoreLock {e.Message}");
            }
            return output;
        }

        public void RemoveParticipant(int identifier)
        {
            Log.D("MemStore", "RemoveParticipant");
            database.RemoveParticipant(identifier);
            try
            {
                memStoreLock.Enter();
                try
                {
                    int eventSpecId = -1;
                    foreach (Participant person in participants.Values.Where(person => person.Identifier == identifier))
                    {
                        eventSpecId = person.EventSpecific.Identifier;
                        break;
                    }
                    if (eventSpecId > 0)
                    {
                        RemoveCachedEntry(eventSpecId);
                    }
                }
                finally
                {
                    memStoreLock.Exit();
                }
            }
            catch (Exception e)
            {
                Log.D("MemStore", $"Exception acquiring memStoreLock. {e.Message}");
                throw new ChronokeepLockException($"memStoreLock {e.Message}");
            }
        }

        public void RemoveParticipantEntries(List<Participant> parts)
        {
            Log.D("MemStore", "RemoveParticipantEntries");
            database.RemoveParticipantEntries(parts);
            try
            {
                memStoreLock.Enter();
                try
                {
                    foreach (Participant person in parts)
                    {
                        RemoveCachedEntry(person.EventSpecific.Identifier);
                    }
                }
                finally
                {
                    memStoreLock.Exit();
                }
            }
            catch (Exception e)
            {
                Log.D("MemStore", $"Exception acquiring memStoreLock. {e.Message}");
                throw new ChronokeepLockException($"memStoreLock {e.Message}");
            }
        }

        public void RemoveParticipantEntry(Participant person)
        {
            Log.D("MemStore", "RemoveParticipantEntries");
            database.RemoveParticipantEntry(person);
            try
            {
                memStoreLock.Enter();
                try
                {
                    RemoveCachedEntry(person.EventSpecific.Identifier);
                }
                finally
                {
                    memStoreLock.Exit();
                }
            }
            catch (Exception e)
            {
                Log.D("MemStore", $"Exception acquiring memStoreLock. {e.Message}");
                throw new ChronokeepLockException($"memStoreLock {e.Message}");
            }
        }

        public void UpdateParticipant(Participant person)
        {
            Log.D("MemStore", "UpdateParticipant");
            try
            {
                memStoreLock.Enter();
                try
                {
                    AssignAgeGroup(person);
                    // This is one of the few functions that has a database call within the ReadWriteLock
                    // This is because we need to update the age group id before putting it in the database
                    database.UpdateParticipant(person);
                    CacheParticipant(person);
                    Dictionary<string, string> bibParticipantsList = [];
                    Dictionary<string, string> chipParticipantsList = [];
                    // The person in the race is put in last so they win a bib someone removed still holds.
                    foreach (Participant part in participants.Values.Where(part => part.Bib.Length > 0).OrderByDescending(part => part.EventSpecific.IsRemoved))
                    {
                        if (bibToChipAssociations.TryGetValue(part.Bib, out Dictionary<string, BibChipAssociation>? chipList))
                        {
                            foreach (BibChipAssociation bc in chipList.Values)
                            {
                                chipParticipantsList[bc.Chip] = $"{part.FirstName} {part.LastName}".Trim();
                            }
                        }
                        bibParticipantsList[part.Bib] = $"{part.FirstName} {part.LastName}".Trim();
                    }
                    foreach (ChipRead read in chipReads.Values)
                    {
                        if (bibParticipantsList.TryGetValue(read.Bib, out string? bibName))
                        {
                            read.Name = bibName;
                        }
                        else if (chipParticipantsList.TryGetValue(read.ChipNumber, out string? chipName))
                        {
                            read.Name = chipName;
                        }
                        else
                        {
                            read.Name = "";
                        }
                    }
                }
                finally
                {
                    memStoreLock.Exit();
                }
            }
            catch (Exception e)
            {
                Log.D("MemStore", $"Exception acquiring memStoreLock. {e.Message}");
                throw new ChronokeepLockException($"memStoreLock {e.Message}");
            }
        }

        public void UpdateParticipants(List<Participant> parts)
        {
            Log.D("MemStore", "UpdateParticipants");
            try
            {
                memStoreLock.Enter();
                try
                {
                    foreach (Participant person in parts)
                    {
                        AssignAgeGroup(person);
                    }
                    // This is one of the few functions that has a database call within the ReadWriteLock
                    // This is because we need to update the age group id before putting it in the database
                    database.UpdateParticipants(parts);
                    foreach (Participant person in parts)
                    {
                        CacheParticipant(person);
                    }
                    Dictionary<string, string> bibParticipantsList = [];
                    Dictionary<string, string> chipParticipantsList = [];
                    // The person in the race is put in last so they win a bib someone removed still holds.
                    foreach (Participant part in participants.Values.Where(part => part.Bib.Length > 0).OrderByDescending(part => part.EventSpecific.IsRemoved))
                    {
                        if (bibToChipAssociations.TryGetValue(part.Bib, out Dictionary<string, BibChipAssociation>? chipList))
                        {
                            foreach (BibChipAssociation bc in chipList.Values)
                            {
                                chipParticipantsList[bc.Chip] = $"{part.FirstName} {part.LastName}".Trim();
                            }
                        }
                        bibParticipantsList[part.Bib] = $"{part.FirstName} {part.LastName}".Trim();
                    }
                    foreach (ChipRead read in chipReads.Values)
                    {
                        if (bibParticipantsList.TryGetValue(read.Bib, out string? bibName))
                        {
                            read.Name = bibName;
                        }
                        else if (chipParticipantsList.TryGetValue(read.ChipNumber, out string? chipName))
                        {
                            read.Name = chipName;
                        }
                        else
                        {
                            read.Name = "";
                        }
                    }
                }
                finally
                {
                    memStoreLock.Exit();
                }
            }
            catch (Exception e)
            {
                Log.D("MemStore", $"Exception acquiring memStoreLock. {e.Message}");
                throw new ChronokeepLockException($"memStoreLock {e.Message}");
            }
        }

        public List<string> GetDivisions(int eventIdentifier)
        {
            HashSet<string> output = [];
            Log.D("MemStore", "GetDivisions");
            try
            {
                if (!memStoreLock.TryEnter(LockTimeout)) return [.. output];
                try
                {
                    if (theEvent != null && theEvent.Identifier == eventIdentifier)
                    {
                        foreach (Participant person in participants.Values)
                        {
                            output.Add(person.EventSpecific.Division);
                        }
                    }
                    else
                    {
                        output.UnionWith(database.GetDivisions(eventIdentifier));
                    }
                }
                finally
                {
                    memStoreLock.Exit();
                }
            }
            catch (Exception e)
            {
                Log.D("MemStore", $"Exception acquiring memStoreLock. {e.Message}");
                throw new ChronokeepLockException($"memStoreLock {e.Message}");
            }
            return [.. output];
        }
    }
}
