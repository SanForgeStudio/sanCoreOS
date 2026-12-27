/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System;

namespace sanCore.windows
{
    /// <summary>A disk as a Windows program sees it: a letter for a folder of sanCore.</summary>
    public struct WindowsDrive
    {
        public char Letter;
        public string Folder;
        public string Label;
        public long Free;
        public long Size;
    }

    /// <summary>What a Windows program gets from the rest of sanCore.</summary>
    public interface IWindowsHost
    {
        DateTime Now { get; }

        /// <summary>How many columns and rows of text fit in the window.</summary>
        (int Columns, int Rows) TextSize { get; }

        WindowsDrive[] Drives { get; }

        /// <summary>Fills the bytes with numbers that nobody can guess.</summary>
        void FillRandom(byte[] bytes);

        /// <summary>Shows text. A line can come in pieces.</summary>
        void Write(string text, ConsoleColor color);

        void ClearText();

        /// <summary>Takes a line that the user typed, if there is one. It is null at the end of all input.</summary>
        bool TryTakeLine(out string line);

        /// <summary>Does something with files, at a moment that this is safe.</summary>
        T OnFiles<T>(Func<T> work);

        /// <summary>Whether the program may change something at this path.</summary>
        bool CanChange(string path);
    }
}
