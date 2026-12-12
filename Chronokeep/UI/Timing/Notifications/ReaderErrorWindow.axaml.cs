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
using Avalonia.Threading;
using Chronokeep.Helpers;
using Chronokeep.Interfaces.UI;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using static Chronokeep.Helpers.Globals;

namespace Chronokeep.UI.Timing.Notifications;

/// <summary>
/// The one box important reader messages pop up in. Messages that come in while it's open are added to it.
/// </summary>
/// <remarks>
/// It's never shown as a dialog. Dialogs opened over the same window at the same moment, as when several readers
/// disconnect together, take the focus from each other endlessly on macOS and make the computer unusable.
/// </remarks>
public partial class ReaderErrorWindow : ChronokeepWindow
{
    /// <summary>A message added this soon before the box was closed may not have been seen, so it's shown again.</summary>
    internal static TimeSpan TimeToNotice = TimeSpan.FromSeconds(1);

    private static ReaderErrorWindow? current;

    private readonly ObservableCollection<ReaderMessage> messages;
    private readonly Dictionary<ReaderMessage, DateTime> addedWhileOpen = [];

    private ReaderErrorWindow(List<ReaderMessage> toShow)
    {
        InitializeComponent();
        ChronokeepInitialize();
        messages = new ObservableCollection<ReaderMessage>(toShow);
        MessageList.ItemsSource = messages;
    }

    /// <summary>
    /// Shows every important message that hasn't been seen yet. Call on the UI thread.
    /// Messages stay unseen if there's no window to show them over.
    /// </summary>
    public static void ShowUnseen()
    {
        List<ReaderMessage> unseen = [.. GetReaderMessages().Where(message => message is { ShouldPopUp: true, Notified: false })];
        if (unseen.Count == 0) return;
        unseen.Sort();
        try
        {
            if (current is { IsVisible: true } && current.Owner == MainWindow.MWindow)
            {
                current.Add(unseen);
            }
            else
            {
                ReaderErrorWindow window = new(unseen);
                window.Closed += (_, _) =>
                {
                    if (current == window) current = null;
                };
                window.Show(MainWindow.MWindow!);
                current = window;
            }
            SetNotified(unseen, true);
        }
        catch (Exception e)
        {
            Log.E("UI.Timing.Notifications.ReaderErrorWindow", $"Unable to show reader messages. {e.Message}");
        }
    }

    private void Add(List<ReaderMessage> toAdd)
    {
        foreach (ReaderMessage message in toAdd)
        {
            messages.Add(message);
            addedWhileOpen[message] = DateTime.UtcNow;
        }
        // Keep the newest in view, once it's been laid out.
        Dispatcher.UIThread.Post(MessageScroll.ScrollToEnd, DispatcherPriority.Background);
    }

    private static void SetNotified(List<ReaderMessage> toUpdate, bool notified)
    {
        foreach (ReaderMessage message in toUpdate)
        {
            message.Notified = notified;
        }
        UpdateReaderMessages(toUpdate);
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        base.OnClosing(e);
        // Only when the user closes the box, not when Chronokeep is closing.
        if (e.Cancel || e.CloseReason != WindowCloseReason.WindowClosing) return;
        DateTime cutoff = DateTime.UtcNow - TimeToNotice;
        List<ReaderMessage> missed = [.. addedWhileOpen.Where(added => added.Value > cutoff).Select(added => added.Key)];
        if (missed.Count == 0) return;
        SetNotified(missed, false);
        Dispatcher.UIThread.Post(ShowUnseen);
    }

    private void DoneButton_Click(object? sender, RoutedEventArgs e)
    {
        Close();
    }

    private void AllMessagesButton_Click(object? sender, RoutedEventArgs e)
    {
        if (MainWindow.MWindow is IMainWindow mainWindow)
        {
            // The list has every message in it, so none of them need to be shown again.
            addedWhileOpen.Clear();
            ReaderNotificationWindow list = ReaderNotificationWindow.NewWindow(mainWindow);
            mainWindow.AddWindow(list);
            list.Show();
        }
        Close();
    }

    protected override Border? TitleBar()
    {
        return ChronokeepToolBar;
    }
}
