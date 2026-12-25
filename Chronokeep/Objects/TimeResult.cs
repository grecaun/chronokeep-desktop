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
using Chronokeep.Timing;
using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using Chronokeep.Constants;
using Twilio.Rest.Api.V2010.Account;
using Twilio.Types;

namespace Chronokeep.Objects
{
    public partial class TimeResult : IEquatable<TimeResult>
    {
        private int uploaded;
        private string ageGroupName = "";

        private DateTime systemTime;
        private Event? theEvent;

        [GeneratedRegex(@"(\d+):(\d{2}):(\d{2})\.(\d{3})")]
        private static partial Regex TimeRegex();

        // database constructor
        public TimeResult(
            int eventId,
            int eventspecificId,
            int locationId,
            int segmentId,
            string time,
            int occurrence,
            string first,
            string last,
            string distance,
            string bib,
            int readId,
            string unknownId,
            long systemTimeSec,
            int systemTimeMill,
            string chipTime,
            int place,
            int agePlace,
            int genderPlace,
            string gender,
            int status,
            string split,
            int ageGroupId,
            string ageGroupName,
            int uploaded,
            string birthday,
            int type,
            string linkedDistanceName,
            string chip,
            bool anonymous,
            string participantId,
            Dictionary<int, TimingLocation> locations,
            Dictionary<int, Segment> segments,
            Dictionary<string, Distance> distances,
            Event theEvent,
            string division,
            int divisionPlace,
            int loop = 0
            )
        {
            EventIdentifier = eventId;
            EventSpecificId = eventspecificId;
            LocationId = locationId;
            SegmentId = segmentId;
            Time = time;
            Occurrence = occurrence;
            RealDistanceName = distance;
            LinkedDistanceName = linkedDistanceName;
            Loop = loop;
            SetFinalValues(locations, segments, distances, theEvent);
            First = first;
            Last = last;
            RealDistanceName = distance;
            Bib = bib;
            UnknownId = unknownId;
            ReadId = readId;
            systemTime = Constants.Timing.RfidEpochToDate(systemTimeSec).AddMilliseconds(systemTimeMill);
            ChipTime = chipTime;
            Place = place;
            AgePlace = agePlace;
            GenderPlace = genderPlace;
            Gender = gender;
            AgeGroupId = ageGroupId;
            this.ageGroupName = ageGroupName;
            Match chipTimeMatch = TimeRegex().Match(chipTime);
            ChipSeconds = 0;
            ChipMilliseconds = 0;
            if (chipTimeMatch.Success)
            {
                ChipSeconds = Convert.ToInt64(chipTimeMatch.Groups[1].Value) * 3600
                   + Convert.ToInt64(chipTimeMatch.Groups[2].Value) * 60
                   + Convert.ToInt64(chipTimeMatch.Groups[3].Value);
                ChipMilliseconds = Convert.ToInt32(chipTimeMatch.Groups[4].Value);
            }
            Match timeMatch = TimeRegex().Match(time);
            Seconds = 0;
            Milliseconds = 0;
            if (timeMatch.Success)
            {
                Seconds = Convert.ToInt64(timeMatch.Groups[1].Value) * 3600
                   + Convert.ToInt64(timeMatch.Groups[2].Value) * 60
                   + Convert.ToInt64(timeMatch.Groups[3].Value);
                Milliseconds = Convert.ToInt32(timeMatch.Groups[4].Value);
            }
            Status = status;
            LapTime = split;
            this.uploaded = uploaded;
            Birthday = birthday;
            Type = type;
            LinkedDistanceName = linkedDistanceName;
            Chip = chip;
            Anonymous = anonymous;
            ParticipantId = participantId;
            this.theEvent = theEvent;
            Division = division;
            DivisionPlace = divisionPlace;
        }

