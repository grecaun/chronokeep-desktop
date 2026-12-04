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

using Avalonia.Platform;
using Chronokeep.Helpers;
using MigraDoc.DocumentObjectModel;
using PdfSharp.Fonts;
using SkiaSharp;
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;

namespace Chronokeep.IO.Pdf
{
    /// <summary>
    /// Gives PDFsharp the fonts used in PDFs. Text is written in Inter, which Chronokeep ships (with Avalonia), so PDFs
    /// look the same on every computer. Inter doesn't have Chinese, Japanese or Korean, or some other alphabets, so those
    /// characters are written in a font the computer has for them, found the same way the screen finds one.
    /// </summary>
    internal class PdfFonts : IFontResolver
    {
        /// <summary>
        /// The font family PDFs are written in.
        /// </summary>
        internal const string Family = "Inter";

        private const string RegularFace = "Inter-Regular";
        private const string BoldFace = "Inter-Bold";
        // Fallback fonts are given family names starting with this, so they can't be mistaken for anything else.
        private const string FallbackPrefix = "Chronokeep Fallback ";

        private static readonly Lock registerLock = new();
        private static bool registered = false;

        private static readonly Lock fontsLock = new();
        // Font files by face name, both Inter's and the fallback fonts.
        private static readonly Dictionary<string, byte[]> fonts = [];
        // The fallback family for each character Inter doesn't have, or null if the computer has no font for it either.
        private static readonly Dictionary<int, string?> fallbackFamilies = [];
        private static SKTypeface? inter;
        // Families with TrueType outlines that have been used for characters Inter doesn't have.
        private static readonly List<string> trueTypeFamilies = [];
        // The 'glyf' table holds TrueType outlines.
        private const uint GlyfTable = ('g' << 24) | ('l' << 16) | ('y' << 8) | 'f';

        /// <summary>
        /// Tells PDFsharp to use these fonts. PDFsharp only allows this to be set once, so later calls do nothing.
        /// </summary>
        internal static void Register()
        {
            lock (registerLock)
            {
                if (registered)
                {
                    return;
                }
                GlobalFontSettings.FontResolver = new PdfFonts();
                registered = true;
            }
        }

        public FontResolverInfo? ResolveTypeface(string familyName, bool bold, bool italic)
        {
            // A fallback font only has one face, so bold and italic are made from it.
            if (familyName.StartsWith(FallbackPrefix, StringComparison.Ordinal))
            {
                return new FontResolverInfo(familyName, bold, italic);
            }
            // Everything else is written in Inter, which has no italic, so it's slanted instead.
            return new FontResolverInfo(bold ? BoldFace : RegularFace, false, italic);
        }

        public byte[]? GetFont(string faceName)
        {
            return FontData(faceName);
        }

        private static byte[]? FontData(string faceName)
        {
            byte[]? output;
            lock (fontsLock)
            {
                if (!fonts.TryGetValue(faceName, out output) && !faceName.StartsWith(FallbackPrefix, StringComparison.Ordinal))
                {
                    try
                    {
                        using Stream stream = AssetLoader.Open(new Uri($"avares://Avalonia.Fonts.Inter/Assets/{faceName}.ttf"));
                        using MemoryStream memory = new();
                        stream.CopyTo(memory);
                        output = memory.ToArray();
                        fonts[faceName] = output;
                    }
                    catch (Exception e)
                    {
                        Log.E("IO.Pdf.PdfFonts", $"Unable to load the font {faceName}. {e.Message}");
                        output = null;
                    }
                }
            }
            return output;
        }

        /// <summary>
        /// Adds text to a paragraph. Parts Inter can't show are written in a font the computer has for them.
        /// </summary>
        internal static void Write(Paragraph paragraph, string text)
        {
            foreach ((string run, string? family) in Runs(text))
            {
                if (family == null)
                {
                    paragraph.AddText(run);
                }
                else
                {
                    FormattedText formatted = paragraph.AddFormattedText(run);
                    formatted.Font.Name = family;
                }
            }
        }

        /// <summary>
        /// Splits text into the parts Inter can show and the parts that need another font.
        /// </summary>
        /// <returns>Each part and the family to write it in, or null for Inter.</returns>
        internal static List<(string Text, string? Family)> Runs(string text)
        {
            List<(string, string?)> output = [];
            StringBuilder run = new();
            string? runFamily = null;
            foreach (Rune character in text.EnumerateRunes())
            {
                string? family = FamilyFor(character.Value);
                if (run.Length > 0 && family != runFamily)
                {
                    output.Add((run.ToString(), runFamily));
                    run.Clear();
                }
                runFamily = family;
                run.Append(character.ToString());
            }
            if (run.Length > 0)
            {
                output.Add((run.ToString(), runFamily));
            }
            return output;
        }

