using System.Reflection;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Chronokeep.Database;
using Chronokeep.Objects;
using Chronokeep.Test.UI.Infrastructure;
using Chronokeep.UI.EventWindows;
using Chronokeep.UI.MainPages;
using Chronokeep.UI.Parts;

namespace Chronokeep.Test.UI
{
    /// <summary>
    /// Copying an event and its parts: a new event copied from an old one, Save Event and Import Event,
    /// and the copy from box on the Distances page. Every field is set to something other than its default,
    /// so a field that isn't copied shows up as a difference.
    /// </summary>
    public class EventCopyTests : UiTestBase
    {
        private int counter = 10;

        /// <summary>Sets every settable int, long, double, string, bool and enum property to a value that isn't its default.</summary>
        private void Fill(object o, params string[] skip)
        {
            foreach (PropertyInfo p in o.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                MethodInfo? set = p.GetSetMethod(true);
                if (set == null || skip.Contains(p.Name) || p.GetIndexParameters().Length > 0) continue;
                counter++;
                Type t = p.PropertyType;
                object? value =
                    t == typeof(int) ? counter
                    : t == typeof(long) ? (long)counter * 3
                    : t == typeof(double) ? counter + 0.25
                    : t == typeof(string) ? $"{p.Name}_{counter}"
                    : t == typeof(bool) ? true
                    : t.IsEnum ? Enum.GetValues(t).GetValue(Enum.GetValues(t).Length - 1)
                    : null;
                if (value != null)
                {
                    set.Invoke(o, [value]);
                }
            }
        }

        /// <summary>The simple properties that differ between two objects, as "Name: old -> new".</summary>
        private static List<string> Differences(object a, object b, params string[] skip)
        {
            List<string> output = [];
            foreach (PropertyInfo p in a.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                Type t = p.PropertyType;
                if (skip.Contains(p.Name) || p.GetIndexParameters().Length > 0
                    || !(t.IsPrimitive || t == typeof(string) || t.IsEnum || t == typeof(DateTime))) continue;
                object? va = p.GetValue(a), vb = p.GetValue(b);
                if (!Equals(va, vb))
                {
                    output.Add($"{a.GetType().Name}.{p.Name}: {va} -> {vb}");
                }
            }
            return output;
        }

        /// <summary>
        /// An old event with every setting changed, a distance with a linked distance, a location,
        /// segments at that location and the finish, and two age groups, the last one marked.
        /// </summary>
        private (Event Old, Distance Half, Distance Relay) BuildOldEvent(bool common)
        {
            Event old = AddEvent("Harvest Half");
            Fill(old, "Identifier", "Name", "Date", "YearCode", "CommonAgeGroups",
                "EventType", "StartSeconds", "StartMilliseconds", "ApiId", "RegistrationApiId");
            old.CommonAgeGroups = common;
            Db.UpdateEvent(old);
            Distance half = AddDistance(old.Identifier, "Half");
            Fill(half, "Identifier", "Name", "EventIdentifier", "LinkedDistance", "StartLocation", "FinishLocation");
            Db.UpdateDistance(half);
            Distance relay = AddDistance(old.Identifier, "Relay");
            Fill(relay, "Identifier", "Name", "EventIdentifier", "LinkedDistance", "StartLocation", "FinishLocation");
            relay.LinkedDistance = half.Identifier;
            Db.UpdateDistance(relay);
            TimingLocation mile = new(old.Identifier, "Mile 6") { MaxOccurrences = 4, IgnoreWithin = 77 };
            mile.Identifier = Db.AddTimingLocation(mile);
            Db.AddSegments(
            [
                new(old.Identifier, half.Identifier, mile.Identifier, 2, 6.2, 6.2, Constants.Distances.KILOMETERS, "Mile Six", "45.1,-122.2", "https://example.com/1"),
                new(old.Identifier, half.Identifier, Constants.Timing.LOCATION_FINISH, 1, 13.1, 6.9, Constants.Distances.KILOMETERS, "Finish Segment", "45.2,-122.3", "https://example.com/2"),
            ]);
            int ageGroupDistance = common ? Constants.Timing.COMMON_AGEGROUPS_DISTANCEID : half.Identifier;
            Db.AddAgeGroups(
            [
                new(old.Identifier, ageGroupDistance, 0, 39, "Young"),
                new(old.Identifier, ageGroupDistance, 40, 99) { LastGroup = true },
            ]);
            Db.SaveCourse(new Course(old.Identifier, half.Identifier, "<gpx>Half</gpx>"));
            return (Db.GetEvent(old.Identifier)!, half, relay);
        }

