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
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Media.Fonts;
using Chronokeep.Helpers;
using Chronokeep.UI;
using Sentry;
using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace Chronokeep
{
    /// <summary>
    /// Interaction logic for App.xaml
    /// </summary>
    public class App : Application
    {
        internal static readonly bool IsWindows = RuntimeInformation.IsOSPlatform(OSPlatform.Windows);
        
        public override void Initialize()
        {
            SentrySdk.Init(options =>
            {
                options.Dsn = "https://69f609b68d42089ccea1545e8942c9e6@o4510042186514432.ingest.us.sentry.io/4510042244317184";
                options.IsGlobalModeEnabled = true;
                options.StackTraceMode = StackTraceMode.Enhanced;
                options.SendDefaultPii = false;
#if DEBUG
                options.Environment = "debug";
#else
                options.Environment = "release";
#endif
                string gitVersion;
                using (Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Chronokeep.version.txt")!)
                {
                    using StreamReader reader = new(stream);
                    gitVersion = reader.ReadToEnd();
                }
                options.Release = $"chronokeep-windows@{gitVersion}";
            });
            Log.D("UI.MainWindow", "Looking for log directory.");
            string logDirPath = ProgramFolders.Logs;
            // Without a logs folder errors just aren't written, the program can still run.
            if (ProgramFolders.CreateFolder(logDirPath))
            {
                Globals.ErrorLogPath = Path.Combine(logDirPath, $"{DateTime.Now:yyyyMMdd}_error_log.txt");
            }
            AvaloniaXamlLoader.Load(this);
        }

        public override void OnFrameworkInitializationCompleted()
        {
            if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            {
                bool safeMode = false;
                foreach (string arg in desktop.Args!)
                {
                    Log.D("AppStartup", $"Startup arg: {arg}");
                    if (arg.Contains("safe", StringComparison.OrdinalIgnoreCase))
                    {
                        safeMode = true;
                    }
                }
                // Off Windows there's no claim to make, so look for another copy by name instead.
                bool alreadyRunning = IsWindows ? !SingleInstance.Claim() : SingleInstance.AnotherProcessRunning();
                desktop.MainWindow = FirstWindow(safeMode, alreadyRunning, () => desktop.Shutdown(), next => desktop.MainWindow = next);
            }

            base.OnFrameworkInitializationCompleted();
        }

        /// <summary>
        /// The window the program opens with. When another copy is already running it opens only a
        /// message saying so, which closes the program when dismissed. Otherwise it opens a small
        /// loading window that opens the database off the UI thread, then swaps itself for the main
        /// window (or the safe mode window), or for a message that closes the program if that failed.
        /// </summary>
        /// <param name="becomeMain">Called with the window that replaces the loading window, just before it's shown.</param>
        /// <param name="openDatabase">Opens the database; <see cref="ProgramDatabase.Open"/> unless a test swaps it.</param>
        internal static Window FirstWindow(bool safeMode, bool alreadyRunning, Action shutdown,
            Action<Window>? becomeMain = null, Func<ProgramDatabase.Opened>? openDatabase = null)
        {
            if (alreadyRunning)
            {
                Log.D("AppStartup", "Chronokeep is already running.");
                return new UI.Util.DialogBox("Chronokeep is already running.", "OK", () => shutdown());
            }
            return new LoadingWindow(() => OpenProgram(safeMode, openDatabase ?? ProgramDatabase.Open, shutdown), becomeMain);
        }

        /// <summary>Opens the database off the UI thread, then makes the window the program runs in.</summary>
        internal static async Task<Window> OpenProgram(bool safeMode, Func<ProgramDatabase.Opened> openDatabase, Action shutdown)
        {
            try
            {
                ProgramDatabase.Opened opened = await Task.Run(openDatabase);
                if (opened.Database == null)
                {
                    Log.D("AppStartup", $"Unable to open the database. {opened.Error}");
                    return new UI.Util.DialogBox(opened.Error ?? "Unable to open the database.", "OK", () => shutdown());
                }
                return safeMode ? new MinWindow(opened.Database) : new MainWindow(opened.Database);
            }
            catch (Exception ex)
            {
                Log.E("AppStartup", $"Error starting Chronokeep. {ex}");
                SentrySdk.CaptureException(ex);
                return new UI.Util.DialogBox($"Chronokeep was unable to start. {ex.Message}", "OK", () => shutdown());
            }
        }

        [STAThread]
        static void Main(string[] args)
            => BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);

        public static AppBuilder BuildAvaloniaApp()
            => AppBuilder.Configure<App>()
                .UsePlatformDetect()
                .ConfigureFonts(fontManager =>
                {
                    fontManager.AddFontCollection(new ChronokeepFontCollection());
                })
                .LogToTrace();

        private static void CaptureException(Exception ex)
        {
            string logDirPath = ProgramFolders.Logs;
            if (ProgramFolders.CreateFolder(logDirPath))
            {
                string date = DateTime.Now.ToString("yyyyMMdd");
                string logPath = Path.Combine(logDirPath, $"{date}_crash_0.txt");
                int ix = 0;
                while (File.Exists(logPath))
                {
                    ix++;
                    logPath = Path.Combine(logDirPath, $"{date}_crash_{ix}.txt");
                }
                File.WriteAllText(logPath, ex.StackTrace);
                ProgramFolders.ShareFile(logPath);
            }
            SentrySdk.CaptureException(ex);
        }
    }

    public sealed class ChronokeepFontCollection() : EmbeddedFontCollection(
        new Uri("fonts:ChronokeepFonts", UriKind.Absolute),
        new Uri("avares://Chronokeep/fonts", UriKind.Absolute));
}

