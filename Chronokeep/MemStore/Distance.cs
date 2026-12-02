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
         * Distance Functions
         *
         * Distances, segments, locations, and age groups are copied on the way in and on the way out.
         * Pages change the ones they're given before deciding whether to save them.
         */

        // Caller must hold memStoreLock.
        private static void UpdateDistanceNames()
        {
            distanceNameDict.Clear();
            foreach (Distance dist in distances.Values)
            {
                distanceNameDict[dist.Name] = dist;
            }
        }

        // The database drops everything that belongs to a distance along with it. Caller must hold memStoreLock.
        private static void RemoveCachedDistance(int identifier)
        {
            if (!distances.Remove(identifier)) return;
            UpdateDistanceNames();
            foreach (int id in (from p in participants.Values where p.EventSpecific.DistanceIdentifier == identifier select p.EventSpecific.Identifier).ToList())
            {
                participants.Remove(id);
            }
            foreach (int id in (from s in segments.Values where s.DistanceId == identifier select s.Identifier).ToList())
            {
                segments.Remove(id);
            }
            ageGroups.Remove(identifier);
            SetAgeGroups();
        }

        public int AddDistance(Distance dist)
        {
            Log.D("MemStore", "AddDistance");
            dist.Identifier = database.AddDistance(dist);
            try
            {
                memStoreLock.Enter();
                try
                {
                    if (theEvent != null && dist.EventIdentifier == theEvent.Identifier && dist.Identifier > 0)
                    {
                        distances[dist.Identifier] = dist.Clone();
                        UpdateDistanceNames();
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
            return dist.Identifier;
        }

        public List<Distance> AddDistances(List<Distance> dists)
        {
            Log.D("MemStore", "AddDistances");
            List<Distance> output = database.AddDistances(dists);
            try
            {
                memStoreLock.Enter();
                try
                {
                    foreach (Distance dist in output)
                    {
                        if (theEvent == null || dist.EventIdentifier != theEvent.Identifier || dist.Identifier <= 0)
                            continue;
                        distances[dist.Identifier] = dist.Clone();
                        UpdateDistanceNames();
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

        public Distance? GetDistance(int divId)
        {
            Log.D("MemStore", "GetDistance");
            Distance? output = null;
            try
            {
                if (!memStoreLock.TryEnter(LockTimeout)) return output;
                try
                {
                    if (distances.TryGetValue(divId, out Distance? known))
                    {
                        output = known.Clone();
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

        public int GetDistanceId(Distance dist)
        {
            Log.D("MemStore", "GetDistanceID");
            int output = -1;
            try
            {
                if (!memStoreLock.TryEnter(LockTimeout)) return output;
                try
                {
                    foreach (Distance known in distances.Values.Where(known => known.Name.Equals(dist.Name, StringComparison.OrdinalIgnoreCase)))
                    {
                        output = known.Identifier;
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

        public List<Distance> GetDistances(int eventId)
        {
            Log.D("MemStore", "GetDistances");
            List<Distance> output = [];
            try
            {
                if (!memStoreLock.TryEnter(LockTimeout)) return output;
                try
                {
                    if (theEvent != null && theEvent.Identifier == eventId)
                    {
                        output.AddRange(distances.Values.Select(dist => dist.Clone()));
                    }
                    else
                    {
                        output.AddRange(database.GetDistances(eventId));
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

        public void RemoveDistance(int identifier)
        {
            Log.D("MemStore", "RemoveDistance");
            database.RemoveDistance(identifier);
            try
            {
                memStoreLock.Enter();
                try
                {
                    RemoveCachedDistance(identifier);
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

        public void RemoveDistance(Distance dist)
        {
            Log.D("MemStore", "RemoveDistance");
            database.RemoveDistance(dist);
            try
            {
                memStoreLock.Enter();
                try
                {
                    RemoveCachedDistance(dist.Identifier);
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

        public void UpdateDistance(Distance dist)
        {
            Log.D("MemStore", "UpdateDistance");
            database.UpdateDistance(dist);
            // A name another distance already has isn't saved, so keep what was saved.
            if (database.GetDistance(dist.Identifier) is Distance saved)
            {
                dist.Update(saved);
            }
            try
            {
                memStoreLock.Enter();
                try
                {
                    Dictionary<string, string> oldDistanceNameDict = new();
                    foreach (Distance old in distances.Values.Where(dist.Equals))
                    {
                        if (!dist.Name.Equals(old.Name))
                        {
                            oldDistanceNameDict[old.Name] = dist.Name;
                        }
                        old.Update(dist);
                    }
                    UpdateDistanceNames();
                    foreach (Participant p in participants.Values.Where(p => p.EventSpecific.DistanceIdentifier == dist.Identifier))
                    {
                        p.EventSpecific.DistanceName = dist.Name;
                    }
                    foreach (TimeResult res in timingResults.Values)
                    {
                        if (oldDistanceNameDict.TryGetValue(res.RealDistanceName, out string? newDistName))
                        {
                            res.RealDistanceName = newDistName;
                        }
                        if (res.LinkedDistanceName.Length > 0 && oldDistanceNameDict.TryGetValue(res.LinkedDistanceName, out string? newDistanceName))
                        {
                            res.LinkedDistanceName = newDistanceName;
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

        public void SetWaveTimes(int eventId, int wave, long seconds, int milliseconds)
        {
            Log.D("MemStore", "SetWaveTimes");
            database.SetWaveTimes(eventId, wave, seconds, milliseconds);
            try
            {
                memStoreLock.Enter();
                try
                {
                    if (theEvent == null || theEvent.Identifier != eventId) return;
                    foreach (Distance old in distances.Values.Where(old => old.Wave == wave))
                    {
                        old.SetWaveTime(wave, seconds, milliseconds);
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
    }
}
