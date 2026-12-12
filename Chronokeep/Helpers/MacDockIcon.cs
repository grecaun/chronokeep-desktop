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

using Avalonia;
using Avalonia.Media.Imaging;
using Chronokeep.Updates;
using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Chronokeep.Helpers
{
    /// <summary>
    /// The icon in the Mac Dock. Chronokeep.app has its own, but the program on its own (such as a debug build)
    /// gets a generic one unless it's set while running.
    /// </summary>
    [SupportedOSPlatform("macos")]
    internal static class MacDockIcon
    {
        private const string ObjC = "/usr/lib/libobjc.dylib";
        private const string IconResource = "Chronokeep.icon.png";
        private const int Size = 1024;
        // Mac icons leave a margin around them. Ours doesn't, so it'd be larger than everything else in the Dock.
        private const int Margin = 100;

        /// <summary>Sets the icon if this isn't running from Chronokeep.app. Has to be called on the UI thread.</summary>
        public static void Set()
        {
            if (UpdatePackage.MacAppBundle(AppContext.BaseDirectory).Length > 0) return;
            try
            {
                byte[] png = IconWithMargin();
                IntPtr data = objc_msgSend(objc_getClass("NSData"), sel_registerName("dataWithBytes:length:"), png, png.Length);
                IntPtr image = objc_msgSend(objc_msgSend(objc_getClass("NSImage"), sel_registerName("alloc")), sel_registerName("initWithData:"), data);
                if (IntPtr.Zero == image) return;
                IntPtr app = objc_msgSend(objc_getClass("NSApplication"), sel_registerName("sharedApplication"));
                objc_msgSend(app, sel_registerName("setApplicationIconImage:"), image);
                objc_msgSend(image, sel_registerName("release"));
            }
            catch (Exception e)
            {
                // It's only an icon, the program works without it.
                Log.E("Helpers.MacDockIcon", $"Unable to set the Dock icon. {e.Message}");
            }
        }

        /// <summary>The program's icon as a PNG, with the margin Mac icons have.</summary>
        internal static byte[] IconWithMargin()
        {
            using Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(IconResource)!;
            using Bitmap icon = new(stream);
            using RenderTargetBitmap output = new(new PixelSize(Size, Size));
            using (var context = output.CreateDrawingContext())
            {
                context.DrawImage(icon, new Rect(Margin, Margin, Size - (2 * Margin), Size - (2 * Margin)));
            }
            using MemoryStream png = new();
            output.Save(png, new PngBitmapEncoderOptions());
            return png.ToArray();
        }

        [DllImport(ObjC, CharSet = CharSet.Ansi)]
        private static extern IntPtr objc_getClass(string name);

        [DllImport(ObjC, CharSet = CharSet.Ansi)]
        private static extern IntPtr sel_registerName(string name);

        [DllImport(ObjC)]
        private static extern IntPtr objc_msgSend(IntPtr receiver, IntPtr selector);

        [DllImport(ObjC)]
        private static extern IntPtr objc_msgSend(IntPtr receiver, IntPtr selector, IntPtr argument);

        [DllImport(ObjC)]
        private static extern IntPtr objc_msgSend(IntPtr receiver, IntPtr selector, byte[] bytes, nint length);
    }
}
