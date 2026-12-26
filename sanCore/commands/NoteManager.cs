/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */


using System;
using System.IO;
using System.Text;
using sanCore.core;

namespace sanCore.commands
{
    public static class NoteManager
    {
        private static bool isWriting = false;
        private static StringBuilder noteBuffer = new StringBuilder();
        private static string currentNoteName = "";

        public static void StartNote(string filename)
        {
            if (isWriting)
            {
                Term.WriteLine("Already writing a note. Stop the current one first.");
                return;
            }

            currentNoteName = filename;
            noteBuffer.Clear();
            isWriting = true;
            Term.WriteLine($"Started writing note: {filename}");
        }

        public static void WriteLine(string line)
        {
            if (isWriting)
            {
                noteBuffer.AppendLine(line);
            }
            else
            {
                Term.WriteLine("Not currently writing a note. Use 'note create' first.");
            }
        }

        public static void StopNote()
        {
            if (!isWriting)
            {
                Term.WriteLine("No active note writing session.");
                return;
            }

            string path = $"{Storage.Home}/{currentNoteName}.txt";
            File.WriteAllText(path, noteBuffer.ToString());
            Term.WriteLine($"Note saved as: {currentNoteName}.txt");

            isWriting = false;
            noteBuffer.Clear();
            currentNoteName = "";
        }

        public static void ReadNote(string filename)
        {
            string path = $"{Storage.Home}/{filename}.txt";
            if (File.Exists(path))
            {
                Term.WriteLine($"Contents of {filename}.txt:");
                Term.WriteLine("--------------------------------");
                string[] lines = File.ReadAllLines(path);
                foreach (var line in lines)
                {
                    Term.WriteLine(line);
                }
                Term.WriteLine("--------------------------------");
            }
            else
            {
                Term.WriteLine("Note not found.");
            }
        }

        public static bool IsWriting()
        {
            return isWriting;
        }
    }
}
