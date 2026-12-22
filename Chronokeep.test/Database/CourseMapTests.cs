using Chronokeep.Objects;

namespace Chronokeep.Test.Database
{
    /// <summary>Courses drawn on the map, one for each distance.</summary>
    public class CourseMapTests : DatabaseTestBase
    {
        [Fact]
        public void A_distance_has_one_course_and_it_goes_with_the_distance()
        {
            Event e = AddEvent(), other = AddEvent("Other");
            Distance fiveK = AddDistance(e.Identifier, "5K"), tenK = AddDistance(e.Identifier, "10K");
            Db.SaveCourse(new Course(e.Identifier, fiveK.Identifier, "first"));
            Db.SaveCourse(new Course(e.Identifier, fiveK.Identifier, "second"));
            Db.SaveCourse(new Course(e.Identifier, tenK.Identifier, "ten"));

            Assert.Equal(["second", "ten"], Db.GetCourses(e.Identifier).Select(x => x.Gpx).Order());
            Assert.Empty(Db.GetCourses(other.Identifier));

            Db.RemoveCourse(fiveK.Identifier);
            Course left = Assert.Single(Db.GetCourses(e.Identifier));
            Assert.Equal((tenK.Identifier, "ten", e.Identifier, false), (left.DistanceId, left.Gpx, left.OwnerEventId, left.IsShared));
            Db.RemoveDistance(tenK.Identifier);
            Assert.Equal((0, 0), (Count("courses"), Count("distance_courses")));
        }

        [Fact]
        public void Copies_share_a_course_until_they_save_their_own_and_it_outlives_its_owner()
        {
            Event original = AddEvent("Original"), copy = AddEvent("Copy"), second = AddEvent("Second Copy");
            Distance d = AddDistance(original.Identifier), copied = AddDistance(copy.Identifier), copiedAgain = AddDistance(second.Identifier);
            Course Of(Event e) => Assert.Single(Db.GetCourses(e.Identifier));
            Db.SaveCourse(new Course(original.Identifier, d.Identifier, "first"));
            Db.ShareCourse(Of(original).Identifier, copy.Identifier, copied.Identifier);
            Db.ShareCourse(Of(copy).Identifier, second.Identifier, copiedAgain.Identifier);

            Db.SaveCourse(new Course(original.Identifier, d.Identifier, "changed"));
            Assert.Equal(("changed", true, original.Identifier), (Of(second).Gpx, Of(second).IsShared, Of(second).OwnerEventId));
            Assert.Equal(1, Count("courses"));
            Assert.Equal([original.Identifier, copy.Identifier, second.Identifier], Db.GetCourseEvents(Of(original).Identifier));

            // A copy that saves gets its own, and the original's stays as it was.
            Db.SaveCourse(new Course(second.Identifier, copiedAgain.Identifier, "own"));
            Assert.Equal(("own", false), (Of(second).Gpx, Of(second).IsShared));
            Assert.Equal(("changed", "changed"), (Of(original).Gpx, Of(copy).Gpx));

            // Without the original, it belongs to the copy.
            Db.RemoveEvent(original.Identifier);
            Assert.Equal(("changed", false, copy.Identifier), (Of(copy).Gpx, Of(copy).IsShared, Of(copy).OwnerEventId));
            Db.RemoveCourse(copied.Identifier);
            Assert.Empty(Db.GetCourses(copy.Identifier));
            Assert.Equal(1, Count("courses"));
        }

        [Fact]
        public void Removing_the_event_or_resetting_the_database_removes_courses()
        {
            Event e = AddEvent();
            Distance d = AddDistance(e.Identifier);
            Db.SaveCourse(new Course(e.Identifier, d.Identifier, "gpx"));
            Db.RemoveEvent(e.Identifier);
            Assert.Equal(0, Count("courses"));

            Db.SaveCourse(new Course(1, 1, "gpx"));
            Db.ResetDatabase();
            Assert.Equal(0, Count("courses"));
        }
    }
}
