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
namespace Chronokeep.Agents.Changes
{
    // What each change needs. Anything that's null stays the way it is.
    internal sealed record AddPersonArguments(string First, string Last, string Distance, string? Bib, int? Age, string? Gender, string? Division);

    internal sealed record ChangePersonArguments(string? Bib, string? Name, string? NewFirst, string? NewLast, string? NewBib, string? Distance, int? Age, string? Gender, string? Division);

    internal sealed record ChangeDistanceArguments(string[] Bibs, string Distance);

    internal sealed record AssignChipArguments(string Chip, string Bib, bool TakeFromOther);

    internal sealed record RemoveChipArguments(string Chip);

    internal sealed record AddTimeArguments(string Bib, string Location, string Time, string CountedFrom);

    internal sealed record MarkDnfArguments(string Bib, string? Location, string? Time, string? CountedFrom, bool Replace);

    internal sealed record MarkDnsArguments(string Bib);

    internal sealed record IgnoreReadsArguments(int[] ReadIds, bool Ignore);

    internal sealed record ShiftReadsArguments(int[] ReadIds, double Seconds);

    internal sealed record SetStartArguments(string Time);

    internal sealed record SetWaveArguments(string Distance, double Seconds);

    internal sealed record SetStartWindowArguments(int Seconds);

    internal sealed record AddLocationArguments(string Name, int MaxCrossings, int IgnoreRepeatsSeconds);

    internal sealed record ChangeLocationArguments(string Name, string? NewName, int? MaxCrossings, int? IgnoreRepeatsSeconds);

    internal sealed record SetLengthArguments(string Distance, double Length, string Unit);

    internal sealed record AddSegmentArguments(string Distance, string Name, string Location, int Crossing, double? DistanceIn, string? Unit, string? InLoop, double? LoopLength, int? TimesThrough);

    internal sealed record ChangeSegmentArguments(string Distance, string Name, string? NewName, string? Location, int? Crossing, double? DistanceIn, string? Unit, double? LoopLength, int? TimesThrough);

    internal sealed record RemoveSegmentArguments(string Distance, string Name);
}
