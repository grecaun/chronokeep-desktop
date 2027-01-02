using Avalonia.Headless.XUnit;
using Chronokeep.Agents.Changes;
using Chronokeep.Maps;
using Chronokeep.Objects;
using Chronokeep.Timing;
using static Chronokeep.Constants.Timing;

namespace Chronokeep.Test.Agents
{
    /// <summary>Changing start times, locations, distance lengths, and segments.</summary>
    public class EventChangesTests : ChangeTestBase
    {
        private List<Segment> Course() => SavedDb.GetSegments(Race.Identifier).FindAll(s => s.DistanceId == FiveK.Identifier);

        private static AddSegmentArguments Segment(string name, string location, int crossing = 1, double? distanceIn = null, string? loop = null, double? length = null, int? times = null) =>
            new("5K", name, location, crossing, distanceIn, "miles", loop, length, times);

        private static ChangeSegmentArguments To(string name, string? newName = null, string? location = null, int? crossing = null, double? distanceIn = null, string? unit = null, double? length = null, int? times = null) =>
            new("5K", name, newName, location, crossing, distanceIn, unit, length, times);

        [AvaloniaFact]
        public void A_start_time_moves_the_start_for_every_read()
        {
            Runner("1");
            Read("1", 1800);

            string answer = Make("set_start_time", new SetStartArguments("7:59:30"));

            Assert.Contains("from 08:00:00.000 to 07:59:30.000", answer);
            Assert.Equal(28770, SavedDb.GetEvent(Race.Identifier)!.StartSeconds);
            Assert.All(Db.GetChipReads(Race.Identifier), r => Assert.Equal(28770, (r.Start - r.Start.Date).TotalSeconds));
            Assert.Contains("already the start time", Refused("set_start_time", new SetStartArguments("07:59:30")));
            Assert.Contains("time of day", Refused("set_start_time", new SetStartArguments("24:00:00")));
        }

        [AvaloniaTheory]
        [InlineData(90.5, 90, 500)]
        [InlineData(-3600, -3600, 0)]
        [InlineData(-0.5, 0, -500)]
        public void Distances_in_the_same_wave_start_together(double seconds, int savedSeconds, int savedMilliseconds)
        {
            Assert.Contains("5K, 5K Early", Make("set_wave_start", new SetWaveArguments("5K", seconds)));

            Assert.All(SavedDb.GetDistances(Race.Identifier), d => Assert.Equal((savedSeconds, savedMilliseconds), ((int)d.StartOffsetSeconds, d.StartOffsetMilliseconds)));
        }

        [AvaloniaFact]
        public void The_start_window_changes()
        {
            Make("set_start_window", new SetStartWindowArguments(900));

            Assert.Equal(900, SavedDb.GetEvent(Race.Identifier)!.StartWindow);
            Assert.Contains("0 seconds", Refused("set_start_window", new SetStartWindowArguments(-1)));
        }

        [AvaloniaFact]
        public void Locations_are_added_and_changed()
        {
            Make("add_location", new AddLocationArguments("Aid", 2, 300));
            Assert.Equal(0, MainWindow.NotifyTimingWorkerCalls);
            Assert.Contains("already a location", Refused("add_location", new AddLocationArguments("aid", 2, 300)));
            Assert.Contains("already a location", Refused("add_location", new AddLocationArguments("Finish", 2, 300)));

            // A new name doesn't score anything again.
            Make("change_location", new ChangeLocationArguments("Aid", "Turnaround", null, null));
            Assert.Equal((0, 1), (MainWindow.NotifyTimingWorkerCalls, MainWindow.NetworkUpdateResultsCalls));
            Make("change_location", new ChangeLocationArguments("Turnaround", null, 4, 60));
            Assert.Equal(1, MainWindow.NotifyTimingWorkerCalls);
            TimingLocation saved = Assert.Single(SavedDb.GetTimingLocations(Race.Identifier));
            Assert.Equal(("Turnaround", 4, 60), (saved.Name, saved.MaxOccurrences, saved.IgnoreWithin));
        }

        [AvaloniaFact]
        public void The_start_and_finish_keep_their_names()
        {
            Make("change_location", new ChangeLocationArguments("Finish", null, 3, 120));
            Event saved = SavedDb.GetEvent(Race.Identifier)!;
            Assert.Equal((3, 120), (saved.FinishMaxOccurrences, saved.FinishIgnoreWithin));
            Assert.Contains("can't be renamed", Refused("change_location", new ChangeLocationArguments("Finish", "End", null, null)));
        }

        [AvaloniaFact]
        public void A_distances_length_changes()
        {
            Make("set_distance_length", new SetLengthArguments("5K", 5, "km"));

            Distance saved = SavedDb.GetDistance(FiveK.Identifier)!;
            Assert.Equal((5, Constants.Distances.KILOMETERS), (saved.DistanceValue, saved.DistanceUnit));
            Assert.Contains("isn't a unit", Refused("set_distance_length", new SetLengthArguments("5K", 5, "furlongs")));
            Assert.Contains("more than 0", Refused("set_distance_length", new SetLengthArguments("5K", 0, "km")));
        }