        /// <summary>Everything about the parts of the copy that doesn't match the original, with ids compared by name.</summary>
        private static List<string> PartDifferences(IdbInterface from, int oldId, IdbInterface to, int newId)
        {
            List<string> output = [];
            Dictionary<int, string> oldDistanceNames = from.GetDistances(oldId).ToDictionary(d => d.Identifier, d => d.Name);
            Dictionary<int, string> newDistanceNames = to.GetDistances(newId).ToDictionary(d => d.Identifier, d => d.Name);
            Dictionary<int, string> oldLocationNames = from.GetTimingLocations(oldId).ToDictionary(l => l.Identifier, l => l.Name);
            Dictionary<int, string> newLocationNames = to.GetTimingLocations(newId).ToDictionary(l => l.Identifier, l => l.Name);
            string Named(Dictionary<int, string> names, int id) => id < 0 ? id.ToString() : names.GetValueOrDefault(id, $"missing {id}");

            Dictionary<string, Distance> oldDistances = from.GetDistances(oldId).ToDictionary(d => d.Name);
            Dictionary<string, Distance> newDistances = to.GetDistances(newId).ToDictionary(d => d.Name);
            Assert.Equal(oldDistances.Keys.Order(), newDistances.Keys.Order());
            foreach (string name in oldDistances.Keys)
            {
                output.AddRange(Differences(oldDistances[name], newDistances[name], "Identifier", "EventIdentifier", "LinkedDistance"));
                if (Named(oldDistanceNames, oldDistances[name].LinkedDistance) != Named(newDistanceNames, newDistances[name].LinkedDistance))
                {
                    output.Add($"Distance {name} linked distance");
                }
            }
            Assert.Equal(
                from.GetCourses(oldId).Select(c => (Named(oldDistanceNames, c.DistanceId), c.Gpx)).Order(),
                to.GetCourses(newId).Select(c => (Named(newDistanceNames, c.DistanceId), c.Gpx)).Order());
            Dictionary<string, TimingLocation> oldLocations = from.GetTimingLocations(oldId).ToDictionary(l => l.Name);
            Dictionary<string, TimingLocation> newLocations = to.GetTimingLocations(newId).ToDictionary(l => l.Name);
            Assert.Equal(oldLocations.Keys.Order(), newLocations.Keys.Order());
            foreach (string name in oldLocations.Keys)
            {
                output.AddRange(Differences(oldLocations[name], newLocations[name], "Identifier", "EventIdentifier"));
            }
            Dictionary<string, Segment> oldSegments = from.GetSegments(oldId).ToDictionary(s => s.Name);
            Dictionary<string, Segment> newSegments = to.GetSegments(newId).ToDictionary(s => s.Name);
            Assert.Equal(oldSegments.Keys.Order(), newSegments.Keys.Order());
            foreach (string name in oldSegments.Keys)
            {
                Segment o = oldSegments[name], n = newSegments[name];
                output.AddRange(Differences(o, n, "Identifier", "EventId", "DistanceId", "LocationId"));
                if (Named(oldDistanceNames, o.DistanceId) != Named(newDistanceNames, n.DistanceId))
                {
                    output.Add($"Segment {name} distance");
                }
                if (Named(oldLocationNames, o.LocationId) != Named(newLocationNames, n.LocationId))
                {
                    output.Add($"Segment {name} location");
                }
            }
            List<AgeGroup> oldGroups = [.. from.GetAgeGroups(oldId).OrderBy(a => a.StartAge)];
            List<AgeGroup> newGroups = [.. to.GetAgeGroups(newId).OrderBy(a => a.StartAge)];
            Assert.Equal(oldGroups.Count, newGroups.Count);
            for (int i = 0; i < oldGroups.Count; i++)
            {
                output.AddRange(Differences(oldGroups[i], newGroups[i], "GroupId", "EventId", "DistanceId"));
                if (Named(oldDistanceNames, oldGroups[i].DistanceId) != Named(newDistanceNames, newGroups[i].DistanceId))
                {
                    output.Add($"Age group {oldGroups[i].StartAge} distance");
                }
            }
            return output;
        }

