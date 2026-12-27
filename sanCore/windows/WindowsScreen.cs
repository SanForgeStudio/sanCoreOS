/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System;
using System.Text;

namespace sanCore.windows
{
    /// <summary>
    /// Turns the bytes that a program prints into text for the window. It understands the codes for
    /// colors that newer programs print, and skips the other codes that start with an escape.
    /// </summary>
    public sealed class WindowsScreen
    {
        private const char Escape = '\x1B';
        private const int LargestPart = 4000;
        private const ushort UsualAttribute = 7;

        // Windows and the escape codes have the same eight colors, but red and blue trade places
        private static readonly ConsoleColor[] colors =
        {
            ConsoleColor.Black, ConsoleColor.DarkBlue, ConsoleColor.DarkGreen, ConsoleColor.DarkCyan,
            ConsoleColor.DarkRed, ConsoleColor.DarkMagenta, ConsoleColor.DarkYellow, ConsoleColor.Gray,
            ConsoleColor.DarkGray, ConsoleColor.Blue, ConsoleColor.Green, ConsoleColor.Cyan,
            ConsoleColor.Red, ConsoleColor.Magenta, ConsoleColor.Yellow, ConsoleColor.White,
        };

        private readonly IWindowsHost host;
        private readonly Decoder decoder = Encoding.UTF8.GetDecoder();
        private readonly StringBuilder shown = new StringBuilder();
        private readonly StringBuilder code = new StringBuilder();
        private bool isInCode;
        private bool isShownError;

        public WindowsScreen(IWindowsHost host)
        {
            this.host = host;
        }

        /// <summary>The color as Windows counts it: 4 bits for the letters and 4 for what is behind them.</summary>
        public ushort Attribute { get; private set; } = UsualAttribute;

        /// <summary>How many letters there are on the line where the next text goes.</summary>
        public int Column { get; private set; }

        public void SetAttribute(ushort attribute)
        {
            Flush();
            Attribute = attribute;
        }

        public void Write(ReadOnlySpan<byte> bytes, bool isError)
        {
            char[] letters = new char[bytes.Length + 1];
            int count = decoder.GetChars(bytes, letters, false);
            Write(letters.AsSpan(0, count), isError);
        }

        public void Write(ReadOnlySpan<char> text, bool isError)
        {
            if (isError != isShownError)
            {
                Flush();
                isShownError = isError;
            }

            foreach (char letter in text)
            {
                if (isInCode)
                {
                    AddToCode(letter);
                }
                else if (letter == Escape)
                {
                    isInCode = true;
                    code.Clear();
                }
                else if (letter >= ' ' || letter is '\n' or '\r' or '\t' or '\b')
                {
                    shown.Append(letter);
                    Column = letter switch
                    {
                        '\n' or '\r' => 0,
                        '\b' => Math.Max(0, Column - 1),
                        _ => Column + 1,
                    };
                }
            }

            if (shown.Length > LargestPart)
            {
                Flush();
            }
        }

        /// <summary>Shows what was printed. Text is kept a moment, because showing every letter apart is slow.</summary>
        public void Flush()
        {
            if (shown.Length > 0)
            {
                string text = shown.ToString();
                shown.Clear();
                host.Write(text, isShownError && Attribute == UsualAttribute ? ConsoleColor.Yellow : colors[Attribute & 15]);
            }
        }

        private void AddToCode(char letter)
        {
            code.Append(letter);
            bool isBracket = code[0] == '[';
            if (isBracket && (code.Length == 1 || letter is < '@' or > '~') && code.Length < 40)
            {
                return;
            }

            isInCode = false;
            if (isBracket && letter == 'm')
            {
                Flush();
                foreach (string part in code.ToString(1, code.Length - 2).Split(';'))
                {
                    ChangeColor(int.TryParse(part, out int number) ? number : 0);
                }
            }
            else if (code.ToString() == "[2J")
            {
                Flush();
                host.ClearText();
            }
        }

        private void ChangeColor(int number)
        {
            Attribute = number switch
            {
                0 or 39 => UsualAttribute,
                1 => (ushort)(Attribute | 8),
                >= 30 and <= 37 => (ushort)(Attribute & ~7 | Swap(number - 30)),
                >= 90 and <= 97 => (ushort)(Swap(number - 90) | 8),
                _ => Attribute,
            };
        }

        private static int Swap(int color) => color & 2 | (color & 1) << 2 | color >> 2;
    }
}