        /// <summary>
        /// The family to write a character in, or null for Inter. Inter is also used when nothing else has it.
        /// </summary>
        private static string? FamilyFor(int character)
        {
            string? output = null;
            lock (fontsLock)
            {
                if (fallbackFamilies.TryGetValue(character, out output))
                {
                    return output;
                }
                inter ??= SKTypeface.FromData(SKData.CreateCopy(FontData(RegularFace) ?? []));
                // Spaces and other characters with nothing to draw are always written in Inter.
                if (inter == null || 0 != inter.GetGlyph(character) || Rune.IsWhiteSpace(new Rune(character)) || Rune.IsControl(new Rune(character)))
                {
                    fallbackFamilies[character] = null;
                    return null;
                }
                try
                {
                    using SKTypeface? typeface = TrueTypeFontFor(character);
                    if (typeface != null)
                    {
                        using SKStreamAsset stream = typeface.OpenStream(out int index);
                        string family = $"{FallbackPrefix}{typeface.FamilyName} {index}";
                        if (!fonts.ContainsKey(family))
                        {
                            byte[] data = new byte[stream.Length];
                            stream.Read(data, data.Length);
                            // PDFsharp can't read a font collection (.ttc), so the font is taken out of it.
                            fonts[family] = IsCollection(data) ? FontFromCollection(data, index) : data;
                            Log.D("IO.Pdf.PdfFonts", $"Using {typeface.FamilyName} for characters Inter doesn't have.");
                        }
                        output = family;
                    }
                }
                catch (Exception e)
                {
                    Log.E("IO.Pdf.PdfFonts", $"Unable to find a font for character {character:X}. {e.Message}");
                    output = null;
                }
                fallbackFamilies[character] = output;
            }
            return output;
        }

        /// <summary>
        /// A font the computer has for a character that PDFsharp can put in a PDF. PDFsharp only reads fonts with
        /// TrueType outlines, and the font the screen would use often has PostScript (CFF) outlines instead, like
        /// Apple SD Gothic Neo on a Mac or Noto Sans CJK on Linux, so another font is looked for when it does.
        /// Fonts already used are tried first, so finding one doesn't mean looking through every font each time.
        /// </summary>
        /// <returns>The font, or null if the computer has no TrueType font for the character.</returns>
        private static SKTypeface? TrueTypeFontFor(int character)
        {
            SKTypeface? match = SKFontManager.Default.MatchCharacter(character);
            if (match != null && 0 != match.GetGlyph(character) && IsTrueType(match))
            {
                return match;
            }
            match?.Dispose();
            foreach (string family in trueTypeFamilies)
            {
                SKTypeface? typeface = TrueTypeFontFor(family, character);
                if (typeface != null)
                {
                    return typeface;
                }
            }
            foreach (string family in SKFontManager.Default.GetFontFamilies())
            {
                if (trueTypeFamilies.Contains(family))
                {
                    continue;
                }
                SKTypeface? typeface = TrueTypeFontFor(family, character);
                if (typeface != null)
                {
                    trueTypeFamilies.Add(family);
                    return typeface;
                }
            }
            return null;
        }

        private static SKTypeface? TrueTypeFontFor(string family, int character)
        {
            SKTypeface? typeface = SKFontManager.Default.MatchFamily(family);
            if (typeface != null && 0 != typeface.GetGlyph(character) && IsTrueType(typeface))
            {
                return typeface;
            }
            typeface?.Dispose();
            return null;
        }

        private static bool IsTrueType(SKTypeface typeface)
        {
            return Array.IndexOf(typeface.GetTableTags(), GlyfTable) >= 0;
        }

        private static bool IsCollection(byte[] data)
        {
            return data.Length > 12 && 't' == data[0] && 't' == data[1] && 'c' == data[2] && 'f' == data[3];
        }

        /// <summary>
        /// Takes one font out of a font collection (.ttc) and makes it a font file of its own, by copying the tables it
        /// uses after a table directory pointing at where they are now.
        /// </summary>
        /// <param name="collection">The collection.</param>
        /// <param name="index">Which font, starting at 0.</param>
        internal static byte[] FontFromCollection(byte[] collection, int index)
        {
            int fontOffset = (int)ReadUInt32(collection, 12 + (4 * index));
            int tableCount = ReadUInt16(collection, fontOffset + 4);
            int directorySize = 12 + (16 * tableCount);
            using MemoryStream output = new();
            // The font's header: its type and the table count, which stay the same.
            output.Write(collection, fontOffset, 12);
            int nextTable = directorySize;
            for (int i = 0; i < tableCount; i++)
            {
                int record = fontOffset + 12 + (16 * i);
                int length = (int)ReadUInt32(collection, record + 12);
                // Tag, checksum, then the table's new place and its length.
                output.Write(collection, record, 8);
                output.Write([(byte)(nextTable >> 24), (byte)(nextTable >> 16), (byte)(nextTable >> 8), (byte)nextTable]);
                output.Write(collection, record + 12, 4);
                // Tables start on four byte boundaries.
                nextTable += (length + 3) & ~3;
            }
            for (int i = 0; i < tableCount; i++)
            {
                int record = fontOffset + 12 + (16 * i);
                int tableOffset = (int)ReadUInt32(collection, record + 8);
                int length = (int)ReadUInt32(collection, record + 12);
                output.Write(collection, tableOffset, length);
                for (int pad = length; pad < ((length + 3) & ~3); pad++)
                {
                    output.WriteByte(0);
                }
            }
            return output.ToArray();
        }

        private static uint ReadUInt32(byte[] data, int offset)
        {
            return ((uint)data[offset] << 24) | ((uint)data[offset + 1] << 16) | ((uint)data[offset + 2] << 8) | data[offset + 3];
        }

        private static ushort ReadUInt16(byte[] data, int offset)
        {
            return (ushort)((data[offset] << 8) | data[offset + 1]);
        }
    }
}
