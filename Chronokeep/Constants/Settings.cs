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
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;

namespace Chronokeep.Constants
{
    internal static partial class Settings
    {
        public const string PROGRAM_DIR           = "Chronokeep";
        public const string HELP_DIR              = "help";

        // Settings 1
        public const string SERVER_NAME                 = "SETTING_SERVER_NAME";
        public const string DATABASE_VERSION            = "DATABASE_VERSION";           // default is database managed
        public const string HARDWARE_IDENTIFIER         = "HARDWARE_IDENTIFIER";        // used to detect if hardware changes so we can update SETTING_UNIQUE_MODIFIER if the user desires
        public const string PROGRAM_VERSION             = "PROGRAM_VERSION";
        public const string AUTO_SHOW_CHANGELOG         = "AUTO_SHOW_CHANGELOG";
        // Settings 2
        public const string DEFAULT_EXPORT_DIR          = "SETTING_DEFAULT_EXPORT_DIR";
        public const string DEFAULT_TIMING_SYSTEM       = "SETTING_DEFAULT_TIMING_SYSTEM";
        public const string CURRENT_EVENT               = "SETTING_CURRENT_EVENT";
        public const string COMPANY_NAME                = "SETTING_COMPANY_NAME";
        public const string CONTACT_EMAIL               = "SETTING_CONTACT_EMAIL";
        // Settings 3
        public const string UPDATE_ON_PAGE_CHANGE       = "SETTING_UPDATE_PAGE_CHANGE";
        public const string EXIT_NO_PROMPT              = "EXIT_NO_PROMPT";
        public const string DEFAULT_CHIP_TYPE           = "DEFAULT_CHIP_TYPE";
        public const string LAST_USED_API_ID            = "SETTING_LAST_USED_API_ID";   // default is not set
        public const string CHECK_UPDATES               = "SETTING_CHECK_UPDATES";
        public const string BACKUP_ON_UPDATE            = "SETTING_BACKUP_ON_UPDATE";   // whether installing an update backs up the database first
        public const string CURRENT_THEME               = "SETTING_THEME";
        // Settings 4
        public const string UPLOAD_INTERVAL             = "SETTING_UPLOAD_INTERVAL";
        public const string DOWNLOAD_INTERVAL           = "SETTINGS_DOWNLOAD_INTERVAL";
        public const string ANNOUNCER_WINDOW            = "SETTING_ANNOUNCER_WINDOW";
        public const string SEEN_WINDOW                 = "SETTING_SEEN_WINDOW";
        public const string ALARM_SOUND                 = "SETTING_ALARM_SOUND";
        public const string MINIMUM_COMPATIBLE_DATABASE = "SETTING_MINIMUM_COMPATIBLE_DATABASE";
        // Settings 5
        public const string PROGRAM_UNIQUE_MODIFIER     = "SETTING_UNIQUE_MODIFIER";
        // Columns hidden or resized on the Timing page's lists, default is not set (how they start out)
        public const string RESULTS_COLUMNS             = "SETTING_RESULTS_COLUMNS";
        public const string RAW_READS_COLUMNS           = "SETTING_RAW_READS_COLUMNS";
        // Columns hidden or resized on other lists, default is not set (how they start out)
        public const string PARTICIPANTS_COLUMNS        = "SETTING_PARTICIPANTS_COLUMNS";
        public const string CONFLICTS_COLUMNS           = "SETTING_CONFLICTS_COLUMNS";
        public const string STATS_ACTIVE_COLUMNS        = "SETTING_STATS_ACTIVE_COLUMNS";
        public const string STATS_PEOPLE_COLUMNS        = "SETTING_STATS_PEOPLE_COLUMNS";
        public const string CHIP_READER_COLUMNS         = "SETTING_CHIP_READER_COLUMNS";
        // Whether AI agents on this computer can read events and results (see Agents.AgentDatabase), off unless it's turned on
        public const string AI_AGENTS                   = "SETTING_AI_AGENTS";
        // Whether they can also change the event that's open (see Agents.Changes.AgentChanges), only used when they can read it
        public const string AI_CHANGES                  = "SETTING_AI_CHANGES";
        // Where the course map comes from, blank for the usual services (see Maps.MapData)
        // The part of the course map that was last looked at, default is not set
        public const string MAP_VIEW                    = "SETTING_MAP_VIEW";

        public const string NULL_EVENT_ID     = "-1";

        public const string SETTING_TRUE      = "TRUE";
        public const string SETTING_FALSE     = "FALSE";

        public const string THEME_SYSTEM      = "THEME_SYSTEM";
        public const string THEME_DARK        = "THEME_DARK";
        public const string THEME_LIGHT       = "THEME_LIGHT";

        public const string CHIP_TYPE_DEC     = "DEC";
        public const string CHIP_TYPE_HEX     = "HEX";

        public const string WAIVER_YEAR       = "[YEAR]";
        public const string WAIVER_EVENT      = "[EVENT]";
        public const string WAIVER_COMPANY    = "[COMPANY]";

        public const string DEFAULT_INTERVAL  = "30";
        public const string DEFAULT_ANNOUNCER = "45";
        public const string DEFAULT_SEEN      = "5";
        public const string DEFAULT_ALARM     = "1";

        [GeneratedRegex("[^a-zA-Z0-9]")]
        public static partial Regex AlphaNum();

        public static void SetupSettings(IdbInterface database)
        {
            // Each default is only made when the setting is missing. They're saved together, as one write to the disk.
            (string Name, Func<string> Value)[] defaults =
            [
                (SERVER_NAME, () => "Chronokeep Registration"),
                (AUTO_SHOW_CHANGELOG, () => SETTING_TRUE),
                (DEFAULT_EXPORT_DIR, () => Helpers.ProgramFolders.Exports),
                (DEFAULT_TIMING_SYSTEM, () => Readers.DEFAULT_TIMING_SYSTEM),
                (CURRENT_EVENT, () => NULL_EVENT_ID),
                (COMPANY_NAME, () => ""),
                (CONTACT_EMAIL, () => ""),
                (UPDATE_ON_PAGE_CHANGE, () => SETTING_TRUE),
                (EXIT_NO_PROMPT, () => SETTING_FALSE),
                (DEFAULT_CHIP_TYPE, () => CHIP_TYPE_DEC),
                (CHECK_UPDATES, () => SETTING_FALSE),
                (BACKUP_ON_UPDATE, () => SETTING_FALSE),
                (CURRENT_THEME, () => THEME_LIGHT),
                (UPLOAD_INTERVAL, () => DEFAULT_INTERVAL),
                (DOWNLOAD_INTERVAL, () => DEFAULT_INTERVAL),
                (ANNOUNCER_WINDOW, () => DEFAULT_ANNOUNCER),
                (SEEN_WINDOW, () => DEFAULT_SEEN),
                (ALARM_SOUND, () => DEFAULT_ALARM),
                (MINIMUM_COMPATIBLE_DATABASE, () => SqLiteInterface.MINIMUM_COMPATIBLE_VERSION.ToString()),
                (PROGRAM_UNIQUE_MODIFIER, () => AlphaNum().Replace(Guid.NewGuid().ToString("N"), "").ToUpper()[0..3]),
                (AI_AGENTS, () => SETTING_FALSE),
                (AI_CHANGES, () => SETTING_FALSE),
            ];
            List<Objects.AppSetting> missing = [];
            foreach ((string name, Func<string> value) in defaults)
            {
                if (database.GetAppSetting(name) == null)
                {
                    missing.Add(new Objects.AppSetting { Name = name, Value = value() });
                }
            }
            database.SetAppSettings(missing);
        }
    }
}

