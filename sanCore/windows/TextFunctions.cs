/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System;
using System.Collections.Generic;
using System.Text;

namespace sanCore.windows
{
    /// <summary>The functions of Windows for text and languages.</summary>
    public static class TextFunctions
    {
        /// <summary>UTF-8. Programs are told that this is how letters are written here.</summary>
        public const uint CodePage = 65001;

        private const uint English = 0x409;

        private static void Add(string name, int slots, WindowsFunction work) => WindowsCalls.Add(name, slots, work);

        public static void AddAll()
        {
            Add("GetACP", 0, c => CodePage);
            Add("GetOEMCP", 0, c => CodePage);
            Add("IsValidCodePage", 1, c => c.UInt() is CodePage or 0 or 1 or 1252 or 437 or 1200 ? 1ul : 0);
            Add("IsDBCSLeadByte", 1, c => 0);
            Add("IsDBCSLeadByteEx", 2, c => 0);
            Add("GetCPInfo", 2, c =>
            {
                bool isUtf8 = c.UInt() is CodePage or 0 or 1;
                ulong info = c.Pointer();
                c.Memory.Fill(info, 0, 20);
                c.Memory.Write(info, isUtf8 ? 4u : 1u);
                c.Memory.Write(info + 4, (byte)'?');
                return 1;
            });
            Add("MultiByteToWideChar", 6, c =>
            {
                uint page = c.UInt(), flags = c.UInt();
                ulong from = c.Pointer();
                int count = c.Int();
                ulong to = c.Pointer();
                int room = c.Int();
                byte[] bytes = c.Memory.ReadBytes(from, count < 0 ? c.Memory.LengthOf(from) + 1 : count);
                string text = Decode(bytes, page);
                if ((flags & 8) != 0 && text.Contains('\uFFFD'))
                {
                    return c.Fail(WindowsError.NoUnicode);
                }

                return Give(c, to, room, text.Length, () => c.Memory.Write(to, System.Runtime.InteropServices.MemoryMarshal.AsBytes(text.AsSpan())));
            });
            Add("WideCharToMultiByte", 8, c =>
            {
                uint page = c.UInt();
                c.UInt();
                ulong from = c.Pointer();
                int count = c.Int();
                ulong to = c.Pointer();
                int room = c.Int();
                c.Pointer();
                ulong lost = c.Pointer();
                string text = count < 0 ? c.Memory.ReadWide(from) + "\0" : c.Memory.ReadWide(from, count);
                byte[] bytes = Encode(text, page);
                if (lost != 0)
                {
                    c.Memory.Write(lost, 0u);
                }

                return Give(c, to, room, bytes.Length, () => c.Memory.Write(to, bytes));
            });
            foreach (bool isWide in new[] { false, true })
            {
                AddSimple(isWide);
            }

            Add("CharPrevExA", 4, c =>
            {
                c.UInt();
                ulong start = c.Pointer(), text = c.Pointer();
                return text <= start ? start : text - 1;
            });
            Add("CharNextExA", 3, c =>
            {
                c.UInt();
                ulong text = c.Pointer();
                return c.Memory.Read<byte>(text) == 0 ? text : text + 1;
            });
            Add("LCMapStringEx", 9, c =>
            {
                c.Pointer();
                return MapText(c);
            });
            Add("LCMapStringW", 6, c =>
            {
                c.Pointer();
                return MapText(c);
            });
            Add("GetStringTypeW", 4, c =>
            {
                c.UInt();
                return TellTypes(c);
            });
            Add("GetStringTypeExW", 5, c =>
            {
                c.UInt();
                c.UInt();
                return TellTypes(c);
            });
            Add("CompareStringW", 6, c =>
            {
                c.UInt();
                return CompareText(c);
            });
            Add("CompareStringEx", 9, c =>
            {
                c.Pointer();
                return CompareText(c);
            });
            Add("CompareStringOrdinal", 5, c =>
            {
                string a = Counted(c), b = Counted(c);
                int order = c.Bool() ? string.Compare(a, b, StringComparison.OrdinalIgnoreCase) : string.CompareOrdinal(a, b);
                return (ulong)(Math.Sign(order) + 2);
            });
            Add("GetUserDefaultLCID", 0, c => English);
            Add("GetSystemDefaultLCID", 0, c => English);
            Add("GetThreadLocale", 0, c => English);
            Add("SetThreadLocale", 1, c => 1);
            Add("GetUserDefaultLangID", 0, c => English);
            Add("GetSystemDefaultLangID", 0, c => English);
            Add("GetUserDefaultUILanguage", 0, c => English);
            Add("GetSystemDefaultUILanguage", 0, c => English);
            Add("IsValidLocale", 2, c => c.UInt() == English ? 1ul : 0);
            Add("IsValidLocaleName", 1, c => 1);
            Add("LocaleNameToLCID", 2, c => English);
            Add("LCIDToLocaleName", 4, TellLocale);
            Add("GetUserDefaultLocaleName", 2, c =>
            {
                ulong buffer = c.Pointer();
                return SystemFunctions.Fill(c, buffer, c.UInt(), "en-US", true) + 1;
            });
            Add("GetLocaleInfoW", 4, TellLocaleInfo);
            Add("GetLocaleInfoEx", 4, TellLocaleInfo);
            Add("GetLocaleInfoA", 4, c => c.Fail(WindowsError.BadParameter));
            Add("EnumSystemLocalesW", 2, c => 1);
            Add("GetDateFormatW", 6, c => FormatTime(c, "M/d/yyyy"));
            Add("GetTimeFormatW", 6, c => FormatTime(c, "h:mm:ss tt"));
        }

