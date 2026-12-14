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
         * Segment Functions
         */

        public int AddSegment(Segment seg)
        {
            Log.D("MemStore", "AddSegment");
            int output = database.AddSegment(seg);
            try
            {
                memStoreLock.Enter();
                try
                {
                    seg.Identifier = output;
                    if (theEvent != null && seg.EventId == theEvent.Identifier && seg.Identifier > 0)
                    {
                        // A spot already in use returns the segment that has it, which keeps its own values.
                        segments.TryAdd(seg.Identifier, seg.Clone());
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
                Log.D("MemStore", $"Exception acquiring segmentLock. {e.Message}");
                throw new ChronokeepLockException("segmentLock");
            }
            return output;
        }

        public List<Segment> AddSegments(List<Segment> segs)
        {
            Log.D("MemStore", "AddSegments");
            List<Segment> output = database.AddSegments(segs);
            try
            {
                memStoreLock.Enter();
                try
                {
                    foreach (Segment seg in output)
                    {
                        if (theEvent != null && seg.EventId == theEvent.Identifier && seg.Identifier > 0)
                        {
                            segments.TryAdd(seg.Identifier, seg.Clone());
                        }
                    }
                    RefreshResults();
                }
                finally
                {
                    memStoreLock.Exit();
                }
            }
            catch (Exception e)
            {
                Log.D("MemStore", $"Exception acquiring segmentLock. {e.Message}");
                throw new ChronokeepLockException("segmentLock");
            }
            return output;
        }

        public int GetSegmentId(Segment seg)
        {
            Log.D("MemStore", "GetSegmentId");
            int output = -1;
            try
            {
                if (!memStoreLock.TryEnter(LockTimeout)) return output;
                try
                {
                    foreach (Segment s in segments.Values.Where(s => s.EventId == seg.EventId
                                                                     && s.DistanceId == seg.DistanceId
                                                                     && s.LocationId == seg.LocationId
                                                                     && s.Occurrence == seg.Occurrence
                                                                     && s.Type == seg.Type
                                                                     && s.ParentId == seg.ParentId))
                    {
                        output = s.Identifier;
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
                Log.D("MemStore", $"Exception acquiring segmentLock. {e.Message}");
                throw new ChronokeepLockException("segmentLock");
            }
            return output;
        }

        public List<Segment> GetSegments(int eventId)
        {
            Log.D("MemStore", "GetSegments");
            List<Segment> output = [];
            try
            {
                if (!memStoreLock.TryEnter(LockTimeout)) return output;
                try
                {
                    if (theEvent != null && theEvent.Identifier == eventId)
                    {
                        output.AddRange(segments.Values.Select(seg => seg.Clone()));
                    }
                    else
                    {
                        output.AddRange(database.GetSegments(eventId));
                    }
                }
                finally
                {
                    memStoreLock.Exit();
                }
            }
            catch (Exception e)
            {
                Log.D("MemStore", $"Exception acquiring segmentLock. {e.Message}");
                throw new ChronokeepLockException("segmentLock");
            }
            return output;
        }

        public int GetMaxSegments(int eventId)
        {
            Log.D("MemStore", "GetMaxSegments");
            int output = 0;
            try
            {
                if (!memStoreLock.TryEnter(LockTimeout)) return output;
                try
                {
                    if (theEvent != null && theEvent.Identifier == eventId)
                    {
                        Dictionary<int, int> maxSegmentsPerDistance = new();
                        foreach (Segment s in segments.Values)
                        {
                            int count = maxSegmentsPerDistance.GetValueOrDefault(s.DistanceId, 0);
                            count++;
                            maxSegmentsPerDistance[s.DistanceId] = count;
                            if (count > output)
                            {
                                output = count;
                            }
                        }
                    }
                    else
                    {
                        output = database.GetMaxSegments(eventId);
                    }
                }
                finally
                {
                    memStoreLock.Exit();
                }
            }
            catch (Exception e)
            {
                Log.D("MemStore", $"Exception acquiring segmentLock. {e.Message}");
                throw new ChronokeepLockException("segmentLock");
            }
            return output;
        }

        public void RemoveSegment(Segment seg)
        {
            Log.D("MemStore", "RemoveSegment");
            database.RemoveSegment(seg);
            try
            {
                memStoreLock.Enter();
                try
                {
                    segments.Remove(seg.Identifier);
                    RefreshResults();
                }
                finally
                {
                    memStoreLock.Exit();
                }
            }
            catch (Exception e)
            {
                Log.D("MemStore", $"Exception acquiring segmentLock. {e.Message}");
                throw new ChronokeepLockException("segmentLock");
            }
        }

        public void RemoveSegment(int identifier)
        {
            Log.D("MemStore", "RemoveSegment");
            database.RemoveSegment(identifier);
            try
            {
                memStoreLock.Enter();
                try
                {
                    segments.Remove(identifier);
                    RefreshResults();
                }
                finally
                {
                    memStoreLock.Exit();
                }
            }
            catch (Exception e)
            {
                Log.D("MemStore", $"Exception acquiring segmentLock. {e.Message}");
                throw new ChronokeepLockException("segmentLock");
            }
        }

        public void RemoveSegments(List<Segment> segs)
        {
            Log.D("MemStore", "RemoveSegments");
            database.RemoveSegments(segs);
            try
            {
                memStoreLock.Enter();
                try
                {
                    foreach (Segment s in segs)
                    {
                        segments.Remove(s.Identifier);
                    }
                    RefreshResults();
                }
                finally
                {
                    memStoreLock.Exit();
                }
            }
            catch (Exception e)
            {
                Log.D("MemStore", $"Exception acquiring segmentLock. {e.Message}");
                throw new ChronokeepLockException("segmentLock");
            }
        }

        public void ResetSegments(int eventId)
        {
            Log.D("MemStore", "RemoveSegments");
            database.ResetSegments(eventId);
            try
            {
                memStoreLock.Enter();
                try
                {
                    if (theEvent != null && theEvent.Identifier == eventId)
                    {
                        segments.Clear();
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
                Log.D("MemStore", $"Exception acquiring segmentLock. {e.Message}");
                throw new ChronokeepLockException("segmentLock");
            }
        }

        public void UpdateSegment(Segment seg)
        {
            Log.D("MemStore", "UpdateSegment");
            database.UpdateSegment(seg);
            // A location and occurrence another segment of the distance already has isn't saved, so keep what was saved.
            Segment? saved = database.GetSegments(seg.EventId).Find(x => x.Identifier == seg.Identifier);
            if (saved != null)
            {
                seg.CopyFrom(saved);
            }
            try
            {
                memStoreLock.Enter();
                try
                {
                    if (segments.TryGetValue(seg.Identifier, out Segment? oldSeg))
                    {
                        oldSeg.CopyFrom(seg);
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
                Log.D("MemStore", $"Exception acquiring segmentLock. {e.Message}");
                throw new ChronokeepLockException("segmentLock");
            }
        }

        public void UpdateSegments(List<Segment> segs)
        {
            Log.D("MemStore", "UpdateSegments");
            database.UpdateSegments(segs);
            // A location and occurrence another segment of the distance already has isn't saved, so keep what was saved.
            foreach (IGrouping<int, Segment> eventSegments in segs.GroupBy(x => x.EventId))
            {
                Dictionary<int, Segment> saved = database.GetSegments(eventSegments.Key).ToDictionary(x => x.Identifier);
                foreach (Segment s in eventSegments)
                {
                    if (saved.TryGetValue(s.Identifier, out Segment? savedSeg))
                    {
                        s.CopyFrom(savedSeg);
                    }
                }
            }
            try
            {
                memStoreLock.Enter();
                try
                {
                    foreach (Segment s in segs)
                    {
                        if (segments.TryGetValue(s.Identifier, out Segment? oldSeg))
                        {
                            oldSeg.CopyFrom(s);
                        }
                    }
                    RefreshResults();
                }
                finally
                {
                    memStoreLock.Exit();
                }
            }
            catch (Exception e)
            {
                Log.D("MemStore", $"Exception acquiring segmentLock. {e.Message}");
                throw new ChronokeepLockException("segmentLock");
            }
        }
    }
}

