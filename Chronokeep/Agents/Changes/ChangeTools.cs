/*
Chronokeep Desktop - Race Scoring Software
Copyright (C) 2026 James Sentinella

This program is free software: you can redistribute it and/or modify
it under the terms of the GNU Affero General Public License as published by
the Free Software Foundation, either version 3 of the License, or
(at your option) any later version.

This program is distributed in the hope that it will be useful,
but WITHOUT ANY WARRANTY; without even the implied warranty of
MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
GNU Affero General Public License for more details.

You should have received a copy of the GNU Affero General Public License
along with this program.  If not, see <https://www.gnu.org/licenses/>.
 */
using ModelContextProtocol.Server;
using System.ComponentModel;
using System.Threading;
using System.Threading.Tasks;

namespace Chronokeep.Agents.Changes
{
    /// <summary>
    /// What AI agents can ask to have changed. These only pass the change on: the copy of the program that's open checks it, logs
    /// it, and makes it, see <see cref="AgentChanges"/>.
    /// </summary>
    internal sealed class ChangeTools(ChangeSender sender)
    {
        private const string EventHelp = "The event's id. It has to be the one that's open in Chronokeep, see open_in_chronokeep in list_events.";
        private const string LocationHelp = "The location's name from get_event, such as Finish.";
        private const string DistanceHelp = "The distance's name from get_event.";
        private const string TimeHelp = "Hours:minutes:seconds, such as 1:02:03 or 1:02:03.456. A time of day can have its date first, such as 2026-05-02 01:30:00, and needs it after the first day.";
        private const string FromHelp = "What the time is counted from: time_of_day for a time on the clock at the race, like the ones in list_reads, gun for time since the race's start time (clock time), or own_start for time since their own distance or wave started.";
        private const string ReadsHelp = "The reads' ids from list_reads or get_person.";
        private const string UnitHelp = "miles, kilometers, meters, yards, or feet.";

        private Task<string> Send(string action, int eventId, McpServer server, object arguments, CancellationToken cancellation) =>
            sender.Send(action, eventId, server.ClientInfo is { } client ? $"{client.Name} {client.Version}".Trim() : "Unknown agent", arguments, cancellation);

        [Description("Adds a person to the event, for someone who ran but isn't entered. Bibs already given to someone else are refused.")]
        internal Task<string> AddPerson(McpServer server, [Description(EventHelp)] int eventId, string first, string last, [Description(DistanceHelp)] string distance,
            [Description("Leave it out for none.")] string? bib = null, [Description("Their age on the day of the event.")] int? age = null,
            [Description("Such as Man, Woman, or Non-Binary.")] string? gender = null, string? division = null, CancellationToken cancellation = default) =>
            Send("add_person", eventId, server, new AddPersonArguments(first, last, distance, bib, age, gender, division), cancellation);

        [Description("Changes a person's name, bib, distance, age, gender, or division. Only what's given changes. To swap two people's bibs, give one of them an empty bib first.")]
        internal Task<string> ChangePerson(McpServer server, [Description(EventHelp)] int eventId, [Description("Who to change.")] string? bib = null,
            [Description("Who to change, first and last name, only for someone without a bib.")] string? name = null, string? newFirst = null, string? newLast = null,
            [Description("An empty one takes their bib away.")] string? newBib = null, [Description(DistanceHelp)] string? distance = null,
            [Description("Their age on the day of the event. This replaces their birthdate.")] int? age = null, string? gender = null, string? division = null, CancellationToken cancellation = default) =>
            Send("change_person", eventId, server, new ChangePersonArguments(bib, name, newFirst, newLast, newBib, distance, age, gender, division), cancellation);

        [Description("Moves several people to another distance at once, such as everyone who took the early start.")]
        internal Task<string> ChangeDistance(McpServer server, [Description(EventHelp)] int eventId, string[] bibs, [Description(DistanceHelp)] string distance, CancellationToken cancellation = default) =>
            Send("change_distance", eventId, server, new ChangeDistanceArguments(bibs, distance), cancellation);

