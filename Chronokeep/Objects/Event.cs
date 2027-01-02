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
using System;
using Chronokeep.Constants;

namespace Chronokeep.Objects
{
    public enum RankingType
    {
        Clock,
        Chip,
        Mixed
    }

    public class Event : IEquatable<Event>, IComparable<Event>
    {
        private int commonAgeGroups = 1, commonStartFinish = 1;
        private int displayPlacements = 1, divisionsEnabled, uploadSpecific, useMaleFemale = 0;

        public Event() { }

        public Event(string n, long d, string yearCode)
        {
            DateTime time = new(d);
            Date = EventDates.From(time);
            Name = n;
            YearCode = yearCode;
            StartWindow = 600;
            FinishIgnoreWithin = 600;
        }

        public Event(int id, string n, long d)
        {
            Identifier = id;
            Name = n;
            DateTime time = new(d);
            Date = EventDates.From(time);
            StartWindow = 600;
            FinishIgnoreWithin = 600;
        }

        public Event(string n, long d, int age, int start, int gun)
        {
            DateTime time = new(d);
            Date = EventDates.From(time);
            Name = n;
            commonAgeGroups = age;
            commonStartFinish = start;
            RankedBy = gun switch
            {
                0 => RankingType.Chip,
                2 => RankingType.Mixed,
                _ => RankingType.Clock
            };
            StartWindow = 600;
            FinishIgnoreWithin = 600;
        }

        public Event(int id, string n, long d, int age, int start, int gun)
        {
            Identifier = id;
            Name = n;
            DateTime time = new(d);
            Date = EventDates.From(time);
            commonAgeGroups = age;
            commonStartFinish = start;
            RankedBy = gun switch
            {
                0 => RankingType.Chip,
                2 => RankingType.Mixed,
                _ => RankingType.Clock
            };
            StartWindow = 600;
            FinishIgnoreWithin = 600;
        }

        public Event(int id, string n, string d, int age, int start,
            int gun, string yearCode, int maxOcc, int ignWith, int window,
            long startSec, int startMill, int type, int apiId,
            string apiEventId, int displayPlacements, int ageGroupsAsDivisions,
            int daysAllowed, int upSpecific, int startMaxOccurrences, bool useMaleFemale)
        {
            Identifier = id;
            Name = n;
            // Normalize also reads dates written in the computer's own format before dates had one format.
            Date = d;
            commonAgeGroups = age;
            commonStartFinish = start;
            RankedBy = gun switch
            {
                0 => RankingType.Chip,
                2 => RankingType.Mixed,
                _ => RankingType.Clock
            };
            YearCode = yearCode;
            FinishMaxOccurrences = maxOcc;
            FinishIgnoreWithin = ignWith;
            StartWindow = window;
            StartSeconds = startSec;
            StartMilliseconds = startMill;
            EventType = type;
            ApiId = apiId;
            ApiEventId = apiEventId;
            this.displayPlacements = displayPlacements;
            divisionsEnabled = ageGroupsAsDivisions;
            DaysAllowed = daysAllowed;
            uploadSpecific = upSpecific;
            StartMaxOccurrences = startMaxOccurrences;
            UseMaleFemale = useMaleFemale;
        }

