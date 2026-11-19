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

using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace Chronokeep.Objects.ChronokeepRemote
{
    /**
     * Responses for read requests
     */
    public class GetReadsResponse
    {
        [JsonPropertyName("count")]
        public long Count { get; init; }
        [JsonPropertyName("reads")]
        public List<RemoteRead>? Reads { get; init; } = [];
        [JsonPropertyName("notification")]
        public RemoteNotification? Notification { get; init; } = new();
    }

    public class DeleteReadsResponse
    {
        [JsonPropertyName("count")]
        public long Count { get; init; }
    }

    /*
     * Response for readers request.
     */
    public class GetReadersResponse
    {
        [JsonPropertyName("readers")]
        public List<RemoteReader> Readers { get; init; } = [];
    }

    /*
     * Response for heartbeats request.
     */
    public class GetHeartbeatsResponse
    {
        [JsonPropertyName("heartbeats")]
        public List<ReaderHeartbeat> Heartbeats { get; init; } = [];
    }
}

