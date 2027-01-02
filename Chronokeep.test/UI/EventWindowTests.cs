using Chronokeep.Helpers;
using Avalonia.Input;
using Avalonia.Headless;
using Avalonia.VisualTree;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Chronokeep.Objects;
using Chronokeep.Test.UI.Infrastructure;
using Chronokeep.UI.EventWindows;

namespace Chronokeep.Test.UI
{
    /// <summary>The New Event and Change Event windows.</summary>
    public class EventWindowTests : UiTestBase
    {
        private NewEventWindow OpenNewEvent() => Show(NewEventWindow.NewWindow(MainWindow, Db));

        private static void FillNewEvent(NewEventWindow window, string name, string year, DateTime date)
        {
            Find<TextBox>(window, "NameBox").Text = name;
            Find<TextBox>(window, "YearCodeBox").Text = year;
            Find<CalendarDatePicker>(window, "DatePicker").SelectedDate = date;
            Pump();
        }

        [AvaloniaFact]
        public void New_event_is_created_with_a_default_distance_and_becomes_current()
        {
            NewEventWindow window = OpenNewEvent();
            FillNewEvent(window, "Harvest Half", "2026", new DateTime(2026, 10, 4));

            Click(Find<Button>(window, "SubmitButton"));

            Event created = Assert.Single(Db.GetEvents());
            Assert.Equal(("Harvest Half", "2026"), (created.Name, created.YearCode));
            Assert.Equal(new DateTime(2026, 10, 4), DateTime.Parse(created.Date));
            Assert.Equal(created.Identifier, Db.GetCurrentEvent()!.Identifier);
            Assert.Equal("Default Distance", Assert.Single(Db.GetDistances(created.Identifier)).Name);
            Assert.False(window.IsVisible);
            Assert.True(MainWindow.WindowFinalizeCalls > 0);
        }

        private static void PickZone(ComboBox box, string id)
        {
            box.SelectedItem = box.Items.OfType<TimeZones.Choice>().First(x => x.Id == id);
            Pump();
        }

        [AvaloniaFact]
        public void New_event_starts_in_this_computers_time_zone_and_it_can_be_changed()
        {
            NewEventWindow window = OpenNewEvent();
            FillNewEvent(window, "Harvest Half", "2026", new DateTime(2026, 10, 4));
            ComboBox zone = Find<ComboBox>(window, "TimeZoneBox");
            Assert.Equal(TimeZones.Computer, Assert.IsType<TimeZones.Choice>(zone.SelectedItem).Id);
            PickZone(zone, "Asia/Tokyo");

            Click(Find<Button>(window, "SubmitButton"));

            Assert.Equal("Asia/Tokyo", Assert.Single(Db.GetEvents()).TimeZone);
        }

        [AvaloniaFact]
        public void New_event_copied_from_an_old_one_has_its_time_zone()
        {
            Db.AddEvent(new Event { Name = "Harvest Half", YearCode = "2025", Date = "2025/10/04", TimeZone = "Asia/Tokyo" });
            NewEventWindow window = OpenNewEvent();
            FillNewEvent(window, "Harvest Half", "2026", new DateTime(2026, 10, 4));
            Find<AutoCompleteBox>(window, "OldEvent").Text = "2025 Harvest Half";
            Pump();

            Click(Find<Button>(window, "SubmitButton"));

            Assert.Equal("Asia/Tokyo", Db.GetEvents().Single(x => x.YearCode == "2026").TimeZone);
        }

        [AvaloniaFact]
        public void New_event_with_nothing_typed_is_not_created()
        {
            NewEventWindow window = OpenNewEvent();

            Click(Find<Button>(window, "SubmitButton"));

            Assert.Empty(Db.GetEvents());
            Assert.True(window.IsVisible);
        }

        [AvaloniaFact]
        public void New_event_without_a_name_is_not_created()
        {
            NewEventWindow window = OpenNewEvent();
            FillNewEvent(window, "   ", "2026", new DateTime(2026, 10, 4));

            Click(Find<Button>(window, "SubmitButton"));

            Assert.Empty(Db.GetEvents());
            Assert.True(window.IsVisible);
        }