        public RankingType RankedBy { get; set; } = RankingType.Clock;
        public int Identifier { get; set; }
        public string Name { get; set; } = "";
        private string date = "";
        /// <summary>The event's date, always stored as yyyy/MM/dd (see EventDates).</summary>
        public string Date { get => date; set => date = EventDates.Normalize(value); }
        /// <summary>The date for people to read, such as June 15, 2026.</summary>
        public string LongDate => EventDates.Display(Date);
        public bool CommonAgeGroups { get => commonAgeGroups != 0; set => commonAgeGroups = value ? 1 : 0; }
        public bool CommonStartFinish { get => commonStartFinish != 0; set => commonStartFinish = value ? 1 : 0; }
        public string YearCode { get; set; } = "";
        public string Year => EventDates.TryParse(Date, out DateTime date) ? date.Year.ToString() : "";
        public int StartWindow { get; set; } = -1;
        public int FinishMaxOccurrences { get; set; } = 1;
        public int FinishIgnoreWithin { get; set; }
        public long StartSeconds { get; set; } = -1;
        public int StartMaxOccurrences { get; set; } = 1;
        public int StartMilliseconds { get; set; }
        /// <summary>
        /// The time zone the race is in (see <see cref="TimeZones"/>). The start, and the times of reads, are in its local time
        /// here and saved in UTC. Use <see cref="ChangeTimeZone"/> for an event that's saved.
        /// </summary>
        public string TimeZone { get; set; } = TimeZones.UTC;
        public int EventType { get; set; } = Constants.Timing.EVENT_TYPE_DISTANCE;
        public int ApiId { get; set; } = ApiConstants.NULL_ID;
        public string ApiEventId { get; set; } = ApiConstants.NULL_EVENT_ID;
        /// <summary>The registration (Runsignup) API this event pulls participants from; separate from the results link.</summary>
        public int RegistrationApiId { get; set; } = ApiConstants.NULL_ID;
        /// <summary>The Runsignup race id. Its events are mapped to distances in registration_distances.</summary>
        public string RegistrationRaceId { get; set; } = ApiConstants.NULL_EVENT_ID;
        /// <summary>Comma list of participant fields copied into Comments, such as "q:51234,team_name".</summary>
        public string RegistrationCommentFields { get; set; } = "";
        public bool IsRegistrationLinked => RegistrationApiId != ApiConstants.NULL_ID && RegistrationRaceId.Length > 0;
        public bool DisplayPlacements { get => displayPlacements != 0; set => displayPlacements = value ? 1 : 0; }
        public bool DivisionsEnabled { get => divisionsEnabled != 0;
            private set => divisionsEnabled = value ? 1 : 0; }
        public int DaysAllowed { get; private set; } = 1;
        public bool UploadSpecific { get => uploadSpecific != 0; set => uploadSpecific = value ? 1 : 0; }
        public bool UseMaleFemale { get => useMaleFemale != 0; set => useMaleFemale = value ? 1 : 0; }

        /// <summary>
        /// How many of each gender to sound an alarm for when they finish, in each distance that doesn't have its own numbers.
        /// </summary>
        public int OverallWinnerAlarms { get; set; }
        /// <summary>How many of each age group to sound an alarm for when they finish.</summary>
        public int AgeGroupWinnerAlarms { get; set; }
        /// <summary>
        /// Whether overall winners count as their age group's winners too. Otherwise the next people in the age group do.
        /// </summary>
        public bool WinnerAlarmsDoubleDip { get; set; }

        public string EventTypeString
        {
            get
            {
                if (EventType == Constants.Timing.EVENT_TYPE_TIME)
                {
                    return "Time Based";
                }
                return EventType switch
                {
                    Constants.Timing.EVENT_TYPE_BACKYARD_ULTRA => "Backyard Ultra",
                    Constants.Timing.EVENT_TYPE_MIXED => "Mixed",
                    _ => "Distance Based"
                };
            }
        }

        public bool IsMixed => Constants.Timing.EVENT_TYPE_MIXED == EventType;

        /// <summary>The name the results website uses for a type of event or distance.</summary>
        public static string ApiType(int type) => type switch
        {
            Constants.Timing.EVENT_TYPE_TIME => ApiConstants.CHRONOKEEP_EVENT_TYPE_TIME,
            Constants.Timing.EVENT_TYPE_BACKYARD_ULTRA => ApiConstants.CHRONOKEEP_EVENT_TYPE_BACKYARD_ULTRA,
            Constants.Timing.EVENT_TYPE_MIXED => ApiConstants.CHRONOKEEP_EVENT_TYPE_MIXED,
            _ => ApiConstants.CHRONOKEEP_EVENT_TYPE_DISTANCE,
        };

        /// <summary>
        /// How a distance is scored. A mixed event scores each distance as distance based or time based, as it's set on
        /// the distance. Every other event scores all of its distances its own way.
        /// </summary>
        /// <param name="distance">The distance, or null for someone we don't know, who is scored as distance based in a mixed event.</param>
        /// <param name="find">Finds a distance by its identifier, so a linked distance is scored like the distance it's linked to.</param>
        public int ScoringType(Distance? distance, Func<int, Distance?>? find = null)
        {
            if (!IsMixed) return EventType;
            if (distance is { LinkedDistance: > 0 } && find?.Invoke(distance.LinkedDistance) is Distance linked)
            {
                distance = linked;
            }
            return distance is { ScoringType: Constants.Timing.EVENT_TYPE_TIME }
                ? Constants.Timing.EVENT_TYPE_TIME
                : Constants.Timing.EVENT_TYPE_DISTANCE;
        }

