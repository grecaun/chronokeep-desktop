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
using Chronokeep.Interfaces.UI;
using Chronokeep.Objects;
using Chronokeep.Objects.ChronokeepPortal;
using Chronokeep.Objects.ChronokeepRemote;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Chronokeep.Timing.Readers
{
    /// <summary>
    /// Saves the reads a reader sends. Ones that can't be saved, such as when the disk is full, are kept and tried again
    /// until they are, even if the reader disconnects.
    /// </summary>
    internal sealed class ReadSaver(IdbInterface database, IMainWindow? window)
    {
        // Each try waits a second longer than the last, up to this many.
        private const int MAX_RETRY_SECONDS = 10;
        // A problem that's gone by now isn't worth telling anyone about.
        private const int TRIES_BEFORE_WARNING = 3;

        // Each message's reads are saved by themselves, so one bad read can't hold up the rest.
        private readonly List<List<ChipRead>> unsaved = [];
        private readonly Lock unsavedLock = new();
        private bool retrying;

        /// <summary>Whether there are reads that haven't been saved yet.</summary>
        internal bool IsRetrying
        {
            get
            {
                lock (unsavedLock)
                {
                    return retrying;
                }
            }
        }

        /// <summary>Saves reads now, or as soon as it's possible.</summary>
        /// <param name="reads">The reads to save.</param>
        /// <param name="readerName">What to call the reader if someone has to be told.</param>
        /// <param name="address">The reader's IP address.</param>
        internal void Save(List<ChipRead> reads, string readerName, string address)
        {
            if (reads.Count < 1 || TrySave(reads)) return;
            lock (unsavedLock)
            {
                unsaved.Add(reads);
                if (retrying) return;
                retrying = true;
            }
            _ = Task.Run(() => Retry(readerName, address));
        }

        private bool TrySave(List<ChipRead> reads)
        {
            try
            {
                // A read that was already saved is ignored by the database, so trying again can't add it twice.
                database.AddChipReads(reads);
                return true;
            }
            catch (Exception e)
            {
                Log.E("Timing.Readers.ReadSaver", $"Unable to save {reads.Count} reads, will try again. {e.Message}");
                return false;
            }
        }

        private async Task Retry(string readerName, string address)
        {
            int tries = 0;
            while (true)
            {
                await Task.Delay(TimeSpan.FromSeconds(Math.Min(tries + 1, MAX_RETRY_SECONDS)));
                List<List<ChipRead>> waiting;
                lock (unsavedLock)
                {
                    waiting = [.. unsaved];
                }
                List<List<ChipRead>> saved = [.. waiting.Where(TrySave)];
                bool done;
                lock (unsavedLock)
                {
                    unsaved.RemoveAll(saved.Contains);
                    done = unsaved.Count < 1;
                    retrying = !done;
                }
                if (saved.Count > 0)
                {
                    window?.NotifyTimingWorker();
                }
                if (done)
                {
                    if (tries >= TRIES_BEFORE_WARNING)
                    {
                        Tell(PortalNotification.READS_SAVED, readerName, address);
                    }
                    return;
                }
                tries++;
                if (TRIES_BEFORE_WARNING == tries)
                {
                    Tell(PortalNotification.READS_NOT_SAVED, readerName, address);
                }
            }
        }

        private void Tell(string type, string readerName, string address)
        {
            window?.ShowNotificationDialog(readerName, address, new RemoteNotification
            {
                Type = type,
                When = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
            });
        }
    }
}
