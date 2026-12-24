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
using Chronokeep.Interfaces.UI;
using Chronokeep.Objects;
using Chronokeep.UI.Parts;
using System.Collections.Generic;

namespace Chronokeep.UI.Participants;

public partial class ParticipantConflicts : ChronokeepWindow
{
    private readonly IMainWindow window;

    private ParticipantConflicts(IMainWindow window, IdbInterface database, List<Participant> participants)
    {
        InitializeComponent();
        ChronokeepInitialize();
        ParticipantsList.Attach<Participant>(new ListColumns(database, Constants.Settings.CONFLICTS_COLUMNS,
        [
            new ListColumn<Participant>("Bib", "Bib", "Bib", 45, p => p.Bib),
            new ListColumn<Participant>("Distance", "Distance", "Distance", 125, p => p.Distance),
            new ListColumn<Participant>("First", "First", "First Name", 100, p => p.FirstName),
            new ListColumn<Participant>("Last", "Last", "Last Name", 175, p => p.LastName),
            new ListColumn<Participant>("Gender", "Gender", "Gender", 75, p => p.Gender),
            new ListColumn<Participant>("Birthday", "Birthday", "Birthday", 100, p => p.Birthdate),
            new ListColumn<Participant>("Phone", "Phone", "Phone", 120, p => p.Phone),
            new ListColumn<Participant>("Mobile", "Mobile", "Mobile", 120, p => p.Mobile),
            new ListColumn<Participant>("EcName", "EC Name", "Emergency Contact Name", 150, p => p.EcName),
            new ListColumn<Participant>("EcPhone", "EC Phone", "Emergency Contact Phone", 150, p => p.EcPhone),
            new ListColumn<Participant>("Email", "Email", "Email", 200, p => p.Email),
            new ListColumn<Participant>("Street", "Street", "Street", 175, p => p.Street),
            new ListColumn<Participant>("Apt", "Apt", "Apartment", 50, p => p.Street2),
            new ListColumn<Participant>("City", "City", "City", 120, p => p.City),
            new ListColumn<Participant>("State", "State", "State", 50, p => p.State),
            new ListColumn<Participant>("Zip", "Zip", "Zip", 70, p => p.Zip),
            new ListColumn<Participant>("Country", "Country", "Country", 60, p => p.Country),
        ]));
        this.window = window;

        ParticipantsList.ItemsSource = participants;
        CanResize = true;
    }

    public static ParticipantConflicts NewWindow(IMainWindow window, IdbInterface database, List<Participant> participants)
    {
        return new ParticipantConflicts(window, database, participants);
    }

    private void Window_Closing(object? sender, WindowClosingEventArgs e)
    {
        window.WindowFinalize();
    }

    protected override Border? TitleBar()
    {
        return ChronokeepToolBar;
    }
}