        /// <summary>
        /// Gets the distance whose start clock times are counted from. Late starts count from the start of the distance they're
        /// linked to when they're distance based, and everyone else from the start of their own.
        /// </summary>
        public Distance ClockDistance(Distance distance, Func<int, Distance?> find) =>
            Constants.Timing.DISTANCE_TYPE_LATE == distance.Type && Constants.Timing.EVENT_TYPE_DISTANCE == ScoringType(distance, find)
                ? find(distance.LinkedDistance) ?? distance
                : distance;

        /// <summary>How a result is scored. Only a mixed event scores its results different ways.</summary>
        public int ResultScoringType(TimeResult result) => IsMixed ? result.ScoringType : EventType;

        /// <summary>
        /// Whether any distance in the event can be scored this way. A mixed event can have distance and time based distances.
        /// </summary>
        public bool Scores(int scoringType) => IsMixed
            ? scoringType is Constants.Timing.EVENT_TYPE_DISTANCE or Constants.Timing.EVENT_TYPE_TIME
            : EventType == scoringType;

        /// <summary>
        /// Changes the time zone without changing when anything happened, so only how times are shown changes. It can't be changed
        /// to one where the race started on a different day than the event's date.
        /// </summary>
        /// <returns>Whether it was changed.</returns>
        public bool ChangeTimeZone(string timeZone)
        {
            if (RaceClock.StartOf(this) is DateTime start)
            {
                DateTime utc = RaceClock.ToUtc(start, this);
                DateTime local = utc + TimeZones.Find(timeZone).GetUtcOffset(utc);
                if (local.Date != start.Date)
                {
                    return false;
                }
                StartSeconds = (long)local.TimeOfDay.TotalSeconds;
            }
            TimeZone = timeZone;
            return true;
        }

        public int CompareTo(Event? other)
        {
            if (other == null) return 1;
            DateTime thisDate = EventDates.Parse(Date);
            DateTime otherDate = EventDates.Parse(other.Date);
            return thisDate.CompareTo(otherDate) * -1;
        }

        public bool Equals(Event? other)
        {
            if (other == null) return false;
            return Date == other.Date && Name == other.Name || Identifier == other.Identifier;
        }

        public void CopyFrom(Event other)
        {
            EventType = other.EventType;
            StartWindow = other.StartWindow;
            StartMaxOccurrences = other.StartMaxOccurrences;
            FinishIgnoreWithin = other.FinishIgnoreWithin;
            FinishMaxOccurrences = other.FinishMaxOccurrences;
            CommonAgeGroups = other.CommonAgeGroups;
            CommonStartFinish = other.CommonStartFinish;
            DisplayPlacements = other.DisplayPlacements;
            DivisionsEnabled = other.DivisionsEnabled;
            DaysAllowed = other.DaysAllowed;
            RankedBy = other.RankedBy;
            UseMaleFemale = other.UseMaleFemale;
            TimeZone = other.TimeZone;
            UploadSpecific = other.UploadSpecific;
            CopyWinnerAlarms(other);
        }

        private void CopyWinnerAlarms(Event other)
        {
            OverallWinnerAlarms = other.OverallWinnerAlarms;
            AgeGroupWinnerAlarms = other.AgeGroupWinnerAlarms;
            WinnerAlarmsDoubleDip = other.WinnerAlarmsDoubleDip;
        }

        public void CopyAll(Event other)
        {
            Name = other.Name;
            Date = other.Date;
            CommonAgeGroups = other.CommonAgeGroups;
            CommonStartFinish = other.CommonStartFinish;
            RankedBy = other.RankedBy;
            YearCode = other.YearCode;
            StartWindow = other.StartWindow;
            FinishMaxOccurrences = other.FinishMaxOccurrences;
            FinishIgnoreWithin = other.FinishIgnoreWithin;
            StartSeconds = other.StartSeconds;
            StartMaxOccurrences = other.StartMaxOccurrences;
            StartMilliseconds = other.StartMilliseconds;
            TimeZone = other.TimeZone;
            EventType = other.EventType;
            ApiId = other.ApiId;
            ApiEventId = other.ApiEventId;
            RegistrationApiId = other.RegistrationApiId;
            RegistrationRaceId = other.RegistrationRaceId;
            RegistrationCommentFields = other.RegistrationCommentFields;
            DisplayPlacements = other.DisplayPlacements;
            DivisionsEnabled = other.DivisionsEnabled;
            DaysAllowed = other.DaysAllowed;
            UploadSpecific = other.UploadSpecific;
            UseMaleFemale = other.UseMaleFemale;
            CopyWinnerAlarms(other);
        }
    }
}