        [Description("Says which bib a chip is on, so its reads count for that bib.")]
        internal Task<string> AssignChip(McpServer server, [Description(EventHelp)] int eventId, string chip, string bib,
            [Description("Whether to take it from the bib that has it now.")] bool takeFromOther = false, CancellationToken cancellation = default) =>
            Send("assign_chip", eventId, server, new AssignChipArguments(chip, bib, takeFromOther), cancellation);

        [Description("Takes a chip off of its bib, so its reads don't count for anyone.")]
        internal Task<string> RemoveChip(McpServer server, [Description(EventHelp)] int eventId, string chip, CancellationToken cancellation = default) =>
            Send("remove_chip", eventId, server, new RemoveChipArguments(chip), cancellation);

        [Description("Adds a time for someone who was missed at a location.")]
        internal Task<string> AddTime(McpServer server, [Description(EventHelp)] int eventId, string bib, [Description(LocationHelp)] string location, [Description(TimeHelp)] string time,
            [Description(FromHelp)] string countedFrom, CancellationToken cancellation = default) =>
            Send("add_time", eventId, server, new AddTimeArguments(bib, location, time, countedFrom), cancellation);

        [Description("Marks someone DNF, or finished in a time based distance. Only what's read before it counts.")]
        internal Task<string> MarkDnf(McpServer server, [Description(EventHelp)] int eventId, string bib, [Description("Where they stopped. The finish when it's left out.")] string? location = null,
            [Description($"When they stopped. Now when it's left out. {TimeHelp}")] string? time = null, [Description(FromHelp)] string? countedFrom = null,
            [Description("Whether to use this instead of one they already have.")] bool replace = false, CancellationToken cancellation = default) =>
            Send("mark_dnf", eventId, server, new MarkDnfArguments(bib, location, time, countedFrom, replace), cancellation);

        [Description("Marks someone DNS, which stops all of their reads from counting. To undo it, ignore the DNS entry with ignore_reads.")]
        internal Task<string> MarkDns(McpServer server, [Description(EventHelp)] int eventId, string bib, CancellationToken cancellation = default) =>
            Send("mark_dns", eventId, server, new MarkDnsArguments(bib), cancellation);

        [Description("Ignores reads, or DNF and DNS entries, so they don't count, or brings ignored ones back. Nothing is deleted.")]
        internal Task<string> IgnoreReads(McpServer server, [Description(EventHelp)] int eventId, [Description(ReadsHelp)] int[] readIds,
            [Description("False brings them back.")] bool ignore = true, CancellationToken cancellation = default) =>
            Send("ignore_reads", eventId, server, new IgnoreReadsArguments(readIds, ignore), cancellation);

        [Description("Moves reads earlier or later, for a reader whose clock was wrong.")]
        internal Task<string> ShiftReads(McpServer server, [Description(EventHelp)] int eventId, [Description(ReadsHelp)] int[] readIds,
            [Description("How many seconds later. Less than 0 is earlier.")] double seconds, CancellationToken cancellation = default) =>
            Send("shift_reads", eventId, server, new ShiftReadsArguments(readIds, seconds), cancellation);

        [Description("Sets the time of day the race started. Everyone's clock times are counted from it.")]
        internal Task<string> SetStartTime(McpServer server, [Description(EventHelp)] int eventId, [Description("Hours:minutes:seconds on a 24 hour clock, such as 07:00:00 or 07:00:00.500.")] string time, CancellationToken cancellation = default) =>
            Send("set_start_time", eventId, server, new SetStartArguments(time), cancellation);

        [Description("Sets when a distance's wave starts. Every distance in the same wave starts with it.")]
        internal Task<string> SetWaveStart(McpServer server, [Description(EventHelp)] int eventId, [Description(DistanceHelp)] string distance,
            [Description("How many seconds after the race's start time. Less than 0 is before it.")] double seconds, CancellationToken cancellation = default) =>
            Send("set_wave_start", eventId, server, new SetWaveArguments(distance, seconds), cancellation);

