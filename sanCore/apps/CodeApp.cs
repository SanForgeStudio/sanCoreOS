/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System;
using System.Drawing;
using System.IO;
using Cosmos.Kernel.System.Graphics;
using Cosmos.Kernel.System.Input;
using sanCore.core;
using sanCore.gui;
using sanCore.lang;

namespace sanCore.apps
{
    /// <summary>The place to write programs: an editor with a Run button and the program's output below it.</summary>
    public sealed class CodeApp : EditorWindow, IProgramConsole
    {
        public static readonly Color ErrorColor = Color.FromArgb(240, 96, 100);

        private const int LargestWidth = 940;
        private const int LargestHeight = 700;
        private const int ScreenMargin = 90; // taskbar, title bar and some air
        private const int OutputHeight = 170;
        private const int LabelHeight = 28;
        private const int FieldHeight = 38;
        private const string NewProgram = "# Press Run, or F5, to start your program\nprint(\"Hello!\")\n";

        private readonly OutputPane output;
        private readonly TextField answerField;
        private readonly Button runButton;
        private RunningProgram program;

        public CodeApp() : this(TextFile.New(NewProgram), "My program")
        {
        }

        private CodeApp(TextFile file, string newName)
            : base("Code", FitWidth, FitHeight, FitHeight - ToolbarHeight - LabelHeight - OutputHeight, file, FileTools.FreePath(ProgramLibrary.DefaultFolder, newName + ProgramLibrary.Extension), true)
        {
            output = new OutputPane(new Rectangle(0, Surface.Height - OutputHeight, Width, OutputHeight - FieldHeight));
            answerField = new TextField
            {
                Hidden = true,
                Area = new Rectangle(8, Surface.Height - FieldHeight + 4, Width - 16, FieldHeight - 8),
            };
            Fields.Add(answerField);
            runButton = AddToolbarButton("Run", RunOrStop, true);
            AddToolbarButton("Guide", () => Desktop.Current.Open(new NotepadApp(TextFile.New(ProgramLibrary.ReadGuide()), "Language guide.txt")));
        }

        private static int FitWidth => Math.Min(LargestWidth, Canvas.GetFullScreen().Width - 20);
        private static int FitHeight => Math.Min(LargestHeight, Canvas.GetFullScreen().Height - ScreenMargin);

        public static void OpenFile(string path) => Open(new ProgramEntry { Name = ProgramLibrary.NameOf(path), Path = path });

        /// <summary>Opens a program that is not saved yet.</summary>
        public static void OpenNew(string name, string source) => Desktop.Current.Open(new CodeApp(TextFile.New(source), name));

        /// <summary>Opens a program in a new window. An example opens as a new program, to change freely.</summary>
        public static void Open(ProgramEntry entry)
        {
            try
            {
                Desktop.Current.Open(new CodeApp(ProgramLibrary.Open(entry), entry.Name));
            }
            catch (Exception e)
            {
                Desktop.Current.ShowToast(e.Message);
            }
        }

        public static string Describe(ScriptError error)
            => error.Line > 0 ? $"Line {error.Line}: {error.Message}." : error.Message + ".";

        public override bool AllowClose()
        {
            if (!base.AllowClose())
            {
                return false;
            }

            program?.Stop();
            return true;
        }

        public override void KeyPressed(KeyEvent key)
        {
            if (key.Key == Key.F5)
            {
                RunOrStop();
            }
            else
            {
                base.KeyPressed(key);
            }
        }

        public override void Scrolled(int amount)
        {
            if (output.Contains(PointerX, PointerY))
            {
                output.Scrolled(amount);
                NeedsRedraw = true;
            }
            else
            {
                base.Scrolled(amount);
            }
        }

        public void Print(string text) => Show(text, Theme.Text);

        public void Ask(string prompt, Action<string> answer)
        {
            if (prompt != "")
            {
                Show(prompt, Theme.Text);
            }

            AskIn(answerField, line =>
            {
                Show("> " + line, Theme.Muted);
                answer(line);
            });
        }

        public void Ended(ScriptError error)
        {
            program = null;
            runButton.Label = "Run";
            if (Typing == answerField)
            {
                Typing = null;
            }

            answerField.Hidden = true;
            if (error == null)
            {
                Show("Program ended.", Theme.Muted);
                return;
            }

            Show(Describe(error), ErrorColor);
            if (error.Line > 0)
            {
                Editor.GoToLine(error.Line);
                Editor.ErrorLine = error.Line;
            }
        }

        protected override string CompletePath(string path)
            => path == "" || path.EndsWith('/') || ProgramLibrary.IsProgram(path) ? path : path + ProgramLibrary.Extension;

        protected override void BeforeSave(string path) => ProgramLibrary.PrepareFolder(path);

        protected override void AfterSave(string path)
        {
            ProgramLibrary.NoteSaved();
            bool lost = Volumes.Of(path)?.Partition == null;
            Desktop.Current.ShowToast(lost ? "Saved in memory only. It is gone after a restart." : "Saved " + path);
        }

        protected override void Draw(Canvas canvas)
        {
            base.Draw(canvas);
            Rectangle label = new Rectangle(0, Surface.Height - OutputHeight - LabelHeight, Width, LabelHeight);
            Theme.TextLeft(canvas, program != null ? "Output, running" : "Output", Theme.Sans, Theme.Small, Theme.Muted, 10, label);
            output.Draw(canvas);
        }

        private void RunOrStop()
        {
            NeedsRedraw = true;
            if (program != null)
            {
                program.Stop();
                return;
            }

            output.Clear();
            Editor.ErrorLine = 0;
            Typing = null;
            string path = PathField.Text.Trim();
            string folder = path.StartsWith('/') ? FileTools.Parent(path) : ProgramLibrary.DefaultFolder;
            program = Programs.Start(Editor.GetText("\n"), folder, this);
            runButton.Label = program != null ? "Stop" : "Run";
        }

        private void Show(string text, Color color)
        {
            output.Add(text, color);
            NeedsRedraw = true;
        }
    }
}
