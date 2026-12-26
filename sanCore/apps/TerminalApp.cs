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
        private const int Columns = 80;
        private const int Rows = 24;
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

        public void Write(string text, ConsoleColor color)
        {
            int start = 0;
            for (int i = 0; i <= text.Length; i++)
            {
                bool end = i == text.Length;
                bool newLine = !end && text[i] == '\n';
                bool full = column + i - start == Columns;
                if (!end && !newLine && !full)
                {
                    continue;
                }

                if (i > start)
                {
                    lines[lines.Count - 1].Add(new Run(text.Substring(start, i - start), color));
                    column += i - start;
                }

                start = i;
                if (newLine || (full && !end))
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

            // The line being typed always sits below the last line of output
            string typed = Command.Prompt + input + "_";
            int typedRows = (typed.Length + Columns - 1) / Columns;
            int total = lines.Count - (column == 0 ? 1 : 0) + typedRows;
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
                    continue;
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
