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
namespace Chronokeep.Interfaces.UI
{
    /// <summary>Something about an event that a page or window can be in the middle of changing.</summary>
    public enum HeldEdit { StartTime, WaveStarts, StartWindow, Locations, Distances, Segments, Person, Read }

    /// <summary>
    /// A page or window that saves what it shows, so a change made somewhere else while it's open would be lost. AI agents
    /// can't change those things until it's closed.
    /// </summary>
    public interface IHoldsEdits
    {
        /// <summary>What to ask the user to do so the change can be made, such as "leave the Segments page".</summary>
        string HowToLetGo { get; }

        /// <summary>Whether it would save over a change.</summary>
        /// <param name="id">The entry or read being changed, for people and reads.</param>
        bool Holds(HeldEdit edit, int id);
    }
}
