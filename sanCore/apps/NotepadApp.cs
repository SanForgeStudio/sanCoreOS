/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System;
using System.Drawing;
using sanCore.core;
using sanCore.gui;

namespace sanCore.apps
{
    public sealed class NotepadApp : EditorWindow
    {
        private static readonly Size editorSize = TextEditor.SizeFor(80, 24);

        public NotepadApp() : this(TextFile.New(""), "note.txt")
        {
        }

        public NotepadApp(TextFile file, string newName)
            : base("Notepad", editorSize.Width, ToolbarHeight + editorSize.Height, editorSize.Height, file, FileTools.FreePath(Storage.Home, newName), false)
        {
        }

        /// <summary>Opens a text file in a new window, or says why it cannot.</summary>
        public static void OpenFile(string path)
        {
            try
            {
                Desktop.Current.Open(new NotepadApp(TextFile.Load(path), ""));
            }
            catch (NotTextException)
            {
                HexApp.OpenFile(path);
            }
            catch (Exception e)
            {
                Desktop.Current.ShowToast(e.Message);
            }
        }
    }
}