        // Used by routines to add new results to the database.
        public TimeResult(
            int eventId,
            int readId,
            int eventspecificId,
            int locationId,
            int segmentId,
            int occurrence,
            long seconds,
            int milliseconds,
            string unknownId,
            long chipSeconds,
            int chipMilliseconds,
            DateTime systemTime,
            string bib,
            int status,
            string division
            )
        {
            EventIdentifier = eventId;
            ReadId = readId;
            EventSpecificId = eventspecificId;
            LocationId = locationId;
            SegmentId = segmentId;
            Occurrence = occurrence;
            Time = Constants.Timing.TIMERESULT_STATUS_DNF == status ? "DNF" : Constants.Timing.TIMERESULT_STATUS_DNS == status ? "DNS" : Constants.Timing.ToTime(seconds, milliseconds);
            UnknownId = unknownId;
            ChipTime = Constants.Timing.TIMERESULT_STATUS_DNF == status ? "DNF" : Constants.Timing.TIMERESULT_STATUS_DNS == status ? "DNS" : Constants.Timing.ToTime(chipSeconds, chipMilliseconds);
            this.systemTime = systemTime;
            Bib = bib;
            Place = Constants.Timing.TIMERESULT_DUMMYPLACE;
            AgePlace = Constants.Timing.TIMERESULT_DUMMYPLACE;
            GenderPlace = Constants.Timing.TIMERESULT_DUMMYPLACE;
            DivisionPlace = Constants.Timing.TIMERESULT_DUMMYPLACE;
            Status = status;
            LapTime = "";
            Seconds = seconds;
            Milliseconds = milliseconds;
            ChipSeconds = chipSeconds;
            ChipMilliseconds = chipMilliseconds;
            Division = division;
        }

        public int EventSpecificId { get; set; }
        public int LocationId { get; set; }
        public int EventIdentifier { get; set; }
        public int SegmentId { get; set; }
        public int Occurrence { get; set; }
        /// <summary>
        /// The lap or loop the result is from: in a time based race the lap a crossing is in, and for a point inside a loop
        /// segment, the time through the loop. 0 when it isn't in one, or for results saved before loops were kept.
        /// </summary>
        public int Loop { get; set; }
        /// <summary>The lap of a time based result. Results saved before loops were kept were one crossing per lap.</summary>
        public int Lap => Loop > 0 ? Loop : Occurrence;
        public string Time { get; set; }
        public string LocationName { get; set; } = "";
        public string SegmentName { get; set; } = "";
        private string distanceCompleted = "";
        private double metersCompleted;
        /// <summary>
        /// How far into the race the result is, such as 3.1 Miles. Blank at the start, for DNF and DNS, and where the distance isn't known.
        /// It's worked out with the final values rather than each time it's shown.
        /// </summary>
        public string DistanceCompleted => IsDnf() || IsDns() ? "" : distanceCompleted;
        /// <summary>The same in meters, or 0 where that's blank.</summary>
        public double MetersCompleted => IsDnf() || IsDns() ? 0 : metersCompleted;
        public string First { get; private set; } = "";
        public string Last { get; private set; } = "";
        public string ParticipantName => $"{First} {Last}".Trim();
        public string PrettyParticipantName => Anonymous ? $"Bib {Bib}" : $"{First} {Last}".Trim();
        public string DistanceName => LinkedDistanceName == "" ? RealDistanceName : LinkedDistanceName;
        internal string LinkedDistanceName { get; set; } = "";
        public string RealDistanceName { get; internal set; } = "";
        public string Bib { get; set; }
        public int AgeGroupId { get; private set; }
        public string UnknownId { get; set; }
        public int ReadId { get; set; }
        public int Place { get; set; }
        public string PlaceStr => theEvent is { DisplayPlacements: true } ? Place < 1 ? "" : Place.ToString() : "";
        public string PrettyPlaceStr =>
            Type == Constants.Timing.DISTANCE_TYPE_EARLY && Place > 0 ? $"{Place}e" :
            Type == Constants.Timing.DISTANCE_TYPE_UNOFFICIAL && Place > 0 ? $"{Place}u" :
            Type == Constants.Timing.DISTANCE_TYPE_DROP && Place > 0 ? $"{Place}d" :
            Type == Constants.Timing.DISTANCE_TYPE_LATE && Place > 0 ? $"{Place}l" :
            Finish && Place > 0 ? Place.ToString() : "";
        public int AgePlace { get; set; }
        public string AgePlaceStr => theEvent is { DisplayPlacements: true } ? AgePlace < 1 ? "" : AgePlace.ToString() : "";
        public int GenderPlace { get; set; }
        public string GenderPlaceStr => theEvent is { DisplayPlacements: true } ? GenderPlace < 1 ? "" : GenderPlace.ToString() : "";
        public string Division { get; set; }
        public int DivisionPlace { get; set; }
        public string DivisionPlaceStr => theEvent is { DisplayPlacements: true } ? DivisionPlace < 1 ? "" : DivisionPlace.ToString() : "";
        public int Type { get; private set; }
        public string Identifier => UnknownId;
        public string PrettyType => PrettyTypeStr();
        public string PrettyGender => ShortGender(Gender);

