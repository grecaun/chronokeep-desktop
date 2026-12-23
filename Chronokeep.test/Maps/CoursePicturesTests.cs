using Chronokeep.Maps;
using MapControl;
using SkiaSharp;

namespace Chronokeep.Test.Maps
{
    public class CoursePicturesTests
    {
        private static readonly List<Location> Line = [new(47.60, -122.33), new(47.62, -122.33), new(47.61, -122.30)];

        [Theory]
        [InlineData(950, 420)]
        [InlineData(420, 420)]
        public void Area_has_the_whole_course_with_room_around_it(int width, int height)
        {
            PictureArea area = PictureArea.Around(Line, width, height);
            foreach (Location place in Line)
            {
                (double x, double y) = PictureArea.Spot(place.Latitude, place.Longitude);
                Assert.InRange((x - area.Left) / (area.Right - area.Left) * width, 44.9, width - 44.9);
                Assert.InRange((y - area.Top) / (area.Bottom - area.Top) * height, 44.9, height - 59.9);
            }
            // The map isn't stretched.
            Assert.Equal((double)width / height, (area.Right - area.Left) / (area.Bottom - area.Top), 0.0001);
        }

        [Fact]
        public void Tiny_course_isnt_zoomed_in_too_far()
        {
            Assert.InRange(PictureArea.Around([new(47.6, -122.33), new(47.6, -122.33)], 950, 420).Zoom, 15, 16);
        }

        [Fact]
        public async Task Picture_is_drawn_once_and_is_sharp()
        {
            MapTestData service = new();
            CoursePictures pictures = new(service.Data());
            PictureArea area = PictureArea.Around(Line, 420, 420);
            CoursePictures.Picture picture = await pictures.Get(area);
            Assert.True(picture.Complete);
            using SKBitmap drawn = SKBitmap.Decode(picture.Contents);
            Assert.True(drawn.Width > 420);
            Assert.InRange(Math.Abs(drawn.Width - drawn.Height), 0, 1);
            // There are streets on it.
            Assert.True(drawn.Pixels.Distinct().Count() > 2);
            int asked = service.Requests.Count;
            Assert.Same(picture, await pictures.Get(area));
            Assert.Equal(asked, service.Requests.Count);
        }

        [Fact]
        public async Task Picture_needs_no_connection_once_the_course_was_saved()
        {
            string folder = Directory.CreateTempSubdirectory("chronokeep-pictures").FullName;
            try
            {
                MapTestData service = new();
                PictureArea area = PictureArea.Around(Line, 950, 420);
                await new CoursePictures(service.Data(folder)).Get(area);
                service.Offline = true;
                Assert.True((await new CoursePictures(service.Data(folder)).Get(area)).Complete);
                CoursePictures.Picture missing = await new CoursePictures(service.Data()).Get(area);
                Assert.Null(missing.Contents);
                Assert.False(missing.Complete);
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }
    }
}
