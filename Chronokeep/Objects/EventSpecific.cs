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

namespace Chronokeep.Objects
{
    public class EventSpecific
    {
        // Constructor to be used when adding to db
        public EventSpecific(
            int eid,
            int did,
            string distanceName,
            string bib,
            int ci,
            string comments,
            string owes,
            string other,
            bool anonymous,
            string apparel,
            string division
            )
        {
            EventIdentifier = eid;
            DistanceIdentifier = did;
            DistanceName = distanceName;
            Bib = bib;
            CheckedIn = ci == 0 ? 0 : 1;
            Comments = comments;
            Owes = owes;
            Other = other;
            Anonymous = anonymous;
            Apparel = apparel;
            Division = division;
            Version = Constants.Timing.EVENTSPECIFIC_DEFAULT_VERSION;
            UploadedVersion = Constants.Timing.EVENTSPECIFIC_DEFAULT_VERSION;
        }

        // Constructor the database uses
        public EventSpecific(
            int id,
            int eid,
            int did,
            string distanceName,
            string bib,
            int ci,
            string comments,
            string owes,
            string other,
            int status,
            string ageGroupName,
            int ageGroupId,
            bool anonymous,
            string apparel,
            string division,
            int version,
            int uploadedVersion
            )
        {
            Identifier = id;
            EventIdentifier = eid;
            DistanceIdentifier = did;
            DistanceName = distanceName;
            Bib = bib;
            CheckedIn = ci != 0 ? 1 : 0;
            Owes = owes;
            Other = other;
            Comments = comments;
            Status = status;
            AgeGroupName = ageGroupName;
            AgeGroupId = ageGroupId;
            Anonymous = anonymous;
            Apparel = apparel;
            Division = division;
            Version = version;
            UploadedVersion = uploadedVersion;
        }

        internal void Trim()
        {
            DistanceName = DistanceName.Trim();
            Bib = Bib.Trim();
            Owes = Owes.Trim();
            Other = Other.Trim();
            Comments = Comments.Trim();
            AgeGroupName = AgeGroupName.Trim();
            Apparel = Apparel.Trim();
            Division = Division.Trim();
            RegistrationDate = RegistrationDate.Trim();
        }

        internal static EventSpecific Blank()
        {
            return new EventSpecific(-1, -1, -1, "None", "", 0, "", "", "", 0, "", Constants.Timing.TIMERESULT_DUMMYAGEGROUP, false, "", "", Constants.Timing.EVENTSPECIFIC_DEFAULT_VERSION, Constants.Timing.EVENTSPECIFIC_DEFAULT_VERSION);
        }

        public int Identifier { get; set; }
        public int EventIdentifier { get; set; }
        public int DistanceIdentifier { get; set; }
        public string Bib { get; set => field = Bibs.Normalize(value); }
        public int CheckedIn { get; private set; }

        /// <summary>Marks them checked in, such as when results or Runsignup says they've checked in.</summary>
        public void CheckIn() => CheckedIn = 1;
        public string Comments { get; private set; }
        public string DistanceName { get; set; }
        public string Owes { get; private set; }
        public string Other { get; private set; }
        public int Status { get; set; } = Constants.Timing.EVENTSPECIFIC_UNKNOWN;
        public string StatusStr => Constants.Timing.EVENTSPECIFIC_STATUS_NAMES[Status];
        public string AgeGroupName { get; set; } = "";
        public int AgeGroupId { get; set; } = Constants.Timing.TIMERESULT_DUMMYAGEGROUP;
        public bool Anonymous { get; private set; }
        public string Apparel { get; private set; }
        public string Division { get; private set; }
        public int Version { get; set; }
        public int UploadedVersion { get; set; }

        /// <summary>Whether this was changed here since it was last uploaded, so a download doesn't replace it.</summary>
        internal bool WasEdited => UploadedVersion < Version;

        /// <summary>Whether the website has this person, from being uploaded or downloaded.</summary>
        internal bool IsOnWebsite => UploadedVersion > Constants.Timing.EVENTSPECIFIC_DEFAULT_VERSION;

        /// <summary>Records that the website has this person. Whether they were edited stays the same.</summary>
        internal void MarkOnWebsite()
        {
            if (IsOnWebsite) return;
            Version += 1;
            UploadedVersion += 1;
        }

        /// <summary>Records that the website doesn't have this person anymore. Whether they were edited stays the same.</summary>
        internal void MarkNotOnWebsite()
        {
            Version = Math.Max(Constants.Timing.EVENTSPECIFIC_DEFAULT_VERSION, Version - UploadedVersion);
            UploadedVersion = Constants.Timing.EVENTSPECIFIC_DEFAULT_VERSION;
        }

        /// <summary>Records which version was uploaded. An edit made during the upload has a newer one, so it still counts as edited.</summary>
        internal void MarkUploaded(int sentVersion)
        {
            int before = Version;
            MarkOnWebsite();
            UploadedVersion = sentVersion + Version - before;
        }
        /// <summary>The day they registered as yyyy/MM/dd, or as it was in the file if it isn't a date. Empty when it isn't known.</summary>
        public string RegistrationDate { get; set; } = "";
        /// <summary>The registration system's id for this entry, such as rsu-{registration_id}. Empty when entered locally.</summary>
        public string ExternalId { get; set; } = "";
        /// <summary>
        /// Whether the registration system removed this entry: empty or active is in the race,
        /// removed_{reason} is out, and reactivated_{reason} was put back by hand.
        /// See <see cref="Constants.Registration"/>.
        /// </summary>
        public string Removed { get; set; } = "";
        public bool IsRemoved => Constants.Registration.IsRemoved(Removed);
        /// <summary>Put back in the race by hand; later downloads won't remove it again.</summary>
        public bool IsReactivated => Constants.Registration.IsReactivated(Removed);

        /// <summary>A copy that can be changed without changing this one.</summary>
        public EventSpecific Clone() => (EventSpecific)MemberwiseClone();

        public void CopyFrom(EventSpecific other)
        {
            EventIdentifier = other.EventIdentifier;
            DistanceIdentifier = other.DistanceIdentifier;
            Bib = other.Bib;
            CheckedIn = other.CheckedIn;
            Comments = other.Comments;
            DistanceName = other.DistanceName;
            Owes = other.Owes;
            Other = other.Other;
            Status = other.Status;
            AgeGroupName = other.AgeGroupName;
            AgeGroupId = other.AgeGroupId;
            Anonymous = other.Anonymous;
            Apparel = other.Apparel;
            Division = other.Division;
            Version = other.Version;
            UploadedVersion = other.UploadedVersion;
            RegistrationDate = other.RegistrationDate;
            ExternalId = other.ExternalId;
            Removed = other.Removed;
        }

        /// <summary>
        /// Copies the fields the participant editor doesn't show (check-in, owes, other,
        /// registration date, and the registration system's id and removed reason), so saving an edit keeps them.
        /// </summary>
        public void CopyFieldsNotInEditor(EventSpecific other)
        {
            CheckedIn = other.CheckedIn;
            Owes = other.Owes;
            Other = other.Other;
            RegistrationDate = other.RegistrationDate;
            ExternalId = other.ExternalId;
            Removed = other.Removed;
        }

        public bool Equals(EventSpecific other)
        {
            return EventIdentifier == other.EventIdentifier
                   && DistanceIdentifier == other.DistanceIdentifier
                   && Bib == other.Bib
                   && Comments == other.Comments
                   && Owes == other.Owes
                   && Other == other.Other
                   && Anonymous == other.Anonymous
                   && Apparel == other.Apparel
                   && Division == other.Division;
        }
    }
}