        [AvaloniaFact]
        public void New_event_can_copy_distances_locations_and_settings_from_an_old_event()
        {
            Event old = AddEvent("Harvest Half");
            old.FinishMaxOccurrences = 3;
            old.UseMaleFemale = true;
            Db.UpdateEvent(old);
            Distance half = AddDistance(old.Identifier, "Half");
            Distance relay = AddDistance(old.Identifier, "Relay");
            relay.LinkedDistance = half.Identifier;
            Db.UpdateDistance(relay);
            Db.AddTimingLocation(new TimingLocation(old.Identifier, "Mile 6"));
            NewEventWindow window = OpenNewEvent();
            FillNewEvent(window, "Harvest Half", "2027", new DateTime(2027, 10, 3));
            Find<AutoCompleteBox>(window, "OldEvent").Text = $"{old.YearCode} {old.Name}";

            Click(Find<Button>(window, "SubmitButton"));

            Event created = Db.GetCurrentEvent()!;
            Assert.NotEqual(old.Identifier, created.Identifier);
            Assert.Equal(3, created.FinishMaxOccurrences);
            Assert.True(created.UseMaleFemale);
            Dictionary<string, Distance> copied = Db.GetDistances(created.Identifier).ToDictionary(d => d.Name);
            Assert.Equal(["Half", "Relay"], copied.Keys.Order());
            Assert.Equal(copied["Half"].Identifier, copied["Relay"].LinkedDistance);
            Assert.Contains(Db.GetTimingLocations(created.Identifier), l => l.Name == "Mile 6");
            Assert.Equal(2, Db.GetDistances(old.Identifier).Count);
        }

        [AvaloniaTheory]
        [InlineData("2025 HARVEST half ", true)]
        [InlineData("Harvest", false)]
        public void New_event_copies_the_old_event_typed_or_says_there_is_not_one(string typed, bool found)
        {
            AllowDialogs();
            Event old = AddEvent("Harvest Half");
            old.YearCode = "2025";
            Db.UpdateEvent(old);
            AddDistance(old.Identifier, "Half");
            NewEventWindow window = OpenNewEvent();
            FillNewEvent(window, "Next Half", "2027", new DateTime(2027, 10, 3));
            Find<AutoCompleteBox>(window, "OldEvent").Text = typed;

            Click(Find<Button>(window, "SubmitButton"));

            Assert.Equal(!found, window.IsVisible);
            Assert.Equal(found ? 2 : 1, Db.GetEvents().Count);
            Assert.Equal(found ? 0 : 1, OpenDialogs().Count);
            if (found) Assert.Equal("Half", Assert.Single(Db.GetDistances(Db.GetCurrentEvent()!.Identifier)).Name);
        }

        [AvaloniaFact]
        public void Cancel_closes_without_creating_an_event()
        {
            NewEventWindow window = OpenNewEvent();
            FillNewEvent(window, "Never Made", "2026", new DateTime(2026, 1, 1));

            Click(Find<Button>(window, "CancelButton"));

            Assert.Empty(Db.GetEvents());
            Assert.False(window.IsVisible);
        }

        [AvaloniaFact]
        public async Task Change_event_lists_dates_written_out()
        {
            AddEvent("Spring Fling", date: "2026/06/15", makeCurrent: true);
            ChangeEventWindow window = OpenChangeEvent();
            await WaitUntil(() => Listed(window).Count == 1, because: "events to load");
            ListBox events = Find<ListBox>(window, "EventList");

            Control row = RowOf(events, events.ItemsSource!.Cast<Event>().Single());

            Assert.Contains("June 15, 2026", row.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text));
        }

        private ChangeEventWindow OpenChangeEvent() => Show(ChangeEventWindow.NewWindow(MainWindow, Db));

        private static List<Event> Listed(ChangeEventWindow window) =>
            [.. (Find<ListBox>(window, "EventList").ItemsSource ?? Array.Empty<Event>()).Cast<Event>()];

