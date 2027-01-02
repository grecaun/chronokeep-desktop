using Avalonia.Headless.XUnit;
using Chronokeep.Agents.Changes;
using Chronokeep.Helpers;
using Chronokeep.Objects;
using static Chronokeep.Constants.Timing;

namespace Chronokeep.Test.Agents
{
    /// <summary>Adding times, DNFs and DNSs, and ignoring and moving reads.</summary>
    public class ReadChangesTests : ChangeTestBase
    {
        private DateTime At(double seconds) => EventDates.Parse(Race.Date).AddSeconds(seconds);

        [AvaloniaTheory]
        [InlineData("0:30:00.5", "gun", (8 * 3600) + 1800.5)]
        [InlineData("0:30:00", "own_start", (8 * 3600) + 1800 + 600)]
        [InlineData("08:45:00", "time_of_day", (8 * 3600) + 2700)]
        [InlineData("2026-06-16 01:00:00", "time_of_day", 25 * 3600)]
        public void A_time_is_counted_from_what_it_says(string time, string from, double seconds)
        {
            Runner("1");
            Db.SetWaveTimes(Race.Identifier, FiveK.Wave, 600, 0);

            Make("add_time", new AddTimeArguments("1", "finish", time, from));

            ChipRead saved = Assert.Single(SavedDb.GetChipReads(Race.Identifier));
            Assert.Equal((At(seconds), "1", LOCATION_FINISH, CHIPREAD_STATUS_NONE), (saved.Time, saved.Bib, saved.LocationId, saved.Status));
        }

        [AvaloniaFact]
        public void A_time_that_is_not_clear_is_refused()
        {
            Runner("1");

            Assert.Contains("isn't a time", Refused("add_time", new AddTimeArguments("1", "Finish", "30:00", "gun")));
            Assert.Contains("counted_from", Refused("add_time", new AddTimeArguments("1", "Finish", "0:30:00", "start")));
            Assert.Contains("needs its date", Refused("add_time", new AddTimeArguments("1", "Finish", "25:30:00", "time_of_day")));
            Assert.Contains("nobody in Big Race has bib 2", Refused("add_time", new AddTimeArguments("2", "Finish", "0:30:00", "gun")));
            Assert.Contains("no location Aid", Refused("add_time", new AddTimeArguments("1", "Aid", "0:30:00", "gun")));
            Make("add_time", new AddTimeArguments("1", "Finish", "0:30:00", "gun"));
            Assert.Contains("already has a read", Refused("add_time", new AddTimeArguments("1", "Finish", "0:30:00", "gun")));
        }

        [AvaloniaFact]
        public void A_dnf_replaces_an_earlier_one_only_when_asked_to()
        {
            Runner("1");
            ChipRead earlier = Read("1", 600, status: CHIPREAD_STATUS_DNF);

            Assert.Contains("already marked DNF", Refused("mark_dnf", new MarkDnfArguments("1", null, null, null, false)));
            Make("mark_dnf", new MarkDnfArguments("1", null, "0:20:00", "gun", true));

            Assert.Equal(CHIPREAD_STATUS_DNF_IGNORE, SavedRead(earlier.ReadId).Status);
            Assert.Equal(At((8 * 3600) + 1200), Assert.Single(SavedDb.GetChipReads(Race.Identifier), r => r.Status == CHIPREAD_STATUS_DNF).Time);
        }

        [AvaloniaFact]
        public void A_dns_can_be_undone_by_ignoring_it()
        {
            Runner("1");
            Read("1", 1800);

            Assert.Contains("1 read doesn't count", Make("mark_dns", new MarkDnsArguments("1")));
            Assert.Contains("already marked DNS", Refused("mark_dns", new MarkDnsArguments("1")));
            ChipRead dns = Assert.Single(SavedDb.GetChipReads(Race.Identifier), r => r.Status == CHIPREAD_STATUS_DNS);
            Make("ignore_reads", new IgnoreReadsArguments([dns.ReadId], true));
            Assert.Equal(CHIPREAD_STATUS_DNS_IGNORE, SavedRead(dns.ReadId).Status);
            Make("ignore_reads", new IgnoreReadsArguments([dns.ReadId], false));
            Assert.Equal(CHIPREAD_STATUS_DNS, SavedRead(dns.ReadId).Status);
        }

        [AvaloniaFact]
        public void Ignoring_says_what_to_do_instead_of_switching_back_and_forth()
        {
            Runner("1");
            ChipRead one = Read("1", 1800), two = Read("1", 1900, status: CHIPREAD_STATUS_IGNORE);

            Assert.StartsWith("Ignored 1 read", Make("ignore_reads", new IgnoreReadsArguments([one.ReadId, two.ReadId], true)));
            Assert.Equal([CHIPREAD_STATUS_IGNORE, CHIPREAD_STATUS_IGNORE], new[] { one, two }.Select(r => SavedRead(r.ReadId).Status));
            Assert.Contains("already ignored", Refused("ignore_reads", new IgnoreReadsArguments([one.ReadId], true)));
            Make("ignore_reads", new IgnoreReadsArguments([one.ReadId, two.ReadId], false));
            Assert.Equal(CHIPREAD_STATUS_NONE, SavedRead(two.ReadId).Status);
        }

        [AvaloniaFact]
        public void Announcer_reads_and_reads_from_other_events_are_never_changed()
        {
            ChipRead announcer = Read("1", 1800, LOCATION_ANNOUNCER);

            Assert.Contains("doesn't have these reads", Refused("ignore_reads", new IgnoreReadsArguments([announcer.ReadId], true)));
            Assert.Contains("999", Refused("shift_reads", new ShiftReadsArguments([999], 5)));
            Assert.Contains("from 1 to", Refused("shift_reads", new ShiftReadsArguments([], 5)));
        }

        [AvaloniaTheory]
        [InlineData(3600)]
        [InlineData(-3600.75)]
        [InlineData(0.25)]
        public void Reads_move_by_exactly_what_is_asked(double seconds)
        {
            Runner("1");
            ChipRead read = Read("1", 1800);
            DateTime before = read.Time;

            string answer = Make("shift_reads", new ShiftReadsArguments([read.ReadId], seconds));

            ChipRead saved = SavedRead(read.ReadId);
            Assert.Equal(before.AddSeconds(seconds), saved.Time);
            Assert.InRange(saved.TimeMilliseconds, 0, 999);
            Assert.Contains(seconds > 0 ? "later" : "earlier", answer);
            Assert.Contains("Say how many", Refused("shift_reads", new ShiftReadsArguments([read.ReadId], 0)));
        }
    }
}
