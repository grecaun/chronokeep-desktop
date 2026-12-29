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
using Chronokeep.Helpers;
using Chronokeep.Interfaces.UI;
using Chronokeep.UI;
using Chronokeep.UI.Util;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace Chronokeep.Updates
{
    public class Version
    {
        public int Major;
        public int Minor;
        public int Patch;
        /// <summary>"beta" or "rc" for a version given out before it's released, or "" for one that's released.</summary>
        public string Stage = "";
        /// <summary>Which beta or release candidate it is.</summary>
        public int StageNumber;

        public bool IsPreRelease => Stage.Length > 0;

        // A release is after its release candidates, which are after its betas.
        private int StageOrder => Stage switch
        {
            "beta" => 0,
            "rc" => 1,
            _ => 2,
        };

        private int CompareTo(Version other)
        {
            return (Major, Minor, Patch, StageOrder, StageNumber).CompareTo((other.Major, other.Minor, other.Patch, other.StageOrder, other.StageNumber));
        }

        public bool Equal(Version other) => CompareTo(other) == 0;

        public bool Newer(Version other) => CompareTo(other) > 0;

        public void Set(Version other)
        {
            Major = other.Major;
            Minor = other.Minor;
            Patch = other.Patch;
            Stage = other.Stage;
            StageNumber = other.StageNumber;
        }

        public override string ToString()
        {
            return $"v{Major}.{Minor}.{Patch}{(IsPreRelease ? $"-{Stage}.{StageNumber}" : "")}";
        }

        private static readonly Regex VersionPattern = new(@"^\s*[vV]?(\d+)\.(\d+)\.(\d+)(?:-(beta|rc)[.-]?(\d{1,6})?(?![a-z0-9]))?", RegexOptions.IgnoreCase);

        /// <summary>
        /// Reads "major.minor.patch" from the start of a tag, release name, or git describe output, with an optional leading "v"
        /// and an optional beta or release candidate number ("v2.0.0-beta.1", "v2.0.0-rc.2", "v2.0.0-RC2").
        /// Anything after that is ignored ("v1.9.10-5-gabc123").
        /// </summary>
        public static bool TryParse(string? text, out Version version)
        {
            version = new Version();
            Match match = VersionPattern.Match(text ?? "");
            if (!match.Success
                || !int.TryParse(match.Groups[1].Value, out int major)
                || !int.TryParse(match.Groups[2].Value, out int minor)
                || !int.TryParse(match.Groups[3].Value, out int patch))
            {
                return false;
            }
            version.Major = major;
            version.Minor = minor;
            version.Patch = patch;
            version.Stage = match.Groups[4].Value.ToLowerInvariant();
            version.StageNumber = match.Groups[5].Success ? int.Parse(match.Groups[5].Value) : 0;
            return true;
        }
    }

    public static class Check
    {
        private const string RepoUrl = "https://api.github.com/repos/grecaun/chronokeep-desktop/releases";
        private const string ReleasesPageUrl = "https://github.com/grecaun/chronokeep-desktop/releases";

        public static async void Do(IMainWindow mWindow, IdbInterface database, bool messageOnNoUpdate = false)
        {
            try
            {
                string curVersion;
                await using (Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Chronokeep.version.txt")!)
                {
                    using StreamReader reader = new(stream);
                    curVersion = await reader.ReadToEndAsync();
                }
                Version.TryParse(curVersion, out Version current);
                Log.D("Updates.Check", $"Current version found {current}");
                List<GithubRelease> releases;
                try
                {
                    releases = await GetReleases();
                }
                catch (Exception ex)
                {
                    Log.E("Updates.Check", ex.Message);
                    DialogBox.AsyncShow("Unable to check for update.");
                    return;
                }
                (GithubRelease? latestRelease, Version latestVersion) = FindLatest(releases);
                Log.D("Updates.Check", $"Latest version is {latestVersion}");
                bool hasDownload = null != latestRelease
                    && null != UpdatePackage.FindAsset(latestRelease, UpdatePackage.CurrentKind(File.Exists));
                if (latestVersion.Newer(current) && hasDownload)
                {
                    Log.D("Updates.Check", "Newer version found.");
                    bool backUp = database.GetAppSetting(Constants.Settings.BACKUP_ON_UPDATE)?.Value == Constants.Settings.SETTING_TRUE;
                    DownloadWindow downloadWindow = new(latestRelease!, latestVersion, mWindow, backUp);
                    _ = downloadWindow.ShowDialog(MainWindow.MWindow!);
                }
                else if (latestVersion.Newer(current))
                {
                    // The release has nothing this computer can install (like a Linux system without dpkg or rpm),
                    // so point them at the release instead.
                    string releasePage = ReleasePage(latestRelease!);
                    DialogBox.AsyncShow(
                        $"Chronokeep {latestVersion} is available.",
                        "Open Release",
                        "Later",
                        () => HelpPages.Open(new Uri(releasePage))
                        );
                }
                else if (messageOnNoUpdate)
                {
                    DialogBox.AsyncShow("No updates found.");
                }
            }
            catch (Exception)
            {
                Log.D("Updates.Check", "Error checking releases.");
            }
        }

        /// <summary>
        /// The web page for a release on GitHub.
        /// </summary>
        /// <param name="release">The release.</param>
        /// <returns>The release's page, or the list of releases if GitHub didn't give one.</returns>
        internal static string ReleasePage(GithubRelease release)
        {
            string output = ReleasesPageUrl;
            if (release.HtmlUrl.StartsWith("https://github.com/", StringComparison.OrdinalIgnoreCase))
            {
                output = release.HtmlUrl;
            }
            return output;
        }

        /// <summary>
        /// Picks the newest published release. Drafts, betas and release candidates are skipped, the version comes
        /// from the tag (falling back to the release name), and releases without a readable version are ignored.
        /// </summary>
        internal static (GithubRelease? Release, Version Version) FindLatest(IEnumerable<GithubRelease> releases)
        {
            GithubRelease? latestRelease = null;
            Version latestVersion = new();
            foreach (GithubRelease release in releases)
            {
                if (release.Draft || release.PreRelease) continue;
                if (!Version.TryParse(release.TagName, out Version releaseVersion)
                    && !Version.TryParse(release.Name, out releaseVersion)) continue;
                if (releaseVersion.IsPreRelease || !releaseVersion.Newer(latestVersion)) continue;
                latestRelease = release;
                latestVersion.Set(releaseVersion);
            }
            return (latestRelease, latestVersion);
        }

        private static async Task<List<GithubRelease>> GetReleases()
        {
            Log.D("Updates.Check", "Getting releases.");
            string content;
            try
            {
                using HttpClient client = GetHttpClient();
                HttpRequestMessage request = new(HttpMethod.Get, RepoUrl);
                HttpResponseMessage response = await client.SendAsync(request);
                if (response.StatusCode == System.Net.HttpStatusCode.OK)
                {
                    Log.D("Updates.Check", "Status Code OK");
                    string json = await response.Content.ReadAsStringAsync();
                    List<GithubRelease>? result = JsonSerializer.Deserialize<List<GithubRelease>>(json)!;
                    return result;
                }
                Log.D("Updates.Check", "Status Code not OK");
                content = await response.Content.ReadAsStringAsync();
            }
            catch (Exception ex)
            {
                throw new Exception($"Exception thrown getting releases: {ex.Message} - {ex.InnerException}");
            }
            throw new Exception($"Unable to get releases. {content}");
        }

        private static HttpClient GetHttpClient()
        {
            // 100 seconds is HttpClient's own default, which this used before.
            HttpClient client = Chronokeep.Network.Util.Helpers.NewHttpClient(TimeSpan.FromSeconds(100));
            client.DefaultRequestHeaders.UserAgent.TryParseAdd("Chronokeep Desktop Application");
            return client;
        }
    }
}
