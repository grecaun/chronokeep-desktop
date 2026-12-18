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
    public class AgeGroup(
        int groupId,
        int eventId,
        int distanceId,
        int startAge,
        int endAge,
        int lastGroup,
        string customName)
        : IEquatable<AgeGroup>, IComparable<AgeGroup>
    {
        private int lastGroup = lastGroup;

        public AgeGroup(
            int eventId,
            int distanceId,
            int startAge,
            int endAge,
            string customName = ""
            ) : this(
                -1,
                eventId,
                distanceId,
                startAge,
                endAge,
                Constants.Timing.AGEGROUPS_LASTGROUP_FALSE,
                customName
                ) { }

        public int EventId { get; set; } = eventId;
        public int DistanceId { get; set; } = distanceId;
        public int StartAge { get; set; } = startAge;
        public int EndAge { get; set; } = endAge;
        public int GroupId { get; set; } = groupId;

        public bool LastGroup
        {
            get => lastGroup == Constants.Timing.AGEGROUPS_LASTGROUP_TRUE;
            set => lastGroup = value ? Constants.Timing.AGEGROUPS_LASTGROUP_TRUE : Constants.Timing.AGEGROUPS_LASTGROUP_FALSE;
        }
        private string Name => LastGroup ? $"Over {StartAge}" : $"{StartAge}-{EndAge}";

        /// <summary>
        /// Whether people older than its end age are in it, since it's called "Over" its start age. People who don't fit
        /// any other way aren't put in an age group.
        /// </summary>
        public bool TakesOlder => LastGroup || EndAge >= 99;

        /// <summary>The oldest group if someone this age is too old for every group and it takes them, or null.</summary>
        public static AgeGroup? TooOldFor(AgeGroup? oldest, int age) => oldest is { TakesOlder: true } && age > oldest.EndAge ? oldest : null;
        public string CustomName { get; set; } = customName;

        public string PrettyName()
        {
            if (CustomName.Length > 0)
            {
                return CustomName;
            }
            if (StartAge < 1 && EndAge > 0)
            {
                return $"Under {EndAge + 1}";
            }
            return EndAge >= 99 ? $"Over {StartAge}" : Name;
        }

        /// <summary>A copy that can be changed without changing this one.</summary>
        public AgeGroup Clone() => (AgeGroup)MemberwiseClone();

        public int CompareTo(AgeGroup? other)
        {
            if (other == null) return 1;
            if (EventId != other.EventId)
            {
                return EventId.CompareTo(other.EventId);
            }
            return DistanceId != other.DistanceId ? DistanceId.CompareTo(other.DistanceId) : StartAge.CompareTo(other.StartAge);
        }

        public bool Equals(AgeGroup? that)
        {
            if (that == null) return false;
            return EventId == that.EventId && DistanceId == that.DistanceId && StartAge == that.StartAge && EndAge == that.EndAge;
        }
    }
}

