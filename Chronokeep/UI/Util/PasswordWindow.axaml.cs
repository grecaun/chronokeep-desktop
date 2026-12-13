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

using Avalonia.Controls;
using Chronokeep.Helpers;
using Chronokeep.IO;
using System;
using System.Threading.Tasks;

namespace Chronokeep.UI.Util;

/// <summary>Asks for the password of a settings file, twice when it's a new one.</summary>
public partial class PasswordWindow : ChronokeepWindow
{
    private readonly bool isNew;
    private readonly Func<string, Task<string?>> use;

    /// <param name="use">Uses the password, and returns what's wrong, or null when it worked and the window can close.</param>
    public PasswordWindow(string title, string message, string button, bool isNew, Func<string, Task<string?>> use)
    {
        InitializeComponent();
        Title = title;
        ChronokeepInitialize();
        this.isNew = isNew;
        this.use = use;
        Message.Text = message;
        OkButton.Content = button;
        RepeatPanel.IsVisible = isNew;
        OkButton.Click += (_, _) => Submit();
        CancelButton.Click += (_, _) => Close();
        Opened += (_, _) => PasswordBox.Focus();
    }

    private async void Submit()
    {
        string password = PasswordBox.Text ?? "";
        if (isNew && password.Length < SettingsFile.MIN_PASSWORD_LENGTH)
        {
            ShowError($"Use at least {SettingsFile.MIN_PASSWORD_LENGTH} characters.");
            return;
        }
        if (isNew && password != (RepeatBox.Text ?? ""))
        {
            ShowError("The passwords aren't the same.");
            return;
        }
        OkButton.IsEnabled = false;
        string? error;
        try
        {
            error = await use(password);
        }
        catch (Exception e)
        {
            Log.E("UI.Util.PasswordWindow", $"Unable to use the password. {e.Message}");
            error = "Something went wrong. Nothing was changed.";
        }
        OkButton.IsEnabled = true;
        if (error == null) Close();
        else ShowError(error);
    }

    private void ShowError(string error)
    {
        ErrorText.Text = error;
        ErrorText.IsVisible = true;
        PasswordBox.Focus();
        PasswordBox.SelectAll();
    }

    protected override Border? TitleBar() => ChronokeepToolBar;
}
