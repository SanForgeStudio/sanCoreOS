/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System;

namespace sanCore.core
{
    /// <summary>Something commands can print to: the text console or a terminal window.</summary>
    public interface ITermOutput
    {
        void Write(string text, ConsoleColor color);
        void Clear();
    }

    /// <summary>
    /// What commands use instead of Console, so the same command works in text
    /// mode and inside a terminal window.
    /// </summary>
    public static class Term
    {
        private const ConsoleColor DefaultColor = ConsoleColor.Gray;

        private static readonly ITermOutput textConsole = new ConsoleOutput();
        private static ITermOutput output = textConsole;
        private static Action<string> pendingRead;

        public static ConsoleColor ForegroundColor { get; set; } = DefaultColor;

        /// <summary>True while a command is waiting for the next line the user types.</summary>
        public static bool IsReading => pendingRead != null;

        /// <summary>Where output goes now, for work that finishes after its command has returned.</summary>
        public static ITermOutput Output => output;

        public static void UseConsole() => output = textConsole;

        public static void UseOutput(ITermOutput target) => output = target;

        public static void Write(string text) => output.Write(text, ForegroundColor);

        public static void WriteLine(string text = "") => output.Write(text + "\n", ForegroundColor);

        public static void ResetColor() => ForegroundColor = DefaultColor;

        public static void Clear() => output.Clear();

        /// <summary>
        /// Hands the next typed line to <paramref name="onLine"/>. Commands cannot
        /// block for input, because the desktop runs on the same thread.
        /// </summary>
        public static void ReadLine(Action<string> onLine) => pendingRead = onLine;

        public static void CancelRead() => pendingRead = null;

        public static void CompleteRead(string line)
        {
            Action<string> read = pendingRead;
            pendingRead = null;
            read(line);
        }

        private sealed class ConsoleOutput : ITermOutput
        {
            public void Write(string text, ConsoleColor color)
            {
                Console.ForegroundColor = color;
                Console.Write(text);
                Console.ResetColor();
            }

            public void Clear() => Console.Clear();
        }
    }
}
