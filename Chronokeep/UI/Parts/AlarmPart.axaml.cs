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
using Avalonia.Interactivity;
using Chronokeep.Helpers;
using Chronokeep.Objects;
using Chronokeep.UI.MainPages.Timing;

namespace Chronokeep.UI.Parts;

public partial class AlarmPart : UserControl
{
    private readonly AlarmsPage page;
    private bool wasEnabled;

    /// <summary>The alarm as it was last saved. Edits aren't made to it until they're saved.</summary>
    public Alarm Saved { get; private set; }

    public AlarmPart(AlarmsPage page, Alarm alarm)
    {
        InitializeComponent();
        this.page = page;
        Saved = alarm;
        wasEnabled = alarm.Enabled;
        BibBox.Text = alarm.Bib;
        ChipBox.Text = alarm.Chip;
        EnabledBox.IsChecked = alarm.Enabled;
        AlarmSoundBox.SelectedIndex = alarm.AlarmSound;
    }

    /// <summary>A new alarm with what's in the boxes now.</summary>
    public Alarm GetUpdatedAlarm()
    {
        string bib = BibBox.Text?.Trim() ?? "";
        string chip = bib.Length > 0 ? "" : ChipBox.Text?.Trim() ?? "";
        return new Alarm(Saved.Identifier, bib, chip, EnabledBox.IsChecked == true, AlarmSoundBox.SelectedIndex);
    }

    /// <summary>Uses the alarm that was just saved from this row.</summary>
    public void SetSaved(Alarm alarm)
    {
        Saved = alarm;
        wasEnabled = alarm.Enabled;
    }

    /// <summary>Turns the row off if its alarm went off, keeping anything else that's been changed in it.</summary>
    public void UpdateEnabled()
    {
        if (wasEnabled == Saved.Enabled) return;
        wasEnabled = Saved.Enabled;
        Alarm updated = GetUpdatedAlarm();
        // A row changed to another bib or chip is a different alarm, which hasn't gone off.
        if (updated.Bib == Saved.Bib && updated.Chip == Saved.Chip)
        {
            EnabledBox.IsChecked = Saved.Enabled;
        }
    }

    private void Remove_Click(object? sender, RoutedEventArgs e)
    {
        Log.D("UI.Timing.AlarmsPage", "Removing alarm.");
        page.RemoveAlarm(this);
    }
}