        [AvaloniaFact]
        public void Segments_are_added_changed_and_removed()
        {
            AddLocation("Aid", 2);
            Make("add_segment", Segment("Turn", "Aid", distanceIn: 1.5));
            Assert.Contains("already a segment named turn", Refused("add_segment", Segment("turn", "Aid", 2)));
            Assert.Contains("is already crossing 1", Refused("add_segment", Segment("Other", "Aid")));
            Assert.Contains("crossed from 1 to 2", Refused("add_segment", Segment("Other", "Aid", 3)));

            string answer = Make("change_segment", To("Turn", "Halfway", crossing: 2, distanceIn: 1.6));
            Assert.Contains("from Turn (Aid crossing 1, 1.5 mi in) to Halfway (Aid crossing 2, 1.6 mi in)", answer);
            Segment saved = Assert.Single(Course());
            Assert.Equal(("Halfway", 2, 1.6), (saved.Name, saved.Occurrence, saved.CumulativeDistance));
            Assert.Contains("Give the distance", Refused("change_segment", To("Halfway", unit: "km")));

            Make("remove_segment", new RemoveSegmentArguments("5K", "Halfway"));
            Assert.Empty(Course());
            Assert.Contains("doesn't have any", Refused("remove_segment", new RemoveSegmentArguments("5K", "Halfway")));
        }

        [AvaloniaFact]
        public void Removing_the_last_segment_takes_it_off_the_map()
        {
            AddLocation("Aid", 2);
            Make("set_distance_length", new SetLengthArguments("5K", 5, "km"));
            CourseFile file = new() { Name = "5K" };
            file.Track.AddRange([new(0, 0), new(0, 5000 / 111195.08)]);
            Db.SaveCourse(new Course(Race.Identifier, FiveK.Identifier, file.ToGpx()));
            List<CourseFile.SavedPin> Pins() => CourseFile.FromGpx(Assert.Single(SavedDb.GetCourses(Race.Identifier)).Gpx).Pins;
            Make("add_segment", Segment("Turn", "Aid", distanceIn: 2));
            Assert.Single(Pins());

            Make("remove_segment", new RemoveSegmentArguments("5K", "Turn"));

            Assert.Empty(Pins());
        }

        [AvaloniaFact]
        public void A_loop_and_its_points_are_added_and_removed_together()
        {
            AddLocation("Aid", 10);
            Race.FinishMaxOccurrences = 10;
            Db.SetFinishOptions(Race);
            FiveK.FinishOccurrence = 3;
            Db.UpdateDistance(FiveK);

            Make("add_segment", Segment("Lake", "Finish", length: 1, times: 3));
            Make("add_segment", Segment("Far Side", "Aid", distanceIn: 0.5, loop: "Lake"));

            Segment loop = Assert.Single(Course(), s => s.IsLoop);
            Assert.Equal((3, 1.0), (loop.LoopCount, loop.SegmentDistance));
            Assert.Equal(loop.Identifier, Assert.Single(Course(), s => !s.IsLoop).ParentId);
            Make("change_segment", To("Lake", times: 2));
            Assert.Equal(2, Assert.Single(Course(), s => s.IsLoop).LoopCount);
            Make("remove_segment", new RemoveSegmentArguments("5K", "Lake"));
            Assert.Empty(Course());
        }

        [AvaloniaFact]
        public void A_change_that_cannot_be_scored_is_refused()
        {
            AddLocation("Aid", 10);
            Make("add_segment", Segment("Lake", "Aid", length: 1, times: 3));

            // It's partway through the loop.
            Assert.Contains("couldn't be scored", Refused("add_segment", Segment("Out", "Aid", 8, 0.5)));
            Make("add_segment", Segment("Out", "Aid", 8, 3.05));
            // The loop would use its crossing.
            Assert.Contains("couldn't be scored", Refused("change_segment", To("Lake", times: 10)));
            Assert.Equal(3, Assert.Single(Course(), s => s.IsLoop).LoopCount);
        }

        [AvaloniaFact]
        public void A_linked_distance_points_to_the_one_with_the_segments()
        {
            Early.LinkedDistance = FiveK.Identifier;
            Early.Type = DISTANCE_TYPE_EARLY;
            Db.UpdateDistance(Early);

            Assert.Contains("uses the segments of 5K", Refused("remove_segment", new RemoveSegmentArguments("5K Early", "Turn")));
        }

        [AvaloniaFact]
        public void Recalculating_clears_the_website_at_the_next_upload_only_when_there_is_one()
        {
            Assert.DoesNotContain("website", Make("recalculate", new { }));
            Race.ApiId = 1;
            Race.ApiEventId = "race,2026";
            Db.UpdateEvent(Race);

            Assert.Contains("website", Make("recalculate", new { }));
            Assert.Equal(2, MainWindow.NotifyTimingWorkerCalls);
            Rescore.WebsiteCleared(Race.Identifier);
        }
    }
}
