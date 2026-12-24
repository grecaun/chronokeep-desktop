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
using Chronokeep.Constants;
using Chronokeep.Database;
using Chronokeep.Helpers;
using Chronokeep.IO.HtmlTemplates;
using Chronokeep.Objects;
using Chronokeep.Objects.Notifications;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;

namespace Chronokeep.Network
{
    /// <summary>
    /// Emails people their results through Mailgun.
    /// </summary>
    internal static class ResultEmails
    {
        /// <summary>Downloads the list of people who don't want emails. Tests replace it.</summary>
        internal static Func<ApiObject?, Task<bool>> UpdateBannedEmails { get; set; } = GlobalVars.UpdateBannedEmails;

        /// <summary>
        /// Emails everyone who has finished and hasn't been sent their result yet.
        /// </summary>
        /// <returns>What to tell the user.</returns>
        internal static async Task<string> Send(IdbInterface database, Event theEvent)
        {
            int sent = 0;
            int failed = 0;
            HashSet<int> sentIDs = [];
            List<int> idents = database.GetEmailAlerts(theEvent.Identifier);
            foreach (int esId in idents)
            {
                sentIDs.Add(esId);
            }
            List<TimeResult> finishTimes = GetResults(database.GetFinishTimes(theEvent.Identifier));
            ApiObject api = database.GetApi(theEvent.ApiId)!;
            Dictionary<string, Participant> participantDictionary = [];
            foreach (Participant p in database.GetParticipants(theEvent.Identifier))
            {
                participantDictionary[p.Identifier.ToString()] = p;
            }

            int distances = database.GetDistances(theEvent.Identifier).Count(d => Constants.Timing.DISTANCE_NO_LINKED_ID == d.LinkedDistance);
            MailgunCredentials credentials = MailgunCredentials.GetCredentials(database);
            if (!credentials.Valid())
            {
                return "Emails not sent. Check the Mailgun settings.";
            }
            // Without the list we could send to people who have asked us not to.
            if (!await UpdateBannedEmails(GlobalVars.BlockedListApi(api, database.GetAllApi())) && GlobalVars.BannedEmails.Count < 1)
            {
                return "Emails not sent. Unable to get the list of people who have unsubscribed.";
            }
            // One client for every email, so they share a connection, closed when it's disposed at the end.
            using HttpClient client = new() { Timeout = TimeSpan.FromSeconds(30) };
            string base64String = Convert.ToBase64String(Encoding.ASCII.GetBytes(
                $"{credentials.Username}:{credentials.ApiKey}"));
            client.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue(@"Basic", base64String);
            foreach (TimeResult result in finishTimes)
            {
                Participant? part = participantDictionary.GetValueOrDefault(result.ParticipantId);
                if (part == null || result.EventSpecificId == Constants.Timing.EVENTSPECIFIC_UNKNOWN) continue;
                if (part.Email.Length <= 0 || GlobalVars.BannedEmails.Contains(part.Email) ||
                    sentIDs.Contains(result.EventSpecificId)) continue;
                using MultipartFormDataContent postData = new()
                {
                    { new StringContent(credentials.From()), "from" },
                    { new StringContent(part.Email), "to" },
                    { new StringContent($"{theEvent.Year} {theEvent.Name}"), "subject" },
                    { new StringContent(new HtmlCertificateEmailTemplate(
                        theEvent,
                        result,
                        part.Email,
                        distances == 1,
                        api
                    ).TransformText()), "html" }
                };
                try
                {
                    // Wait for each email, and only count it as sent once Mailgun takes it, so one that
                    // fails is sent again next time.
                    using HttpResponseMessage response = await client.PostAsync($"https://api.mailgun.net/v3/{credentials.Domain}/messages", postData);
                    if (!response.IsSuccessStatusCode)
                    {
                        Log.E("Network.ResultEmails", $"Error sending email: {(int)response.StatusCode} {response.ReasonPhrase}");
                        failed++;
                        continue;
                    }
                }
                catch (Exception ex)
                {
                    Log.E("Network.ResultEmails", $"Error sending email: {ex.Message}");
                    failed++;
                    continue;
                }
                database.AddEmailAlert(theEvent.Identifier, result.EventSpecificId);
                sentIDs.Add(result.EventSpecificId);
                sent++;
            }
            Log.D("Network.ResultEmails", "Async operation to send emails finished.");
            return Message(sent, failed);
        }

        /// <summary>
        /// Finds the result to email each person, the last one they finished. People who did not finish, did not
        /// start, or were removed from the event are left out.
        /// </summary>
        /// <param name="finishTimes">Every finish result in the event.</param>
        /// <returns>One result for each person.</returns>
        internal static List<TimeResult> GetResults(List<TimeResult> finishTimes)
        {
            List<TimeResult> output = [.. finishTimes
                .Where(x => Constants.Timing.TIMERESULT_DUMMYPERSON != x.EventSpecificId && !x.IsDnf() && !x.IsDns() && !x.Removed)
                .GroupBy(x => x.EventSpecificId)
                .Select(x => x.MaxBy(y => y.Occurrence)!)];
            return output;
        }

        internal static string Message(int sent, int failed)
        {
            string output = "There are no new emails to send.";
            if (failed > 0)
            {
                output = $"{sent} sent, {failed} unable to be sent.";
            }
            else if (sent > 0)
            {
                output = "Emails sent.";
            }
            return output;
        }
    }
}
