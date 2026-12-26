/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System;
using System.Collections.Generic;
using System.Drawing;
using Cosmos.Kernel.System.Graphics;
using sanCore.gui;
using sanCore.lang;

namespace sanCore.apps
{
    /// <summary>
    /// The console of a program started from My apps. Its window opens at the
    /// first print or question, so programs with their own window never show it.
    /// </summary>
    public sealed class ProgramConsole : IProgramConsole
    {
        private readonly string title;
        private ConsoleWindow window;

        private ProgramConsole(string title)
        {
            this.title = title;
        }

        public static void Start(string name, string source, string folder)
        {
            ProgramConsole console = new ProgramConsole(name);
            Programs.Start(source, folder, console);
        }

        public void Print(string text) => Window().Print(text, Theme.Text);

        public void Ask(string prompt, Action<string> answer) => Window().Ask(prompt, answer);

        public void Ended(ScriptError error)
        {
            if (error != null)
            {
                Window().End(CodeApp.Describe(error), CodeApp.ErrorColor);
            }
            else
            {
                window?.End("Program ended.", Theme.Muted);
            }
        }

        private ConsoleWindow Window()
        {
            if (window == null)
            {
                window = new ConsoleWindow(title, () => Programs.Stop(program => program.Console == this));
                Desktop.Current.Open(window);
            }

            return window;
        }
    }

    public sealed class ConsoleWindow : Window
    {
        private const int PaneWidth = 640;
        private const int PaneHeight = 360;
        private const int FieldHeight = 44;

        private readonly OutputPane output = new OutputPane(new Rectangle(0, 0, PaneWidth, PaneHeight));
        private readonly TextField answerField;
        private readonly Action onClose;

        public ConsoleWindow(string title, Action onClose) : base(title, PaneWidth, PaneHeight + FieldHeight)
        {
            this.onClose = onClose;
            answerField = new TextField { Hidden = true, Area = new Rectangle(8, PaneHeight + 7, PaneWidth - 16, FieldHeight - 14) };
            Fields.Add(answerField);
        }

        public void Print(string text, Color color)
        {
            output.Add(text, color);
            NeedsRedraw = true;
        }

        public void Ask(string prompt, Action<string> answer)
        {
            if (prompt != "")
            {
                Print(prompt, Theme.Text);
            }

            AskIn(answerField, line =>
            {
                Print("> " + line, Theme.Muted);
                answer(line);
            });
        }

        public void End(string message, Color color)
        {
            Print(message, color);
            answerField.Hidden = true;
            Typing = null;
        }

        public override bool AllowClose()
        {
            onClose();
            return true;
        }

        public override void Scrolled(int amount)
        {
            output.Scrolled(amount);
            NeedsRedraw = true;
        }

        protected override void Draw(Canvas canvas)
        {
            canvas.Clear(Theme.Panel);
            output.Draw(canvas);
        }
    }
}
