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
            Assert.Equal(new Course(e.Identifier, tenK.Identifier, "ten"), Assert.Single(Db.GetCourses(e.Identifier)));
            Db.RemoveDistance(tenK.Identifier);
            Assert.Equal(0, Count("courses"));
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
