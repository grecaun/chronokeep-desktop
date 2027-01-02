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
using Chronokeep.Constants;

namespace Chronokeep.Objects
{
    public class Distance : IEquatable<Distance>, IComparable<Distance>
    {
        public Distance(string name, int eventIdentifier)
        {
            Name = name;
            EventIdentifier = eventIdentifier;
        }

        public Distance(string name, int eventIdentifier, int linkedIdentifier, int type, int ranking, int wave, int startOffsetSeconds, int startOffsetMilliseconds)
        {
            Name = name;
            EventIdentifier = eventIdentifier;
            LinkedDistance = linkedIdentifier;
            Type = type;
            Ranking = ranking;
            Wave = wave;
            StartOffsetSeconds = startOffsetSeconds;
            StartOffsetMilliseconds = startOffsetMilliseconds;
            Upload = false;
        }

        public Distance(int identifier, string name, int eventIdentifier,
            double distance, int distanceUnit, int finishLocation, int finishOccurrence,
            int startLocation, int startWithin, int wave, int startOffsetSeconds, int startOffsetMilliseconds,
            int endseconds, int linkedDistance, int type, int ranking, bool upload, string certification,
            int scoringType = Constants.Timing.EVENT_TYPE_DISTANCE)
        {
            Identifier = identifier;
            Name = name;
            EventIdentifier = eventIdentifier;
            DistanceValue = distance;
            DistanceUnit = distanceUnit;
            FinishLocation = finishLocation;
            FinishOccurrence = finishOccurrence;
            StartLocation = startLocation;
            StartWithin = startWithin;
            Wave = wave;
            StartOffsetSeconds = startOffsetSeconds;
            StartOffsetMilliseconds = startOffsetMilliseconds;
            EndSeconds = endseconds;
            LinkedDistance = linkedDistance;
            Type = type;
            Ranking = ranking;
            Upload = upload;
            Certification = certification;
            ScoringType = scoringType;
        }

        /// <summary>
        /// Whether a linked distance scored this way can be this type. People in time based distances all have the same amount of
        /// time, so there aren't early or late starts.
        /// </summary>
        public static bool AllowsType(int scoringType, int type) => Constants.Timing.EVENT_TYPE_TIME != scoringType
            || type is not (Constants.Timing.DISTANCE_TYPE_EARLY or Constants.Timing.DISTANCE_TYPE_LATE);

        public int Identifier { get; set; }
        public string Name { get; set; }
        public int EventIdentifier { get; set; }
        public double DistanceValue { get; set; }
        public int DistanceUnit { get; set; } = Distances.MILES;
        public int FinishLocation { get; set; } = Constants.Timing.LOCATION_FINISH;
        public int FinishOccurrence { get; set; } = 1;
        public int StartLocation { get; set; } = Constants.Timing.LOCATION_START;
        public int StartWithin { get; set; }
        public int Wave { get; set; } = 1;
        public int StartOffsetSeconds { get; set; }
        public int StartOffsetMilliseconds { get; set; }
        public int EndSeconds { get; set; }
        public int LinkedDistance { get; set; } = Constants.Timing.DISTANCE_NO_LINKED_ID;
        public int Type { get; set; }
        public int Ranking { get; set; }
        public bool Upload { get; set; }
        public string Certification { get; set; } = "";
        /// <summary>
        /// How the distance is scored (an EVENT_TYPE value). Only used in mixed events; other events score every
        /// distance their own way. Linked distances are scored the same way as the distance they're linked to.
        /// </summary>
        public int ScoringType { get; set; } = Constants.Timing.EVENT_TYPE_DISTANCE;

        /// <summary>
        /// Winner alarms for only this distance, which work like the event's. The event's are used when both numbers are 0.
        /// </summary>
        public int OverallWinnerAlarms { get; set; }
        public int AgeGroupWinnerAlarms { get; set; }
        public bool WinnerAlarmsDoubleDip { get; set; }
        public bool HasWinnerAlarms => OverallWinnerAlarms > 0 || AgeGroupWinnerAlarms > 0;

        public int CompareTo(Distance? other)
        {
            if (other == null) return 1;
            return EventIdentifier == other.EventIdentifier ? string.Compare(Name, other.Name, StringComparison.Ordinal) : EventIdentifier.CompareTo(other.EventIdentifier);
        }

        public bool Equals(Distance? other)
        {
            if (other == null) return false;
            return EventIdentifier == other.EventIdentifier && Identifier == other.Identifier;
        }

        /// <summary>A copy that can be changed without changing this one.</summary>
        public Distance Clone() => (Distance)MemberwiseClone();

        public void Update(Distance other)
        {
            Name = other.Name;
            EventIdentifier = other.EventIdentifier;
            DistanceValue = other.DistanceValue;
            DistanceUnit = other.DistanceUnit;
            StartLocation = other.StartLocation;
            StartWithin = other.StartWithin;
            FinishLocation = other.FinishLocation;
            FinishOccurrence = other.FinishOccurrence;
            Wave = other.Wave;
            StartOffsetSeconds = other.StartOffsetSeconds;
            StartOffsetMilliseconds = other.StartOffsetMilliseconds;
            EndSeconds = other.EndSeconds;
            LinkedDistance = other.LinkedDistance;
            Type = other.Type;
            Ranking = other.Ranking;
            Upload = other.Upload;
            Certification = other.Certification;
            ScoringType = other.ScoringType;
            OverallWinnerAlarms = other.OverallWinnerAlarms;
            AgeGroupWinnerAlarms = other.AgeGroupWinnerAlarms;
            WinnerAlarmsDoubleDip = other.WinnerAlarmsDoubleDip;
        }

        public void SetWaveTime(int iWave, long seconds, int milliseconds)
        {
            Wave = iWave;
            StartOffsetSeconds = (int)seconds;
            StartOffsetMilliseconds = milliseconds;
        }
    }
}

