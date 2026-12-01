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
using Chronokeep.Network.Remote;
using Chronokeep.Objects.ChronokeepRemote;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Chronokeep.Objects
{
    public class ApiObject(int id, string type, string url, string nickname, string authToken, string webUrl)
    {
        public ApiObject() : this(
            0,
            Constants.ApiConstants.CHRONOKEEP_RESULTS,
            Constants.ApiConstants.API_URL[Constants.ApiConstants.CHRONOKEEP_RESULTS],
            "",
            "",
            "") { }

        public int Identifier { get; set; } = id;
        public string Type { get; set; } = type;
        public string Url { get; set; } = url;
        public string Nickname { get; set; } = nickname;
        public string AuthToken { get; set; } = authToken;
        public string WebUrl { get; set; } = webUrl;
        /// <summary>A Runsignup API keeps its secret in the URL column; its key is the auth token.</summary>
        public string Secret => Url;
        public bool IsRunsignup => Type == Constants.ApiConstants.RUNSIGNUP;

        public async Task<List<RemoteReader>> GetReaders()
        {
            if (Type != Constants.ApiConstants.CHRONOKEEP_REMOTE && Type != Constants.ApiConstants.CHRONOKEEP_REMOTE_SELF)
            {
                throw new Exception("not a valid reader type");
            }
            GetReadersResponse response = await RemoteHandlers.GetReaders(this);
            return response.Readers;
        }

        public async Task<(List<ChipRead>, RemoteNotification?)> GetReads(RemoteReader reader, DateTime start, DateTime end)
        {
            if (Type != Constants.ApiConstants.CHRONOKEEP_REMOTE && Type != Constants.ApiConstants.CHRONOKEEP_REMOTE_SELF)
            {
                throw new Exception("not a valid reader type");
            }
            GetReadsResponse result = await RemoteHandlers.GetReads(
                    this,
                    reader.Name,
                    Constants.Timing.UnixDateToEpoch(start.ToUniversalTime()),
                    Constants.Timing.UnixDateToEpoch(end.ToUniversalTime())
                );
            List<ChipRead> output = [];
            foreach (RemoteRead read in result.Reads ?? [])
            {
                // Without knowing if it's a bib or a chip there's nobody to give the read to.
                if (IdentType.unknown == read.IdentType)
                {
                    Log.E("Objects.ApiObject", $"Remote read of {read.Identifier} isn't a bib or a chip.");
                    continue;
                }
                output.Add(read.ConvertToChipRead(reader.EventId, reader.LocationId));
            }
            return (output, result.Notification);
        }

        public async Task<long> DeleteReads(RemoteReader reader, DateTime start, DateTime end)
        {
            if (Type != Constants.ApiConstants.CHRONOKEEP_REMOTE && Type != Constants.ApiConstants.CHRONOKEEP_REMOTE_SELF)
            {
                throw new Exception("not a valid reader type");
            }
            DeleteReadsResponse result = await RemoteHandlers.DeleteReads(
                    this,
                    reader.Name,
                    Constants.Timing.UnixDateToEpoch(start.ToUniversalTime()),
                    Constants.Timing.UnixDateToEpoch(end.ToUniversalTime())
                );
            return result.Count;
        }
    }
}

