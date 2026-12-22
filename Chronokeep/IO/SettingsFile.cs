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
using Chronokeep.Objects;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Chronokeep.IO;

/// <summary>
/// Saves the program's settings and API connections to a file, and loads them from one. The file has keys and passwords in
/// it, so all of it is encrypted with a password the person picks.
/// </summary>
internal static class SettingsFile
{
    internal const int MIN_PASSWORD_LENGTH = 8;

    private const string PROGRAM = "Chronokeep Settings";
    private const int VERSION = 1;
    private const int ITERATIONS = 600_000;
    private const int MAX_ITERATIONS = 10_000_000;
    private const long MAX_FILE_SIZE = 10_000_000;
    private const int SALT_SIZE = 16;
    private const int NONCE_SIZE = 12;
    private const int TAG_SIZE = 16;
    private const int KEY_SIZE = 32;

    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    /// <summary>
    /// The settings that are saved, with what each one can be. Left out are the ones that are only right for one computer or
    /// database (the program identifier, current event and versions), and whether AI agents can read events, so that loading a
    /// file never lets them.
    /// </summary>
    internal static readonly IReadOnlyDictionary<string, Func<string, bool>> Saved = new Dictionary<string, Func<string, bool>>
    {
        { Constants.Settings.SERVER_NAME, _ => true },
        { Constants.Settings.AUTO_SHOW_CHANGELOG, OnOrOff },
        { Constants.Settings.DEFAULT_EXPORT_DIR, FolderExists },
        { Constants.Settings.DEFAULT_TIMING_SYSTEM, Constants.Readers.SYSTEM_NAMES.ContainsKey },
        { Constants.Settings.COMPANY_NAME, _ => true },
        { Constants.Settings.CONTACT_EMAIL, _ => true },
        { Constants.Settings.UPDATE_ON_PAGE_CHANGE, OnOrOff },
        { Constants.Settings.EXIT_NO_PROMPT, OnOrOff },
        { Constants.Settings.DEFAULT_CHIP_TYPE, x => x is Constants.Settings.CHIP_TYPE_DEC or Constants.Settings.CHIP_TYPE_HEX },
        { Constants.Settings.CHECK_UPDATES, OnOrOff },
        { Constants.Settings.CURRENT_THEME, x => x is Constants.Settings.THEME_SYSTEM or Constants.Settings.THEME_LIGHT or Constants.Settings.THEME_DARK },
        // The same limits as the Settings page.
        { Constants.Settings.UPLOAD_INTERVAL, x => Between(x, 1, 60) },
        { Constants.Settings.DOWNLOAD_INTERVAL, x => Between(x, 1, 60) },
        { Constants.Settings.ANNOUNCER_WINDOW, x => Between(x, 30, 1200) },
        { Constants.Settings.SEEN_WINDOW, x => Between(x, 0, 300) },
        { Constants.Settings.ALARM_SOUND, x => Between(x, 0, 10) },
        { Constants.Settings.CERTIFICATE_TOP_MARGIN, IsNumber },
        { Constants.Settings.CERTIFICATE_LEFT_MARGIN, IsNumber },
        { Constants.Settings.CERTIFICATE_SCALE, IsNumber },
        { Constants.Settings.RESULTS_COLUMNS, _ => true },
        { Constants.Settings.RAW_READS_COLUMNS, _ => true },
        { Constants.Settings.PARTICIPANTS_COLUMNS, _ => true },
        { Constants.Settings.CONFLICTS_COLUMNS, _ => true },
        { Constants.Settings.STATS_ACTIVE_COLUMNS, _ => true },
        { Constants.Settings.STATS_PEOPLE_COLUMNS, _ => true },
        { Constants.Settings.CHIP_READER_COLUMNS, _ => true },
        { Constants.Settings.MAP_DATA_URL, Maps.MapData.IsDataAddress },
        { Constants.Settings.MAP_SHADING_URL, Maps.MapData.IsShadingAddress },
        { Constants.Settings.MAP_VIEW, x => Maps.MapView.Parse(x) != null },
        { Constants.Settings.TWILIO_ACCOUNT_SID, _ => true },
        { Constants.Settings.TWILIO_AUTH_TOKEN, _ => true },
        { Constants.Settings.TWILIO_PHONE_NUMBER, _ => true },
        { Constants.Settings.MAILGUN_FROM_NAME, _ => true },
        { Constants.Settings.MAILGUN_FROM_EMAIL, _ => true },
        { Constants.Settings.MAILGUN_API_KEY, _ => true },
        { Constants.Settings.MAILGUN_API_URL, _ => true },
    };

    /// <summary>What's in a file once it's decrypted.</summary>
    internal sealed class Contents
    {
        public Dictionary<string, string> Settings { get; set; } = [];
        public List<Connection> Apis { get; set; } = [];
    }

    internal sealed record Connection(string Type, string Url, string Nickname, string AuthToken, string WebUrl);

    // The file itself. Data is the contents, encrypted.
    private sealed record Envelope(string Program, int Version, int Iterations, byte[] Salt, byte[] Nonce, byte[] Tag, byte[] Data);

    /// <summary>The file isn't one that can be loaded. The message says why, for the person loading it.</summary>
    internal sealed class SettingsFileException(string message) : Exception(message);

