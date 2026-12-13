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
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Rendering.Composition;
using Avalonia.Rendering.Composition.Animations;
using Chronokeep.Helpers;
using System;
using System.Threading.Tasks;

namespace Chronokeep.UI
{
    /// <summary>
    /// The logo with a gap going around its stopwatch, and nothing behind it, shown while the program starts. Once it's on screen it runs the load it was
    /// given, shows the window that load produced (the main window, or a message if starting failed)
    /// and closes itself.
    /// </summary>
    public partial class LoadingWindow : Window
    {
        private readonly Func<Task<Window>>? load;
        private readonly Action<Window>? becomeMain;
        private bool started;

        /// <summary>The window the load produced, once it has been shown.</summary>
        internal Window? Next { get; private set; }

        public LoadingWindow()
        {
            InitializeComponent();
            Opened += (_, _) => StartSpinning();
        }

        /// <param name="load">Builds the window to show next. Runs once this window has opened.</param>
        /// <param name="becomeMain">Called with that window just before it's shown, so the program can treat it as its main window.</param>
        internal LoadingWindow(Func<Task<Window>> load, Action<Window>? becomeMain = null) : this()
        {
            this.load = load;
            this.becomeMain = becomeMain;
            Opened += async (_, _) => await Finish();
        }

        /// <summary>
        /// Sends the hole around the stopwatch's ring once a second. The renderer runs this, not the UI thread, so it
        /// keeps going while the UI thread is busy making the main window.
        /// </summary>
        private void StartSpinning()
        {
            Turn(Spinner, 1);
            Turn(SpinnerColors, -1);
        }

        private static void Turn(Control control, int direction)
        {
            if (ElementComposition.GetElementVisual(control) is not { } visual) return;
            visual.CenterPoint = new Vector3D(control.Width / 2, control.Height / 2, 0);
            ScalarKeyFrameAnimation turn = visual.Compositor.CreateScalarKeyFrameAnimation();
            turn.InsertKeyFrame(0, 0, new LinearEasing());
            turn.InsertKeyFrame(1, (float)(direction * 2 * Math.PI), new LinearEasing());
            turn.Duration = TimeSpan.FromSeconds(1);
            turn.IterationBehavior = AnimationIterationBehavior.Forever;
            visual.StartAnimation("RotationAngle", turn);
        }

        private async Task Finish()
        {
            if (started || load == null) return;
            started = true;
            Window next;
            try
            {
                next = await load();
            }
            catch (Exception ex)
            {
                // The load is meant to turn its own failures into a message; this is the last resort.
                Log.E("UI.LoadingWindow", $"Error loading the program. {ex}");
                Close();
                throw;
            }
            Next = next;
            becomeMain?.Invoke(next);
            next.Show();
            Close();
        }
    }
}
