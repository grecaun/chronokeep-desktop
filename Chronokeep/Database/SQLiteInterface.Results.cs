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

using Chronokeep.Database.SQLite;
using Chronokeep.Helpers;
using Chronokeep.Objects;
using System.Collections.Generic;
using System.Data.SQLite;

namespace Chronokeep.Database
{
    internal partial class SqLiteInterface
    {
        public void AddTimingResult(TimeResult result)
        {
            Log.D("SQLiteInterface", "Attempting to grab Lock: ID 51");
            dbLock.Enter();
            try
            {
                SQLiteConnection connection = new($"Data Source={info};Version=3;Foreign Keys=False");
                connection.Open();
                Results.AddTimingResult(result, connection);
                connection.Close();
            }
            finally
            {
                dbLock.Exit();
            }
        }

        public void AddTimingResults(List<TimeResult> results)
        {
            if (results.Count < 1)
            {
                return;
            }
            Log.D("SQLiteInterface", "Attempting to grab Lock: ID 52");
            dbLock.Enter();
            try
            {
                SQLiteConnection connection = new($"Data Source={info};Version=3;Foreign Keys=False");
                connection.Open();
                using (SQLiteTransaction? transaction = connection.BeginTransaction())
                {
                    foreach (TimeResult result in results)
                    {
                        Results.AddTimingResult(result, connection);
                    }
                    transaction.Commit();
                }
                connection.Close();
            }
            finally
            {
                dbLock.Exit();
            }
        }

        public void RemoveTimingResult(TimeResult tr)
        {
            Log.D("SQLiteInterface", "Attempting to grab Lock: ID 53");
            dbLock.Enter();
            try
            {
                SQLiteConnection connection = new($"Data Source={info};Version=3;Foreign Keys=False");
                connection.Open();
                Results.RemoveTimingResult(tr, connection);
                connection.Close();
            }
            finally
            {
                dbLock.Exit();
            }
        }

        public List<TimeResult> GetTimingResults(int eventId)
        {
            List<TimeResult> output = [];
            Log.D("SQLiteInterface", "Attempting to grab Lock: ID 54");
            if (!dbLock.TryEnter(3000))
            {
                Log.D("SQLiteInterface", "Failed to grab Lock: ID 54");
                return output;
            }
            try
            {
                SQLiteConnection connection = new($"Data Source={info};Version=3;Foreign Keys=False");
                connection.Open();
                output = Results.GetTimingResults(eventId, connection);
                connection.Close();
            }
            finally
            {
                dbLock.Exit();
            }
            return output;
        }

        public List<TimeResult> GetFinishTimes(int eventId)
        {
            List<TimeResult> output = [];
            Log.D("SQLiteInterface", "Attempting to grab Lock: ID 120");
            if (!dbLock.TryEnter(3000))
            {
                Log.D("SQLiteInterface", "Failed to grab Lock: ID 120");
                return output;
            }
            try
            {
                SQLiteConnection connection = new($"Data Source={info};Version=3;Foreign Keys=False");
                connection.Open();
                output = Results.GetFinishTimes(eventId, connection);
                connection.Close();
            }
            finally
            {
                dbLock.Exit();
            }
            return output;
        }

        public List<TimeResult> GetLastSeenResults(int eventId)
        {
            List<TimeResult> output = [];
            Log.D("SQLiteInterface", "Attempting to grab Lock: ID 137");
            if (!dbLock.TryEnter(3000))
            {
                Log.D("SQLiteInterface", "Failed to grab Lock: ID 137");
                return output;
            }
            try
            {
                SQLiteConnection connection = new($"Data Source={info};Version=3;Foreign Keys=False");
                connection.Open();
                output = Results.GetLastSeenResults(eventId, connection);
                connection.Close();
            }
            finally
            {
                dbLock.Exit();
            }
            return output;
        }

