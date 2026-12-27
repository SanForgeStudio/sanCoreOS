/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System;
using System.Collections.Generic;
using System.Drawing;
using Cosmos.Kernel.System.Graphics;
using Cosmos.Kernel.System.Input;
using sanCore.commands;
using sanCore.core;
using sanCore.gui;

namespace sanCore.apps
{
    /// <summary>The sanCore command line in a window, with the same commands as text mode.</summary>
    public sealed class TerminalApp : Window, ITermOutput
    {
        public const int Columns = 80;
        public const int Rows = 24;

        private const int Padding = 8;
        private const int MaxLines = 500;

        private readonly struct Run
        {
            public readonly string Text;
            public readonly ConsoleColor Color;

            public Run(string text, ConsoleColor color)
            {
                Text = text;
                Color = color;
            }
        }

        private static readonly int cellWidth = Theme.Mono.GetAdvance('M', Theme.MonoSize);
        private static readonly int cellHeight = Theme.Mono.GetLineHeight(Theme.MonoSize);

        private readonly List<List<Run>> lines = new List<List<Run>> { new List<Run>() };
        private int column;
        private int scrollBack;
        private string input = "";
        private int historyIndex;

        public TerminalApp() : base("Terminal", Columns * cellWidth + 2 * Padding, Rows * cellHeight + 2 * Padding)
        {
            Write("sanCore " + Kernel.Version + ". Type 'help' for commands.\n", ConsoleColor.Red);
            historyIndex = CommandHistory.Entries.Count;
        }

        /// <summary>An empty one, for a program that prints text.</summary>
        public TerminalApp(string title) : base(title, Columns * cellWidth + 2 * Padding, Rows * cellHeight + 2 * Padding)
        {
            historyIndex = CommandHistory.Entries.Count;
        }

        public void Write(string text, ConsoleColor color)
        {
            int start = 0;
            for (int i = 0; i <= text.Length; i++)
            {
                bool end = i == text.Length;
                bool newLine = !end && text[i] == '\n';
                bool goesBack = !end && text[i] is '\r' or '\b';
                bool full = column + i - start == Columns;
                if (!end && !newLine && !goesBack && !full)
                {
                    continue;
                }

                if (i > start)
                {
                    Put(new Run(text.Substring(start, i - start), color));
                }

                start = i;
                if (goesBack)
                {
                    // Programs do this to show progress: they write over what was there
                    column = text[i] == '\r' ? 0 : Math.Max(0, column - 1);
                    start++;
                }
                else if (newLine || (full && !end))
                {
                    lines.Add(new List<Run>());
                    column = 0;
                }

                if (newLine)
                {
                    start++;
                }
            }

            if (lines.Count > MaxLines)
            {
                lines.RemoveRange(0, lines.Count - MaxLines);
            }

            NeedsRedraw = true;
        }

        /// <summary>Puts text at the current place in the last line, over what is there already.</summary>
        private void Put(Run added)
        {
            List<Run> line = lines[lines.Count - 1], result = new List<Run>();
            int end = column + added.Text.Length, place = 0;
            foreach (Run run in line)
            {
                if (place < column)
                {
                    result.Add(new Run(run.Text.Substring(0, Math.Min(run.Text.Length, column - place)), run.Color));
                }

                place += run.Text.Length;
            }

            result.Add(added);
            place = 0;
            foreach (Run run in line)
            {
                if (place + run.Text.Length > end)
                {
                    result.Add(new Run(run.Text.Substring(Math.Max(0, end - place)), run.Color));
                }

                place += run.Text.Length;
            }

            lines[lines.Count - 1] = result;
            column = end;
        }

        public void Clear()
        {
            lines.Clear();
            lines.Add(new List<Run>());
            column = 0;
            NeedsRedraw = true;
        }

        public override bool AllowClose()
        {
            ProgramCommands.StopIn(this);
            SecurityCommands.StopIn(this);
            AssistantCommands.StopIn(this);
            return true;
        }

        public override void Scrolled(int amount)
        {
            scrollBack = Math.Clamp(scrollBack - amount * 3, 0, Math.Max(0, lines.Count + 1 - Rows));
            NeedsRedraw = true;
        }

