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

using System;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Threading;

namespace Chronokeep.Helpers
{
    /// <summary>
    /// Avalonia can't start on a Mac without a screen that's on, it throws when it makes the timer it draws with.
    /// So before starting it, this turns the screen on and waits for it.
    /// </summary>
    internal static class MacScreen
    {
        private const string CoreVideo = "/System/Library/Frameworks/CoreVideo.framework/CoreVideo";
        private const string CoreFoundation = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
        private const string IOKit = "/System/Library/Frameworks/IOKit.framework/IOKit";
        private const uint Utf8 = 0x08000100;
        private static readonly TimeSpan CheckEvery = TimeSpan.FromMilliseconds(250);

        [SupportedOSPlatform("macos")]
        public static void WaitUntilOn() => WaitUntilOn(IsOn, TurnOn, () => Thread.Sleep(CheckEvery));

        /// <summary>
        /// Waits as long as it takes, since a Mac with its lid closed has no screen to turn on until it's opened.
        /// </summary>
        internal static void WaitUntilOn(Func<bool> isOn, Action turnOn, Action wait)
        {
            if (isOn()) return;
            Log.D("Helpers.MacScreen", "The screen is off, turning it on before starting.");
            turnOn();
            while (!isOn())
            {
                wait();
            }
        }

        /// <summary>Checks by making the same timer Avalonia does.</summary>
        [SupportedOSPlatform("macos")]
        internal static bool IsOn()
        {
            try
            {
                if (CVDisplayLinkCreateWithActiveCGDisplays(out IntPtr link) != 0) return false;
                CVDisplayLinkRelease(link);
            }
            catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
            {
                // There's no way to tell, so start the way it would have without checking.
                Log.E("Helpers.MacScreen", $"Unable to check the screen. {e.Message}");
            }
            return true;
        }

        /// <summary>Tells macOS somebody is using the Mac, the same as moving the mouse.</summary>
        [SupportedOSPlatform("macos")]
        private static void TurnOn()
        {
            try
            {
                IntPtr reason = CFStringCreateWithCString(IntPtr.Zero, "Opening Chronokeep", Utf8);
                int error = IOPMAssertionDeclareUserActivity(reason, 0, out _);
                CFRelease(reason);
                if (error != 0)
                {
                    Log.E("Helpers.MacScreen", $"Unable to turn the screen on. Error {error}");
                }
            }
            catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
            {
                Log.E("Helpers.MacScreen", $"Unable to turn the screen on. {e.Message}");
            }
        }

        [DllImport(CoreVideo)]
        private static extern int CVDisplayLinkCreateWithActiveCGDisplays(out IntPtr link);

        [DllImport(CoreVideo)]
        private static extern void CVDisplayLinkRelease(IntPtr link);

        [DllImport(CoreFoundation)]
        private static extern IntPtr CFStringCreateWithCString(IntPtr allocator, [MarshalAs(UnmanagedType.LPUTF8Str)] string text, uint encoding);

        [DllImport(CoreFoundation)]
        private static extern void CFRelease(IntPtr value);

        [DllImport(IOKit)]
        private static extern int IOPMAssertionDeclareUserActivity(IntPtr reason, int userActive, out uint assertion);
    }
}
