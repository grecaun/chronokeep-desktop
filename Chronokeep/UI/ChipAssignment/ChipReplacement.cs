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

using Chronokeep.Helpers;
using Chronokeep.Objects;
using Chronokeep.UI.Util;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Chronokeep.UI.ChipAssignment;

/// <summary>Asks before chips are taken from the bibs they're linked to.</summary>
internal static class ChipReplacement
{
    // The most chips that would be replaced to list.
    private const int SHOWN = 10;

    /// <summary>Saves links, after asking if any of their chips are linked to a different bib. Nothing's saved if they say no.</summary>
    /// <param name="saved">The chips that are linked now.</param>
    /// <param name="links">The links to be saved.</param>
    /// <param name="save">Saves them.</param>
    internal static void Ask(List<BibChipAssociation> saved, List<BibChipAssociation> links, Action save)
    {
        List<(BibChipAssociation Link, string OldBib)> replacing = ChipMatch.Replacing(saved, links);
        if (replacing.Count < 1)
        {
            save();
            return;
        }
        DialogBox.AsyncShow(Message(replacing), "Yes", "No", () => save());
    }

    /// <summary>Says which chips would be taken from other bibs, and asks if they should be.</summary>
    private static string Message(List<(BibChipAssociation Link, string OldBib)> replacing)
    {
        StringBuilder output = new(1 == replacing.Count
            ? "This chip is already linked to a different bib. Replace it?"
            : "These chips are already linked to different bibs. Replace them?");
        foreach ((BibChipAssociation link, string oldBib) in replacing.Take(SHOWN))
        {
            output.Append($"\nChip {link.Chip} - Bib {oldBib} to Bib {link.Bib}");
        }
        if (replacing.Count > SHOWN)
        {
            output.Append($"\nand {replacing.Count - SHOWN} more");
        }
        return output.ToString();
    }
}