        /// <summary>
        /// The short code shown for a gender: M (man or male), W (woman), F (female) or X (non-binary), nothing
        /// when it isn't specified, and otherwise its first two letters.
        /// </summary>
        public static string ShortGender(string? gender) => gender switch
        {
            null => "",
            "Man" or "Male" => "M",
            "Woman" => "W",
            "Non-Binary" => "X",
            "Female" => "F",
            "Not Specified" => "",
            _ when gender.Equals("ns", StringComparison.OrdinalIgnoreCase) => "",
            _ => gender.Length <= 2 ? gender : gender[..2],
        };

        private string PrettyTypeStr()
        {
            string output = Type switch
            {
                Constants.Timing.DISTANCE_TYPE_EARLY => "E",
                Constants.Timing.DISTANCE_TYPE_UNOFFICIAL => "U",
                Constants.Timing.DISTANCE_TYPE_LATE => "L",
                Constants.Timing.DISTANCE_TYPE_VIRTUAL => "V",
                Constants.Timing.DISTANCE_TYPE_DROP => "D",
                Constants.Timing.DISTANCE_TYPE_NOT_RANKED => "N",
                _ => ""
            };
            return Anonymous ? $"A{output}" : output;
        }

        public DateTime SystemTime { get => systemTime; set => systemTime = value; }

        public string SysTime => systemTime.ToString("MMM dd HH:mm:ss.fff");
        public string ChipLapTime => theEvent != null && Constants.Timing.EVENT_TYPE_TIME == ScoringType ? LapTime : ChipTime;

        /// <summary>
        /// How the result is scored (an EVENT_TYPE value). It's the event's type, unless the event is mixed, where it's
        /// the type of the person's distance.
        /// </summary>
        // The status of whoever the result is for.
        internal int PersonStatus { get; set; } = Constants.Timing.EVENTSPECIFIC_UNKNOWN;
        /// <summary>
        /// Whether they were marked finished in a time based race with a DNF entry. That isn't a result here, since they keep
        /// their laps and place, but they aren't running anymore.
        /// </summary>
        public bool Done => Constants.Timing.EVENT_TYPE_TIME == ScoringType && Constants.Timing.EVENTSPECIFIC_FINISHED == PersonStatus;
        public int ScoringType { get; private set; } = Constants.Timing.EVENT_TYPE_DISTANCE;

        private static int ScoringTypeFor(Event theEvent, string distance, string linkedDistanceName, Dictionary<string, Distance> distances)
            => theEvent.ScoringType(distances.GetValueOrDefault(linkedDistanceName.Length > 0 ? linkedDistanceName : distance));
        public string ChipTime { get; set; }
        public string ChipTimeNoMilliseconds => ChipTime.Split('.').Length > 0 ? ChipTime.Split('.')[0] : ChipTime;
        public string Gender { get; private set; } = "";
        public string AgeGroupName { get => PrettyAgeGroupName(); set => ageGroupName = value; }
        public int Status { get; set; }
        public string LapTime { get; set; }
        public long ChipSeconds { get; set; }
        public int ChipMilliseconds { get; set; }
        public long Seconds { get; set; }
        public int Milliseconds { get; set; }
        public int Uploaded { get => uploaded; set => uploaded = value == Constants.Timing.TIMERESULT_UPLOADED_FALSE ? Constants.Timing.TIMERESULT_UPLOADED_FALSE : Constants.Timing.TIMERESULT_UPLOADED_TRUE; }
        private string Birthday { get; set; } = "";
        public string Chip { get; private set; } = "";
        public bool Anonymous { get; private set; }
        public string AgeGenderString => theEvent != null ? $"{Age(theEvent.Date)} {PrettyGender}" : $"? {PrettyGender}";
        public bool Finish => SegmentId == Constants.Timing.SEGMENT_FINISH;
        public string ParticipantId { get; private set; } = "";