        [AvaloniaTheory]
        [InlineData(true)]
        [InlineData(false)]
        public void New_event_copied_from_an_old_one_keeps_every_setting_and_part(bool common)
        {
            (Event old, _, _) = BuildOldEvent(common);
            NewEventWindow window = Show(NewEventWindow.NewWindow(MainWindow, Db));
            Find<TextBox>(window, "NameBox").Text = "Harvest Half";
            Find<TextBox>(window, "YearCodeBox").Text = "2027";
            Find<CalendarDatePicker>(window, "DatePicker").SelectedDate = new DateTime(2027, 10, 3);
            Pump();
            Find<AutoCompleteBox>(window, "OldEvent").Text = $"{old.YearCode} {old.Name}";

            Click(Find<Button>(window, "SubmitButton"));

            Event created = Db.GetCurrentEvent()!;
            Assert.NotEqual(old.Identifier, created.Identifier);
            // The new event gets its own name, date and year, and isn't linked to last year's website or registration.
            Assert.Empty(Differences(old, SavedDb.GetEvent(created.Identifier)!, "Identifier", "Name", "Date", "YearCode", "Year", "LongDate",
                "ApiEventId", "RegistrationRaceId", "RegistrationCommentFields"));
            Assert.Empty(PartDifferences(SavedDb, old.Identifier, SavedDb, created.Identifier));
        }

        [AvaloniaTheory]
        [InlineData(true)]
        [InlineData(false)]
        public void Saving_and_importing_an_event_keeps_every_setting_and_part(bool common)
        {
            (Event old, Distance half, Distance relay) = BuildOldEvent(common);
            Participant runner = NewParticipant(old.Identifier, half, "101");
            Fill(runner, "Identifier", "Status", "Birthdate", "EventSpecific");
            Fill(runner.EventSpecific, "Identifier", "EventIdentifier", "DistanceIdentifier", "DistanceName", "Bib", "AgeGroupId", "AgeGroupName", "Status", "Removed");
            Db.AddParticipant(runner);
            Db.AddParticipant(NewParticipant(old.Identifier, relay, "102", first: "Bob"));
            TimingLocation mile = Db.GetTimingLocations(old.Identifier).Single();
            Db.AddChipReads([NewRead(old.Identifier, "1001", 60), NewRead(old.Identifier, "1002", 120, mile.Identifier)]);
            string directory = Path.GetDirectoryName(DbPath)!;
            SqLiteInterface savedFile = new(Path.Combine(directory, "saved.sqlite"));
            savedFile.Initialize();
            SqLiteInterface importedInto = new(Path.Combine(directory, "imported.sqlite"));
            importedInto.Initialize();

            int savedId = DashboardPage.Save_Event(old, Db, savedFile);
            int importedId = DashboardPage.Save_Event(savedFile.GetEvent(savedId)!, savedFile, importedInto);

            // The other database doesn't have this one's APIs, so the website and registration links are dropped.
            string[] eventSkip = ["Identifier", "ApiEventId", "RegistrationRaceId", "RegistrationCommentFields"];
            Assert.Empty(Differences(old, savedFile.GetEvent(savedId)!, eventSkip));
            Assert.Empty(PartDifferences(SavedDb, old.Identifier, savedFile, savedId));
            Assert.Empty(Differences(savedFile.GetEvent(savedId)!, importedInto.GetEvent(importedId)!, eventSkip));
            Assert.Empty(PartDifferences(savedFile, savedId, importedInto, importedId));
            Dictionary<string, Participant> oldRunners = SavedDb.GetParticipants(old.Identifier).ToDictionary(p => p.Bib);
            Dictionary<string, Participant> savedRunners = savedFile.GetParticipants(savedId).ToDictionary(p => p.Bib);
            Assert.Equal(oldRunners.Keys.Order(), savedRunners.Keys.Order());
            foreach (string bib in oldRunners.Keys)
            {
                Assert.Empty(Differences(oldRunners[bib], savedRunners[bib], "Identifier"));
                Assert.Empty(Differences(oldRunners[bib].EventSpecific, savedRunners[bib].EventSpecific, "Identifier", "EventIdentifier", "DistanceIdentifier", "AgeGroupId"));
            }
            List<ChipRead> oldReads = [.. SavedDb.GetChipReads(old.Identifier).OrderBy(r => r.ChipNumber)];
            List<ChipRead> savedReads = [.. savedFile.GetChipReads(savedId).OrderBy(r => r.ChipNumber)];
            Assert.Equal(oldReads.Count, savedReads.Count);
            for (int i = 0; i < oldReads.Count; i++)
            {
                Assert.Empty(Differences(oldReads[i], savedReads[i], "ReadId", "EventId", "LocationId"));
            }
        }

