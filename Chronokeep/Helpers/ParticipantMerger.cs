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

using Chronokeep.Objects;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Chronokeep.Helpers
{
    /// <summary>
    /// How one download source (the Chronokeep API, Runsignup) describes its people to
    /// <see cref="ParticipantMerger"/>: how to match them to local participants and how to build
    /// the updated or new participant.
    /// </summary>
    internal abstract class MergeSource<T>
    {
        /// <summary>The source's id for a local participant, or "" if it didn't come from this source.</summary>
        public abstract string LocalKey(Participant local);
        /// <summary>The source's id for a downloaded person.</summary>
        public abstract string Key(T item);
        /// <summary>First, last, birthdate and distance name, for people not matched by id.</summary>
        public abstract (string First, string Last, string Birthdate, string Distance) BasicKey(T item);
        /// <summary>Whether a person matched by id really is that local participant.</summary>
        public virtual bool IsSamePerson(T item, Participant local) => true;
        /// <summary>Whether a local participant may be matched by name, birthdate and distance.</summary>
        public virtual bool CanMatchByName(Participant local) => true;
        /// <summary>Finds someone by more than their name, for a person who isn't matched by id.</summary>
        public virtual Participant? FindSame(T item, List<Participant> people) => null;
        /// <summary>Whether a person is another entry of someone who was already matched, instead of someone else with the same name.</summary>
        public virtual bool IsRepeat(T item, Participant matched) => false;
        /// <summary>Gives someone the bib from another entry of theirs if they don't have one. Returns whether it did.</summary>
        public virtual bool TakeBib(T item, Participant matched) => false;
        /// <summary>Whether this download may change the local participant. False skips them.</summary>
        public virtual bool CanUpdate(T item, Participant local) => !WasEditedLocally(local);
        public abstract Participant Updated(T item, Participant local);
        public abstract Participant Created(T item);
        /// <summary>
        /// When a bib changes, the old entry can be kept as its own row so results on the old bib still
        /// have a name. Returns that row, or null to keep nothing.
        /// </summary>
        public virtual Participant? OldBibRow(Participant local)
        {
            // A copy, since the person found may be the one in use and is about to be given their new bib.
            Participant output = local.Clone();
            output.Identifier = Constants.Timing.PARTICIPANT_DUMMYIDENTIFIER;
            output.EventSpecific.Identifier = -1;
            return output;
        }

        /// <summary>
        /// A copy of someone that holds a bib they don't use anymore. It's marked as removed, so it isn't placed, counted or uploaded.
        /// </summary>
        public static Participant BibChangedRow(Participant local)
        {
            Participant output = local.Clone();
            output.Identifier = Constants.Timing.PARTICIPANT_DUMMYIDENTIFIER;
            output.EventSpecific.Identifier = -1;
            output.EventSpecific.ExternalId = "";
            output.EventSpecific.Removed = Constants.Registration.Removed(Constants.Registration.BIB_CHANGED);
            return output;
        }

        /// <summary>Edited in Chronokeep since it was last uploaded or downloaded.</summary>
        public static bool WasEditedLocally(Participant local) =>
            local.EventSpecific.WasEdited;
    }

    internal class MergeResult
    {
        public List<Participant> ToAdd { get; } = [];
        public List<Participant> ToUpdate { get; } = [];
        /// <summary>People a download left alone because they were edited in Chronokeep, or the source said not to.</summary>
        public int Skipped { get; set; }
        /// <summary>Every downloaded person's local participant after the merge, by the source's id.</summary>
        public Dictionary<string, Participant> ByKey { get; } = [];
    }

    /// <summary>
    /// Merges downloaded people into an event's participants. A person is matched by the source's id
    /// first, then any other way the source has, then by first name, last name, birthdate and distance.
    /// Participants edited in Chronokeep since the last upload aren't overwritten. Nothing is saved; the
    /// caller saves ToAdd and ToUpdate.
    /// </summary>
    internal static class ParticipantMerger
    {
        // People type their own names, so capitals don't matter.
        private static (string, string, string, string) NameKey(string first, string last, string birthdate, string distance)
            => (first.ToLowerInvariant(), last.ToLowerInvariant(), birthdate, distance.ToLowerInvariant());

        public static MergeResult Merge<T>(List<Participant> existing, IEnumerable<T> incoming, MergeSource<T> source)
        {
            MergeResult result = new();
            Dictionary<(string, string, string, string), Participant> byName = [];
            Dictionary<string, Participant> byKey = [];
            foreach (Participant p in existing)
            {
                if (source.CanMatchByName(p))
                {
                    byName[NameKey(p.FirstName, p.LastName, p.Birthdate, p.Distance)] = p;
                }
                string key = source.LocalKey(p);
                if (key.Length > 0)
                {
                    byKey[key] = p;
                }
            }
            // Everyone matched so far, with what they are after the merge.
            Dictionary<Participant, Participant> merged = [];
            List<T> people = [.. incoming];
            // Ids go first, so someone isn't taken by another entry with their name.
            Dictionary<int, Participant> byId = [];
            HashSet<Participant> taken = [];
            for (int i = 0; i < people.Count; i++)
            {
                if (byKey.TryGetValue(source.Key(people[i]), out Participant? keyed) && !taken.Contains(keyed) && source.IsSamePerson(people[i], keyed))
                {
                    byId[i] = keyed;
                    taken.Add(keyed);
                }
            }
            List<Participant> known = [.. existing.Where(source.CanMatchByName)];
            // People matched by id are merged first, so other entries of theirs are compared with what they'll be.
            foreach (int i in Enumerable.Range(0, people.Count).OrderBy(x => !byId.ContainsKey(x)))
            {
                T item = people[i];
                string key = source.Key(item);
                (string first, string last, string birthdate, string distance) = source.BasicKey(item);
                (string, string, string, string) name = NameKey(first, last, birthdate, distance);
                Participant? old = byId.GetValueOrDefault(i) ?? source.FindSame(item, known) ?? byName.GetValueOrDefault(name);
                if (old != null && merged.TryGetValue(old, out Participant? matched))
                {
                    if (source.IsRepeat(item, matched))
                    {
                        if (source.TakeBib(item, matched) && !result.ToAdd.Contains(matched) && !result.ToUpdate.Contains(matched))
                        {
                            result.ToUpdate.Add(matched);
                        }
                        result.ByKey[key] = matched;
                        continue;
                    }
                    old = null;
                }
                if (old == null)
                {
                    Participant created = source.Created(item);
                    result.ToAdd.Add(created);
                    result.ByKey[key] = created;
                    merged[created] = created;
                    byName.TryAdd(name, created);
                    known.Add(created);
                    continue;
                }
                merged[old] = old;
                if (!source.CanUpdate(item, old))
                {
                    result.Skipped++;
                    result.ByKey[key] = old;
                    continue;
                }
                Participant updated = source.Updated(item, old);
                if (old.Bib.Length > 0 && !old.Bib.Equals(updated.Bib, StringComparison.OrdinalIgnoreCase)
                    && source.OldBibRow(old) is Participant oldRow)
                {
                    // The same person is only saved once, so adding this row mustn't put back their old details.
                    if (oldRow.PersonKey() == updated.PersonKey())
                    {
                        oldRow.CopyPersonFrom(updated);
                    }
                    result.ToAdd.Add(oldRow);
                }
                result.ToUpdate.Add(updated);
                merged[old] = updated;
                result.ByKey[key] = updated;
            }
            return result;
        }
    }
}