        public string PrettyAgeGroupName()
        {
            string[] agSplit = ageGroupName.Split('-');
            if (agSplit.Length <= 1 || agSplit[0] != "0") return ageGroupName;
            if (int.TryParse(agSplit[1], out int topAge) && topAge > 0)
            {
                return $"Under {topAge + 1}";
            }
            return topAge >= 99 ? $"Over {agSplit[0]}" : ageGroupName;
        }

        public static string BibToIdentifier(string iBib)
        {
            return $"Bib:{iBib}";
        }
        public static string ChipToIdentifier(string iChip)
        {
            return $"Chip:{iChip}";
        }

        /// <summary>
        /// The participant was removed in the registration system. Their results still show locally
        /// (tinted on the results page) but are never uploaded.
        /// </summary>
        public bool Removed { get; set; }
        /// <summary>Why the registration system removed the participant, when <see cref="Removed"/>.</summary>
        public string RemovedReason { get; set; } = "";
        /// <summary>The results page tooltip for a removed participant's row; null for everyone else.</summary>
        public string? RemovedTip => Removed ? $"Removed in Runsignup: {RemovedReason}" : null;

        public void SetParticipant(Participant p)
        {
            Removed = p.EventSpecific.IsRemoved;
            RemovedReason = p.RemovedReason;
            ParticipantId = p.Identifier.ToString();
            Anonymous = p.Anonymous;
            RealDistanceName = p.EventSpecific.DistanceName;
            Gender = p.Gender;
            First = p.FirstName;
            Last = p.LastName;
            AgeGroupId = p.EventSpecific.AgeGroupId;
            ageGroupName = p.EventSpecific.AgeGroupName;
            Birthday = p.Birthdate;
            Division = p.EventSpecific.Division;
            PersonStatus = p.Status;
        }

        public void SetBlankParticipant()
        {
            Removed = false;
            RemovedReason = "";
            ParticipantId = "";
            Anonymous = false;
            RealDistanceName = "";
            Gender = "";
            First = "";
            Last = "";
            AgeGroupId = -1;
            ageGroupName = "";
            Birthday = "";
            Division = "";
            LinkedDistanceName = "";
            PersonStatus = Constants.Timing.EVENTSPECIFIC_UNKNOWN;
        }

        public void SetLinkedDistanceName(string linkedDistanceName)
        {
            LinkedDistanceName = linkedDistanceName;
        }

        public void SetResultType(int type)
        {
            Type = type;
        }

        public void SetChipRead(
            string chip,
            string bib,
            long systemTimeSec,
            int systemTimeMill
            )
        {
            Chip = chip;
            Bib = bib;
            systemTime = Constants.Timing.RfidEpochToDate(systemTimeSec).AddMilliseconds(systemTimeMill);
        }

