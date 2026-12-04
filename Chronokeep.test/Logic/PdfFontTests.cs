using Avalonia.Headless.XUnit;
using Chronokeep.IO.HtmlTemplates.Printables;
using Chronokeep.IO.Pdf;
using Chronokeep.Objects;
using SkiaSharp;
using System.Text;

namespace Chronokeep.Test.Logic
{
    /// <summary>Characters Inter doesn't have, like Chinese, Japanese and Korean, are written in a font the computer has.</summary>
    public class PdfFontTests
    {
        /// <summary>
        /// Whether this computer has a TrueType font for a character, the only kind PDFsharp can use. Test machines
        /// without one for CJK can't check the fallback.
        /// </summary>
        private static bool ComputerHasFontFor(char character)
        {
            const uint glyf = ('g' << 24) | ('l' << 16) | ('y' << 8) | 'f';
            foreach (string family in SKFontManager.Default.GetFontFamilies())
            {
                using SKTypeface? typeface = SKFontManager.Default.MatchFamily(family);
                if (typeface != null && 0 != typeface.GetGlyph(character) && typeface.GetTableTags().Contains(glyf))
                {
                    return true;
                }
            }
            return false;
        }

        [AvaloniaFact]
        public void Text_inter_has_is_one_run_in_inter()
        {
            Assert.Equal([("Zoë Müller-Łukasz Ελένη Иван", (string?)null)], PdfFonts.Runs("Zoë Müller-Łukasz Ελένη Иван"));
        }

        [AvaloniaTheory]
        [InlineData("山田 太郎", '山')]
        [InlineData("김 민준", '김')]
        [InlineData("张 伟", '张')]
        public void Chinese_japanese_and_korean_use_a_font_the_computer_has(string name, char sample)
        {
            if (!ComputerHasFontFor(sample))
            {
                return;
            }

            List<(string Text, string? Family)> runs = PdfFonts.Runs($"Bib 1 {name}");

            Assert.Equal(("Bib 1 ", (string?)null), runs[0]);
            Assert.All(runs.Where(r => r.Text.Trim().Length > 0 && !r.Text.StartsWith("Bib")), r => Assert.NotNull(r.Family));
            Assert.Equal($"Bib 1 {name}", string.Concat(runs.Select(r => r.Text)));
        }

        private static byte[] PdfWithNames(params string[] names)
        {
            Event e = PrintableData.TheEvent();
            var (results, dnf) = PrintableResults.Overall([.. names.Select((n, i) => PrintableData.R($"{i + 1}", n, place: i + 1))], e, []);
            return ResultsPdf.Render(ResultsPdf.Overall(e, results, dnf));
        }

        /// <summary>The fonts a PDF uses, without the tag PDFsharp puts in front of each one's name.</summary>
        private static List<string> FontNames(byte[] pdf) =>
            [.. System.Text.RegularExpressions.Regex.Matches(Encoding.Latin1.GetString(pdf), @"/BaseFont\s*/[A-Z]{6}\+([^\s/]+)")
                .Select(m => m.Groups[1].Value)
                .Distinct()];

        [AvaloniaFact]
        public void A_korean_name_puts_another_font_in_the_pdf()
        {
            if (!ComputerHasFontFor('김'))
            {
                return;
            }

            byte[] pdf = PdfWithNames("Ann First", "김 민준");

            Assert.Contains(FontNames(pdf), name => !name.StartsWith("Inter", StringComparison.Ordinal));
            Assert.All(FontNames(PdfWithNames("Ann First", "Bob Second")), name => Assert.StartsWith("Inter", name));
            Assert.Equal(1, PdfPages.Count(pdf));
        }

        private static void WriteUInt32(List<byte> bytes, uint value) =>
            bytes.AddRange([(byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value]);

        private static void WriteUInt16(List<byte> bytes, ushort value) =>
            bytes.AddRange([(byte)(value >> 8), (byte)value]);

        [Fact]
        public void A_font_is_taken_out_of_a_collection_with_its_own_tables()
        {
            // A collection with two fonts. Each has two tables, and they share the second one, like real collections do.
            byte[] aaaa = Encoding.ASCII.GetBytes("first font");      // 10 bytes, padded to 12
            byte[] bbbb = Encoding.ASCII.GetBytes("second!");         // 7 bytes, padded to 8
            byte[] shrd = Encoding.ASCII.GetBytes("shared");          // 6 bytes
            int headerSize = 12 + 8;
            int fontDirectory = 12 + (16 * 2);
            int tablesStart = headerSize + (2 * fontDirectory);
            int aaaaAt = tablesStart, bbbbAt = aaaaAt + 12, shrdAt = bbbbAt + 8;
            List<byte> ttc = [.. Encoding.ASCII.GetBytes("ttcf")];
            WriteUInt32(ttc, 0x00010000);
            WriteUInt32(ttc, 2);
            WriteUInt32(ttc, (uint)headerSize);
            WriteUInt32(ttc, (uint)(headerSize + fontDirectory));
            foreach ((string tag, int at, int length) in new[] { ("AAAA", aaaaAt, aaaa.Length), ("BBBB", bbbbAt, bbbb.Length) })
            {
                WriteUInt32(ttc, 0x00010000);
                WriteUInt16(ttc, 2);
                WriteUInt16(ttc, 32);
                WriteUInt16(ttc, 1);
                WriteUInt16(ttc, 0);
                ttc.AddRange(Encoding.ASCII.GetBytes(tag));
                WriteUInt32(ttc, 0x11111111);
                WriteUInt32(ttc, (uint)at);
                WriteUInt32(ttc, (uint)length);
                ttc.AddRange(Encoding.ASCII.GetBytes("SHRD"));
                WriteUInt32(ttc, 0x22222222);
                WriteUInt32(ttc, (uint)shrdAt);
                WriteUInt32(ttc, (uint)shrd.Length);
            }
            ttc.AddRange(aaaa); ttc.AddRange([0, 0]);
            ttc.AddRange(bbbb); ttc.Add(0);
            ttc.AddRange(shrd);

            byte[] font = PdfFonts.FontFromCollection([.. ttc], 1);

            // Header, a directory of two tables, then "second!" and "shared", each padded to 8 bytes.
            Assert.Equal(12 + 32 + 8 + 8, font.Length);
            Assert.Equal([0, 1, 0, 0, 0, 2], font[..6]);
            Assert.Equal("BBBB", Encoding.ASCII.GetString(font, 12, 4));
            Assert.Equal(44, (font[20] << 24) | (font[21] << 16) | (font[22] << 8) | font[23]);
            Assert.Equal("SHRD", Encoding.ASCII.GetString(font, 28, 4));
            Assert.Equal(52, (font[36] << 24) | (font[37] << 16) | (font[38] << 8) | font[39]);
            Assert.Equal("second!", Encoding.ASCII.GetString(font, 44, 7));
            Assert.Equal("shared", Encoding.ASCII.GetString(font, 52, 6));
        }
    }
}