    internal static Contents Read(IdbInterface database)
    {
        Contents output = new();
        foreach (string name in Saved.Keys)
        {
            if (database.GetAppSetting(name) is { Value: not null } setting) output.Settings[name] = setting.Value;
        }
        output.Apis.AddRange(database.GetAllApi().Select(x => new Connection(x.Type, x.Url, x.Nickname, x.AuthToken, x.WebUrl)));
        return output;
    }

    internal static void Save(string path, Contents contents, string password)
    {
        byte[] salt = RandomNumberGenerator.GetBytes(SALT_SIZE);
        byte[] nonce = RandomNumberGenerator.GetBytes(NONCE_SIZE);
        byte[] plain = JsonSerializer.SerializeToUtf8Bytes(contents);
        byte[] data = new byte[plain.Length];
        byte[] tag = new byte[TAG_SIZE];
        using (AesGcm aes = new(Key(password, salt, ITERATIONS), TAG_SIZE))
        {
            aes.Encrypt(nonce, plain, data, tag);
        }
        File.WriteAllBytes(path, JsonSerializer.SerializeToUtf8Bytes(new Envelope(PROGRAM, VERSION, ITERATIONS, salt, nonce, tag, data), Options));
    }

    /// <summary>Reads a settings file.</summary>
    /// <returns>What's in it, or null if the password is wrong.</returns>
    /// <exception cref="SettingsFileException">It isn't a settings file this version can read.</exception>
    internal static Contents? Load(string path, string password)
    {
        Envelope file = Open(path);
        byte[] plain = new byte[file.Data.Length];
        try
        {
            using AesGcm aes = new(Key(password, file.Salt, file.Iterations), TAG_SIZE);
            aes.Decrypt(file.Nonce, file.Data, file.Tag, plain);
        }
        catch (AuthenticationTagMismatchException)
        {
            return null;
        }
        try
        {
            return JsonSerializer.Deserialize<Contents>(plain) is { Settings: not null, Apis: not null } contents ? contents : throw new JsonException();
        }
        catch (JsonException)
        {
            throw new SettingsFileException("This settings file is damaged.");
        }
    }

    /// <summary>Checks that a file is a settings file, before asking for its password.</summary>
    /// <exception cref="SettingsFileException">It isn't a settings file this version can read.</exception>
    internal static void Check(string path) => Open(path);

    private static Envelope Open(string path)
    {
        Envelope? file = null;
        try
        {
            if (new FileInfo(path).Length <= MAX_FILE_SIZE) file = JsonSerializer.Deserialize<Envelope>(File.ReadAllBytes(path));
        }
        catch (JsonException) { }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new SettingsFileException("Unable to read that file.");
        }
        if (file is not { Program: PROGRAM })
        {
            throw new SettingsFileException("That isn't a Chronokeep settings file.");
        }
        if (file.Version > VERSION)
        {
            throw new SettingsFileException("This settings file was saved by a newer version of Chronokeep. Update Chronokeep to load it.");
        }
        if (file is not { Salt.Length: SALT_SIZE, Nonce.Length: NONCE_SIZE, Tag.Length: TAG_SIZE, Data: not null, Iterations: > 0 and <= MAX_ITERATIONS })
        {
            throw new SettingsFileException("This settings file is damaged.");
        }
        return file;
    }

    /// <summary>
    /// Replaces the settings with the ones from a file, and adds its API connections. The ones there already are kept, since
    /// events can be using them. Settings this version doesn't have, or with values it can't use, are left as they are.
    /// </summary>
    /// <returns>How many API connections were added, and whether the export folder is one this computer doesn't have.</returns>
    internal static (int ApisAdded, bool FolderMissing) Apply(IdbInterface database, Contents contents)
    {
        bool folderMissing = false;
        foreach ((string name, string value) in contents.Settings)
        {
            if (value == null || !Saved.TryGetValue(name, out Func<string, bool>? usable)) continue;
            if (usable(value)) database.SetAppSetting(name, value);
            else if (name == Constants.Settings.DEFAULT_EXPORT_DIR) folderMissing = true;
        }
        HashSet<(string, string)> known = [.. database.GetAllApi().Select(x => (x.Url, x.AuthToken))];
        int added = 0;
        foreach (Connection api in contents.Apis)
        {
            if (api is not { Type: not null, Url: not null, AuthToken: not null } || !Constants.ApiConstants.API_TYPE_NAMES.ContainsKey(api.Type)) continue;
            if (!known.Add((api.Url, api.AuthToken))) continue;
            database.AddApi(new ApiObject(0, api.Type, api.Url, api.Nickname ?? "", api.AuthToken, api.WebUrl ?? ""));
            added++;
        }
        return (added, folderMissing);
    }

    private static byte[] Key(string password, byte[] salt, int iterations) =>
        // The same characters can be typed more than one way, depending on the computer.
        Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(password.Normalize()), salt, iterations, HashAlgorithmName.SHA256, KEY_SIZE);

    private static bool OnOrOff(string value) => value is Constants.Settings.SETTING_TRUE or Constants.Settings.SETTING_FALSE;

    private static bool Between(string value, int low, int high) =>
        int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int number) && number >= low && number <= high;

    private static bool IsNumber(string value) =>
        double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double number) && double.IsFinite(number);

    // The folder is kept as a path or as a file address, depending on how it was picked.
    private static bool FolderExists(string value) =>
        Directory.Exists(Uri.TryCreate(value, UriKind.Absolute, out Uri? address) && address.IsFile ? address.LocalPath : value);
}