        public void SetFinalValues(
            Dictionary<int, TimingLocation> locations,
            Dictionary<int, Segment> segments,
            Dictionary<string, Distance> distances,
            Event iEvent
            )
        {
            LocationName = locations.TryGetValue(LocationId, out TimingLocation? loc) ? loc.Name : "Unknown";
            // Set once it's worked out, since pages and uploads can read it while results are brought up to date.
            string name;
            switch (SegmentId)
            {
                case Constants.Timing.SEGMENT_FINISH:
                    name = "Finish ";
                    break;
                case Constants.Timing.SEGMENT_START:
                    name = "Start ";
                    break;
                default:
                {
                    name = segments.TryGetValue(SegmentId, out Segment? seg) ? $"{seg.Name} " : "";
                    break;
                }
            }
            ScoringType = ScoringTypeFor(iEvent, RealDistanceName, LinkedDistanceName, distances);
            Distance? lapDistance = LinkedDistanceName.Length > 0 && distances.TryGetValue(LinkedDistanceName, out Distance? linkedDist) && linkedDist.DistanceValue > 0
                ? linkedDist
                : RealDistanceName.Length > 0 && distances.TryGetValue(RealDistanceName, out Distance? oDist) && oDist.DistanceValue > 0
                    ? oDist
                    : null;
            switch (ScoringType)
            {
                case Constants.Timing.EVENT_TYPE_TIME when Constants.Timing.SEGMENT_FINISH == SegmentId:
                {
                    name = lapDistance != null
                        ? string.Format("{1:0.##} {2} - Lap {0}", Lap, lapDistance.DistanceValue * Lap, Distances.DistanceString(lapDistance.DistanceUnit))
                        : $"Lap {Lap}";
                    break;
                }
                case Constants.Timing.EVENT_TYPE_TIME:
                {
                    if (Constants.Timing.SEGMENT_START != SegmentId)
                    {
                        // A point inside a lap is the laps before it plus how far into the lap it is.
                        if (LinkedDistanceName.Length > 0
                            && segments.TryGetValue(SegmentId, out Segment? oSeg)
                            && oSeg is { CumulativeDistance: > 0, IsSubSegment: false })
                        {
                            double into = lapDistance != null && lapDistance.DistanceUnit == oSeg.DistanceUnit && oSeg.CumulativeDistance < lapDistance.DistanceValue
                                ? (Lap - 1) * lapDistance.DistanceValue + oSeg.CumulativeDistance
                                : oSeg.CumulativeDistance * Lap;
                            name = $"{into:0.##} {Distances.DistanceString(oSeg.DistanceUnit)} - {name}{Lap}";
                        }
                        else
                        {
                            name = $"{name.Trim()} {Lap}";
                        }
                    }

                    break;
                }
                case Constants.Timing.EVENT_TYPE_BACKYARD_ULTRA:
                {
                    int hour = (Occurrence / 2) + 1;
                    name = SegmentId switch
                    {
                        Constants.Timing.SEGMENT_FINISH when lapDistance != null => string.Format(
                            "{1:0.##} {2} - Hour {0}", hour, lapDistance.DistanceValue * hour,
                            Distances.DistanceString(lapDistance.DistanceUnit)),
                        Constants.Timing.SEGMENT_FINISH => $"Hour {hour}",
                        Constants.Timing.SEGMENT_START => $"Start {hour}",
                        // Points on the course are named for the hour they're in.
                        _ when Loop > 0 => $"{name.Trim()} {Loop}",
                        _ => name
                    };

                    break;
                }
                default:
                {
                    // Points inside a loop are named for the time through the loop they're from.
                    if (Loop > 0 && Constants.Timing.SEGMENT_FINISH != SegmentId && Constants.Timing.SEGMENT_START != SegmentId)
                    {
                        name = segments.TryGetValue(SegmentId, out Segment? looped)
                            ? CourseLayout.NameOf(name, looped, Loop, Occurrence + ((looped.LoopCount - Loop) * looped.Occurrence),
                                distances.GetValueOrDefault(LinkedDistanceName.Length > 0 ? LinkedDistanceName : RealDistanceName), ScoringType)
                            : $"{name.Trim()} {Loop}";
                    }
                    break;
                }
            }
            SegmentName = name.Trim();
            distanceCompleted = FindDistanceCompleted(segments, lapDistance);
            theEvent = iEvent;
        }

        private string FindDistanceCompleted(Dictionary<int, Segment> segments, Distance? distance)
        {
            // How many times the whole distance was covered before this one: laps, or hours of a backyard ultra.
            int before = ScoringType switch
            {
                Constants.Timing.EVENT_TYPE_TIME => Lap - 1,
                Constants.Timing.EVENT_TYPE_BACKYARD_ULTRA => Constants.Timing.SEGMENT_FINISH == SegmentId ? Occurrence / 2 : Loop - 1,
                _ => 0,
            };
            double covered = 0;
            int unit = Constants.Distances.UNKNOWN;
            if (Constants.Timing.SEGMENT_FINISH == SegmentId)
            {
                covered = (before + 1) * (distance?.DistanceValue ?? 0);
                unit = distance?.DistanceUnit ?? unit;
            }
            else if (before >= 0 && segments.TryGetValue(SegmentId, out Segment? segment))
            {
                unit = segment.DistanceUnit;
                if (Constants.Timing.EVENT_TYPE_DISTANCE == ScoringType && (segment.IsLoop || segment.IsSubSegment))
                {
                    Segment? loop = segment.IsLoop ? segment : segments.GetValueOrDefault(segment.ParentId);
                    if (Loop > 0 && loop is { SegmentDistance: > 0 })
                    {
                        // Points inside a loop are in the loop's unit, the same as when the course is laid out for scoring.
                        unit = loop.DistanceUnit;
                        covered = loop.CumulativeDistance + ((Loop - 1) * loop.SegmentDistance)
                            + (segment.IsLoop ? loop.SegmentDistance : segment.CumulativeDistance);
                    }
                }
                else if (before == 0)
                {
                    covered = segment.CumulativeDistance;
                }
                else if (segment.CumulativeDistance > 0 && distance != null)
                {
                    // The segment can be in another unit than the distance.
                    double lap = distance.DistanceUnit == unit ? distance.DistanceValue
                        : Distances.Meters(unit) > 0 ? distance.DistanceValue * Distances.Meters(distance.DistanceUnit) / Distances.Meters(unit)
                        : 0;
                    covered = lap > 0 ? (before * lap) + segment.CumulativeDistance : 0;
                }
            }
            metersCompleted = covered > 0 ? covered * Constants.Distances.Meters(unit) : 0;
            return covered > 0 ? $"{covered:0.##} {Distances.DistanceString(unit)}".Trim() : "";
        }

