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

using Chronokeep.Database;
using Chronokeep.Helpers;
using System;
using System.Collections.Generic;
using System.Threading;

namespace Chronokeep.Objects
{
    public class Alarm(int identifier, string bib, string chip, bool enabled, int sound) : IEquatable<Alarm>, IComparable<Alarm>
    {
        // Older reads don't sound, such as ones from a log or that were downloaded late.
        private const int RECENT_MINUTES = 1;

        private static readonly List<Alarm> Alarms = [];
        private static readonly Dictionary<string, Alarm> BibAlarms = [];
        private static readonly Dictionary<string, Alarm> ChipAlarms = new(ChipMatch.Comparer);

        public int Identifier { get; set; } = identifier;
        public string Bib { get; set => field = Bibs.Normalize(value); } = Bibs.Normalize(bib);
        public string Chip { get; set; } = chip;
        public bool Enabled { get; set; } = enabled;
        // Any number not assigned to a sound (1-5 currently) is assumed to be the default.
        public int AlarmSound { get; set; } = sound;
        private static Lock ListMtx { get; } = new();

        /// <summary>Reads and finishes have to be after this, in the race's time, to sound an alarm.</summary>
        public static DateTime Recent => RaceClock.Now.AddMinutes(-RECENT_MINUTES);

        public static void SaveAlarms(int eventId, IdbInterface database)
        {
            Log.D("Objects.Alarm", "Saving multiple alarms.");
            if (ListMtx.TryEnter(3000))
            {
                try
                {
                    database.SaveAlarms(eventId, Alarms);
                }
                finally
                {
                    ListMtx.Exit();
                }
            }
            ClearAlarms();
            AddAlarms(database.GetAlarms(eventId));
        }

        public static void SaveAlarm(int eventId, IdbInterface database, Alarm alarm)
        {
            Log.D("Objects.Alarm", "Saving single alarm.");
            if (ListMtx.TryEnter(3000))
            {
                try
                {
                    database.SaveAlarm(eventId, alarm);
                }
                finally
                {
                    ListMtx.Exit();
                }
            }
            ClearAlarms();
            AddAlarms(database.GetAlarms(eventId));
        }

        public static List<Alarm> GetAlarms()
        {
            Log.D("Objects.Alarm", "Getting alarms.");
            List<Alarm> output = [];
            if (!ListMtx.TryEnter(3000)) return output;
            try
            {
                output.AddRange(Alarms);
            }
            finally
            {
                ListMtx.Exit();
            }
            return output;
        }

        public static (Dictionary<string, Alarm>, Dictionary<string, Alarm>) GetAlarmDictionaries()
        {
            Dictionary<string, Alarm> outBib = [];
            Dictionary<string, Alarm> outChip = new(ChipMatch.Comparer);
            if (!ListMtx.TryEnter(3000)) return (outBib, outChip);
            try
            {
                outBib = new Dictionary<string, Alarm>(BibAlarms);
                outChip = new Dictionary<string, Alarm>(ChipAlarms, ChipMatch.Comparer);
            }
            finally
            {
                ListMtx.Exit();
            }
            return (outBib, outChip);
        }

        public static bool RemoveAlarm(Alarm alarm)
        {
            bool output = false;
            if (!ListMtx.TryEnter(3000)) return output;
            try
            {
                // Match on bib and chip rather than identifier, since unsaved alarms all share the same placeholder id.
                if (alarm.Bib.Length > 0)
                {
                    output |= BibAlarms.Remove(alarm.Bib);
                }
                if (alarm.Chip.Length > 0)
                {
                    output |= ChipAlarms.Remove(alarm.Chip);
                }
                output |= Alarms.RemoveAll(x => x.Bib == alarm.Bib && x.Chip == alarm.Chip) > 0;
            }
            finally
            {
                ListMtx.Exit();
            }
            return output;
        }

        public static bool ClearAlarms()
        {
            bool output = false;
            if (!ListMtx.TryEnter(3000)) return output;
            try
            {
                Alarms.Clear();
                BibAlarms.Clear();
                ChipAlarms.Clear();
                output = true;
            }
            finally
            {
                ListMtx.Exit();
            }
            return output;
        }

        public static bool AddAlarm(Alarm alarm)
        {
            Log.D("Objects.Alarm", "Adding alarm.");
            bool output = false;
            if (!ListMtx.TryEnter(3000)) return output;
            try
            {
                Alarms.Add(alarm);
                if (alarm.Bib.Length > 0)
                {
                    BibAlarms[alarm.Bib] = alarm;
                }
                if (alarm.Chip.Length > 0)
                {
                    ChipAlarms[alarm.Chip] = alarm;
                }
                output = true;
            }
            finally
            {
                ListMtx.Exit();
            }
            return output;
        }

        public static bool AddAlarms(List<Alarm> newAlarms)
        {
            Log.D("Objects.Alarm", "Adding alarms.");
            bool output = false;
            if (!ListMtx.TryEnter(3000)) return output;
            try
            {
                Log.D("Objects.Alarm", $"Number of alarms: {newAlarms.Count}");
                foreach (Alarm alarm in newAlarms)
                {
                    if (alarm.Bib.Length > 0)
                    {
                        BibAlarms[alarm.Bib] = alarm;
                    }
                    if (alarm.Chip.Length > 0)
                    {
                        ChipAlarms[alarm.Chip] = alarm;
                    }
                    output = true;
                }
                Alarms.Clear();
                Alarms.AddRange(BibAlarms.Values);
                Alarms.AddRange(ChipAlarms.Values);
            }
            finally
            {
                ListMtx.Exit();
            }
            return output;
        }

        public static Alarm? GetAlarmByBib(string bib)
        {
            Alarm? output = null;
            if (!ListMtx.TryEnter(3000)) return output;
            try
            {
                if (BibAlarms.TryGetValue(Bibs.Normalize(bib), out Alarm? alarm))
                {
                    output = alarm;
                }
            }
            finally
            {
                ListMtx.Exit();
            }
            return output;
        }

        public static Alarm? GetAlarmByChip(string chip)
        {
            Alarm? output = null;
            if (!ListMtx.TryEnter(3000)) return output;
            try
            {
                if (ChipAlarms.TryGetValue(chip, out Alarm? alarm))
                {
                    output = alarm;
                }
            }
            finally
            {
                ListMtx.Exit();
            }
            return output;
        }

        public int CompareTo(Alarm? other)
        {
            if (other == null) return 1;
            return Bib == other.Bib ? string.Compare(Chip, other.Chip, StringComparison.Ordinal) : string.Compare(Bib, other.Bib, StringComparison.Ordinal);
        }

        public bool Equals(Alarm? other)
        {
            if (other == null) return false;
            return Identifier == other.Identifier;
        }
    }
}