        public List<TimeResult> GetStartTimes(int eventId)
        {
            List<TimeResult> output = [];
            Log.D("SQLiteInterface", "Attempting to grab Lock: ID 55");
            if (!dbLock.TryEnter(3000))
            {
                Log.D("SQLiteInterface", "Failed to grab Lock: ID 55");
                return output;
            }
            try
            {
                SQLiteConnection connection = new($"Data Source={info};Version=3;Foreign Keys=False");
                connection.Open();
                output = Results.GetStartTimes(eventId, connection);
                connection.Close();
            }
            finally
            {
                dbLock.Exit();
            }
            return output;
        }

        public List<TimeResult> GetSegmentTimes(int eventId, int segmentId)
        {
            List<TimeResult> output = [];
            Log.D("SQLiteInterface", "Attempting to grab Lock: ID 56");
            if (!dbLock.TryEnter(3000))
            {
                Log.D("SQLiteInterface", "Failed to grab Lock: ID 56");
                return output;
            }
            try
            {
                SQLiteConnection connection = new($"Data Source={info};Version=3;Foreign Keys=False");
                connection.Open();
                output = Results.GetSegmentTimes(eventId, segmentId, connection);
                connection.Close();
            }
            finally
            {
                dbLock.Exit();
            }
            return output;
        }

        public void UpdateTimingResult(TimeResult oldResult, string newTime)
        {
            Log.D("SQLiteInterface", "Attempting to grab Lock: ID 57");
            dbLock.Enter();
            try
            {
                SQLiteConnection connection = new($"Data Source={info};Version=3;Foreign Keys=False");
                connection.Open();
                Results.UpdateTimingResult(oldResult, newTime, connection);
                connection.Close();
            }
            finally
            {
                dbLock.Exit();
            }
        }

        public void SetUploadedTimingResults(List<TimeResult> results)
        {
            Log.D("SQLiteInterface", "Attempting to grab Lock: ID 129");
            dbLock.Enter();
            try
            {
                SQLiteConnection connection = new($"Data Source={info};Version=3;Foreign Keys=False");
                connection.Open();
                Results.SetUploadedTimingResults(results, connection);
                connection.Close();
            }
            finally
            {
                dbLock.Exit();
            }
        }

        public List<TimeResult> GetNonUploadedResults(int eventId)
        {
            List<TimeResult> output = [];
            Log.D("SQLiteInterface", "Attempting to grab Lock: ID 130");
            if (!dbLock.TryEnter(3000))
            {
                Log.D("SQLiteInterface", "Failed to grab Lock: ID 130");
                return output;
            }
            try
            {
                SQLiteConnection connection = new($"Data Source={info};Version=3;Foreign Keys=False");
                connection.Open();
                output = Results.GetNonUploadedResults(eventId, connection);
                connection.Close();
            }
            finally
            {
                dbLock.Exit();
            }
            return output;
        }

        public bool UnprocessedResultsExist(int eventId)
        {
            long output;
            Log.D("SQLiteInterface", "Attempting to grab Lock: ID 59");
            if (!dbLock.TryEnter(3000))
            {
                Log.D("SQLiteInterface", "Failed to grab Lock: ID 59");
                return false;
            }
            try
            {
                SQLiteConnection connection = new($"Data Source={info};Version=3;Foreign Keys=False");
                connection.Open();
                output = Results.UnprocessedResultsExist(eventId, connection);
                connection.Close();
            }
            finally
            {
                dbLock.Exit();
            }
            return output != 0;
        }

        public void ResetTimingResultsEvent(int eventId)
        {
            Log.D("SQLiteInterface", "Attempting to grab Lock: ID 60");
            dbLock.Enter();
            try
            {
                SQLiteConnection connection = new($"Data Source={info};Version=3;Foreign Keys=False");
                connection.Open();
                Results.ResetTimingResultsEvent(eventId, connection);
                connection.Close();
            }
            finally
            {
                dbLock.Exit();
            }
        }

        public void ResetTimingResultsPlacements(int eventId)
        {
            Log.D("SQLiteInterface", "Attempting to grab Lock: ID 64");
            dbLock.Enter();
            try
            {
                SQLiteConnection connection = new($"Data Source={info};Version=3;Foreign Keys=False");
                connection.Open();
                Results.ResetTimingResultsPlacements(eventId, connection);
                connection.Close();
            }
            finally
            {
                dbLock.Exit();
            }
        }
    }
}
