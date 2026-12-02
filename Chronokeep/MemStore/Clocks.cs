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
using Chronokeep.Objects;
using System;
using System.Collections.Generic;

namespace Chronokeep.MemStore
{
    internal partial class MemStore
    {
        /**
         * Banned Email/Phone Functions
         */

        public List<Chronoclock> GetClocks()
        {
            Log.D("MemStore", "GetClocks");
            List<Chronoclock> output = [];
            try
            {
                if (!memStoreLock.TryEnter(LockTimeout)) return output;
                try
                {
                    output.AddRange(clocks.Values);
                }
                finally
                {
                    memStoreLock.Exit();
                }
            }
            catch (Exception e)
            {
                Log.D("MemStore", $"Exception acquiring memStoreLock. {e.Message}");
                throw new ChronokeepLockException($"memStoreLock {e.Message}");
            }
            return output;
        }

        public int AddClock(Chronoclock clock)
        {
            Log.D("MemStore", "AddClock");
            clock.Identifier = database.AddClock(clock);
            try
            {
                memStoreLock.Enter();
                try
                {
                    // The database ignores a clock with a name or url that's already taken.
                    if (clock.Identifier > 0)
                    {
                        clocks[clock.Identifier] = clock;
                    }
                }
                finally
                {
                    memStoreLock.Exit();
                }
            }
            catch (Exception e)
            {
                Log.D("MemStore", $"Exception acquiring memStoreLock. {e.Message}");
                throw new ChronokeepLockException($"memStoreLock {e.Message}");
            }
            return clock.Identifier;
        }

        public void UpdateClock(Chronoclock clock)
        {
            Log.D("MemStore", "UpdateClock");
            database.UpdateClock(clock);
            try
            {
                memStoreLock.Enter();
                try
                {
                    // The database ignores a name or url that's already taken, so keep what was saved.
                    clocks[clock.Identifier] = database.GetClocks().Find(x => x.Identifier == clock.Identifier) ?? clock;
                }
                finally
                {
                    memStoreLock.Exit();
                }
            }
            catch (Exception e)
            {
                Log.D("MemStore", $"Exception acquiring memStoreLock. {e.Message}");
                throw new ChronokeepLockException($"memStoreLock {e.Message}");
            }
        }

        public void RemoveClocks(List<Chronoclock> iClocks)
        {
            Log.D("MemStore", "RemoveClocks");
            database.RemoveClocks(iClocks);
            try
            {
                memStoreLock.Enter();
                try
                {
                    foreach (Chronoclock clock in iClocks)
                    {
                        clocks.Remove(clock.Identifier);
                    }
                }
                finally
                {
                    memStoreLock.Exit();
                }
            }
            catch (Exception e)
            {
                Log.D("MemStore", $"Exception acquiring memStoreLock. {e.Message}");
                throw new ChronokeepLockException($"memStoreLock {e.Message}");
            }
        }
    }
}
