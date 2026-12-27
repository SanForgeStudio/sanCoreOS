/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace sanCore.windows
{
    /// <summary>What printf and scanf of the language C do.</summary>
    public static class CFormat
    {
        private const int MostWidth = 100_000;
        private const int MostDigits = 1000;

        private struct Part
        {
            public bool IsLeft, HasPlus, HasSpace, HasSign, HasZeros;
            public int Width;
            public int Digits; // -1 when there are none given
            public string Size;
            public char Kind;
        }

        /// <param name="isWide">Whether the format itself is wide, which decides what %s means.</param>
        /// <param name="isOld">msvcrt.dll writes exponents with three digits. The newer library uses two.</param>
        public static string Print(string format, WindowsCall arguments, bool isWide, bool isOld)
        {
            StringBuilder text = new StringBuilder();
            for (int n = 0; n < format.Length; n++)
            {
                if (format[n] != '%')
                {
                    text.Append(format[n]);
                    continue;
                }

                if (++n >= format.Length)
                {
                    break;
                }

                if (format[n] == '%')
                {
                    text.Append('%');
                    continue;
                }

                Part part = ReadPart(format, ref n, arguments);
                PrintPart(text, part, arguments, isWide, isOld);
            }

            return text.ToString();
        }

        private static Part ReadPart(string format, ref int n, WindowsCall arguments)
        {
            Part part = new Part { Digits = -1, Size = "" };
            for (; n < format.Length && "-+ #0".Contains(format[n]); n++)
            {
                part.IsLeft |= format[n] == '-';
                part.HasPlus |= format[n] == '+';
                part.HasSpace |= format[n] == ' ';
                part.HasSign |= format[n] == '#';
                part.HasZeros |= format[n] == '0';
            }

            part.Width = ReadNumber(format, ref n, arguments);
            if (part.Width < 0)
            {
                part.IsLeft = true;
                part.Width = -part.Width;
            }

            part.Width = Math.Min(part.Width, MostWidth);
            if (n < format.Length && format[n] == '.')
            {
                n++;
                part.Digits = Math.Clamp(ReadNumber(format, ref n, arguments), -1, MostWidth);
            }

            int start = n;
            while (n < format.Length && ("hlLqjztwI".Contains(format[n]) || n > start && format[start] == 'I' && format[n] is '3' or '2' or '6' or '4'))
            {
                n++;
            }

            part.Size = format.Substring(start, n - start);
            part.Kind = n < format.Length ? format[n] : '\0';
            return part;
        }

        private static int ReadNumber(string format, ref int n, WindowsCall arguments)
        {
            if (n < format.Length && format[n] == '*')
            {
                n++;
                return arguments.Int();
            }

            int value = 0;
            for (; n < format.Length && char.IsAsciiDigit(format[n]); n++)
            {
                value = Math.Min(value * 10 + format[n] - '0', MostWidth);
            }

            return value;
        }

        private static bool IsLong(string size, bool is64)
            => size is "ll" or "I64" or "j" or "q" or "L" || is64 && size is "z" or "t" or "I";

        private static void PrintPart(StringBuilder text, Part part, WindowsCall arguments, bool isWide, bool isOld)
        {
            string body, sign = "";
            switch (part.Kind)
            {
                case 'd' or 'i':
                {
                    long value = IsLong(part.Size, arguments.Is64) ? arguments.Long() : part.Size switch
                    {
                        "h" => (short)arguments.Int(),
                        "hh" => (sbyte)arguments.Int(),
                        _ => arguments.Int(),
                    };
                    sign = SignOf(part, value < 0);
                    body = PadDigits(value < 0 ? (0 - (ulong)value).ToString() : value.ToString(), part.Digits);
                    break;
                }
                case 'u' or 'x' or 'X' or 'o' or 'b':
                {
                    ulong value = IsLong(part.Size, arguments.Is64) ? (ulong)arguments.Long() : part.Size switch
                    {
                        "h" => (ushort)arguments.UInt(),
                        "hh" => (byte)arguments.UInt(),
                        _ => arguments.UInt(),
                    };
                    body = part.Kind switch
                    {
                        'x' => value.ToString("x"),
                        'X' => value.ToString("X"),
                        'o' => Convert.ToString((long)value, 8),
                        'b' => Convert.ToString((long)value, 2),
                        _ => value.ToString(),
                    };
                    body = PadDigits(body, part.Digits);
                    sign = !part.HasSign || value == 0 ? "" : part.Kind switch { 'x' => "0x", 'X' => "0X", 'o' => "0", _ => "" };
                    break;
                }
                case 'p':
                    body = arguments.Pointer().ToString(arguments.Is64 ? "X16" : "X8");
                    break;
                case 'c' or 'C':
                    part.HasZeros = false;
                    body = ((char)(ushort)arguments.Int()).ToString();
                    break;
                case 's' or 'S':
                {
                    bool isWideText = part.Size is "l" or "w" || part.Size != "h" && (part.Kind == 'S') != isWide;
                    part.HasZeros = false;
                    body = ReadText(arguments, isWideText, part.Digits);
                    break;
                }
                case 'e' or 'E' or 'f' or 'F' or 'g' or 'G' or 'a' or 'A':
                {
                    double value = arguments.LooseDouble();
                    bool isNegative = double.IsNegative(value);
                    sign = SignOf(part, isNegative && !double.IsNaN(value));
                    body = PrintDouble(Math.Abs(value), part.Kind, Math.Min(part.Digits, MostDigits), part.HasSign, isOld);
                    part.HasZeros &= double.IsFinite(value);
                    part.Digits = -1; // they do not stop the zeros in front
                    break;
                }
                case 'n':
                    throw new ProgramFault("It uses %n in a format, which Windows does not allow");
                default:
                    text.Append(part.Kind);
                    return;
            }

            int missing = part.Width - sign.Length - body.Length;
            if (missing <= 0)
            {
                text.Append(sign).Append(body);
            }
            else if (part.IsLeft)
            {
                text.Append(sign).Append(body).Append(' ', missing);
            }
            else if (part.HasZeros && part.Digits < 0)
            {
                text.Append(sign).Append('0', missing).Append(body);
            }
            else
            {
                text.Append(' ', missing).Append(sign).Append(body);
            }
        }

        private static string SignOf(Part part, bool isNegative) => isNegative ? "-" : part.HasPlus ? "+" : part.HasSpace ? " " : "";

        private static string PadDigits(string body, int digits) => digits == 0 && body == "0" ? "" : body.PadLeft(Math.Max(0, digits), '0');

        private static string ReadText(WindowsCall arguments, bool isWide, int most)
        {
            ulong address = arguments.Pointer();
            if (address == 0)
            {
                return most is >= 0 and < 6 ? "(null)".Substring(0, most) : "(null)";
            }

            GuestMemory memory = arguments.Memory;
            if (most < 0)
            {
                return isWide ? memory.ReadWide(address) : memory.ReadText(address);
            }

            // It does not have to end with a zero when it is long enough
            int count = 0;
            while (count < most && (isWide ? memory.Read<ushort>(address + (ulong)count * 2) : memory.Read<byte>(address + (ulong)count)) != 0)
            {
                count++;
            }

            return isWide ? memory.ReadWide(address, count) : memory.ReadText(address, count);
        }

        public static string PrintDouble(double value, char kind, int digits, bool keepsPoint, bool isOld)
        {
            bool isUpper = char.IsUpper(kind);
            if (!double.IsFinite(value))
            {
                string word = isOld ? double.IsNaN(value) ? "1.#QNAN" : "1.#INF" : double.IsNaN(value) ? "nan" : "inf";
                return isUpper ? word.ToUpperInvariant() : word;
            }

            string text;
            kind = char.ToLowerInvariant(kind);
            if (kind == 'a')
            {
                text = PrintHex(value, digits);
            }
            else
            {
                digits = digits < 0 ? 6 : digits;
                text = kind switch
                {
                    'f' => value.ToString("F" + digits, CultureInfo.InvariantCulture),
                    'e' => FixExponent(value.ToString("e" + digits, CultureInfo.InvariantCulture), isOld),
                    _ => PrintShortest(value, Math.Max(1, digits), keepsPoint, isOld),
                };
                text += keepsPoint && digits == 0 && !text.Contains('.') ? "." : "";
            }

            return isUpper ? text.ToUpperInvariant() : text;
        }

        /// <summary>.NET writes three digits for an exponent.</summary>
        private static string FixExponent(string text, bool isOld)
        {
            int place = text.IndexOf('e') + 2;
            return !isOld && text[place] == '0' ? text.Remove(place, 1) : text;
        }

        private static string PrintShortest(double value, int digits, bool keepsZeros, bool isOld)
        {
            string text = FixExponent(value.ToString("e" + (digits - 1), CultureInfo.InvariantCulture), isOld);
            int split = text.IndexOf('e'), exponent = value == 0 ? 0 : int.Parse(text.AsSpan(split + 1), NumberStyles.AllowLeadingSign);
            string end = "";
            if (exponent < -4 || exponent >= digits)
            {
                end = text.Substring(split);
                text = text.Substring(0, split);
            }
            else
            {
                text = value.ToString("F" + (digits - 1 - exponent), CultureInfo.InvariantCulture);
            }

            return (keepsZeros || !text.Contains('.') ? text : text.TrimEnd('0').TrimEnd('.')) + end;
        }

        private static string PrintHex(double value, int digits)
        {
            ulong bits = BitConverter.DoubleToUInt64Bits(value), rest = bits & 0xFFFFFFFFFFFFF;
            int exponent = (int)(bits >> 52) & 0x7FF, first = exponent == 0 ? 0 : 1;
            exponent = value == 0 ? 0 : exponent == 0 ? -1022 : exponent - 1023;
            if (digits is >= 0 and < 13)
            {
                ulong whole = (ulong)first << 52 | rest, half = 1ul << (13 - digits) * 4 - 1;
                whole += half;
                whole &= ~(half * 2 - 1);
                first = (int)(whole >> 52);
                rest = whole & 0xFFFFFFFFFFFFF;
            }

            string text = rest.ToString("x13");
            text = digits < 0 ? text.TrimEnd('0') : text.PadRight(digits, '0').Substring(0, digits);
            return "0x" + first + (text == "" ? "" : "." + text) + "p" + (exponent < 0 ? "-" : "+") + Math.Abs(exponent);
        }

        /// <summary>Reads values from text, like scanf. <paramref name="next"/> gives a letter, or -1 at the end.</summary>
        public static int Scan(Func<int> next, Action<int> back, string format, WindowsCall arguments, bool isWide)
        {
            int found = 0;
            for (int n = 0; n < format.Length; n++)
            {
                if (char.IsWhiteSpace(format[n]))
                {
                    SkipSpace(next, back);
                    continue;
                }

                if (format[n] != '%' || n + 1 < format.Length && format[n + 1] == '%')
                {
                    n += format[n] == '%' ? 1 : 0;
                    int letter = next();
                    if (letter != format[n])
                    {
                        back(letter);
                        return found == 0 && letter < 0 ? -1 : found;
                    }

                    continue;
                }

                n++;
                bool isSkipped = n < format.Length && format[n] == '*';
                n += isSkipped ? 1 : 0;
                Part part = ReadPart(format, ref n, arguments);
                int result = ScanPart(next, back, part, ref n, format, isSkipped ? null : arguments, isWide);
                if (result <= 0)
                {
                    return found == 0 && result < 0 ? -1 : found;
                }

                found += isSkipped || part.Kind == 'n' ? 0 : 1;
            }

            return found;
        }

        private static void SkipSpace(Func<int> next, Action<int> back)
        {
            int letter = next();
            while (letter >= 0 && char.IsWhiteSpace((char)letter))
            {
                letter = next();
            }

            back(letter);
        }

        /// <summary>Returns 1 when it was there, 0 when something else was, and -1 at the end.</summary>
        private static int ScanPart(Func<int> next, Action<int> back, Part part, ref int n, string format, WindowsCall arguments, bool isWide)
        {
            int most = part.Width == 0 ? int.MaxValue : part.Width;
            if (part.Kind is not ('c' or 'C' or '[' or 'n'))
            {
                SkipSpace(next, back);
            }

            int first = next();
            back(first);
            if (first < 0 && part.Kind != 'n')
            {
                return -1;
            }

            switch (part.Kind)
            {
                case 'd' or 'i' or 'u' or 'x' or 'X' or 'o' or 'p':
                {
                    int radix = part.Kind switch { 'd' or 'u' => 10, 'o' => 8, 'i' => 0, _ => 16 };
                    string digits = TakeNumber(next, back, most, radix, false);
                    if (!CNumbers.TryReadWhole(digits, radix, out ulong value, out _, out _))
                    {
                        return 0;
                    }

                    StoreWhole(part, arguments, value);
                    return 1;
                }
                case 'e' or 'E' or 'f' or 'F' or 'g' or 'G' or 'a':
                {
                    string digits = TakeNumber(next, back, most, 10, true);
                    if (CNumbers.ReadDouble(digits, out double value) == 0)
                    {
                        return 0;
                    }

                    if (arguments != null)
                    {
                        ulong place = arguments.Pointer();
                        if (part.Size is "l" or "L")
                        {
                            arguments.Memory.Write(place, value);
                        }
                        else
                        {
                            arguments.Memory.Write(place, (float)value);
                        }
                    }

                    return 1;
                }
                case 's' or 'S' or 'c' or 'C' or '[':
                    return ScanText(next, back, part, most, ReadSet(part, ref n, format), arguments, isWide);
                default:
                    return 0;
            }
        }

        private static Func<char, bool> ReadSet(Part part, ref int n, string format)
        {
            if (part.Kind != '[')
            {
                return part.Kind is 'c' or 'C' ? letter => true : letter => !char.IsWhiteSpace(letter);
            }

            n++;
            bool isNot = n < format.Length && format[n] == '^';
            n += isNot ? 1 : 0;
            HashSet<char> letters = new HashSet<char>();
            for (int start = n; n < format.Length && (format[n] != ']' || n == start); n++)
            {
                if (format[n] == '-' && n > start && n + 1 < format.Length && format[n + 1] != ']')
                {
                    for (char letter = format[n - 1]; letter <= format[n + 1]; letter++)
                    {
                        letters.Add(letter);
                    }

                    n++;
                }
                else
                {
                    letters.Add(format[n]);
                }
            }

            return letter => letters.Contains(letter) != isNot;
        }

        private static int ScanText(Func<int> next, Action<int> back, Part part, int most, Func<char, bool> fits, WindowsCall arguments, bool isWide)
        {
            bool isLetters = part.Kind is 'c' or 'C';
            most = isLetters && part.Width == 0 ? 1 : most;
            StringBuilder text = new StringBuilder();
            while (text.Length < most)
            {
                int letter = next();
                if (letter < 0 || !fits((char)letter))
                {
                    back(letter);
                    break;
                }

                text.Append((char)letter);
            }

            if (text.Length == 0)
            {
                return 0;
            }

            if (arguments != null)
            {
                ulong place = arguments.Pointer();
                bool isWideText = part.Size is "l" or "w" || part.Size != "h" && isWide;
                ulong width = isWideText ? 2ul : 1;
                text.Append(isLetters ? "" : "\0");
                for (int n = 0; n < text.Length; n++)
                {
                    if (isWideText)
                    {
                        arguments.Memory.Write(place + (ulong)n * width, (ushort)text[n]);
                    }
                    else
                    {
                        arguments.Memory.Write(place + (ulong)n * width, (byte)text[n]);
                    }
                }
            }

            return 1;
        }

        private static string TakeNumber(Func<int> next, Action<int> back, int most, int radix, bool isDouble)
        {
            StringBuilder text = new StringBuilder();
            while (text.Length < most)
            {
                int letter = next();
                char last = text.Length == 0 ? '\0' : text[^1];
                bool fits = letter >= 0 && (char.IsAsciiDigit((char)letter)
                    || letter is '+' or '-' && (last == '\0' || isDouble && last is 'e' or 'E')
                    || isDouble && letter is '.' or 'e' or 'E'
                    || !isDouble && radix != 10 && char.IsAsciiHexDigit((char)letter)
                    || !isDouble && letter is 'x' or 'X' && last == '0');
                if (!fits)
                {
                    back(letter);
                    break;
                }

                text.Append((char)letter);
            }

            return text.ToString();
        }

        private static void StoreWhole(Part part, WindowsCall arguments, ulong value)
        {
            if (arguments == null)
            {
                return;
            }

            ulong place = arguments.Pointer();
            if (part.Kind == 'p')
            {
                arguments.WritePointer(place, value);
            }
            else if (IsLong(part.Size, arguments.Is64))
            {
                arguments.Memory.Write(place, value);
            }
            else if (part.Size == "h")
            {
                arguments.Memory.Write(place, (ushort)value);
            }
            else if (part.Size == "hh")
            {
                arguments.Memory.Write(place, (byte)value);
            }
            else
            {
                arguments.Memory.Write(place, (uint)value);
            }
        }
    }

    /// <summary>Reads numbers from text the way C does: as far as it goes.</summary>
    public static class CNumbers
    {
        /// <param name="radix">0 finds out from the start: 0x for 16, 0 for 8.</param>
        /// <param name="length">How many letters it took, with the spaces in front.</param>
        public static bool TryReadWhole(string text, int radix, out ulong value, out int length, out bool isTooLarge)
        {
            int n = SkipSpace(text);
            bool isNegative = n < text.Length && text[n] == '-';
            n += n < text.Length && text[n] is '-' or '+' ? 1 : 0;
            bool hasPrefix = n + 2 < text.Length && text[n] == '0' && text[n + 1] is 'x' or 'X' && char.IsAsciiHexDigit(text[n + 2]);
            if (radix is 0 or 16 && hasPrefix)
            {
                radix = 16;
                n += 2;
            }

            radix = radix != 0 ? radix : n < text.Length && text[n] == '0' ? 8 : 10;
            value = 0;
            isTooLarge = false;
            int start = n;
            for (; n < text.Length; n++)
            {
                int digit = char.IsAsciiDigit(text[n]) ? text[n] - '0' : char.IsAsciiLetter(text[n]) ? (text[n] | 32) - 'a' + 10 : 99;
                if (digit >= radix)
                {
                    break;
                }

                isTooLarge |= value > (ulong.MaxValue - (ulong)digit) / (ulong)radix;
                value = value * (ulong)radix + (ulong)digit;
            }

            length = n == start ? 0 : n;
            value = isNegative ? 0 - value : value;
            return n > start;
        }

        /// <summary>Returns how many letters it took, or 0 when there is no number.</summary>
        public static int ReadDouble(string text, out double value)
        {
            int start = SkipSpace(text), n = start;
            n += n < text.Length && text[n] is '-' or '+' ? 1 : 0;
            foreach ((string word, double special) in new[] { ("infinity", double.PositiveInfinity), ("inf", double.PositiveInfinity), ("nan", double.NaN) })
            {
                if (text.AsSpan(n).StartsWith(word, StringComparison.OrdinalIgnoreCase))
                {
                    value = text[start] == '-' ? -special : special;
                    return n + word.Length;
                }
            }

            int digits = n;
            while (n < text.Length && char.IsAsciiDigit(text[n]))
            {
                n++;
            }

            int count = n - digits;
            if (n < text.Length && text[n] == '.')
            {
                int point = n++;
                while (n < text.Length && char.IsAsciiDigit(text[n]))
                {
                    n++;
                }

                count += n - point - 1;
            }

            value = 0;
            if (count == 0)
            {
                return 0;
            }

            if (n < text.Length && text[n] is 'e' or 'E')
            {
                int end = n + 1;
                end += end < text.Length && text[end] is '-' or '+' ? 1 : 0;
                if (end < text.Length && char.IsAsciiDigit(text[end]))
                {
                    n = end;
                    while (n < text.Length && char.IsAsciiDigit(text[n]))
                    {
                        n++;
                    }
                }
            }

            value = double.Parse(text.AsSpan(start, n - start), NumberStyles.Float, CultureInfo.InvariantCulture);
            return n;
        }

        private static int SkipSpace(string text)
        {
            int n = 0;
            while (n < text.Length && text[n] is ' ' or (>= '\t' and <= '\r'))
            {
                n++;
            }

            return n;
        }
    }
}
