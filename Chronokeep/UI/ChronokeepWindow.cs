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

using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Chronokeep.UI.UhfRfidReader;

namespace Chronokeep.UI;

public class ChronokeepWindow : Window
{
    // What Enter was last pressed on in this window.
    private object? enterPressedOn;

    protected virtual void Maximize() {}
    protected virtual void SetMaximizeIcon() {}
    protected virtual void SetPlatform() {}
    protected virtual Border? TitleBar() { return null; }

    internal void ChronokeepInitialize()
    {
        AddHandler(KeyDownEvent, (_, e) => enterPressedOn = Key.Enter == e.Key ? e.Source : null, RoutingStrategies.Tunnel, true);
        if (!App.IsWindows)
        {
            Title = "";
            WindowDecorations = WindowDecorations.Full;
            ExtendClientAreaToDecorationsHint = false;
            TitleBar()?.Height = 0;
            TitleBar()?.IsVisible = false;
        }
        else
        {
            WindowDecorations = WindowDecorations.BorderOnly;
            ExtendClientAreaToDecorationsHint = true;
            TitleBar()?.Height = 32;
            TitleBar()?.IsVisible = true;
        }
        if (this is MainWindow or MinWindow or ChipReaderWindow) return;
        // Follows the theme, which can change while the window's open.
        this[!BackgroundProperty] = new DynamicResourceExtension("PrimaryBackground");
        CanResize = false;
        Topmost = true;
    }
    
    /// <summary>
    /// Whether Enter was pressed and let go on the same control. Pressing it on a button or a message can move to another
    /// control before it's let go, which shouldn't count as pressing it there too.
    /// </summary>
    protected bool EnterReleased(KeyEventArgs e)
    {
        if (Key.Enter != e.Key) return false;
        bool output = enterPressedOn != null && ReferenceEquals(enterPressedOn, e.Source);
        enterPressedOn = null;
        return output;
    }

    internal void OnMinimize(object? sender, RoutedEventArgs e)
    {
        WindowState = WindowState.Minimized;
    }

    internal void OnMaximize(object? sender, RoutedEventArgs e)
    {
        Maximize();
    }

    internal void OnClose(object? sender, RoutedEventArgs e)
    {
        Close();
    }

    internal void Window_PropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        SetMaximizeIcon();
    }
    
    internal void OnTitleBarPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            BeginMoveDrag(e);
        }
    }

    internal void OnTitleBarDoubleTapped(object? sender, TappedEventArgs e)
    {
        Maximize();
    }
}
