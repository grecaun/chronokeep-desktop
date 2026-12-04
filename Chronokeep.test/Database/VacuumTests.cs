using Chronokeep.Database;
using System.Data.SQLite;

namespace Chronokeep.Test.Database
{
    public class VacuumTests : DatabaseTestBase
    {
        private void Exec(string sql)
        {
            using SQLiteConnection connection = new($"Data Source={DbPath};Version=3;Foreign Keys=False");
            connection.Open();
            using SQLiteCommand command = new(sql, connection);
            command.ExecuteNonQuery();
        }

        private long AutoVacuum() => Convert.ToInt64(Scalar("PRAGMA auto_vacuum;"));

        private long FreePages() => Convert.ToInt64(Scalar("PRAGMA freelist_count;"));

        private void AddAndDeleteFiller()
        {
            Exec("CREATE TABLE filler (x TEXT);");
            Exec("WITH RECURSIVE n(i) AS (SELECT 1 UNION ALL SELECT i + 1 FROM n WHERE i < 5000) " +
                "INSERT INTO filler SELECT hex(randomblob(200)) FROM n;");
            Exec("DELETE FROM filler;");
        }

        [Fact]
        public void NewDatabase_HasIncrementalAutoVacuum()
        {
            Assert.Equal(2L, AutoVacuum());
        }

        [Fact]
        public void Vacuum_GivesBackDeletedSpace()
        {
            AddAndDeleteFiller();
            long before = new FileInfo(DbPath).Length;
            Assert.True(FreePages() > 0);

            Db.Vacuum();

            Assert.Equal(0L, FreePages());
            Assert.True(new FileInfo(DbPath).Length < before);
        }

        [Fact]
        public void Vacuum_TurnsOnAutoVacuumForOldDatabase()
        {
            Exec("PRAGMA auto_vacuum = NONE; VACUUM;");
            Assert.Equal(0L, AutoVacuum());
            var e = AddEvent();
            AddAndDeleteFiller();

            Db.Vacuum();

            Assert.Equal(2L, AutoVacuum());
            Assert.Equal(0L, FreePages());
            Assert.Contains(Db.GetEvents(), ev => ev.Identifier == e.Identifier);
        }

        [Fact]
        public void Vacuum_KeepsData()
        {
            var e = AddEvent("Kept Race");
            AddAndDeleteFiller();

            Db.Vacuum();

            Assert.Equal("Kept Race", Db.GetEvent(e.Identifier)!.Name);
        }

        [Fact]
        public void Vacuum_NotADatabase_DoesNotThrow()
        {
            string path = Path.Combine(Path.GetDirectoryName(DbPath)!, "not-a-database.sqlite");
            File.WriteAllText(path, "This isn't a database file, it's just some text that is long enough to not be a header.");
            SqLiteInterface notDb = new(path);

            notDb.Vacuum();
        }
    }
}