        public static string Decode(byte[] bytes, uint page) => (page is CodePage or 0 or 1 ? Encoding.UTF8 : Encoding.Latin1).GetString(bytes);

        private static byte[] Encode(string text, uint page) => (page is CodePage or 0 or 1 ? Encoding.UTF8 : Encoding.Latin1).GetBytes(text);

        private static ulong Give(WindowsCall c, ulong target, int room, int size, Action write)
        {
            if (room == 0)
            {
                return (ulong)size;
            }

            if (size > room || target == 0)
            {
                return c.Fail(WindowsError.BufferTooSmall);
            }

            write();
            return (ulong)size;
        }

        private static string Counted(WindowsCall c)
        {
            ulong text = c.Pointer();
            return c.Memory.ReadWide(text, c.Int());
        }

        private static void AddSimple(bool isWide)
        {
            string end = isWide ? "W" : "A";
            Add("lstrlen" + end, 1, c => (ulong)(c.TextOrNull(isWide)?.Length ?? 0));
            Add("lstrcmp" + end, 2, c => Order(string.CompareOrdinal(c.AnyText(isWide), c.AnyText(isWide))));
            Add("lstrcmpi" + end, 2, c => Order(string.Compare(c.AnyText(isWide), c.AnyText(isWide), StringComparison.OrdinalIgnoreCase)));
            Add("lstrcpy" + end, 2, c => Copy(c, isWide, false));
            Add("lstrcat" + end, 2, c => Copy(c, isWide, true));
            Add("lstrcpyn" + end, 3, c =>
            {
                ulong target = c.Pointer();
                string text = c.AnyText(isWide);
                int room = c.Int();
                SystemFunctions.Fill(c, target, uint.MaxValue, text.Substring(0, Math.Clamp(room - 1, 0, text.Length)), isWide);
                return target;
            });
            Add("CharUpper" + end, 1, c => ChangeCase(c, isWide, true));
            Add("CharLower" + end, 1, c => ChangeCase(c, isWide, false));
            Add("CharUpperBuff" + end, 2, c => ChangeCounted(c, isWide, true));
            Add("CharLowerBuff" + end, 2, c => ChangeCounted(c, isWide, false));
            Add("CharNext" + end, 1, c =>
            {
                ulong text = c.Pointer();
                bool isEnd = isWide ? c.Memory.Read<ushort>(text) == 0 : c.Memory.Read<byte>(text) == 0;
                return isEnd ? text : text + (isWide ? 2ul : 1);
            });
            Add("CharPrev" + end, 2, c =>
            {
                ulong start = c.Pointer(), text = c.Pointer();
                return text <= start ? start : text - (isWide ? 2ul : 1);
            });
            Add("CommandLineToArgv" + end, 2, c =>
            {
                List<string> parts = CLibrary.SplitCommand(c.AnyText(isWide));
                c.Memory.Write(c.Pointer(), parts.Count);
                return c.Program.C.AllocateList(parts, isWide);
            });
        }

        private static ulong Order(int order) => (ulong)(long)Math.Sign(order);

        private static ulong Copy(WindowsCall c, bool isWide, bool isAdding)
        {
            ulong target = c.Pointer(), place = target;
            string text = c.AnyText(isWide);
            if (isAdding)
            {
                place += isWide ? (ulong)c.Memory.ReadWide(target).Length * 2 : (ulong)c.Memory.LengthOf(target);
            }

            SystemFunctions.Fill(c, place, uint.MaxValue, text, isWide);
            return target;
        }

        private static ulong ChangeCase(WindowsCall c, bool isWide, bool isUpper)
        {
            ulong text = c.Pointer();
            if (text >> 16 == 0)
            {
                // Not an address but one letter
                return isUpper ? char.ToUpperInvariant((char)text) : char.ToLowerInvariant((char)text);
            }

            ChangeAt(c, text, isWide ? c.Memory.ReadWide(text).Length : c.Memory.LengthOf(text), isWide, isUpper);
            return text;
        }

        private static ulong ChangeCounted(WindowsCall c, bool isWide, bool isUpper)
        {
            ulong text = c.Pointer();
            uint count = c.UInt();
            ChangeAt(c, text, (int)count, isWide, isUpper);
            return count;
        }