        [AvaloniaFact]
        public async Task Change_event_lists_events_newest_first_and_switches_to_the_selected_one()
        {
            Event older = AddEvent("Older Race", DateString(2025), makeCurrent: true);
            Event newer = AddEvent("Newer Race", DateString(2026));
            ChangeEventWindow window = OpenChangeEvent();
            await WaitUntil(() => Listed(window).Count == 2, because: "events to load");
            Assert.Equal(["Newer Race", "Older Race"], Listed(window).Select(ev => ev.Name));

            Find<ListBox>(window, "EventList").SelectedItem = Listed(window).Single(ev => ev.Identifier == newer.Identifier);
            Click(Find<Button>(window, "ChangeButton"));

            Assert.Equal(newer.Identifier, Db.GetCurrentEvent()!.Identifier);
            Assert.False(window.IsVisible);
            Assert.NotEqual(older.Identifier, Db.GetCurrentEvent()!.Identifier);
        }

        [AvaloniaFact]
        public async Task Search_filters_the_event_list_by_name()
        {
            AddEvent("Spring Fling", DateString(2026, 4));
            AddEvent("Fall Classic", DateString(2026, 10));
            ChangeEventWindow window = OpenChangeEvent();
            await WaitUntil(() => Listed(window).Count == 2);

            Find<TextBox>(window, "SearchBox").Text = "fall";
            await WaitUntil(() => Listed(window).Count == 1, because: "the search to apply");

            Assert.Equal("Fall Classic", Listed(window).Single().Name);
        }

        [AvaloniaFact]
        public async Task Change_button_comes_back_after_a_search_with_no_matches_is_cleared()
        {
            AddEvent("Spring Fling");
            ChangeEventWindow window = OpenChangeEvent();
            TextBox search = Find<TextBox>(window, "SearchBox");
            Button change = Find<Button>(window, "ChangeButton");
            await WaitUntil(() => Listed(window).Count == 1);

            search.Text = "no such race";
            await WaitUntil(() => Listed(window).Count == 0, because: "the empty search");
            Assert.False(change.IsEnabled);

            search.Text = "";
            await WaitUntil(() => Listed(window).Count == 1, because: "the search to clear");
            Assert.True(change.IsEnabled);
        }

        [AvaloniaFact]
        public async Task Delete_removes_the_selected_event_and_refreshes_the_list()
        {
            Event keep = AddEvent("Keep Me", DateString(2026, 4));
            Event drop = AddEvent("Drop Me", DateString(2026, 10));
            AllowDialogs();
            ChangeEventWindow window = OpenChangeEvent();
            await WaitUntil(() => Listed(window).Count == 2);

            Find<ListBox>(window, "EventList").SelectedItem = Listed(window).Single(ev => ev.Identifier == drop.Identifier);
            Click(Find<Button>(window, "DeleteButton"));
            // Nothing is deleted until it's confirmed.
            Answer(await WaitForDialog("delete Drop Me"), yes: false);
            Assert.Equal(2, Db.GetEvents().Count);

            Click(Find<Button>(window, "DeleteButton"));
            Answer(await WaitForDialog("delete Drop Me"), yes: true);
            await WaitUntil(() => Listed(window).Count == 1, because: "the list to refresh");

            Assert.Equal(keep.Identifier, Assert.Single(Db.GetEvents()).Identifier);
            Assert.True(window.IsVisible);
        }

        [AvaloniaTheory]
        [InlineData("NameBox")]
        [InlineData("YearCodeBox")]
        [InlineData("DatePicker")]
        public void Enter_creates_the_event_only_when_its_pressed_in_the_window(string control)
        {
            NewEventWindow window = OpenNewEvent();
            FillNewEvent(window, "Harvest Half", "2026", new DateTime(2026, 10, 4));
            Control box = Find<Control>(window, control);
            InputElement target = box as TextBox ?? box.GetVisualDescendants().OfType<TextBox>().FirstOrDefault() ?? (InputElement)box;
            target.Focus();
            Pump();

            // It was pressed on a message that's closed now.
            window.KeyReleaseQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            Pump();
            Assert.Empty(Db.GetEvents());

            PressKey(target, PhysicalKey.Enter);
            Assert.Equal("Harvest Half", Assert.Single(Db.GetEvents()).Name);
        }
    }
}