        public override void KeyPressed(KeyEvent key)
        {
            NeedsRedraw = true;
            if (ProgramCommands.IsStopKey(key))
            {
                ProgramCommands.StopIn(this);
                SecurityCommands.StopIn(this);
                AssistantCommands.StopIn(this);
                return;
            }

            if (ProgramCommands.IsEndKey(key))
            {
                WindowsRun.Type(this, null);
                return;
            }

            switch (key.Key)
            {
                case Key.PageUp:
                    Scrolled(-Rows / 3);
                    return;
                case Key.PageDown:
                    Scrolled(Rows / 3);
                    return;
                case Key.Enter:
                case Key.NumEnter:
                    Submit();
                    break;
                case Key.Backspace:
                    if (input.Length > 0)
                    {
                        input = input.Substring(0, input.Length - 1);
                    }

                    break;
                case Key.UpArrow:
                    Recall(-1);
                    break;
                case Key.DownArrow:
                    Recall(1);
                    break;
                default:
                    if (key.KeyChar >= ' ')
                    {
                        input += key.KeyChar;
                    }

                    break;
            }

            scrollBack = 0;
        }

        protected override void Draw(Canvas canvas)
        {
            canvas.Clear(Theme.Background);

            // The line being typed sits below the last line of output, or right after it when a Windows program asks something
            bool isInProgram = WindowsRun.IsRunningIn(this);
            string typed = (isInProgram ? new string(' ', column) : Command.Prompt) + input + "_";
            int typedRows = (typed.Length + Columns - 1) / Columns;
            int total = lines.Count - (isInProgram || lines[lines.Count - 1].Count == 0 ? 1 : 0) + typedRows;
            int first = Math.Max(0, total - Rows - scrollBack);

            for (int row = 0; row < Rows && first + row < total; row++)
            {
                int index = first + row;
                int y = Padding + row * cellHeight;
                int typedRow = index - (total - typedRows);
                if (typedRow >= 0)
                {
                    int start = typedRow * Columns;
                    string part = typed.Substring(start, Math.Min(Columns, typed.Length - start));
                    canvas.DrawString(part, Theme.Mono, Theme.MonoSize, Theme.Text, Padding, y);
                    if (!isInProgram || typedRow > 0)
                    {
                        continue;
                    }
                }

                int x = Padding;
                foreach (Run run in lines[index])
                {
                    canvas.DrawString(run.Text, Theme.Mono, Theme.MonoSize, ToColor(run.Color), x, y);
                    x += run.Text.Length * cellWidth;
                }
            }
        }

        private void Submit()
        {
            string line = input;
            input = "";
            if (WindowsRun.IsRunningIn(this))
            {
                Write(line + "\n", ConsoleColor.Gray);
                WindowsRun.Type(this, line);
                return;
            }

            Write(Command.Prompt + line + "\n", ConsoleColor.DarkGray);

            Term.UseOutput(this);
            try
            {
                Command.Execute(line);
            }
            finally
            {
                Term.UseConsole();
            }

            historyIndex = CommandHistory.Entries.Count;
        }

        private void Recall(int direction)
        {
            IReadOnlyList<string> history = CommandHistory.Entries;
            historyIndex = Math.Clamp(historyIndex + direction, 0, history.Count);
            input = historyIndex < history.Count ? history[historyIndex] : "";
        }

        public static Color ToColor(ConsoleColor color) => color switch
        {
            ConsoleColor.Red or ConsoleColor.DarkRed => Color.FromArgb(240, 96, 100),
            ConsoleColor.Green or ConsoleColor.DarkGreen => Theme.Good,
            ConsoleColor.Yellow or ConsoleColor.DarkYellow => Color.FromArgb(236, 200, 96),
            ConsoleColor.Cyan or ConsoleColor.DarkCyan => Color.FromArgb(104, 208, 220),
            ConsoleColor.Magenta or ConsoleColor.DarkMagenta => Color.FromArgb(214, 130, 220),
            ConsoleColor.DarkGray => Theme.Muted,
            _ => Theme.Text,
        };
    }
}
