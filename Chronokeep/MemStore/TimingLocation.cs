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
         * TimingLocation Functions
         */

        public int AddTimingLocation(TimingLocation tp)
        {
            Log.D("MemStore", "AddTimingLocation");
            int output = database.AddTimingLocation(tp);
            try
            {
                memStoreLock.Enter();
                try
                {
                    tp.Identifier = output;
                    // A name already in use returns the location that has it, which keeps its own values.
                    if (theEvent != null && tp.EventIdentifier == theEvent.Identifier && tp.Identifier > 0 && !locations.ContainsKey(tp.Identifier))
                    {
                        locations[tp.Identifier] = tp.Clone();
                        // It can have the id of a location that was removed, and reads made there are now its reads.
                        UpdateReadBibs();
                        RefreshResults();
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

        public List<TimingLocation> AddTimingLocations(List<TimingLocation> locs)
        {
            Log.D("MemStore", "AddTimingLocations");
            List<TimingLocation> output = database.AddTimingLocations(locs);
            try
            {
                memStoreLock.Enter();
                try
                {
                    foreach (TimingLocation tp in locs)
                    {
                        if (theEvent != null && tp.EventIdentifier == theEvent.Identifier && tp.Identifier > 0)
                        {
                            locations.TryAdd(tp.Identifier, tp.Clone());
                        }
                    }
                    UpdateReadBibs();
                    RefreshResults();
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

        public int GetTimingLocationId(TimingLocation tp)
        {
            Log.D("MemStore", "GetTimingLocationID");
            int output = -1;
            try
            {
                if (!memStoreLock.TryEnter(LockTimeout)) return output;
                try
                {
                    foreach (TimingLocation loc in locations.Values.Where(loc => loc.Name.Equals(tp.Name, StringComparison.OrdinalIgnoreCase)
                                 && loc.EventIdentifier == tp.EventIdentifier))
                    {
                        output = loc.Identifier;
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

        public List<TimingLocation> GetTimingLocations(int eventId)
        {
            Log.D("MemStore", "GetTimingLocations");
            List<TimingLocation> output = [];
            try
            {
                if (!memStoreLock.TryEnter(LockTimeout)) return output;
                try
                {
                    if (theEvent != null && theEvent.Identifier == eventId)
                    {
                        output.AddRange(locations.Values.Where(loc => loc.Identifier != Constants.Timing.LOCATION_FINISH && loc.Identifier != Constants.Timing.LOCATION_START && loc.Identifier != Constants.Timing.LOCATION_ANNOUNCER).Select(loc => loc.Clone()));
                    }
                    else
                    {
                        output.AddRange(database.GetTimingLocations(eventId));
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

        public void RemoveTimingLocation(TimingLocation tp)
        {
            Log.D("MemStore", "RemoveTimingLocation");
            database.RemoveTimingLocation(tp);
            try
            {
                memStoreLock.Enter();
                try
                {
                    locations.Remove(tp.Identifier);
                    RemoveCachedSegmentsAt(tp.Identifier);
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

        public void RemoveTimingLocation(int identifier)
        {
            Log.D("MemStore", "RemoveTimingLocation");
            database.RemoveTimingLocation(identifier);
            try
            {
                memStoreLock.Enter();
                try
                {
                    locations.Remove(identifier);
                    RemoveCachedSegmentsAt(identifier);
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

        public void UpdateTimingLocation(TimingLocation tp)
        {
            Log.D("MemStore", "UpdateTimingLocation");
            database.UpdateTimingLocation(tp);
            // A name another location already has isn't saved, so keep what was saved.
            TimingLocation? saved = database.GetTimingLocations(tp.EventIdentifier).Find(x => x.Identifier == tp.Identifier);
            if (saved != null)
            {
                tp.CopyFrom(saved);
            }
            try
            {
                memStoreLock.Enter();
                try
                {
                    if (locations.TryGetValue(tp.Identifier, out TimingLocation? loc))
                    {
                        loc.CopyFrom(tp);
                        UpdateReadBibs();
                        RefreshResults();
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

        // Segments at a location are deleted with it. Caller must hold memStoreLock.
        private static void RemoveCachedSegmentsAt(int locationId)
        {
            foreach (int id in segments.Values.Where(seg => seg.LocationId == locationId).Select(seg => seg.Identifier).ToList())
            {
                segments.Remove(id);
            }
            UpdateReadBibs();
            RefreshResults();
        }
    }
}