        public int Age(string eventDate)
        {
            if (Birthday.Length < 1)
            {
                return -1;
            }
            // Both dates read the same on every computer (see EventDates and Birthdates).
            if (!EventDates.TryParse(eventDate, out DateTime eventDateTime) || !Birthdates.TryParse(Birthday, out DateTime myDateTime))
            {
                return -1;
            }
            int numYears = eventDateTime.Year - myDateTime.Year;
            if (eventDateTime.Month < myDateTime.Month || eventDateTime.Month == myDateTime.Month && eventDateTime.Day < myDateTime.Day)
            {
                numYears--;
            }
            return numYears < 0 ? -1 : numYears;
        }

        /// <summary>Their age on the day of the event, or blank when it isn't known.</summary>
        public string AgeStr(string eventDate)
        {
            int age = Age(eventDate);
            return age < 0 ? "" : age.ToString();
        }

        public bool IsUploaded()
        {
            return uploaded != Constants.Timing.TIMERESULT_UPLOADED_FALSE;
        }

        public bool IsDnf()
        {
            return Status == Constants.Timing.TIMERESULT_STATUS_DNF;
        }

        public bool IsDns()
        {
            return Constants.Timing.TIMERESULT_STATUS_DNS == Status;
        }

        /// <summary>
        /// Takes away every place the result may have had.
        /// </summary>
        public void ClearPlaces()
        {
            Place = Constants.Timing.TIMERESULT_DUMMYPLACE;
            AgePlace = Constants.Timing.TIMERESULT_DUMMYPLACE;
            GenderPlace = Constants.Timing.TIMERESULT_DUMMYPLACE;
            DivisionPlace = Constants.Timing.TIMERESULT_DUMMYPLACE;
        }

        public static int CompareByGunTime(TimeResult one, TimeResult two)
        {
            return one.Seconds == two.Seconds ? one.Milliseconds.CompareTo(two.Milliseconds) : one.Seconds.CompareTo(two.Seconds);
        }

        public static int CompareByNetTime(TimeResult one, TimeResult two)
        {
            return one.ChipSeconds == two.ChipSeconds ? one.ChipMilliseconds.CompareTo(two.ChipMilliseconds) : one.ChipSeconds.CompareTo(two.ChipSeconds);
        }

        public static int CompareByAgeGroup(TimeResult one, TimeResult two)
        {
            if (!one.DistanceName.Equals(two.DistanceName)) return string.Compare(one.DistanceName, two.DistanceName, StringComparison.Ordinal);
            if (one.AgeGroupId != two.AgeGroupId) return one.AgeGroupId.CompareTo(two.AgeGroupId);
            if (!one.Gender.Equals(two.Gender)) return string.Compare(one.Gender, two.Gender, StringComparison.Ordinal);
            return one.Occurrence.Equals(two.Occurrence) ? one.Place.CompareTo(two.Place) : one.Occurrence.CompareTo(two.Occurrence);
        }

        public static int CompareByGender(TimeResult one, TimeResult two)
        {
            if (!one.DistanceName.Equals(two.DistanceName)) return string.Compare(one.DistanceName, two.DistanceName, StringComparison.Ordinal);
            return one.Gender.Equals(two.Gender) ? one.systemTime.CompareTo(two.systemTime) : string.Compare(one.Gender, two.Gender, StringComparison.Ordinal);
        }

        public static int CompareBySystemTime(TimeResult one, TimeResult two)
        {
            return one.systemTime.CompareTo(two.systemTime);
        }

