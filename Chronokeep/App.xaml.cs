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

using Chronokeep.Database;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Media.Fonts;
using Avalonia.Platform;
using Avalonia.Threading;
using Chronokeep.Agents;
using Chronokeep.Helpers;
using Chronokeep.UI;
using Chronokeep.UI.Util;
using Sentry;
using System;
using System.IO;
using System.Linq;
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
            UI.Util.Tooltips.SetUp();
            AvaloniaXamlLoader.Load(this);
        }

        public override void OnFrameworkInitializationCompleted()
        {
            KeepRunningAfterUiErrors();
            KeepAccentBright(this);
            if (OperatingSystem.IsMacOS())
            {
                MacDockIcon.Set();
            }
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
                if (safeMode && NativeMenu.GetMenu(this) is { } menu)
                {
                    // There's no About page in safe mode.
                    foreach (NativeMenuItem item in menu.Items.OfType<NativeMenuItem>())
                    {
                        item.IsEnabled = false;
                    }
                }
                // Before the first window, so messages while starting are already in the theme that was picked.
                RequestedThemeVariant = ProgramDatabase.ChosenTheme();
                // Off Windows there's no claim to make, so look for another copy by name instead.
                bool alreadyRunning = IsWindows ? !SingleInstance.Claim() : SingleInstance.AnotherProcessRunning();
                desktop.MainWindow = FirstWindow(safeMode, alreadyRunning, () => desktop.Shutdown(), next => desktop.MainWindow = next);
            }

            base.OnFrameworkInitializationCompleted();
        }

        /// <summary>
        /// Fluent 2 fills switches, sliders and so on with a lightened accent color when it's dark. This has it use the
        /// accent color picked on the computer instead, as it was before. The light theme doesn't use these.
        /// </summary>
        internal static void KeepAccentBright(Application app)
        {
            if (app.PlatformSettings is { } settings)
            {
                Use(settings.GetColorValues());
                settings.ColorValuesChanged += (_, colors) => Use(colors);
            }

            void Use(PlatformColorValues colors)
            {
                app.Resources["SystemAccentColorLight2"] = colors.AccentColor1;
                app.Resources["SystemAccentColorLight3"] = colors.AccentColor1;
            }
        }

        /// <summary>
        /// About Chronokeep in the Mac menu bar. Opens the About page.
        /// </summary>
        private void About_Click(object? sender, EventArgs e)
        {
            if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime { MainWindow: MainWindow window })
            {
                window.ShowAbout();
            }
        }

        /// <summary>
        /// The window the program opens with. When another copy is already running it opens only a
        /// message saying so, which closes the program when dismissed. Otherwise it opens a small
        /// loading window that opens the database off the UI thread, then swaps itself for the main
        /// window (or the safe mode window), or for a message that closes the program if that failed.
        /// </summary>
        /// <param name="becomeMain">Called with the window that replaces the loading window, just before it's shown.</param>
        /// <param name="openDatabase">Opens the database, in place of asking about an update and opening the program's. For tests.</param>
        internal static Window FirstWindow(bool safeMode, bool alreadyRunning, Action shutdown,
            Action<Window>? becomeMain = null, Func<ProgramDatabase.Opened>? openDatabase = null)
        {
            if (alreadyRunning)
            {
                Log.D("AppStartup", "Chronokeep is already running.");
                return new UI.Util.DialogBox("Chronokeep is already running.", "OK", () => shutdown());
            }
            return new LoadingWindow(() => OpenProgram(safeMode, openDatabase, shutdown), becomeMain);
        }

        /// <summary>Opens the database off the UI thread, then makes the window the program runs in.</summary>
        internal static async Task<Window> OpenProgram(bool safeMode, Func<ProgramDatabase.Opened>? openDatabase, Action shutdown)
        {
            try
            {
                ProgramDatabase.Opened opened = openDatabase != null ? await Task.Run(openDatabase) : await OpenDatabase();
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

        /// <summary>Opens the database off the UI thread. One from an older version might need the user to answer something first.</summary>
        private static async Task<ProgramDatabase.Opened> OpenDatabase()
        {
            List<UpdateQuestion> questions = await Task.Run(ProgramDatabase.Questions);
            if (questions.Count == 0)
            {
                return await Task.Run(ProgramDatabase.Open);
            }
            return await UpdateWizard.Ask(questions)
                ? await Task.Run(() => ProgramDatabase.UpdateAndOpen(questions))
                : new ProgramDatabase.Opened(null, "The database wasn't updated, so Chronokeep can't open it. Nothing was changed.");
        }

        [STAThread]
        static void Main(string[] args)
        {
            // Write a crash log for anything that would close the program, on any thread.
            AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            {
                if (e.ExceptionObject is Exception ex)
                {
                    CaptureException(ex);
                }
            };
            // An AI agent started the program to read results, so nothing is shown.
            if (AgentServer.IsRequested(args))
            {
                AgentServer.Run(args).GetAwaiter().GetResult();
                return;
            }
            if (OperatingSystem.IsMacOS())
            {
                MacScreen.WaitUntilOn();
            }
            BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        }

        public static AppBuilder BuildAvaloniaApp()
            => AppBuilder.Configure<App>()
                .UsePlatformDetect()
                .ConfigureFonts(fontManager =>
                {
                    fontManager.AddFontCollection(new ChronokeepFontCollection());
                })
                .LogToTrace();

        private static bool keepingRunning;

        /// <summary>
        /// Something going wrong after a click shouldn't close the program, possibly in the middle of a race. Errors
        /// on the UI thread are written to a crash log the same as one that closed it, and the user is told, but it
        /// keeps running. Errors on other threads still close it, after writing the crash log.
        /// </summary>
        internal static void KeepRunningAfterUiErrors()
        {
            if (keepingRunning)
            {
                return;
            }
            keepingRunning = true;
            Dispatcher.UIThread.UnhandledException += (_, e) =>
            {
                e.Handled = true;
                Log.E("App", $"Error on the UI thread. {e.Exception}");
                string path = CaptureException(e.Exception);
                DialogBox.AsyncShow(path.Length > 0
                    ? $"Something went wrong: {e.Exception.Message}\n\nChronokeep is still running. Details were saved to {path}"
                    : $"Something went wrong: {e.Exception.Message}\n\nChronokeep is still running.");
            };
        }

        /// <summary>
        /// Writes a crash log (the error and where it happened) to the logs folder and sends it to Sentry.
        /// Returns the path of the log written, or "" if it couldn't be written.
        /// </summary>
        internal static string CaptureException(Exception ex)
        {
            string output = "";
            try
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
                    File.WriteAllText(logPath, ex.ToString());
                    ProgramFolders.ShareFile(logPath);
                    output = logPath;
                }
            }
            catch (Exception e)
            {
                Log.E("App", $"Unable to write the crash log. {e.Message}");
            }
            SentrySdk.CaptureException(ex);
            return output;
        }
    }

    public sealed class ChronokeepFontCollection() : EmbeddedFontCollection(
        new Uri("fonts:ChronokeepFonts", UriKind.Absolute),
        new Uri("avares://Chronokeep/fonts", UriKind.Absolute));
}

