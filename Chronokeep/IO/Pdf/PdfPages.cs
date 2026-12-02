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

using PDFtoImage;
using SkiaSharp;
using System;

// PDFtoImage lists Windows, macOS and Linux (and phones). Chronokeep only runs on those three, and each
// method below refuses anything else, which the analyzer can't see.
#pragma warning disable CA1416

namespace Chronokeep.IO.Pdf
{
    /// <summary>
    /// Reads the pages of a PDF, using PDFium through PDFtoImage. It's used for the print preview and for printing on Windows.
    /// </summary>
    internal static class PdfPages
    {
        /// <summary>
        /// How many pages a PDF has.
        /// </summary>
        internal static int Count(byte[] pdf)
        {
            if (!(OperatingSystem.IsWindows() || OperatingSystem.IsLinux() || OperatingSystem.IsMacOS()))
            {
                throw new PlatformNotSupportedException("PDF pages can only be read on Windows, macOS and Linux.");
            }
            return Conversion.GetPageCount(pdf);
        }

        /// <summary>
        /// A page of a PDF as an image.
        /// </summary>
        /// <param name="pdf">The PDF.</param>
        /// <param name="page">The page, starting at 0.</param>
        /// <param name="dpi">How many dots per inch to draw it at.</param>
        internal static SKBitmap Image(byte[] pdf, int page, int dpi)
        {
            if (!(OperatingSystem.IsWindows() || OperatingSystem.IsLinux() || OperatingSystem.IsMacOS()))
            {
                throw new PlatformNotSupportedException("PDF pages can only be read on Windows, macOS and Linux.");
            }
            return Conversion.ToImage(pdf, page, options: new RenderOptions(Dpi: dpi, WithAnnotations: true, BackgroundColor: SKColors.White));
        }
    }
}