        private static void ChangeAt(WindowsCall c, ulong text, int count, bool isWide, bool isUpper)
        {
            for (int n = 0; n < count; n++)
            {
                ulong place = text + (ulong)n * (isWide ? 2ul : 1);
                char letter = isWide ? (char)c.Memory.Read<ushort>(place) : (char)c.Memory.Read<byte>(place);
                if (!isWide && letter > 127)
                {
                    continue;
                }

                letter = isUpper ? char.ToUpperInvariant(letter) : char.ToLowerInvariant(letter);
                if (isWide)
                {
                    c.Memory.Write(place, (ushort)letter);
                }
                else
                {
                    c.Memory.Write(place, (byte)letter);
                }
            }
        }

        private static ulong MapText(WindowsCall c)
        {
            uint how = c.UInt();
            string text = CountedOrWhole(c);
            ulong target = c.Pointer();
            int room = c.Int();
            text = (how & 0x100) != 0 ? text.ToLowerInvariant() : (how & 0x200) != 0 ? text.ToUpperInvariant() : text;
            return Give(c, target, room, text.Length, () => c.Memory.Write(target, System.Runtime.InteropServices.MemoryMarshal.AsBytes(text.AsSpan())));
        }

        private static string CountedOrWhole(WindowsCall c)
        {
            ulong text = c.Pointer();
            int count = c.Int();
            return count < 0 ? c.Memory.ReadWide(text) + "\0" : c.Memory.ReadWide(text, count);
        }

        private static ulong TellTypes(WindowsCall c)
        {
            string text = CountedOrWhole(c);
            ulong types = c.Pointer();
            for (int n = 0; n < text.Length; n++)
            {
                c.Memory.Write(types + (ulong)n * 2, (ushort)TypeOf(text[n]));
            }

            return 1;
        }

        /// <summary>What kind of letter it is, as Windows and the C library count it.</summary>
        public static int TypeOf(char letter)
            => (char.IsUpper(letter) ? 1 : 0)
                | (char.IsLower(letter) ? 2 : 0)
                | (char.IsDigit(letter) ? 4 : 0)
                | (letter is ' ' or (>= '\t' and <= '\r') or '\u00A0' ? 8 : 0)
                | (char.IsPunctuation(letter) || char.IsSymbol(letter) ? 0x10 : 0)
                | (char.IsControl(letter) ? 0x20 : 0)
                | (letter is ' ' or '\t' ? 0x40 : 0)
                | (char.IsAsciiHexDigit(letter) ? 0x80 : 0)
                | (char.IsLetter(letter) ? 0x100 : 0);

        private static ulong CompareText(WindowsCall c)
        {
            bool ignoresCase = (c.UInt() & 1) != 0;
            string a = Counted(c), b = Counted(c);
            int order = string.Compare(a, b, StringComparison.OrdinalIgnoreCase);
            order = order == 0 && !ignoresCase ? -string.CompareOrdinal(a, b) : order;
            return (ulong)(Math.Sign(order) + 2);
        }

        private static ulong TellLocale(WindowsCall c)
        {
            c.UInt();
            ulong buffer = c.Pointer();
            int room = c.Int();
            return room == 0 ? 6 : SystemFunctions.Fill(c, buffer, (uint)room, "en-US", true) + 1;
        }

        private static ulong TellLocaleInfo(WindowsCall c)
        {
            c.Pointer();
            uint which = c.UInt();
            ulong buffer = c.Pointer();
            int room = c.Int();
            if ((which & 0x20000000) != 0)
            {
                c.Memory.Write(buffer, (which & 0xFFFF) is 0x1004 or 0xB ? CodePage : 0);
                return 2;
            }

            string text = (which & 0xFFFF) switch
            {
                0x0E => ".",
                0x0F => ",",
                0x10 => "3;0",
                0x1D => "/",
                0x1E => ":",
                0x1F => "M/d/yyyy",
                0x1003 => "h:mm:ss tt",
                0x1004 or 0x0B => CodePage.ToString(),
                0x59 => "en",
                0x5A => "US",
                0x5C => "en-US",
                0x1001 => "English",
                0x1002 => "United States",
                _ => "",
            };
            return room == 0 ? (ulong)text.Length + 1 : SystemFunctions.Fill(c, buffer, (uint)room, text, true) + 1;
        }

        private static ulong FormatTime(WindowsCall c, string usual)
        {
            c.Pointer();
            c.UInt();
            ulong time = c.Pointer();
            string format = c.TextOrNull(true) ?? usual;
            ulong buffer = c.Pointer();
            int room = c.Int();
            DateTime value = c.Program.Host.Now;
            if (time != 0)
            {
                ushort Part(ulong n) => c.Memory.Read<ushort>(time + n * 2);
                value = new DateTime(Math.Clamp((int)Part(0), 1601, 9999), Math.Clamp((int)Part(1), 1, 12), Math.Clamp((int)Part(3), 1, 28)).AddDays(Math.Max(0, Part(3) - 28))
                    .AddHours(Part(4)).AddMinutes(Part(5)).AddSeconds(Part(6));
            }

            string text = value.ToString(format, System.Globalization.CultureInfo.InvariantCulture);
            return room == 0 ? (ulong)text.Length + 1 : SystemFunctions.Fill(c, buffer, (uint)room, text, true) + 1;
        }
    }
}
