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

using System.Text.Json.Serialization;

namespace Chronokeep.Objects.ChronokeepRemote
{
    /*
     * Reads requests
     */
    public class GetReadsRequest
    {
        [JsonPropertyName("reader")]
        public string ReaderName { get; set; } = "";
        [JsonPropertyName("start")]
        public long Start { get; set; }
        [JsonPropertyName("end")]
        public long End { get; set; }
    }

    /// <summary>Limits a heartbeats request to one reader; an empty reader asks for every reader on the account.</summary>
    public class GetHeartbeatsRequest
    {
        [JsonPropertyName("reader")]
        public string ReaderName { get; set; } = "";
    }

    public class DeleteReadsRequest
    {
        [JsonPropertyName("reader")]
        public string ReaderName { get; set; } = "";
        [JsonPropertyName("start")]
        public long Start { get; set; }
        [JsonPropertyName("end")]
        public long End { get; set; }
    }
}

