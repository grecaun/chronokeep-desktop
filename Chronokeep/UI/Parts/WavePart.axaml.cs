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
using Avalonia.Input;
using Avalonia.Interactivity;
using Chronokeep.Helpers;
using System;

namespace Chronokeep.UI.Parts;

public partial class WavePart : UserControl
{
    private int Wave { get; set; }
    private string WaveStr => $"{Wave}";
    private bool PlusWave { get; set; }

    private const string TimeFormat = "{0:D2}:{1:D2}:{2:D2}.{3:D3}";

    public WavePart(int num, long startSeconds, int startMilliseconds)
    {
        InitializeComponent();
        Wave = num;
        // An offset under a second can be negative with zero seconds.
        PlusWave = startSeconds >= 0 && startMilliseconds >= 0;
        PlusIcon.IsVisible = PlusWave;
        MinusIcon.IsVisible = !PlusWave;
        startSeconds = Math.Abs(startSeconds);
        startMilliseconds = Math.Abs(startMilliseconds);
        StartOffset.Text = string.Format(TimeFormat, startSeconds / 3600,
            (startSeconds % 3600) / 60, startSeconds % 60,
            startMilliseconds);
        WaveName.Text = WaveStr;
    }

    public void SetTime(long seconds, int milliseconds)
    {
        seconds = Math.Abs(seconds);
        milliseconds = Math.Abs(milliseconds);
        if (milliseconds >= 1000)
        {
            milliseconds -= 1000;
            seconds += 1;
        }
        StartOffset.Text = string.Format(TimeFormat, seconds / 3600,
            (seconds % 3600) / 60, seconds % 60,
            milliseconds);
    }

    public int GetWave()
    {
        return Wave;
    }

    public (int, long, int) GetValues()
    {
        string[] firstParts = StartOffset.Text!.Replace('_', '0').Split(':');
        string[] secondParts = firstParts[2].Split('.');
        try
        {
            int hours = Convert.ToInt32(firstParts[0]),
                minutes = Convert.ToInt32(firstParts[1]),
                seconds = Convert.ToInt32(secondParts[0]),
                milliseconds = Convert.ToInt32(secondParts[1]);
            seconds = (hours * 3600) + (minutes * 60) + seconds;
            if (PlusWave) return (Wave, seconds, milliseconds);
            Log.D("UI.Timing.WaveWindow", "Negative wave, setting values to match.");
            seconds *= -1;
            milliseconds *= -1;
            return (Wave, seconds, milliseconds);
        }
        catch
        {
            Log.D("UI.Timing.WaveWindow", "Error evaluating values.");
        }
        return (Wave, 0, 0);
    }

    private void SelectAll(object sender, FocusChangedEventArgs e)
    {
        TextBox src = (TextBox)e.Source!;
        src.SelectAll();
    }

    private void SwapWaveType_Click(object sender, RoutedEventArgs e)
    {
        Log.D("UI.Timing.WaveWindow", $"Plus/Minus sign clicked. WaveType is: {(PlusWave ? "+" : "-")}");
        PlusWave = !PlusWave;
        PlusIcon.IsVisible = PlusWave;
        MinusIcon.IsVisible = !PlusWave;
    }
}