        private DistancesPage OpenDistances()
        {
            DistancesPage page = new(MainWindow, Db);
            Host(page);
            page.UpdateView();
            Pump();
            return page;
        }

        private static DistancePart Row(DistancesPage page, string name) =>
            Find<ListBox>(page, "DistancesBox").Items.OfType<DistancePart>().Single(r => r.GetDistance().Name == name);

        private static void CopyFrom(DistancePart row, string name)
        {
            ComboBox box = Find<ComboBox>(row, "CopyFromBox");
            box.SelectedItem = box.Items.OfType<ComboBoxItem>().Single(i => (string?)i.Content == name);
            Pump();
        }

        [AvaloniaFact]
        public void Copy_from_another_distance_copies_its_time_limit()
        {
            Event e = AddEvent(makeCurrent: true);
            e.EventType = Constants.Timing.EVENT_TYPE_TIME;
            Db.UpdateEvent(e);
            Distance sixHour = AddDistance(e.Identifier, "6 Hour");
            sixHour.EndSeconds = 6 * 3600;
            sixHour.Wave = 2;
            Db.UpdateDistance(sixHour);
            Distance other = AddDistance(e.Identifier, "Other");
            DistancesPage page = OpenDistances();

            CopyFrom(Row(page, "Other"), "6 Hour");

            Distance copied = Db.GetDistance(other.Identifier)!;
            Assert.Equal(6 * 3600, copied.EndSeconds);
            Assert.Equal(2, copied.Wave);
        }

        [AvaloniaFact]
        public void Copy_from_another_distance_keeps_what_was_typed_on_the_page()
        {
            Event e = AddEvent(makeCurrent: true);
            AddDistance(e.Identifier, "Marathon");
            Distance half = AddDistance(e.Identifier, "Half");
            Distance tenK = AddDistance(e.Identifier, "10K");
            DistancesPage page = OpenDistances();
            Find<TextBox>(Row(page, "10K"), "DistanceName").Text = "10K Run";
            Find<TextBox>(Row(page, "Half"), "Certification").Text = "OR-26-001";

            CopyFrom(Row(page, "Half"), "Marathon");

            Assert.Equal("10K Run", Db.GetDistance(tenK.Identifier)!.Name);
            Assert.Equal("OR-26-001", Db.GetDistance(half.Identifier)!.Certification);
            Assert.Equal("10K Run", Find<TextBox>(Row(page, "10K Run"), "DistanceName").Text);
        }
    }
}
