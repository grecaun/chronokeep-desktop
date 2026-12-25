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

using System;

namespace Chronokeep.Objects
{
    public class Segment(
        int id,
        int e,
        int d,
        int l,
        int occ,
        double dseg,
        double dcum,
        int dunit,
        string n,
        string gps,
        string ml)
        : IEquatable<Segment>, IComparable<Segment>
    {
        /// <summary>How far the segment is in meters, for putting segments with different units in order.</summary>
        public double SortDistance { get; set; }

        public Segment(Segment seg) : this(
            -1,
            seg.EventId,
            seg.DistanceId,
            seg.LocationId,
            seg.Occurrence,
            seg.SegmentDistance,
            seg.CumulativeDistance,
            seg.DistanceUnit,
            seg.Name,
            seg.Gps,
            seg.MapLink)
        {
            Type = seg.Type;
            ParentId = seg.ParentId;
            LoopCount = seg.LoopCount;
        }

        public Segment(
            int e,
            int d,
            int l,
            int occ,
            double dseg,
            double dcum,
            int dunit,
            string n,
            string gps,
            string ml
            ) : this(-1, e, d, l, occ, dseg, dcum, dunit, n, gps, ml) { }

        public string Name { get; set; } = n;
        public int DistanceUnit { get; set; } = dunit;
        public double SegmentDistance { get; set; } = dseg;
        public double CumulativeDistance { get; set; } = dcum;
        public int EventId { get; set; } = e;
        public int DistanceId { get; set; } = d;
        public int LocationId { get; set; } = l;
        public int Occurrence { get; set; } = occ;
        public int Identifier { get; set; } = id;
        public string Gps { get; set; } = gps;
        public string MapLink { get; set; } = ml;
        /// <summary>
        /// Normal or loop. A loop's LocationId is its start/finish reader, Occurrence is how many times that reader
        /// is crossed in one loop, SegmentDistance is the length of one loop and CumulativeDistance is where it starts: 0 for the
        /// start, or the distance of the segment before it at its reader.
        /// </summary>
        public int Type { get; set; } = Constants.Timing.SEGMENT_TYPE_NORMAL;
        /// <summary>
        /// The loop a sub-segment is part of. A sub-segment's Occurrence and CumulativeDistance count from the start of the loop.
        /// </summary>
        public int ParentId { get; set; } = Constants.Timing.SEGMENT_NO_PARENT;
        /// <summary>How many times a loop is run, at least once.</summary>
        public int LoopCount { get; set; }
        public bool IsLoop => Type == Constants.Timing.SEGMENT_TYPE_LOOP;
        public bool IsSubSegment => ParentId != Constants.Timing.SEGMENT_NO_PARENT;
        /// <summary>Which time through its loop a segment made for scoring stands for. 0 when it isn't in a loop.</summary>
        public int LoopNumber { get; set; }
        /// <summary>The crossing its loop finishes on the last time through, for a segment made for scoring. 0 when it isn't in a loop.</summary>
        public int LoopEnd { get; set; }

        /// <summary>How many meters are in one of the segment's unit. A segment without a unit is in miles.</summary>
        public double UnitMeters => Constants.Distances.Meters(DistanceUnit) is > 0 and var meters ? meters : Constants.Distances.Meters(Constants.Distances.MILES);
        public double CumulativeMeters => CumulativeDistance * UnitMeters;

        public int CompareTo(Segment? other)
        {
            if (other == null) return 1;
            if (EventId != other.EventId)
            {
                return EventId.CompareTo(other.EventId);
            }
            if (other.DistanceId != DistanceId)
            {
                return DistanceId.CompareTo(other.DistanceId);
            }
            double meters = CumulativeMeters, otherMeters = other.CumulativeMeters;
            if (Math.Abs(meters - otherMeters) > 0.01)
            {
                return meters.CompareTo(otherMeters);
            }
            // A loop comes after the segment it starts at.
            if (IsLoop != other.IsLoop)
            {
                return IsLoop.CompareTo(other.IsLoop);
            }
            return LocationId != other.LocationId ? LocationId.CompareTo(other.LocationId) : Occurrence.CompareTo(other.Occurrence);
        }

        public bool Equals(Segment? other)
        {
            if (other == null) return false;
            return EventId == other.EventId &&
                DistanceId == other.DistanceId &&
                LocationId == other.LocationId &&
                Occurrence == other.Occurrence &&
                Type == other.Type &&
                ParentId == other.ParentId;
        }

        /// <summary>A copy, id included, that can be changed without changing this one.</summary>
        public Segment Clone() => (Segment)MemberwiseClone();

        public void CopyFrom(Segment other)
        {
            EventId = other.EventId;
            DistanceId = other.DistanceId;
            LocationId = other.LocationId;
            Occurrence = other.Occurrence;
            Name = other.Name;
            SegmentDistance = other.SegmentDistance;
            CumulativeDistance = other.CumulativeDistance;
            DistanceUnit = other.DistanceUnit;
            Gps = other.Gps;
            MapLink = other.MapLink;
            Type = other.Type;
            ParentId = other.ParentId;
            LoopCount = other.LoopCount;
        }
    }
}

