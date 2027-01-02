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
using Chronokeep.UI.Participants;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Chronokeep.Agents.Changes
{
    /// <summary>Changes to people and the chips they wear, saved the way the Participants and Chips pages save them.</summary>
    internal sealed class PeopleChanges(Event theEvent, IdbInterface database)
    {
        private readonly List<Participant> people = database.GetParticipants(theEvent.Identifier);
        private readonly List<Distance> distances = database.GetDistances(theEvent.Identifier);

        internal Change Add(AddPersonArguments wanted)
        {
            string first = wanted.First.Trim(), last = wanted.Last.Trim();
            if (first.Length < 1 && last.Length < 1)
            {
                throw new AgentException("Nobody was added, because they need a name.");
            }
            Distance distance = AgentChanges.FindDistance(distances, wanted.Distance);
            string bib = Bibs.Normalize(wanted.Bib?.Trim());
            CheckBibFree(bib, null);
            EventSpecific entry = new(theEvent.Identifier, distance.Identifier, distance.Name, bib, 0, "", "", "", false, "", wanted.Division?.Trim() ?? "");
            Participant person = new(first, last, "", "", "", "", wanted.Age is { } age ? BirthdateFor(age) : "", entry, "", "", "", "", "", "",
                Participant.FormatGender(wanted.Gender ?? "", theEvent.UseMaleFemale), "", "");
            // The way it's saved, so the log says what it will be.
            person.FormatData(theEvent.UseMaleFemale);
            CheckNotEntered(person, people);
            string details = string.Join(", ", new[]
            {
                distance.Name,
                bib.Length > 0 ? $"bib {bib}" : "no bib",
                wanted.Age is { } years ? $"age {years}" : "no age",
                person.Gender,
                entry.Division.Length > 0 ? $"division {entry.Division}" : "",
            }.Where(x => x.Length > 0));
            return new($"Added {Name(person)}: {details}.", () =>
            {
                Participant.MarkChangedDetails([person], people, theEvent.UseMaleFemale);
                database.AddParticipant(person);
                return "";
            });
        }

        internal Change Change(ChangePersonArguments wanted)
        {
            Participant person = Find(wanted.Bib, wanted.Name);
            Participant changed = person.Clone();
            EventSpecific entry = changed.EventSpecific;
            Distance? distance = wanted.Distance == null ? null : AgentChanges.FindDistance(distances, wanted.Distance);
            string first = wanted.NewFirst?.Trim() ?? person.FirstName, last = wanted.NewLast?.Trim() ?? person.LastName;
            if (first.Length < 1 && last.Length < 1)
            {
                throw new AgentException("Nothing was changed, because a person needs a name.");
            }
            string bib = wanted.NewBib == null ? person.Bib : Bibs.Normalize(wanted.NewBib.Trim());
            if (bib != person.Bib)
            {
                CheckBibFree(bib, person);
            }
            if (person.Anonymous && (wanted.NewFirst != null || wanted.NewLast != null))
            {
                throw new AgentException("Nothing was changed, because this person asked to be anonymous. The user can change their name on the Participants page.");
            }
            changed.Update(first, last,
                wanted.Gender == null ? person.Gender : Participant.FormatGender(wanted.Gender, theEvent.UseMaleFemale),
                wanted.Age is { } age && age != person.GetAge(theEvent.Date) ? BirthdateFor(age) : person.Birthdate,
                distance ?? distances.Find(d => d.Identifier == entry.DistanceIdentifier) ?? throw new AgentException("Nothing was changed, because this person isn't in a distance. Say which one they're in."),
                bib, person.Mobile);
            entry.Division = wanted.Division?.Trim() ?? entry.Division;
            changed.FormatData(theEvent.UseMaleFemale);

            // Older entries can be written another way, such as F, which isn't a change.
            Participant before = person.Clone();
            before.FormatData(theEvent.UseMaleFemale);
            List<string> changes = [];
            void Compare(string what, string old, string next)
            {
                if (old != next)
                {
                    changes.Add($"{what} {Or(old)} to {Or(next)}");
                }
            }
            Compare("name", $"{before.FirstName} {before.LastName}".Trim(), $"{changed.FirstName} {changed.LastName}".Trim());
            Compare("bib", person.Bib, changed.Bib);
            Compare("distance", DistanceName(person), DistanceName(changed));
            Compare("age", person.Age(theEvent.Date), changed.Age(theEvent.Date));
            Compare("gender", before.Gender, changed.Gender);
            Compare("division", person.Division, changed.Division);
            if (changes.Count < 1)
            {
                throw new AgentException($"Nothing was changed, because {Who(person)} already has those details.");
            }
            CheckNotEntered(changed, people.Where(p => p.EventSpecific.Identifier != entry.Identifier));
            return new($"Changed {Who(person)}: {string.Join(", ", changes)}.", () =>
            {
                // A higher version tells downloads from the website that it was changed here.
                entry.Version += 1;
                var saved = changed.EntryKey();
                database.UpdateParticipant(changed);
                if (saved != changed.EntryKey())
                {
                    throw new AgentException("The change wasn't saved, because someone else was entered with the same details.");
                }
                return "";
            })
            { Touches = [(HeldEdit.Person, entry.Identifier)] };
        }

        internal Change ChangeDistance(ChangeDistanceArguments wanted)
        {
            Distance distance = AgentChanges.FindDistance(distances, wanted.Distance);
            List<Participant> moving = [.. wanted.Bibs.Select(b => Bibs.Normalize(b.Trim())).Distinct().Select(b => Find(b, null)).Where(p => p.EventSpecific.DistanceIdentifier != distance.Identifier)];
            if (moving.Count < 1)
            {
                throw new AgentException($"Nothing was changed, because everyone given is already in {distance.Name}.");
            }
            List<Participant> changed = [];
            foreach (Participant person in moving)
            {
                Participant next = person.Clone();
                next.EventSpecific.DistanceIdentifier = distance.Identifier;
                next.EventSpecific.DistanceName = distance.Name;
                next.EventSpecific.Version += 1;
                CheckNotEntered(next, people.Where(p => p.EventSpecific.Identifier != person.EventSpecific.Identifier));
                changed.Add(next);
            }
            return new($"Moved {moving.Count} to {distance.Name}: {string.Join(", ", moving.Select(p => $"{Who(p)} from {Or(DistanceName(p))}"))}.", () =>
            {
                database.UpdateParticipants(changed);
                List<Participant> kept = changed.FindAll(p => p.EventSpecific.DistanceIdentifier != distance.Identifier);
                return kept.Count < 1 ? "" : $"These weren't moved, because the distance already has the same person: {string.Join(", ", kept.Select(Who))}.";
            })
            { Touches = [.. changed.Select(p => (HeldEdit.Person, p.EventSpecific.Identifier))] };
        }

        internal Change AssignChip(AssignChipArguments wanted)
        {
            string chip = wanted.Chip.Trim(), bib = Bibs.Normalize(wanted.Bib.Trim());
            if (chip.Length < 1 || bib.Length < 1)
            {
                throw new AgentException("Nothing was changed, because a chip and a bib are both needed.");
            }
            string? oldBib = SavedChip(chip)?.Bib;
            if (oldBib == bib)
            {
                throw new AgentException($"Nothing was changed, because chip {chip} is already bib {bib}'s.");
            }
            if (oldBib != null && !wanted.TakeFromOther)
            {
                throw new AgentException($"Nothing was changed, because chip {chip} is bib {oldBib}'s. Set take_from_other to true if it should be bib {bib}'s instead.");
            }
            List<string> notes = [];
            if (!people.Exists(p => p.Bib == bib))
            {
                notes.Add($"Nobody has bib {bib} yet.");
            }
            if (database.GetBibChips(-1).Exists(c => ChipMatch.Comparer.Equals(c.Chip, chip)))
            {
                notes.Add("This chip is on the list of ignored chips, so its reads still don't count. The user can change that on the Chips page.");
            }
            return new($"Gave chip {chip} to bib {bib}{(oldBib == null ? "" : $", taken from bib {oldBib}")}.", () =>
            {
                database.AddBibChipAssociation(theEvent.Identifier, [new() { EventId = theEvent.Identifier, Bib = bib, Chip = chip }]);
                return string.Join(" ", notes);
            });
        }

        internal Change RemoveChip(RemoveChipArguments wanted)
        {
            BibChipAssociation saved = SavedChip(wanted.Chip.Trim()) ?? throw new AgentException($"Nothing was changed, because chip {wanted.Chip.Trim()} isn't anyone's.");
            return new($"Took chip {saved.Chip} from bib {saved.Bib}.", () =>
            {
                database.RemoveBibChipAssociation(saved);
                return "";
            });
        }

        private BibChipAssociation? SavedChip(string chip) => database.GetBibChips(theEvent.Identifier).Find(c => ChipMatch.Comparer.Equals(c.Chip, chip));

        // Someone without a bib can only be found by name.
        private Participant Find(string? bib, string? name)
        {
            string wantedBib = Bibs.Normalize(bib?.Trim()), wantedName = name?.Trim() ?? "";
            if (wantedBib.Length < 1 && wantedName.Length < 1)
            {
                throw new AgentException("Nothing was changed. Say who to change with their bib, or their name if they don't have one.");
            }
            List<Participant> found = wantedBib.Length > 0
                ? people.FindAll(p => p.Bib == wantedBib)
                : people.FindAll(p => !p.Anonymous && $"{p.FirstName} {p.LastName}".Trim().Equals(wantedName, StringComparison.OrdinalIgnoreCase));
            // Someone removed from registration may still have a bib that's been given to someone else.
            if (found.Count > 1 && found.Exists(p => !p.EventSpecific.IsRemoved))
            {
                found.RemoveAll(p => p.EventSpecific.IsRemoved);
            }
            string who = wantedBib.Length > 0 ? $"bib {wantedBib}" : wantedName;
            return found.Count switch
            {
                0 => throw new AgentException($"Nothing was changed, because nobody in {theEvent.Name} is {who}."),
                1 => found[0],
                _ => throw new AgentException($"Nothing was changed, because {found.Count} entries are {who}. The user can change them on the Participants page."),
            };
        }

        private void CheckBibFree(string bib, Participant? except)
        {
            if (bib.Length < 1) return;
            if (people.Find(p => p.Bib == bib && p.EventSpecific.Identifier != except?.EventSpecific.Identifier) is { } owner)
            {
                throw new AgentException($"Nothing was changed, because bib {bib} is already {(owner.Anonymous ? "someone anonymous's" : $"{Name(owner)}'s")}. Give them another bib first, or an empty one for none.");
            }
        }

        // Two entries that are the same in every way can't both be saved.
        private static void CheckNotEntered(Participant person, IEnumerable<Participant> others)
        {
            if (others.Any(p => p.EntryKey() == person.EntryKey()))
            {
                throw new AgentException($"Nothing was changed, because {Who(person)} would be the same as another entry, with the same details, distance, and bib.");
            }
        }

        private string BirthdateFor(int age)
        {
            if (age is < 1 or > ModifyParticipantWindow.MAX_AGE)
            {
                throw new AgentException($"Nothing was changed, because an age has to be from 1 to {ModifyParticipantWindow.MAX_AGE}.");
            }
            int year = EventDates.TryParse(theEvent.Date, out DateTime eventDate) ? eventDate.Year : DateTime.Now.Year;
            return Birthdates.JanuaryFirst(year - age);
        }

        private string DistanceName(Participant person) => distances.Find(d => d.Identifier == person.EventSpecific.DistanceIdentifier)?.Name ?? "";

        private static string Or(string value) => value.Length > 0 ? value : "none";

        // Agents never see the names of anonymous people.
        private static string Name(Participant person) => person.Anonymous ? "someone anonymous" : $"{person.FirstName} {person.LastName}".Trim();

        private static string Who(Participant person) => person.Bib.Length > 0 ? $"{Name(person)} (bib {person.Bib})" : Name(person);
    }
}
