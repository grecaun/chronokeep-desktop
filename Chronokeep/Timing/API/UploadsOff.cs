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
using Chronokeep.Network.API;
using Chronokeep.Objects;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Chronokeep.Timing.API
{
    /// <summary>
    /// Takes a distance's results off the website after uploading it is turned off, or the distance is removed. They'd stay
    /// there without being updated otherwise.
    /// </summary>
    internal static class UploadsOff
    {
        // How long to wait for an upload that's already going, which could put the results back.
        private const int UPLOAD_WAIT_SECONDS = 30;

        /// <summary>
        /// Finds the distances that have results on the website, for asking if they should be removed.
        /// </summary>
        /// <param name="theEvent">The event.</param>
        /// <param name="database">The database.</param>
        /// <param name="off">The distances that aren't going to be uploaded, as they were last saved.</param>
        /// <returns>The ones with results on the website, or an empty list if the event isn't linked to one.</returns>
        public static List<Distance> OnWebsite(Event theEvent, IdbInterface database, IEnumerable<Distance> off)
        {
            // Results of linked distances go up under the main distance's name.
            List<Distance> output = [.. off.Where(x => Constants.Timing.DISTANCE_NO_LINKED_ID == x.LinkedDistance)];
            if (output.Count < 1 || !TryGetWebsite(theEvent, database, out _, out _)) return [];
            HashSet<string> uploaded = Rescore.UploadedDistances(theEvent, database);
            output.RemoveAll(x => !uploaded.Contains(x.Name));
            return output;
        }

        /// <summary>Asks if the results of distances that aren't uploaded anymore should be removed.</summary>
        public static string Question(List<Distance> off) =>
            $"Results for {Names(off)} have already been uploaded. They'll stay on the website but won't be updated anymore. Do you want to remove them?";

        /// <summary>Asks if the results of distances that are about to be removed should be removed from the website too.</summary>
        public static string RemovedQuestion(List<Distance> removing) =>
            $"Results for {Names(removing)} have already been uploaded. Do you want to remove them from the website too?";

        /// <summary>
        /// Removes distances' results from the website, once they're saved as not uploaded. One that can't be removed is turned
        /// back on, so it can be tried again.
        /// </summary>
        /// <param name="theEvent">The event.</param>
        /// <param name="database">The database.</param>
        /// <param name="off">The distances with the names they were uploaded with.</param>
        /// <returns>The distances that were turned back on.</returns>
        public static async Task<List<Distance>> Remove(Event theEvent, IdbInterface database, List<Distance> off)
        {
            List<Distance> output = [];
            bool ready = await WaitForUpload();
            foreach (Distance distance in off)
            {
                if (await TryRemove(theEvent, database, distance, ready)) continue;
                if (database.GetDistance(distance.Identifier) is not Distance saved) continue;
                saved.Upload = true;
                database.UpdateDistance(saved);
                output.Add(saved);
            }
            return output;
        }

        /// <summary>
        /// Removes the results of distances that have been removed from the event. Any that can't be are removed at the next upload.
        /// </summary>
        /// <param name="theEvent">The event.</param>
        /// <param name="database">The database.</param>
        /// <param name="removed">The distances that were removed.</param>
        /// <returns>The distances with results that are still on the website.</returns>
        public static async Task<List<Distance>> RemoveGone(Event theEvent, IdbInterface database, List<Distance> removed)
        {
            List<Distance> output = [];
            bool ready = await WaitForUpload();
            foreach (Distance distance in removed)
            {
                if (!await TryRemove(theEvent, database, distance, ready))
                {
                    output.Add(distance);
                }
            }
            if (output.Count > 0)
            {
                Rescore.RemoveBeforeUpload(theEvent.Identifier, output.Select(x => x.Name));
            }
            return output;
        }

        private static async Task<bool> TryRemove(Event theEvent, IdbInterface database, Distance distance, bool ready)
        {
            bool output = false;
            try
            {
                if (!ready || !TryGetWebsite(theEvent, database, out ApiObject? api, out string[] eventIds))
                {
                    throw new InvalidOperationException("Results are still being uploaded, or the event isn't linked anymore.");
                }
                await ApiHandlers.DeleteDistanceResults(api!, eventIds[0], eventIds[1], distance.Name);
                // It could have been renamed when it was turned off.
                Rescore.DistanceRemoved(theEvent, database, [distance.Name, database.GetDistance(distance.Identifier)?.Name ?? distance.Name]);
                output = true;
            }
            catch (Exception ex)
            {
                Log.E("Timing.API.UploadsOff", $"Unable to remove a distance's results from the website. {ex.Message}");
            }
            return output;
        }

        /// <summary>Says which results couldn't be removed.</summary>
        public static string NotRemoved(List<Distance> kept) =>
            $"The results for {Names(kept)} couldn't be removed from the website, so Upload Results was turned back on. Turn it off on the Distances page to try again.";

        /// <summary>Says which removed distances still have results on the website.</summary>
        public static string GoneNotRemoved(List<Distance> kept) =>
            $"The results for {Names(kept)} couldn't be removed from the website. Chronokeep will try again at the next upload, as long as it isn't closed before then.";

        private static string Names(List<Distance> distances) => string.Join(", ", distances.Select(x => x.Name));

        private static bool TryGetWebsite(Event theEvent, IdbInterface database, out ApiObject? api, out string[] eventIds)
        {
            eventIds = theEvent.ApiEventId.Split(',');
            api = theEvent.ApiId > 0 && eventIds.Length == 2 ? database.GetApi(theEvent.ApiId) : null;
            return api != null;
        }

        private static async Task<bool> WaitForUpload()
        {
            for (int i = 0; i < UPLOAD_WAIT_SECONDS && ApiController.IsUploading(); i++)
            {
                await Task.Delay(1000);
            }
            return !ApiController.IsUploading();
        }
    }
}
