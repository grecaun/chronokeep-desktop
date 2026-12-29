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
using System.Linq;

namespace Chronokeep.MemStore
{
    internal partial class MemStore
    {
        /**
         * BibChipAssociation Functions
         */

        // Brings every read's bib, name, and location in line with what's saved now. Caller must hold memStoreLock.
        private static void UpdateReadBibs()
        {
            Dictionary<string, Participant> bibPartDict = [];
            foreach (Participant part in participants.Values.Where(part => part.Bib.Length > 0).OrderByDescending(part => part.EventSpecific.IsRemoved))
            {
                bibPartDict[part.Bib] = part;
            }
            foreach (ChipRead cr in chipReads.Values)
            {
                cr.ChipBib = chipToBibAssociations.TryGetValue(cr.ChipNumber, out BibChipAssociation? bc) ? bc.Bib : Constants.Timing.CHIPREAD_DUMMYBIB;
                cr.Name = bibPartDict.TryGetValue(cr.Bib, out Participant? p) ? $"{p.FirstName} {p.LastName}".Trim() : "";
                cr.LocationName = locations.TryGetValue(cr.LocationId, out TimingLocation? loc) ? loc.Name : "";
            }
        }

        /// <summary>
        /// Removes chips from the database that were just saved again written another way. It keeps both, and the old one
        /// could be used the next time the event is opened. Caller must hold memStoreLock.
        /// </summary>
        /// <param name="old">What was saved for the chips before.</param>
        /// <param name="current">What's saved for them now.</param>
        private void RemoveOldSpellings(List<BibChipAssociation> old, Dictionary<string, BibChipAssociation> current)
        {
            List<BibChipAssociation> replaced = old.FindAll(x => current[x.Chip].Chip != x.Chip);
            if (replaced.Count > 0)
            {
                database.RemoveBibChipAssociations(replaced);
            }
        }

        public void AddBibChipAssociation(int eventId, List<BibChipAssociation> assoc)
        {
            Log.D("MemStore", "AddBibChipAssociation");
            foreach (BibChipAssociation bc in assoc)
            {
                bc.TrimFields();
            }
            database.AddBibChipAssociation(eventId, assoc);
            try
            {
                memStoreLock.Enter();
                try
                {
                    if (theEvent != null && theEvent.Identifier == eventId)
                    {
                        List<BibChipAssociation> old = [];
                        foreach (BibChipAssociation item in assoc)
                        {
                            // Where it's saved is decided by the event id given, not the one the chip came with.
                            BibChipAssociation bc = new() { EventId = eventId, Bib = item.Bib, Chip = item.Chip };
                            if (chipToBibAssociations.TryGetValue(bc.Chip, out BibChipAssociation? known))
                            {
                                old.Add(known);
                            }
                            RemoveCachedChip(bc.Chip);
                            chipToBibAssociations[bc.Chip] = bc;
                            if (!bibToChipAssociations.TryGetValue(bc.Bib, out Dictionary<string, BibChipAssociation>? _))
                            {
                                bibToChipAssociations[bc.Bib] = new(ChipMatch.Comparer);
                            }
                            bibToChipAssociations[bc.Bib][bc.Chip] = bc;
                        }
                        RemoveOldSpellings(old, chipToBibAssociations);
                        UpdateReadBibs();
                    }
                    else if (eventId == -1)
                    {
                        List<BibChipAssociation> old = [];
                        foreach (BibChipAssociation soc in assoc)
                        {
                            if (ignoredChips.TryGetValue(soc.Chip, out BibChipAssociation? known))
                            {
                                old.Add(known);
                            }
                            ignoredChips[soc.Chip] = new BibChipAssociation { EventId = eventId, Bib = soc.Bib, Chip = soc.Chip };
                        }
                        RemoveOldSpellings(old, ignoredChips);
                    }
                }
                finally
                {
                    memStoreLock.Exit();
                }
            }
            catch (Exception e)
            {
                Log.E("MemStore", $"Exception acquiring memStoreLock. {e.Message}");
                throw new ChronokeepLockException($"memStoreLock {e.Message}");
            }
        }

        public List<BibChipAssociation> GetBibChips()
        {
            Log.D("MemStore", "GetBibChips");
            List<BibChipAssociation> output = [];
            try
            {
                if (!memStoreLock.TryEnter(LockTimeout)) return output;
                try
                {
                    output.AddRange(chipToBibAssociations.Values);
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

        public List<BibChipAssociation> GetBibChips(int eventId)
        {
            Log.D("MemStore", "GetBibChips");
            List<BibChipAssociation> output = [];
            try
            {
                if (!memStoreLock.TryEnter(LockTimeout)) return output;
                try
                {
                    if (theEvent != null && theEvent.Identifier == eventId)
                    {
                        output.AddRange(chipToBibAssociations.Values);
                    }
                    else if (eventId == -1)
                    {
                        output.AddRange(ignoredChips.Values);
                    }
                    else
                    {
                        output.AddRange(database.GetBibChips(eventId));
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
            return output;
        }

        /// <summary>
        /// Removes a chip from both association maps, keeping any other chips assigned to the same bib.
        /// Caller must hold memStoreLock.
        /// </summary>
        private static void RemoveCachedChip(string chip)
        {
            if (!chipToBibAssociations.Remove(chip, out BibChipAssociation? assoc)) return;
            if (bibToChipAssociations.TryGetValue(assoc.Bib, out Dictionary<string, BibChipAssociation>? chips))
            {
                chips.Remove(chip);
                if (chips.Count == 0)
                {
                    bibToChipAssociations.Remove(assoc.Bib);
                }
            }
        }

        public void RemoveBibChipAssociation(int eventId, string chip)
        {
            Log.D("MemStore", "RemoveBibChipAssociation");
            database.RemoveBibChipAssociation(eventId, chip);
            try
            {
                memStoreLock.Enter();
                try
                {
                    if (theEvent != null && theEvent.Identifier == eventId)
                    {
                        RemoveCachedChip(chip);
                        UpdateReadBibs();
                    }
                    else if (eventId == -1)
                    {
                        ignoredChips.Remove(chip);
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

        public void RemoveBibChipAssociation(BibChipAssociation assoc)
        {
            Log.D("MemStore", "RemoveBibChipAssociation");
            database.RemoveBibChipAssociation(assoc);
            try
            {
                memStoreLock.Enter();
                try
                {
                    if (theEvent != null && theEvent.Identifier == assoc.EventId)
                    {
                        RemoveCachedChip(assoc.Chip);
                    }
                    else if (assoc.EventId == -1)
                    {
                        ignoredChips.Remove(assoc.Chip);
                    }
                    UpdateReadBibs();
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

        public void RemoveBibChipAssociations(List<BibChipAssociation> assocs)
        {
            Log.D("MemStore", "RemoveBibChipAssociation");
            database.RemoveBibChipAssociations(assocs);
            try
            {
                memStoreLock.Enter();
                try
                {
                    foreach (BibChipAssociation assoc in assocs)
                    {
                        if (theEvent != null && theEvent.Identifier == assoc.EventId)
                        {
                            RemoveCachedChip(assoc.Chip);
                        }
                        else if (assoc.EventId == -1)
                        {
                            ignoredChips.Remove(assoc.Chip);
                        }
                    }
                    UpdateReadBibs();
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
