/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System;
using System.IO;
using System.Text;

namespace sanCore.core
{
    public sealed class NotTextException : IOException
    {
        public NotTextException() : base("This is not a text file")
        {
        }
    }

    /// <summary>A text file as the editors need it: with '\n' line ends, and a way back to how it was stored.</summary>
    public sealed class TextFile
    {
        private const int MaxBytes = 512 * 1024;

        private string lineEnding = "\n";
        private bool hasBom;

        /// <summary>Where the file is stored, or null for new text.</summary>
        public string Path { get; private set; }

        public string Text { get; private set; }

        public string LineEnding => lineEnding;

        public static TextFile New(string text) => new TextFile { Text = text };

        /// <summary>Opens a file. Throws an <see cref="IOException"/> with a readable reason when it cannot.</summary>
        public static TextFile Load(string path)
        {
            if (new FileInfo(path).Length > MaxBytes)
            {
                throw new IOException("This file is too large to edit (over 512 KB)");
            }

            // Only text that survives a round trip opens, so saving can never damage a file
            byte[] data = File.ReadAllBytes(path);
            int start = data.Length >= 3 && data[0] == 0xEF && data[1] == 0xBB && data[2] == 0xBF ? 3 : 0;
            string text;
            try
            {
                text = new UTF8Encoding(false, true).GetString(data, start, data.Length - start);
            }
            catch (ArgumentException)
            {
                throw new NotTextException();
            }

            if (text.Contains('\0'))
            {
                throw new NotTextException();
            }

            return new TextFile
            {
                Path = path,
                Text = text.Replace("\r\n", "\n"),
                lineEnding = text.Contains("\r\n") ? "\r\n" : "\n",
                hasBom = start > 0,
            };
        }

        /// <summary>Why this path cannot be saved to, or null when it can.</summary>
        public static string CheckPath(string path)
        {
            string wrong = FileTools.CheckName(FileTools.NameOf(path));
            if (wrong != null || !path.StartsWith('/'))
            {
                return wrong ?? "Type a full path, such as " + Storage.Home + "/note.txt";
            }

            return Volumes.Of(path) is { CanWrite: true }
                ? null
                : "That place is read-only. Press 'Allow saving' in Files first.";
        }

        public void Save(string path, string text)
        {
            File.WriteAllText(path, text, new UTF8Encoding(hasBom));
            Path = path;
        }
    }
}