        public static int CompareByBib(TimeResult one, TimeResult two)
        {
            if (one.Bib == two.Bib)
            {
                return one.systemTime.CompareTo(two.systemTime);
            }
            return Bibs.Compare(one.Bib, two.Bib);
        }

        public static int CompareByDistance(TimeResult one, TimeResult two)
        {
            return one.DistanceName.Equals(two.DistanceName) ? one.systemTime.CompareTo(two.systemTime) : string.Compare(one.DistanceName, two.DistanceName, StringComparison.Ordinal);
        }

        public int CompareChip(TimeResult other)
        {
            return ChipSeconds == other.ChipSeconds ? ChipMilliseconds.CompareTo(other.ChipMilliseconds) : ChipSeconds.CompareTo(other.ChipSeconds);
        }

        public int CompareClock(TimeResult other)
        {
            return Seconds == other.Seconds ? Milliseconds.CompareTo(other.Milliseconds) : Seconds.CompareTo(other.Seconds);
        }

        public static int CompareByDistanceChip(TimeResult one, TimeResult two)
        {
            if (!one.DistanceName.Equals(two.DistanceName)) return string.Compare(one.DistanceName, two.DistanceName, StringComparison.Ordinal);
            return one.ChipSeconds == two.ChipSeconds ? one.ChipMilliseconds.CompareTo(two.ChipMilliseconds) : one.ChipSeconds.CompareTo(two.ChipSeconds);
        }

        public static int CompareByDistancePlace(TimeResult one, TimeResult two)
        {
            if (!one.DistanceName.Equals(two.DistanceName)) return string.Compare(one.DistanceName, two.DistanceName, StringComparison.Ordinal);
            if (one.Occurrence != two.Occurrence)
            {
                return two.Occurrence.CompareTo(one.Occurrence);
            }
            if (one.Status == Constants.Timing.TIMERESULT_STATUS_DNF && two.Status != Constants.Timing.TIMERESULT_STATUS_DNF)
            {
                return 1;
            }
            if (one.Status != Constants.Timing.TIMERESULT_STATUS_DNF && two.Status == Constants.Timing.TIMERESULT_STATUS_DNF)
            {
                return -1;
            }
            return one.Place == two.Place ? one.SystemTime.CompareTo(two.SystemTime) : one.Place.CompareTo(two.Place);
        }

        public static int CompareByDistanceGenderPlace(TimeResult one, TimeResult two)
        {
            return one.DistanceName.Equals(two.DistanceName) ? one.GenderPlace.CompareTo(two.GenderPlace) : string.Compare(one.DistanceName, two.DistanceName, StringComparison.Ordinal);
        }

        public static int CompareByDistanceAgeGroupPlace(TimeResult one, TimeResult two)
        {
            return one.DistanceName.Equals(two.DistanceName) ? one.AgePlace.CompareTo(two.AgePlace) : string.Compare(one.DistanceName, two.DistanceName, StringComparison.Ordinal);
        }

        public static int CompareByOccurrence(TimeResult one, TimeResult two)
        {
            if (!one.Occurrence.Equals(two.Occurrence)) return one.Occurrence.CompareTo(two.Occurrence);
            return one.Seconds == two.Seconds ? one.Milliseconds.CompareTo(two.Milliseconds) : one.Seconds.CompareTo(two.Seconds);
        }

        public static int CompareForBackyardElapsed(TimeResult one, TimeResult two)
        {
            if (!one.Occurrence.Equals(two.Occurrence)) return two.Occurrence.CompareTo(one.Occurrence);
            return one.Seconds == two.Seconds ? one.Milliseconds.CompareTo(two.Milliseconds) : one.Seconds.CompareTo(two.Seconds);
        }

        public static int CompareForBackyardCumulative(TimeResult one, TimeResult two)
        {
            if (!one.Occurrence.Equals(two.Occurrence)) return two.Occurrence.CompareTo(one.Occurrence);
            return one.ChipSeconds == two.ChipSeconds ? one.ChipMilliseconds.CompareTo(two.ChipMilliseconds) : one.ChipSeconds.CompareTo(two.ChipSeconds);
        }

        public static bool IsNotKnown(TimeResult one)
        {
            return one.EventSpecificId == Constants.Timing.TIMERESULT_DUMMYPERSON;
        }

        public static bool IsKnown(TimeResult one)
        {
            return one.EventSpecificId != Constants.Timing.TIMERESULT_DUMMYPERSON;
        }