        [Description("Sets how long after the start reads at the start line count as someone's start.")]
        internal Task<string> SetStartWindow(McpServer server, [Description(EventHelp)] int eventId, int seconds, CancellationToken cancellation = default) =>
            Send("set_start_window", eventId, server, new SetStartWindowArguments(seconds), cancellation);

        [Description("Adds a place where reads are taken.")]
        internal Task<string> AddLocation(McpServer server, [Description(EventHelp)] int eventId, string name, [Description("The most times someone crosses it.")] int maxCrossings = 1,
            [Description("How long after someone is read there that more reads are ignored.")] int ignoreRepeatsSeconds = Constants.Timing.DEFAULT_LOCATION_IGNORE_WITHIN, CancellationToken cancellation = default) =>
            Send("add_location", eventId, server, new AddLocationArguments(name, maxCrossings, ignoreRepeatsSeconds), cancellation);

        [Description("Changes a location's name, the most times it's crossed, or how long repeat reads there are ignored. Only what's given changes.")]
        internal Task<string> ChangeLocation(McpServer server, [Description(EventHelp)] int eventId, [Description(LocationHelp)] string name, string? newName = null,
            int? maxCrossings = null, int? ignoreRepeatsSeconds = null, CancellationToken cancellation = default) =>
            Send("change_location", eventId, server, new ChangeLocationArguments(name, newName, maxCrossings, ignoreRepeatsSeconds), cancellation);

        [Description("Sets how long a distance is, which paces are worked out from.")]
        internal Task<string> SetDistanceLength(McpServer server, [Description(EventHelp)] int eventId, [Description(DistanceHelp)] string distance, double length, [Description(UnitHelp)] string unit, CancellationToken cancellation = default) =>
            Send("set_distance_length", eventId, server, new SetLengthArguments(distance, length, unit), cancellation);

        [Description("Adds a segment, a place on a distance's course where people get a time, or a loop. Give loop_length and times_through only for a loop. Look at the distance's segments in get_event first.")]
        internal Task<string> AddSegment(McpServer server, [Description(EventHelp)] int eventId, [Description(DistanceHelp)] string distance, string name, [Description(LocationHelp)] string location,
            [Description("Which time the location is crossed. For a loop it's how many times its location is crossed each time around, and for a point in a loop it's counted from the start of the loop.")] int crossing = 1,
            [Description("How far in it is, from the start of the course, or from the start of the loop it's in.")] double? distanceIn = null, [Description(UnitHelp)] string? unit = null,
            [Description("The name of the loop it's in, if it's in one.")] string? inLoop = null, double? loopLength = null, int? timesThrough = null, CancellationToken cancellation = default) =>
            Send("add_segment", eventId, server, new AddSegmentArguments(distance, name, location, crossing, distanceIn, unit, inLoop, loopLength, timesThrough), cancellation);

        [Description("Changes a segment or loop. Only what's given changes, and the course map is changed to match.")]
        internal Task<string> ChangeSegment(McpServer server, [Description(EventHelp)] int eventId, [Description(DistanceHelp)] string distance, string name, string? newName = null,
            [Description(LocationHelp)] string? location = null, int? crossing = null, double? distanceIn = null, [Description(UnitHelp)] string? unit = null,
            double? loopLength = null, int? timesThrough = null, CancellationToken cancellation = default) =>
            Send("change_segment", eventId, server, new ChangeSegmentArguments(distance, name, newName, location, crossing, distanceIn, unit, loopLength, timesThrough), cancellation);

        [Description("Removes a segment, or a loop and the points in it.")]
        internal Task<string> RemoveSegment(McpServer server, [Description(EventHelp)] int eventId, [Description(DistanceHelp)] string distance, string name, CancellationToken cancellation = default) =>
            Send("remove_segment", eventId, server, new RemoveSegmentArguments(distance, name), cancellation);

        [Description("Works out all of the results again. Other changes already do this, so it's only for when results look out of date.")]
        internal Task<string> Recalculate(McpServer server, [Description(EventHelp)] int eventId, CancellationToken cancellation = default) =>
            Send("recalculate", eventId, server, new { }, cancellation);
    }
}
