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
using Avalonia.Input.Platform;
using Chronokeep.Agents;
using Chronokeep.Helpers;
using System;

namespace Chronokeep.UI.Util;

/// <summary>Shows how to connect an AI agent to this copy of the program, so people can read what they're about to run.</summary>
public partial class AgentSetupWindow : ChronokeepWindow
{
    public AgentSetupWindow()
    {
        InitializeComponent();
        ChronokeepInitialize();
        ClaudeCommand.Text = AgentServer.SetupCommand();
        OtherConfig.Text = AgentServer.SetupConfig();
        CopyClaude.Click += (_, _) => Copy(ClaudeCommand, CopyClaude);
        CopyOther.Click += (_, _) => Copy(OtherConfig, CopyOther);
        HelpButton.Click += (_, _) => HelpPages.OpenPage(HelpPages.Agents);
        DoneButton.Click += (_, _) => Close();
    }

    private async void Copy(TextBox box, Button button)
    {
        try
        {
            if (Clipboard is not { } clipboard) return;
            await clipboard.SetTextAsync(box.Text);
            // Only the last one copied is on the clipboard.
            CopyClaude.Content = CopyOther.Content = "Copy";
            button.Content = "Copied";
        }
        catch (Exception e)
        {
            Log.E("UI.Util.AgentSetupWindow", $"Unable to copy. {e.Message}");
        }
    }

    protected override Border? TitleBar() => ChronokeepToolBar;
}
