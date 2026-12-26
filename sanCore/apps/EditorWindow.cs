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

namespace sanCore.apps
{
    /// <summary>A window that edits one text file, with its path and a Save button at the top.</summary>
    public abstract class EditorWindow : Window
    {
        protected const int ToolbarHeight = 44;

        private const int ButtonWidth = 80;
        private const int ButtonGap = 8;

        protected readonly TextEditor Editor;
        protected readonly TextField PathField;

        private readonly TextFile file;
        private int nextButtonRight;
        private bool changed;
        private bool confirmClose;
        private string confirmedPath;

        protected EditorWindow(string title, int width, int height, int editorHeight, TextFile file, string suggestedPath, bool isCode)
            : base(title, width, height)
        {
            this.file = file;
            Editor = new TextEditor(new Rectangle(0, ToolbarHeight, width, editorHeight), file.Text, isCode)
            {
                Changed = () =>
                {
                    changed = true;
                    confirmClose = false;
                },
            };

            PathField = new TextField { Text = file.Path ?? suggestedPath, OnEnter = Save };
            Fields.Add(PathField);
            nextButtonRight = width - ButtonGap;
            AddToolbarButton("Save", Save, true);
        }

        public override bool AllowClose()
        {
            if (!changed || confirmClose)
            {
                return true;
            }

            confirmClose = true;
            Desktop.Current.ShowToast("Not saved yet. Close again to throw the changes away.");
            return false;
        }

        public override void Scrolled(int amount)
        {
            Editor.Scrolled(amount);
            NeedsRedraw = true;
        }

        public override void KeyPressed(KeyEvent key)
        {
            NeedsRedraw = true;
            if (key.Key == Key.S && key.Modifiers == ConsoleModifiers.Control)
            {
                Save();
            }
            else
            {
                Editor.KeyPressed(key);
            }
        }

        protected override void Clicked(int x, int y) => Editor.Clicked(x, y);

        protected override void Draw(Canvas canvas)
        {
            canvas.Clear(Theme.Panel);
            Editor.Draw(canvas, Typing == null);
        }

        /// <summary>Adds a button left of the ones already there. The path takes the space that is left.</summary>
        protected Button AddToolbarButton(string label, Action onClick, bool isMain = false)
        {
            Button button = new Button
            {
                Label = label,
                Area = new Rectangle(nextButtonRight - ButtonWidth, 7, ButtonWidth, ToolbarHeight - 14),
                OnClick = onClick,
            };
            if (isMain)
            {
                button.Color = Theme.Accent;
                button.HoverColor = Theme.AccentHover;
            }

            Buttons.Add(button);
            nextButtonRight -= ButtonWidth + ButtonGap;
            PathField.Area = new Rectangle(ButtonGap, 7, nextButtonRight - ButtonGap, ToolbarHeight - 14);
            return button;
        }

        /// <summary>A last chance to correct the path the user typed, before it is checked.</summary>
        protected virtual string CompletePath(string path) => path;

        /// <summary>Called when the path is fine and the file is about to be written.</summary>
        protected virtual void BeforeSave(string path)
        {
        }

        protected virtual void AfterSave(string path) => Desktop.Current.ShowToast("Saved " + path);

        private void Save()
        {
            string path = CompletePath(PathField.Text.Trim());
            PathField.Text = path;
            string wrong = TextFile.CheckPath(path);
            if (wrong != null)
            {
                Desktop.Current.ShowToast(wrong);
                return;
            }

            if (path != file.Path && path != confirmedPath && File.Exists(path))
            {
                confirmedPath = path;
                Desktop.Current.ShowToast(FileTools.NameOf(path) + " already exists. Save again to replace it.");
                return;
            }

            try
            {
                BeforeSave(path);
                file.Save(path, Editor.GetText(file.LineEnding));
                changed = false;
                confirmedPath = null;
                Typing = null;
                AfterSave(path);
            }
            catch (Exception e)
            {
                Desktop.Current.ShowToast("Not saved: " + e.Message);
            }
        }
    }
}
