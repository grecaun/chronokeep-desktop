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

using Chronokeep.Objects;
using System.Collections.Generic;

namespace Chronokeep.Timing
{
    public class TimingDictionary
    {
        // Dictionaries for storing information about the race.
        public readonly Dictionary<int, TimingLocation> LocationDictionary = [];
        // (DistanceId, LocationId, Occurrence)
        public readonly Dictionary<(int, int, int), Segment> SegmentDictionary = [];
        // Participants are stored based upon BIB and EVENT SPECIFIC IDENTIFIER because we use both
        public readonly Dictionary<string, Participant> ParticipantBibDictionary = [];
        public readonly Dictionary<int, Participant> ParticipantEventSpecificDictionary = [];
        // Start times. Item at 0 should always be 00:00:00.000. Key is Distance ID
        public readonly Dictionary<int, (long Seconds, int Milliseconds)> DistanceStartDict = [];
        public readonly Dictionary<int, (long Seconds, int Milliseconds)> DistanceEndDict = [];
        public readonly Dictionary<int, Distance> DistanceDictionary = [];
        public readonly Dictionary<string, Distance> DistanceNameDictionary = [];

        // Link bibs and chip reads for adding occurrence to bib based dnf entry.
        // We changed the database to allow multiple chips per bib.
        public readonly Dictionary<string, List<string>> BibToChipDictionary = [];
        public readonly Dictionary<string, string> ChipToBibDictionary = [];

        // Linked distance dictionaries
        public readonly Dictionary<string, (Distance, int)> LinkedDistanceDictionary = [];
        public readonly Dictionary<int, int> LinkedDistanceIdentifierDictionary = [];

        // HashSet for non-linked distances.
        public readonly HashSet<Distance> MainDistances = [];
        public readonly Dictionary<int, ApiObject> Apis = [];

        // Dictionaries for keeping track of Segments by distance
        public readonly Dictionary<int, List<Segment>> DistanceSegmentOrder = [];
        public readonly Dictionary<int, Segment> SegmentByIdDictionary = [];

        // HashSet to keep track of chips & bibs of DNS entries.
        public readonly HashSet<string> DnsChips = [];
        public readonly HashSet<string> DnsBibs = [];
        public int DnsEntryCount = 0;

        // Age groups by distance, only used when each distance has its own.
        public readonly Dictionary<int, List<AgeGroup>> AgeGroups = [];

        /// <summary>
        /// Gets the age group to rank a person in. When each distance has its own age groups, people in a linked
        /// distance are ranked in the age groups of the distance it's linked to.
        /// </summary>
        /// <param name="theEvent">The event.</param>
        /// <param name="person">The person to rank.</param>
        /// <param name="mainDistance">The distance they're being ranked in.</param>
        public int GetAgeGroupId(Event theEvent, Participant person, int mainDistance)
        {
            int output = person.EventSpecific.AgeGroupId;
            if (!theEvent.CommonAgeGroups && mainDistance != person.EventSpecific.DistanceIdentifier
                && AgeGroups.TryGetValue(mainDistance, out List<AgeGroup>? groups))
            {
                int age = person.GetAge(theEvent.Date);
                AgeGroup? group = groups.Find(x => x.StartAge <= age && age <= x.EndAge);
                if (group != null)
                {
                    output = group.GroupId;
                }
            }
            return output;
        }
    }
}

