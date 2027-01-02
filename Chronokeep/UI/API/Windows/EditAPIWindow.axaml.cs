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
using Chronokeep.Database;
using Chronokeep.Helpers;
using Chronokeep.Interfaces.UI;
using Chronokeep.Objects;

namespace Chronokeep.UI.API.Windows;

public partial class EditApiWindow : ChronokeepWindow
{
    private readonly IMainWindow? window;

    // Variables relating to information we're collecting.
    private readonly ApiObject? api;
    private readonly string? slug, year, timeZone;

    private EditApiWindow(IMainWindow window, IdbInterface database)
    {
        InitializeComponent();
        ChronokeepInitialize();
        this.window = window;
        Event? theEvent1 = database.GetCurrentEvent();
        // Get API to upload.
        if (theEvent1 == null || theEvent1.Identifier < 1 || theEvent1.ApiId < 0 || theEvent1.ApiEventId.Length < 1)
        {
            Log.E("UI.API.APIWindow", "event not found or no apis set up");
            EditApiFrame.Content = new Pages.EditApiErrorPage(this, true);
            return;
        }
        api = database.GetApi(theEvent1.ApiId);
        string[] eventIds = theEvent1.ApiEventId.Split(',');
        if (eventIds.Length != 2)
        {
            return;
        }
        slug = eventIds[0];
        year = eventIds[1];
        timeZone = theEvent1.TimeZone;
        EditApiFrame.Content = new Pages.EditApiPage1(this, database);
    }

    public void NetworkUpdateResults()
    {
        window?.NetworkUpdateResults();
    }

    public static EditApiWindow NewWindow(IMainWindow window, IdbInterface database)
    {
        return new EditApiWindow(window, database);
    }

    public void GotoEditEvent()
    {
        EditApiFrame.Content = new Pages.EditEventPage(this, api!, slug!);
    }

    public void GotoEditYear()
    {
        EditApiFrame.Content = new Pages.EditYearPage(this, api!, slug!, year!, timeZone!);
    }

    private void Window_Closing(object? sender, WindowClosingEventArgs e)
    {
        window?.WindowFinalize();
    }

    protected override Border? TitleBar()
    {
        return ChronokeepToolBar;
    }
}