        public static bool StartTimes(TimeResult one)
        {
            return one.EventSpecificId == Constants.Timing.TIMERESULT_DUMMYPERSON || one.SegmentId == Constants.Timing.SEGMENT_START;
        }

        public static bool IsNotStart(TimeResult one)
        {
            return one.SegmentId != Constants.Timing.SEGMENT_START;
        }

        public static bool IsNotFinish(TimeResult one)
        {
            return one.SegmentId != Constants.Timing.SEGMENT_FINISH;
        }

        public static bool IsNotFinishOrKnown(TimeResult one)
        {
            return one.SegmentId == Constants.Timing.SEGMENT_START
                || one.EventSpecificId != Constants.Timing.TIMERESULT_DUMMYPERSON
                || one.LocationId != Constants.Timing.LOCATION_FINISH;
        }

        public static bool IsNotStartOrKnown(TimeResult one)
        {
            return one.SegmentId != Constants.Timing.SEGMENT_START
                || one.EventSpecificId != Constants.Timing.TIMERESULT_DUMMYPERSON;
        }

        public bool IsNotMatch(string value)
        {
            return !Bib.Equals(value.Trim(), StringComparison.OrdinalIgnoreCase) &&
                !ParticipantName.Contains(value, StringComparison.OrdinalIgnoreCase);
        }

        public bool SmsCanBeSent(TimingDictionary dictionary)
        {
            if (GlobalVars.TwilioCredentials.AccountSid.Length < 1 || GlobalVars.TwilioCredentials.AuthToken.Length < 1)
            {
                return false;
            }
            if (!dictionary.ParticipantBibDictionary.TryGetValue(Bib, out Participant? part) || !part.EventSpecific.SmsEnabled)
            {
                return false;
            }
            string validPhone = GlobalVars.GetValidPhone(part.Mobile);
            if (validPhone.Length == 0)
            {
                validPhone = GlobalVars.GetValidPhone(part.Phone);
            }
            // Invalid length. +15555551234 is a valid phone
            return validPhone.Length == 12 && GlobalVars.TwilioCredentials.PhoneNumber.Length == 12;
        }

        public static SmsState SendSmsAlert(string phone, string sms)
        {
            // Texting hasn't been set up, or our own phone number isn't valid. +15555551234 is a valid phone.
            if (GlobalVars.TwilioCredentials.AccountSid.Length < 1
                || GlobalVars.TwilioCredentials.AuthToken.Length < 1
                || 12 != GlobalVars.TwilioCredentials.PhoneNumber.Length)
            {
                return SmsState.NotSetUp;
            }
            // Invalid length.
            if (12 != phone.Length)
            {
                return SmsState.Invalid;
            }
            // Verify phone number isn't in our list of banned phone numbers (i.e. they've told us to not send texts)
            // return true if it is in the banned list, otherwise try to send it, and return true if we were able to send it
            if (GlobalVars.BannedPhones.Contains(phone))
            {
                Log.D("Objects.TimeResult", "Phone number is banned.");
                return SmsState.Invalid;
            }
            try
            {
                Log.D("Objects.TimeResult", $"sms: '{sms}' phone: {phone}");
                CreateMessageOptions messageOptions = new(
                    new PhoneNumber(phone)
                    )
                {
                    From = new PhoneNumber(GlobalVars.TwilioCredentials.PhoneNumber),
                    Body = sms
                };
                MessageResource? message = MessageResource.Create(messageOptions);
                if (message.ErrorMessage != null)
                {
                    return SmsState.AddToBanned;
                }
            }
            catch
            {
                return SmsState.NetworkError;
            }
            return SmsState.Success;
        }

        public bool Equals(TimeResult? other)
        {
            return other != null && EventSpecificId == other.EventSpecificId
                && LocationId == other.LocationId
                && SegmentId == other.SegmentId
                && Occurrence == other.Occurrence
                // Chips and bibs that aren't anybody's all share the same person, so this tells them apart.
                && UnknownId == other.UnknownId;
        }

        public void UpdateEvent(Event newEvent)
        {
            theEvent = newEvent;
        }

        public enum SmsState
        {
            None = 0,
            Success,
            AddToBanned,
            Invalid,
            NetworkError,
            // Texting isn't set up, so the message should be tried again once it is.
            NotSetUp
        }
    }
}

