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
using Chronokeep.Database;
using Chronokeep.Interfaces.UI;
using Chronokeep.IO.HtmlTemplates;
using System.Globalization;

namespace Chronokeep.UI.Util;

/// <summary>
/// The margins and size of the printable certificates the web server shows.
/// </summary>
public partial class PrintSettingsWindow : ChronokeepWindow
{
    private readonly IdbInterface? database;
    private readonly IMainWindow? mWindow;

    public PrintSettingsWindow() : this(null, null)
    {
    }

    internal PrintSettingsWindow(IdbInterface? database, IMainWindow? mWindow)
    {
        InitializeComponent();
        ChronokeepInitialize();
        this.database = database;
        this.mWindow = mWindow;
        TopMarginBox.Text = HtmlPrintableTemplate.TopMargin.ToString();
        LeftMarginBox.Text = HtmlPrintableTemplate.LeftMargin.ToString();
        ScalingBox.Text = HtmlPrintableTemplate.Scale.ToString();
    }

    /// <summary>
    /// Loads the saved margins and size. Settings that were never saved keep the defaults.
    /// </summary>
    internal static void LoadSettings(IdbInterface database)
    {
        if (int.TryParse(database.GetAppSetting(Constants.Settings.CERTIFICATE_TOP_MARGIN)?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int topMargin) && topMargin >= 0)
        {
            HtmlPrintableTemplate.TopMargin = topMargin;
        }
        if (int.TryParse(database.GetAppSetting(Constants.Settings.CERTIFICATE_LEFT_MARGIN)?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int leftMargin) && leftMargin >= 0)
        {
            HtmlPrintableTemplate.LeftMargin = leftMargin;
        }
        if (double.TryParse(database.GetAppSetting(Constants.Settings.CERTIFICATE_SCALE)?.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double scale) && scale > 0)
        {
            HtmlPrintableTemplate.Scale = scale;
        }
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        // Margins can't be negative and the page must have a size, so other values are ignored.
        if (int.TryParse(TopMarginBox.Text, out int topMargin) && topMargin >= 0)
        {
            HtmlPrintableTemplate.TopMargin = topMargin;
        }
        if (int.TryParse(LeftMarginBox.Text, out int leftMargin) && leftMargin >= 0)
        {
            HtmlPrintableTemplate.LeftMargin = leftMargin;
        }
        if (double.TryParse(ScalingBox.Text, out double scaling) && scaling > 0)
        {
            HtmlPrintableTemplate.Scale = scaling;
        }
        // Keep them for next time, written the same way on every computer.
        database?.SetAppSetting(Constants.Settings.CERTIFICATE_TOP_MARGIN, HtmlPrintableTemplate.TopMargin.ToString(CultureInfo.InvariantCulture));
        database?.SetAppSetting(Constants.Settings.CERTIFICATE_LEFT_MARGIN, HtmlPrintableTemplate.LeftMargin.ToString(CultureInfo.InvariantCulture));
        database?.SetAppSetting(Constants.Settings.CERTIFICATE_SCALE, HtmlPrintableTemplate.Scale.ToString(CultureInfo.InvariantCulture));
        // The web server keeps certificates it has already made, so have it make them again.
        mWindow?.NetworkUpdateResults();
    }

    private void Close_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }

    protected override Border? TitleBar()
    {
        return ChronokeepToolBar;
    }
}
