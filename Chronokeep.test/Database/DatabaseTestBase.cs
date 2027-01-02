using Chronokeep.Database;
using Chronokeep.Helpers;
using Chronokeep.Objects;
using System.Data.SQLite;

// The SQLite layer keeps static state (Results' cached event/locations/segments),
// so tests must not run in parallel.
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace Chronokeep.Test.Database
{
    /// <summary>
    /// Empty databases made once per test run and copied for each test, so tests don't each pay for making
    /// every table. Each test still gets its own copy, so nothing one test saves reaches another.
    /// </summary>
    internal static class TemplateDatabases
    {
        private static readonly Lock MakeLock = new();
        private static readonly string Directory = Path.Combine(Path.GetTempPath(), "chronokeep-tests", $"templates-{Guid.NewGuid():N}");
        private static string? plain;
        private static string? withSettings;

        /// <summary>A database with every table made, as the program makes it.</summary>
        internal static string Plain
        {
            get
            {
                lock (MakeLock)
                {
                    if (plain == null)
                    {
                        System.IO.Directory.CreateDirectory(Directory);
                        AppDomain.CurrentDomain.ProcessExit += (_, _) => Delete();
                        string path = Path.Combine(Directory, "plain.sqlite");
                        new SqLiteInterface(path).Initialize();
                        SQLiteConnection.ClearAllPools();
                        plain = path;
                    }
                    return plain;
                }
            }
        }

        /// <summary>The plain database with the default settings the program saves at startup.</summary>
        internal static string WithSettings
        {
            get
            {
                string source = Plain;
                lock (MakeLock)
                {
                    if (withSettings == null)
                    {
                        string path = Path.Combine(Directory, "settings.sqlite");
                        File.Copy(source, path);
                        // The default export folder comes from the data folder, so use the real one as the program would.
                        string? data = ProgramFolders.DataOverride;
                        ProgramFolders.DataOverride = null;
                        try
                        {
                            Constants.Settings.SetupSettings(new SqLiteInterface(path));
                        }
                        finally
                        {
                            ProgramFolders.DataOverride = data;
                        }
                        SQLiteConnection.ClearAllPools();
                        withSettings = path;
                    }
                    return withSettings;
                }
            }
        }

        private static void Delete()
        {
            try
            {
                SQLiteConnection.ClearAllPools();
                System.IO.Directory.Delete(Directory, true);
            }
            catch (Exception)
            {
                // It's in temp, so leave it.
            }
        }
    }

    /// <summary>
    /// Gives every test a freshly initialized SQLite database in a temp file, copied from
    /// <see cref="TemplateDatabases"/>, plus helpers for building the rows most tests depend on.
    /// </summary>
    public abstract class DatabaseTestBase : IDisposable
    {
        private readonly string directory;

        internal string DbPath { get; }
        internal SqLiteInterface Db { get; }

        /// <summary>Where the helpers below add their rows.</summary>
        internal virtual IdbInterface HelperDb => Db;

        protected DatabaseTestBase() : this(false) { }

        /// <param name="withDefaultSettings">Start with the default settings the program saves at startup already saved.</param>
        protected DatabaseTestBase(bool withDefaultSettings)
        {
            directory = Path.Combine(Path.GetTempPath(), "chronokeep-tests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            DbPath = Path.Combine(directory, "test.sqlite");
            File.Copy(withDefaultSettings ? TemplateDatabases.WithSettings : TemplateDatabases.Plain, DbPath);
            Globals.ErrorLogPath = Path.Combine(directory, "error_log.txt");
            // Another test may have left it on its event.
            RaceClock.Set(null);
            Db = new SqLiteInterface(DbPath);
            // The program opens its database this way at startup; on a copy it only checks the version.
            Db.Initialize();
        }

        public virtual void Dispose()
        {
            SQLiteConnection.ClearAllPools();
            GC.Collect();
            GC.WaitForPendingFinalizers();
            try
            {
                Directory.Delete(directory, true);
            }
            catch (IOException)
            {
                // A connection the production code didn't dispose may still hold the file; it's in temp, so leave it.
            }
            catch (UnauthorizedAccessException)
            {
            }
            GC.SuppressFinalize(this);
        }

        /// <summary>Runs a raw scalar query against the test database.</summary>
        internal object? Scalar(string sql)
        {
            using SQLiteConnection connection = new($"Data Source={DbPath};Version=3;Foreign Keys=False");
            connection.Open();
            using SQLiteCommand command = new(sql, connection);
            return command.ExecuteScalar();
        }

        /// <summary>Runs SQL that has no answer against the test database.</summary>
        internal void Exec(string sql)
        {
            using SQLiteConnection connection = new($"Data Source={DbPath};Version=3;Foreign Keys=False");
            connection.Open();
            using SQLiteCommand command = new(sql, connection);
            command.ExecuteNonQuery();
        }

        internal long Count(string table, string where = "1=1")
        {
            return Convert.ToInt64(Scalar($"SELECT COUNT(*) FROM {table} WHERE {where};"));
        }

        internal static string DateString(int year = 2026, int month = 6, int day = 15)
            => new DateTime(year, month, day).ToShortDateString();

        internal Event AddEvent(string name = "Test Race", string? date = null, bool makeCurrent = false)
        {
            Event e = new()
            {
                Name = name,
                Date = date ?? DateString(),
                YearCode = "2026",
                // Tests use this computer's time for reads and starts.
                TimeZone = TimeZones.Computer,
            };
            e.Identifier = HelperDb.AddEvent(e);
            if (makeCurrent)
            {
                HelperDb.SetCurrentEvent(e.Identifier);
            }
            return e;
        }

        internal Distance AddDistance(int eventId, string name = "5K")
        {
            Distance d = new(name, eventId)
            {
                DistanceValue = 3.1,
                Certification = "CERT-1",
            };
            d.Identifier = HelperDb.AddDistance(d);
            return d;
        }

        internal static Participant NewParticipant(
            int eventId,
            Distance distance,
            string bib,
            string first = "Jane",
            string last = "Runner",
            string birthday = "01/02/1990",
            string gender = "F",
            string division = "")
        {
            return new Participant(
                first, last, "123 Main St", "Springfield", "OR", "97477", birthday,
                new EventSpecific(eventId, distance.Identifier, distance.Name, bib, 0,
                    "comment", "owes", "other", false, "M", division),
                "jane@example.com", "555-0100", "555-0101", "Parent", "USA", "Apt 1",
                gender, "EC Name", "555-0199");
        }

        internal Participant AddParticipant(
            int eventId,
            Distance distance,
            string bib,
            string first = "Jane",
            string last = "Runner",
            string birthday = "01/02/1990",
            string gender = "F",
            string division = "")
        {
            Participant? p = HelperDb.AddParticipant(NewParticipant(eventId, distance, bib, first, last, birthday, gender, division));
            Assert.NotNull(p);
            return p;
        }

        internal static ChipRead NewRead(int eventId, string chip, int seconds = 0, int locationId = Constants.Timing.LOCATION_FINISH)
            => new(eventId, locationId, chip, new DateTime(2026, 6, 15, 8, 0, 0).AddSeconds(seconds));
    }
}
