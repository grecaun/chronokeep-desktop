using Chronokeep.IO;
using Chronokeep.Objects;
using Chronokeep.Test.Database;
using TC = Chronokeep.Constants.Timing;

namespace Chronokeep.Test.IO
{
    public class LogExporterTests : DatabaseTestBase
    {
        private string LogPath => Path.Combine(Path.GetDirectoryName(DbPath)!, "log.csv");

        private static ChipRead ReadAt(string location, string chip)
        {
            ChipRead output = NewRead(1, chip, 10, TC.LOCATION_FINISH);
            output.LocationName = location;
            return output;
        }

        [Fact]
        public void One_location_is_saved_to_the_file_that_was_picked()
        {
            LogExporter.Save([ReadAt("Finish", "100"), ReadAt("Finish", "200")], LogPath);

            string[] lines = File.ReadAllLines(LogPath);
            Assert.Equal(3, lines.Length);
            Assert.Equal(["status", "chip_number"], CsvImporter.ParseLine(lines[0]).Take(2));
            Assert.Equal(["100", "200"], lines.Skip(1).Select(x => CsvImporter.ParseLine(x).ElementAt(1)));
        }

        [Fact]
        public void Each_location_gets_its_own_file()
        {
            LogExporter.Save([ReadAt("Finish", "100"), ReadAt("Aid", "200"), ReadAt("Finish", "300")], LogPath);

            string folder = Path.GetDirectoryName(LogPath)!;
            Assert.False(File.Exists(LogPath));
            Assert.Equal(3, File.ReadAllLines(Path.Combine(folder, "finish-log.csv")).Length);
            Assert.Equal(2, File.ReadAllLines(Path.Combine(folder, "aid-log.csv")).Length);
        }
    }
}
