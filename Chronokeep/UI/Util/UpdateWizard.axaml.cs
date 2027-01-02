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
using Chronokeep.UI.Parts;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace Chronokeep.UI.Util;

/// <summary>
/// Asks the user what has to be known before a database can be updated, one question at a time. The answers are saved in the
/// questions. Nothing is changed by closing it.
/// </summary>
public partial class UpdateWizard : ChronokeepWindow
{
    private readonly List<Control> parts = [];
    private readonly List<UpdateQuestion> questions;
    private int current;

    internal bool Answered { get; private set; }

    /// <param name="note">What happens when it's finished, or blank.</param>
    internal UpdateWizard(List<UpdateQuestion> questions, string note)
    {
        InitializeComponent();
        ChronokeepInitialize();
        this.questions = questions;
        NoteBlock.Text = note;
        NoteBlock.IsVisible = note.Length > 0;
        foreach (UpdateQuestion question in questions)
        {
            parts.Add(question switch
            {
                TimeZoneQuestion zones => new TimeZoneQuestionPart(zones),
                _ => throw new NotImplementedException($"There's no part for {question.Title}."),
            });
        }
        BackButton.Click += (_, _) => ShowQuestion(current - 1);
        NextButton.Click += (_, _) => Next();
        ShowQuestion(0);
    }

    /// <summary>Asks about the program's own database, while it's starting.</summary>
    /// <returns>Whether everything was answered.</returns>
    internal static Task<bool> Ask(List<UpdateQuestion> questions)
    {
        TaskCompletionSource<bool> output = new();
        UpdateWizard wizard = new(questions, "The database is backed up first. Older versions of Chronokeep can't open it once it's been updated.");
        wizard.Closed += (_, _) => output.SetResult(wizard.Answered);
        wizard.Show();
        return output.Task;
    }

    private void ShowQuestion(int index)
    {
        current = index;
        TitleBlock.Text = questions[index].Title;
        ExplanationBlock.Text = questions[index].Explanation;
        QuestionHolder.Content = parts[index];
        BackButton.IsVisible = index > 0;
        NextButton.Content = index + 1 < questions.Count ? "Next" : "Update";
    }

    private void Next()
    {
        if (current + 1 < questions.Count)
        {
            ShowQuestion(current + 1);
            return;
        }
        Answered = true;
        Close();
    }

    protected override Border? TitleBar()
    {
        return ChronokeepToolBar;
    }
}
