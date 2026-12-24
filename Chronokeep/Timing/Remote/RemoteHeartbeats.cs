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
using Chronokeep.Network.API;
using Chronokeep.Network.Remote;
using Chronokeep.Objects;
using Chronokeep.Objects.ChronokeepRemote;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Chronokeep.Timing.Remote
{
    /// <summary>
    /// Gets how the readers sending reads to a Chronokeep Remote are doing.
    /// </summary>
    internal static class RemoteHeartbeats
    {
        /// <summary>Gets the latest heartbeats from each remote API with readers set up, one request per API.</summary>
        internal static async Task<List<(string Name, ReaderStatus Status)>> GetStatuses(List<RemoteReader> readers, List<ApiObject> allApis)
        {
            Dictionary<int, ApiObject> apis = allApis.ToDictionary(a => a.Identifier);
            List<(string Name, ReaderStatus Status)> output = [];
            foreach (IGrouping<int, RemoteReader> group in readers.GroupBy(r => r.ApiiDentifier))
            {
                if (!apis.TryGetValue(group.Key, out ApiObject? api))
                {
                    continue;
                }
                Dictionary<string, ReaderHeartbeat>? beats = null;
                try
                {
                    GetHeartbeatsResponse response = await RemoteHandlers.GetHeartbeats(api);
                    beats = [];
                    foreach (ReaderHeartbeat beat in response.Heartbeats ?? [])
                    {
                        beats[beat.ReaderName] = beat;
                    }
                }
                catch (ApiException ex)
                {
                    Log.D("Timing.Remote.RemoteHeartbeats", $"Unable to get heartbeats from {api.Nickname}: {ex.Message}");
                }
                foreach (RemoteReader reader in group)
                {
                    ReaderStatus status = beats == null
                        ? HeartbeatStatus.Unreachable(api.Nickname)
                        : HeartbeatStatus.Describe(reader.Name, beats.GetValueOrDefault(reader.Name));
                    output.Add((reader.Name, status));
                }
            }
            return [.. output.OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase)];
        }
    }
}
