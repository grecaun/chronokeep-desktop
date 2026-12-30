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

using Chronokeep.Objects.ChronokeepAPI;
using Chronokeep.Helpers;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Chronokeep.Objects
{
    public class Participant : IEquatable<Participant>, IComparable<Participant>
    {
        private static string currentEventDate = "";
        private string birthdate;

        public Participant(
            string first, string last, string street, string city, string state, string zip,
            string birthday, EventSpecific epi, string email, string phone,
            string mobile, string parent, string country, string street2, string gender,
            string ecName, string ecPhone
            )
        {
            birthdate = Helpers.Birthdates.Normalize(birthday);
            FirstName = first;
            LastName = last;
            Street = street;
            City = city;
            State = state;
            Zip = zip;
            EventSpecific = epi;
            Email = email;
            Phone = phone;
            Mobile = mobile;
            Parent = parent;
            Country = country;
            Street2 = street2;
            Gender = gender;
            EcName = ecName;
            EcPhone = ecPhone;
            Trim();
            //FormatData();
        }

        public Participant(
            int id, string first, string last, string street, string city, string state, string zip,
            string birthday, EventSpecific? epi, string email, string phone,
            string mobile, string parent, string country, string street2, string gender,
            string ecName, string ecPhone
            )
        {
            birthdate = Helpers.Birthdates.Normalize(birthday);
            Identifier = id;
            FirstName = first;
            LastName = last;
            Street = street;
            City = city;
            State = state;
            Zip = zip;
            EventSpecific = epi ?? EventSpecific.Blank();
            Email = email;
            Phone = phone;
            Mobile = mobile;
            Parent = parent;
            Country = country;
            Street2 = street2;
            Gender = gender;
            EcName = ecName;
            EcPhone = ecPhone;
            Trim();
        }

        public int Identifier { get; set; } = Constants.Timing.PARTICIPANT_DUMMYIDENTIFIER;
        public string Birthdate => GetBirthdateString();

        private string GetBirthdateString()
        {
            if (!Birthdates.TryParse(birthdate, out DateTime bd)) return "";
            return bd.Year < (DateTime.Now.Year - 120) ? "" : birthdate;
        }

        internal EventSpecific EventSpecific { get; }

        /// <summary>Sets the details that make someone a different person.</summary>
        internal void SetIdentity(string first, string last, string street, string zip, string birthday)
        {
            FirstName = first;
            LastName = last;
            Street = street;
            Zip = zip;
            birthdate = birthday;
        }

        /// <summary>The details that make someone a different person.</summary>
        internal (string, string, string, string, string) PersonKey() => (FirstName, LastName, Street, Zip, Birthdate);

        /// <summary>The details, distance, and bib that only one entry in an event can have.</summary>
        internal (string, string, string, string, string, int, string) EntryKey() =>
            (FirstName, LastName, Street, Zip, Birthdate, EventSpecific.DistanceIdentifier, Bib);

        /// <summary>Takes everything about a person that isn't about one event, or part of what makes them a different person.</summary>
        internal void CopyPersonFrom(Participant other)
        {
            City = other.City;
            State = other.State;
            Country = other.Country;
            Street2 = other.Street2;
            Email = other.Email;
            Phone = other.Phone;
            Mobile = other.Mobile;
            Parent = other.Parent;
            Gender = other.Gender;
            EcName = other.EcName;
            EcPhone = other.EcPhone;
        }

        /// <summary>Whether everything <see cref="CopyPersonFrom"/> takes is already the same.</summary>
        internal bool HasDetailsOf(Participant other) =>
            City == other.City
            && State == other.State
            && Country == other.Country
            && Street2 == other.Street2
            && Email == other.Email
            && Phone == other.Phone
            && Mobile == other.Mobile
            && Parent == other.Parent
            && Gender == other.Gender
            && EcName == other.EcName
            && EcPhone == other.EcPhone;

        /// <summary>
        /// Marks new entries as edited here when they change the details of someone already in the event. Their entries share
        /// those details, so a download would put the old ones back otherwise.
        /// </summary>
        /// <param name="added">The entries that are about to be added.</param>
        /// <param name="people">Everyone in the event.</param>
        /// <param name="useMaleFemale">Which words the event uses for genders.</param>
        internal static void MarkChangedDetails(List<Participant> added, List<Participant> people, bool useMaleFemale)
        {
            // Details are tidied up when they're saved, so both sides are compared that way.
            Participant Tidied(Participant person)
            {
                Participant output = person.Clone();
                output.Trim();
                output.FormatData(useMaleFemale);
                return output;
            }
            Dictionary<(string, string, string, string, string), Participant> saved = [];
            foreach (Participant person in people)
            {
                Participant tidied = Tidied(person);
                saved[tidied.PersonKey()] = tidied;
            }
            foreach (Participant person in added)
            {
                Participant tidied = Tidied(person);
                if (!saved.TryGetValue(tidied.PersonKey(), out Participant? before)) continue;
                // Anything left blank stays as it was.
                tidied.FillBlanks(before);
                if (!tidied.HasDetailsOf(before))
                {
                    person.EventSpecific.Version = person.EventSpecific.UploadedVersion + 1;
                }
            }
        }

        /// <summary>Takes the details someone was saved with before for any that are blank.</summary>
        internal void FillBlanks(Participant saved)
        {
            static string Known(string now, string before) => string.IsNullOrWhiteSpace(now) ? before : now;
            // Parts of two different addresses aren't put together.
            if (string.IsNullOrWhiteSpace(City + State + Country))
            {
                City = saved.City;
                State = saved.State;
                Country = saved.Country;
            }
            Street2 = Known(Street2, saved.Street2);
            Email = Known(Email, saved.Email);
            Phone = Known(Phone, saved.Phone);
            Mobile = Known(Mobile, saved.Mobile);
            Parent = Known(Parent, saved.Parent);
            EcName = Known(EcName, saved.EcName);
            EcPhone = Known(EcPhone, saved.EcPhone);
            if (!HasGender && saved.HasGender)
            {
                Gender = saved.Gender;
            }
        }

        internal void Trim()
        {
            birthdate = Helpers.Birthdates.Normalize(birthdate);
            FirstName = FirstName.Trim();
            LastName = LastName.Trim();
            Street = Street.Trim();
            Street2 = Street2.Trim();
            City = City.Trim();
            State = State.Trim();
            Zip = Zip.Trim();
            EventSpecific.Trim();
            Email = Email.Trim();
            Phone = Phone.Trim();
            Mobile = Mobile.Trim();
            Parent = Parent.Trim();
            Country = Country.Trim();
            Gender = Gender.Trim();
            EcName = EcName.Trim();
            EcPhone = EcPhone.Trim();
        }

        internal void FormatData(bool UseMaleFemale)
        {
            if (!string.IsNullOrEmpty(FirstName))
            {
                FirstName = CapitalizeFirst(FirstName);
            }
            if (!string.IsNullOrEmpty(LastName))
            {
                LastName = CapitalizeFirst(LastName);
            }
            if (!string.IsNullOrEmpty(City))
            {
                City = CapitalizeFirst(City);
            }
            if (!string.IsNullOrEmpty(Street))
            {
                (Street, Street2) = SplitStreet(Street, Street2, City, State, Zip, Country);
            }
            if (!string.IsNullOrEmpty(Country))
            {
                if (Country.Equals("USA", StringComparison.OrdinalIgnoreCase) || Country.Equals("United States of America", StringComparison.OrdinalIgnoreCase) || Country.Equals("United States", StringComparison.OrdinalIgnoreCase))
                {
                    Country = "US";
                }
                else if (Country.Equals("CAN", StringComparison.OrdinalIgnoreCase) || Country.Equals("Canad", StringComparison.OrdinalIgnoreCase) || Country.Equals("Canada", StringComparison.OrdinalIgnoreCase))
                {
                    Country = "CA";
                }
            }
            if (!string.IsNullOrEmpty(State))
            {
                if (State.Length > 2)
                {
                    if (State.Equals("Alabama", StringComparison.OrdinalIgnoreCase))
                    {
                        State = "AL";
                    }
                    else if (State.Equals("Alaska", StringComparison.OrdinalIgnoreCase))
                    {
                        State = "AK";
                    }
                    else if (State.Equals("Arizona", StringComparison.OrdinalIgnoreCase))
                    {
                        State = "AZ";
                    }
                    else if (State.Equals("Arkansas", StringComparison.OrdinalIgnoreCase))
                    {
                        State = "AR";
                    }
                    else if (State.Equals("California", StringComparison.OrdinalIgnoreCase))
                    {
                        State = "CA";
                    }
                    else if (State.Equals("Colorado", StringComparison.OrdinalIgnoreCase))
                    {
                        State = "CO";
                    }
                    else if (State.Equals("Connecticut", StringComparison.OrdinalIgnoreCase))
                    {
                        State = "CT";
                    }
                    else if (State.Equals("Delaware", StringComparison.OrdinalIgnoreCase))
                    {
                        State = "DE";
                    }
                    else if (State.Equals("Florida", StringComparison.OrdinalIgnoreCase))
                    {
                        State = "FL";
                    }
                    else if (State.Equals("Georgia", StringComparison.OrdinalIgnoreCase))
                    {
                        State = "GA";
                    }
                    else if (State.Equals("Hawaii", StringComparison.OrdinalIgnoreCase))
                    {
                        State = "HI";
                    }
                    else if (State.Equals("Idaho", StringComparison.OrdinalIgnoreCase))
                    {
                        State = "ID";
                    }
                    else if (State.Equals("Illinois", StringComparison.OrdinalIgnoreCase))
                    {
                        State = "IL";
                    }
                    else if (State.Equals("Indiana", StringComparison.OrdinalIgnoreCase))
                    {
                        State = "IN";
                    }
                    else if (State.Equals("Iowa", StringComparison.OrdinalIgnoreCase))
                    {
                        State = "IA";
                    }
                    else if (State.Equals("Kansas", StringComparison.OrdinalIgnoreCase))
                    {
                        State = "KS";
                    }
                    else if (State.Equals("Kentucky", StringComparison.OrdinalIgnoreCase))
                    {
                        State = "KY";
                    }
                    else if (State.Equals("Louisiana", StringComparison.OrdinalIgnoreCase))
                    {
                        State = "LA";
                    }
                    else if (State.Equals("Maine", StringComparison.OrdinalIgnoreCase))
                    {
                        State = "ME";
                    }
                    else if (State.Equals("Maryland", StringComparison.OrdinalIgnoreCase))
                    {
                        State = "MD";
                    }
                    else if (State.Equals("Massachusetts", StringComparison.OrdinalIgnoreCase))
                    {
                        State = "MA";
                    }
                    else if (State.Equals("Michigan", StringComparison.OrdinalIgnoreCase))
                    {
                        State = "MI";
                    }
                    else if (State.Equals("Minnesota", StringComparison.OrdinalIgnoreCase))
                    {
                        State = "MN";
                    }
                    else if (State.Equals("Mississippi", StringComparison.OrdinalIgnoreCase))
                    {
                        State = "MS";
                    }
                    else if (State.Equals("Missouri", StringComparison.OrdinalIgnoreCase))
                    {
                        State = "MO";
                    }
                    else if (State.Equals("Montana", StringComparison.OrdinalIgnoreCase))
                    {
                        State = "MT";
                    }
                    else if (State.Equals("Nebraska", StringComparison.OrdinalIgnoreCase))
                    {
                        State = "NE";
                    }
                    else if (State.Equals("Nevada", StringComparison.OrdinalIgnoreCase))
                    {
                        State = "NV";
                    }
                    else if (State.Equals("New Hampshire", StringComparison.OrdinalIgnoreCase))
                    {
                        State = "NH";
                    }
                    else if (State.Equals("New Jersey", StringComparison.OrdinalIgnoreCase))
                    {
                        State = "NJ";
                    }
                    else if (State.Equals("New Mexico", StringComparison.OrdinalIgnoreCase))
                    {
                        State = "NM";
                    }
                    else if (State.Equals("New York", StringComparison.OrdinalIgnoreCase))
                    {
                        State = "NY";
                    }
                    else if (State.Equals("North Carolina", StringComparison.OrdinalIgnoreCase))
                    {
                        State = "NC";
                    }
                    else if (State.Equals("North Dakota", StringComparison.OrdinalIgnoreCase))
                    {
                        State = "ND";
                    }
                    else if (State.Equals("Ohio", StringComparison.OrdinalIgnoreCase))
                    {
                        State = "OH";
                    }
                    else if (State.Equals("Oklahoma", StringComparison.OrdinalIgnoreCase))
                    {
                        State = "OK";
                    }
                    else if (State.Equals("Oregon", StringComparison.OrdinalIgnoreCase))
                    {
                        State = "OR";
                    }
                    else if (State.Equals("Pennsylvania", StringComparison.OrdinalIgnoreCase))
                    {
                        State = "PA";
                    }
                    else if (State.Equals("Rhode Island", StringComparison.OrdinalIgnoreCase))
                    {
                        State = "RI";
                    }
                    else if (State.Equals("South Carolina", StringComparison.OrdinalIgnoreCase))
                    {
                        State = "SC";
                    }
                    else if (State.Equals("South Dakota", StringComparison.OrdinalIgnoreCase))
                    {
                        State = "SD";
                    }
                    else if (State.Equals("Tennessee", StringComparison.OrdinalIgnoreCase))
                    {
                        State = "TN";
                    }
                    else if (State.Equals("Texas", StringComparison.OrdinalIgnoreCase))
                    {
                        State = "TX";
                    }
                    else if (State.Equals("Utah", StringComparison.OrdinalIgnoreCase))
                    {
                        State = "UT";
                    }
                    else if (State.Equals("Vermont", StringComparison.OrdinalIgnoreCase))
                    {
                        State = "VT";
                    }
                    else if (State.Equals("Virginia", StringComparison.OrdinalIgnoreCase))
                    {
                        State = "VA";
                    }
                    else if (State.Equals("Washington", StringComparison.OrdinalIgnoreCase))
                    {
                        State = "WA";
                    }
                    else if (State.Equals("West Virginia", StringComparison.OrdinalIgnoreCase))
                    {
                        State = "WV";
                    }
                    else if (State.Equals("Wisconsin", StringComparison.OrdinalIgnoreCase))
                    {
                        State = "WI";
                    }
                    else if (State.Equals("Wyoming", StringComparison.OrdinalIgnoreCase))
                    {
                        State = "WY";
                    }
                    else if (State.Equals("American Samoa", StringComparison.OrdinalIgnoreCase))
                    {
                        State = "AS";
                    }
                    else if (State.Equals("District of Columbia", StringComparison.OrdinalIgnoreCase))
                    {
                        State = "DC";
                    }
                    else if (State.Equals("Federated States of Micronesia", StringComparison.OrdinalIgnoreCase))
                    {
                        State = "FM";
                    }
                    else if (State.Equals("Guam", StringComparison.OrdinalIgnoreCase))
                    {
                        State = "GU";
                    }
                    else if (State.Equals("Marshall Islands", StringComparison.OrdinalIgnoreCase))
                    {
                        State = "MH";
                    }
                    else if (State.Equals("Northern Mariana Islands", StringComparison.OrdinalIgnoreCase))
                    {
                        State = "MP";
                    }
                    else if (State.Equals("Puerto Rico", StringComparison.OrdinalIgnoreCase))
                    {
                        State = "PR";
                    }
                    else if (State.Equals("Palau", StringComparison.OrdinalIgnoreCase))
                    {
                        State = "PW";
                    }
                    else if (State.Equals("Virgin Islands", StringComparison.OrdinalIgnoreCase))
                    {
                        State = "VI";
                    }
                    else if (State.Equals("Armed Forces Americas", StringComparison.OrdinalIgnoreCase))
                    {
                        State = "AA";
                    }
                    else if (State.Equals("Armed Forces Africa", StringComparison.OrdinalIgnoreCase) || State.Equals("Armed Forces Canada", StringComparison.OrdinalIgnoreCase) || State.Equals("Armed Forces Europe", StringComparison.OrdinalIgnoreCase) || State.Equals("Armed Forces Middle East", StringComparison.OrdinalIgnoreCase))
                    {
                        State = "AE";
                    }
                    else if (State.Equals("Armed Forces Pacific", StringComparison.OrdinalIgnoreCase))
                    {
                        State = "AP";
                    }
                    else if (State.Equals("British Columbia", StringComparison.OrdinalIgnoreCase))
                    {
                        State = "BC";
                    }
                }
                else
                {
                    State = State.ToUpper();
                }
            }
            string tmpPhone;
            if (!string.IsNullOrEmpty(Phone))
            {
                tmpPhone = Phone.Replace("-", "").Replace("+", "").Replace("(", "").Replace(")", "").Replace(" ", "").Replace(",", "").Replace(".", "").Trim();
                Phone = tmpPhone.Length switch
                {
                    10 => $"{tmpPhone[..3]}-{tmpPhone.Substring(3, 3)}-{tmpPhone.Substring(6, 4)}",
                    11 => $"{tmpPhone[..1]}-{tmpPhone.Substring(1, 3)}-{tmpPhone.Substring(4, 3)}-{tmpPhone.Substring(7, 4)}",
                    _ => Phone
                };
            }
            if (!string.IsNullOrEmpty(Mobile))
            {
                tmpPhone = Mobile.Replace("-", "").Replace("+", "").Replace("(", "").Replace(")", "").Replace(" ", "").Replace(",", "").Replace(".", "").Trim();
                Mobile = tmpPhone.Length switch
                {
                    10 => $"{tmpPhone[..3]}-{tmpPhone.Substring(3, 3)}-{tmpPhone.Substring(6, 4)}",
                    11 => $"{tmpPhone[..1]}-{tmpPhone.Substring(1, 3)}-{tmpPhone.Substring(4, 3)}-{tmpPhone.Substring(7, 4)}",
                    _ => Mobile
                };
            }
            if (!string.IsNullOrEmpty(EcPhone))
            {
                tmpPhone = EcPhone.Replace("-", "").Replace("+", "").Replace("(", "").Replace(")", "").Replace(" ", "").Replace(",", "").Replace(".", "").Trim();
                EcPhone = tmpPhone.Length switch
                {
                    10 => $"{tmpPhone[..3]}-{tmpPhone.Substring(3, 3)}-{tmpPhone.Substring(6, 4)}",
                    11 => $"{tmpPhone[..1]}-{tmpPhone.Substring(1, 3)}-{tmpPhone.Substring(4, 3)}-{tmpPhone.Substring(7, 4)}",
                    _ => EcPhone
                };
            }
            Gender = FormatGender(Gender, UseMaleFemale);
            birthdate = Helpers.Birthdates.TryParse(birthdate, out DateTime birthDateTime)
                ? Helpers.Birthdates.Stored(birthDateTime)
                : Helpers.Birthdates.Default;
        }

        /// <summary>
        /// The way a gender is saved: Man, Woman (or Male, Female when the event uses those) or Non-Binary however it was
        /// written, Not Specified when there isn't one, and anything else as it is with its words capitalized.
        /// </summary>
        internal static string FormatGender(string gender, bool useMaleFemale)
        {
            string output = "Not Specified";
            if (!string.IsNullOrEmpty(gender))
            {
                output = CapitalizeFirstAll(gender.Trim());
                if (output.Equals("M", StringComparison.OrdinalIgnoreCase)
                    || output.Equals("Male", StringComparison.OrdinalIgnoreCase)
                    || output.Equals("Man", StringComparison.OrdinalIgnoreCase))
                {
                    output = useMaleFemale ? "Male" : "Man";
                }
                else if (output.Equals("F", StringComparison.OrdinalIgnoreCase)
                    || output.Equals("Female", StringComparison.OrdinalIgnoreCase)
                    || output.Equals("W", StringComparison.OrdinalIgnoreCase)
                    || output.Equals("Woman", StringComparison.OrdinalIgnoreCase))
                {
                    output = useMaleFemale ? "Female" : "Woman";
                }
                else if (output.Equals("NB", StringComparison.OrdinalIgnoreCase) ||
                    output.Equals("Non-Binary", StringComparison.OrdinalIgnoreCase) ||
                    output.Equals("non binary", StringComparison.OrdinalIgnoreCase) ||
                    output.Equals("nonbinary", StringComparison.OrdinalIgnoreCase) ||
                    output.Equals("X", StringComparison.OrdinalIgnoreCase))
                {
                    output = "Non-Binary";
                }
            }
            return output;
        }

        /// <summary>
        /// Splits a street typed with commas into the street and the apartment. Parts at the end that repeat the person's
        /// city, state, zip, or country are dropped, since those have their own fields. What's left after the first part
        /// goes in the apartment, unless the apartment already has something, in which case the street is left as it is.
        /// </summary>
        internal static (string Street, string Street2) SplitStreet(string street, string street2, string city, string state, string zip, string country)
        {
            List<string> parts = [.. street.Split(',').Select(x => x.Trim())];
            if (parts.Count < 2) return (street, street2);
            string[] known = [.. new[] { city, state, zip, country, $"{state} {zip}" }.Select(x => x.Trim()).Where(x => x.Length > 0)];
            while (parts.Count > 1 && (parts[^1].Length == 0 || known.Contains(parts[^1], StringComparer.OrdinalIgnoreCase)))
            {
                parts.RemoveAt(parts.Count - 1);
            }
            string rest = string.Join(", ", parts.Skip(1).Where(x => x.Length > 0));
            if (rest.Length == 0) return (parts[0], street2);
            return street2.Trim().Length == 0 ? (parts[0], rest) : (street, street2);
        }

        private static bool AllCaps(string val) => val.Equals(val.ToUpper());

        private static string CapitalizeFirst(string val)
        {
            string outval = val;
            if (AllCaps(val))
            {
                outval = val.ToLower();
            }
            return outval.Length switch
            {
                < 1 => outval,
                1 => outval.ToUpper(),
                _ => string.Concat(outval[..1].ToUpper(), outval.AsSpan(1, outval.Length - 1))
            };
        }

        private static string CapitalizeFirstAll(string val)
        {
            string[] tmp = val.Split(' ');
            StringBuilder output = new();
            foreach (string s in tmp)
            {
                output.Append($"{CapitalizeFirst(s.Trim())} ");
            }
            return output.ToString().Trim();
        }

        // Event Specific binding stuffs
        public int EventIdentifier => EventSpecific.EventIdentifier;
        public string Bib => EventSpecific.Bib;
        public string Distance => EventSpecific.DistanceName;
        public string CheckedInStr => EventSpecific.CheckedIn == 0 ? "No" : "Yes";
        public bool IsCheckedIn => EventSpecific.CheckedIn == 1;
        public string Owes => EventSpecific.Owes;
        public string Other => EventSpecific.Other;
        public string Comments => EventSpecific.Comments;
        public int Status { get => EventSpecific.Status; set => EventSpecific.Status = value; }
        public string Apparel => EventSpecific.Apparel;
        /// <summary>Why the registration system removed this person ("Transferred"), or "" when they're in the race.</summary>
        public string RemovedReason => EventSpecific.IsRemoved ? Constants.Registration.Label(Constants.Registration.Reason(EventSpecific.Removed)) : "";

        // Emergency Contact binding stuffs
        public string EcName { get; private set; }
        public string EcPhone { get; private set; }
        public string FirstName { get; private set => field = CleanName(value); }
        public string LastName { get; private set => field = CleanName(value); }

        /// <summary>
        /// A name never starts with =. Spreadsheets read a cell starting with one as a formula, so any at the start
        /// are dropped, and a name is never exported that way.
        /// </summary>
        internal static string CleanName(string? name)
        {
            string output = name ?? "";
            string trimmed = output.TrimStart();
            return trimmed.StartsWith('=') ? trimmed.TrimStart('=', ' ', '\t') : output;
        }
        public string Street { get; private set; }
        public string City { get; private set; }
        public string State { get; private set; }
        public string Zip { get; private set; }
        public string Email { get; private set; }
        public string Phone { get; private set; }
        public string Mobile { get; private set; }
        public string Parent { get; private set; }
        public string Country { get; private set; }
        public string Street2 { get; private set; }
        public string Gender { get; private set; }
        /// <summary>Whether there's a gender to rank them by, which gender and age group places need. Older databases can have "ns" instead of Not Specified.</summary>
        public bool HasGender => !string.IsNullOrWhiteSpace(Gender)
            && !Gender.Equals("Not Specified", StringComparison.OrdinalIgnoreCase)
            && !Gender.Equals("ns", StringComparison.OrdinalIgnoreCase);
        public bool Anonymous => EventSpecific.Anonymous;
        public string Division => EventSpecific.Division;

        public int CompareTo(Participant? other)
        {
            if (other == null) return 1;
            return EventSpecific.DistanceIdentifier == other.EventSpecific.DistanceIdentifier
                ? LastName == other.LastName
                    ? string.Compare(FirstName, other.FirstName, StringComparison.Ordinal)
                    : string.Compare(LastName, other.LastName, StringComparison.Ordinal)
                : string.Compare(EventSpecific.DistanceName, other.EventSpecific.DistanceName,
                    StringComparison.Ordinal);
        }

        public bool Equals(Participant? other)
        {
            if (other == null) return false;
            return Identifier == other.Identifier
                && Bib == other.Bib
                && EventSpecific.Identifier == other.EventSpecific.Identifier
                && FirstName.Equals(other.FirstName, StringComparison.OrdinalIgnoreCase)
                && LastName.Equals(other.LastName, StringComparison.OrdinalIgnoreCase)
                && Street.Equals(other.Street, StringComparison.OrdinalIgnoreCase)
                && Zip.Equals(other.Zip, StringComparison.OrdinalIgnoreCase)
                && Birthdate.Equals(other.Birthdate, StringComparison.OrdinalIgnoreCase);
        }

        public bool Is(Participant? other)
        {
            if (other == null) return false;
            return FirstName.Equals(other.FirstName, StringComparison.OrdinalIgnoreCase)
                && LastName.Equals(other.LastName, StringComparison.OrdinalIgnoreCase)
                && Street.Equals(other.Street, StringComparison.OrdinalIgnoreCase)
                && Zip.Equals(other.Zip, StringComparison.OrdinalIgnoreCase)
                && Birthdate.Equals(other.Birthdate, StringComparison.OrdinalIgnoreCase);
        }

        public bool Matches(Participant? other)
        {
            if (other == null) return false;
            return Identifier == other.Identifier
                && EventSpecific.Equals(other.EventSpecific)
                && FirstName.Equals(other.FirstName, StringComparison.OrdinalIgnoreCase)
                && LastName.Equals(other.LastName, StringComparison.OrdinalIgnoreCase)
                && Street.Equals(other.Street, StringComparison.OrdinalIgnoreCase)
                && Street2.Equals(other.Street2, StringComparison.OrdinalIgnoreCase)
                && City.Equals(other.City, StringComparison.OrdinalIgnoreCase)
                && State.Equals(other.State, StringComparison.OrdinalIgnoreCase)
                && Zip.Equals(other.Zip, StringComparison.OrdinalIgnoreCase)
                && Country.Equals(other.Country, StringComparison.OrdinalIgnoreCase)
                && Gender.Equals(other.Gender, StringComparison.OrdinalIgnoreCase)
                && Email.Equals(other.Email, StringComparison.OrdinalIgnoreCase)
                && Phone.Equals(other.Phone, StringComparison.OrdinalIgnoreCase)
                && Mobile.Equals(other.Mobile, StringComparison.OrdinalIgnoreCase)
                && Parent.Equals(other.Parent, StringComparison.OrdinalIgnoreCase)
                && EcName.Equals(other.EcName, StringComparison.OrdinalIgnoreCase)
                && EcPhone.Equals(other.EcPhone, StringComparison.OrdinalIgnoreCase)
                && Birthdate.Equals(other.Birthdate, StringComparison.OrdinalIgnoreCase);
        }

        public string Age(string eventDate)
        {
            if (string.IsNullOrEmpty(birthdate))
            {
                return "";
            }
            // Both dates read the same on every computer (see EventDates and Birthdates).
            if (!EventDates.TryParse(eventDate, out DateTime eventDateTime) || !Birthdates.TryParse(birthdate, out DateTime myDateTime))
            {
                return "";
            }
            int numYears = eventDateTime.Year - myDateTime.Year;
            if (eventDateTime.Month < myDateTime.Month || eventDateTime.Month == myDateTime.Month && eventDateTime.Day < myDateTime.Day)
            {
                numYears--;
            }
            return numYears is > 120 or < 0 ? "" : Convert.ToString(numYears);
        }

        public int GetAge(string eventDate)
        {
            if (string.IsNullOrEmpty(birthdate))
            {
                return -1;
            }
            // Both dates read the same on every computer (see EventDates and Birthdates).
            if (!EventDates.TryParse(eventDate, out DateTime eventDateTime) || !Birthdates.TryParse(birthdate, out DateTime myDateTime))
            {
                return -1;
            }
            int numYears = eventDateTime.Year - myDateTime.Year;
            if (eventDateTime.Month < myDateTime.Month || eventDateTime.Month == myDateTime.Month && eventDateTime.Day < myDateTime.Day)
            {
                numYears--;
            }
            if (numYears is > 120 or < 0)
            {
                return -1;
            }
            return numYears;
        }

        public static int CompareByDistance(Participant? one, Participant? two)
        {
            if (two == null || one == null) return 1;
            return one.CompareTo(two);
        }

        public static int CompareByBib(Participant? one, Participant? two)
        {
            if (two == null || one == null) return 1;
            return Bibs.Compare(one.Bib, two.Bib);
        }

        public static int CompareByName(Participant? one, Participant? two)
        {
            if (two == null || one == null) return 1;
            return one.LastName == two.LastName ? string.Compare(one.FirstName, two.FirstName, StringComparison.Ordinal) : string.Compare(one.LastName, two.LastName, StringComparison.Ordinal);
        }

        public bool IsNotMatch(string value)
        {
            return !EventSpecific.Bib.Contains(value, StringComparison.OrdinalIgnoreCase)
                && !FirstName.Contains(value, StringComparison.OrdinalIgnoreCase)
                && !LastName.Contains(value, StringComparison.OrdinalIgnoreCase);
        }

        public string PrettyAnonymous => Anonymous ? "Yes" : "";

        public void Update(
            string firstName,
            string lastName,
            string gender,
            string birthDate,
            Distance d,
            string bib,
            string mobile)
        {
            FirstName = firstName;
            LastName = lastName;
            Gender = gender;
            birthdate = Helpers.Birthdates.Normalize(birthDate);
            EventSpecific.DistanceIdentifier = d.Identifier;
            EventSpecific.DistanceName = d.Name;
            EventSpecific.Bib = bib;
            Mobile = mobile;
            Trim();
            //FormatData();
        }

        /// <summary>A copy, entry included, that can be changed without changing this one.</summary>
        public Participant Clone()
        {
            Participant output = new(
                Identifier,
                FirstName,
                LastName,
                Street,
                City,
                State,
                Zip,
                birthdate,
                EventSpecific.Clone(),
                Email,
                Phone,
                Mobile,
                Parent,
                Country,
                Street2,
                Gender,
                EcName,
                EcPhone
                );
            return output;
        }

        public void CopyFrom(Participant other)
        {
            // Saving can change which person an entry belongs to.
            Identifier = other.Identifier;
            EventSpecific.CopyFrom(other.EventSpecific);
            FirstName = other.FirstName;
            LastName = other.LastName;
            Gender = other.Gender;
            birthdate = other.Birthdate;
            Street = other.Street;
            City = other.City;
            State = other.State;
            Zip = other.Zip;
            Email = other.Email;
            Phone = other.Phone;
            Mobile = other.Mobile;
            Parent = other.Parent;
            Country = other.Country;
            Street2 = other.Street2;
            EcPhone = other.EcPhone;
            EcName = other.EcName;
            Trim();
            //FormatData();
        }

        public bool IsSimilar(ApiPerson other)
        {
            return FirstName.Equals(other.First, StringComparison.OrdinalIgnoreCase)
                || LastName.Equals(other.Last, StringComparison.OrdinalIgnoreCase)
                || (Gender.Equals(other.Gender, StringComparison.OrdinalIgnoreCase)
                && birthdate.Equals(other.Birthdate, StringComparison.OrdinalIgnoreCase));
        }

        public bool IsSimilar(Registration.Participant other)
        {
            return FirstName.Equals(other.FirstName, StringComparison.OrdinalIgnoreCase)
                || LastName.Equals(other.LastName, StringComparison.OrdinalIgnoreCase)
                || (Gender.Equals(other.Gender, StringComparison.OrdinalIgnoreCase)
                && birthdate.Equals(other.Birthdate, StringComparison.OrdinalIgnoreCase));
        }

        public bool IsSimilar(Participant other)
        {
            return FirstName.Equals(other.FirstName, StringComparison.OrdinalIgnoreCase)
                || LastName.Equals(other.LastName, StringComparison.OrdinalIgnoreCase)
                || (Gender.Equals(other.Gender, StringComparison.OrdinalIgnoreCase)
                && birthdate.Equals(other.birthdate, StringComparison.OrdinalIgnoreCase));
        }

        public bool IsBasicMatch(Participant other)
        {
            return FirstName.Equals(other.FirstName, StringComparison.OrdinalIgnoreCase)
                && LastName.Equals(other.LastName, StringComparison.OrdinalIgnoreCase)
                && Gender.Equals(other.Gender, StringComparison.OrdinalIgnoreCase)
                && birthdate.Equals(other.birthdate, StringComparison.OrdinalIgnoreCase);
        }

        public string CurrentAge => Age(currentEventDate);

        public static void SetCurrentEventDate(string date)
        {
            currentEventDate = date;
        }
    }
}

