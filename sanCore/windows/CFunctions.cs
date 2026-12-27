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
    /// <summary>The functions of the C library for memory, text, numbers, time, and starting and ending a program.</summary>
    public static class CFunctions
    {
        private const int OutOfRange = 34;
        private const ulong NotFound = 0;
        private const int LineSize = 64;

        private static readonly string[] days = { "Sunday", "Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday" };

        private static void Add(string names, WindowsFunction work) => WindowsCalls.AddC(names, work);

        public static void AddAll()
        {
            AddMemory();
            foreach (bool isWide in new[] { false, true })
            {
                AddText(isWide);
                AddNumbers(isWide);
                AddTimeText(isWide);
            }

            AddLetters();
            AddConversions();
            AddTime();
            AddStart();
            AddSettings();
            AddSorting();
        }

        public static long ToSeconds(DateTime time) => (long)(time - DateTime.UnixEpoch).TotalSeconds;

        public static string DescribeError(int error) => error switch
        {
            0 => "No error",
            1 => "Operation not permitted",
            2 => "No such file or directory",
            4 => "Interrupted function call",
            5 => "Input/output error",
            7 => "Arg list too long",
            9 => "Bad file descriptor",
            11 => "Resource temporarily unavailable",
            12 => "Not enough space",
            13 => "Permission denied",
            17 => "File exists",
            20 => "Not a directory",
            21 => "Is a directory",
            22 => "Invalid argument",
            24 => "Too many open files",
            28 => "No space left on device",
            30 => "Read-only file system",
            32 => "Broken pipe",
            33 => "Domain error",
            34 => "Result too large",
            41 => "Directory not empty",
            42 => "Illegal byte sequence",
            _ => "Unknown error",
        };

        private static ulong Number(long value) => (ulong)value;

        private static void AddMemory()
        {
            Add("malloc _malloc_base _malloc_dbg ??2@YAPEAX_K@Z ??2@YAPAXI@Z ??_U@YAPEAX_K@Z ??_U@YAPAXI@Z", c => c.Program.Heap.Allocate(c.Pointer(), false));
            Add("calloc _calloc_base", c =>
            {
                ulong count = c.Pointer(), size = c.Pointer();
                return size != 0 && count > int.MaxValue / size ? 0 : c.Program.Heap.Allocate(count * size, true);
            });
            Add("realloc _realloc_base", c =>
            {
                ulong address = c.Pointer(), size = c.Pointer();
                if (size == 0 && address != 0)
                {
                    c.Program.Heap.Free(address);
                    return 0;
                }

                return c.Program.Heap.Resize(address, size, false);
            });
            Add("_recalloc", c =>
            {
                ulong address = c.Pointer(), count = c.Pointer();
                return c.Program.Heap.Resize(address, count * c.Pointer(), true);
            });
            Add("free _free_base ??3@YAXPEAX@Z ??3@YAXPAX@Z ??3@YAXPEAX_K@Z ??3@YAXPAXI@Z ??_V@YAXPEAX@Z ??_V@YAXPAX@Z", c =>
            {
                c.Program.Heap.Free(c.Pointer());
                return 0;
            });
            Add("_msize", c => c.Program.Heap.SizeOf(c.Pointer()));
            Add("_aligned_malloc", c =>
            {
                // The start of the whole piece is kept in front of the part that is given
                ulong size = c.Pointer(), step = Math.Max(c.Pointer(), 16), piece = c.Program.Heap.Allocate(size + step + 16, false);
                if (piece == 0)
                {
                    return 0;
                }

                ulong given = piece + 16 + step - 1 & ~(step - 1);
                c.Memory.Write(given - 8, piece);
                return given;
            });
            Add("_aligned_free", c =>
            {
                ulong given = c.Pointer();
                c.Program.Heap.Free(given == 0 ? 0 : c.Memory.Read<ulong>(given - 8));
                return 0;
            });
            Add("_heapmin _heapchk _set_new_mode _set_new_handler _callnewh _query_new_mode", c => 0);
            Add("memcpy memmove", c =>
            {
                ulong target = c.Pointer(), source = c.Pointer();
                c.Memory.Copy(target, source, c.Size());
                return target;
            });
            Add("memcpy_s memmove_s", c =>
            {
                ulong target = c.Pointer();
                long room = c.Size();
                ulong source = c.Pointer();
                long count = c.Size();
                if (count > room)
                {
                    return OutOfRange;
                }

                c.Memory.Copy(target, source, count);
                return 0;
            });
            Add("memset", c =>
            {
                ulong target = c.Pointer();
                byte value = (byte)c.Int();
                c.Memory.Fill(target, value, c.Size());
                return target;
            });
            Add("memcmp", c =>
            {
                ulong a = c.Pointer(), b = c.Pointer();
                long count = c.Size();
                while (count > 0)
                {
                    ReadOnlySpan<byte> first = c.Memory.Part(a, count, false), second = c.Memory.Part(b, first.Length, false);
                    first = first.Slice(0, second.Length);
                    int same = first.CommonPrefixLength(second);
                    if (same < first.Length)
                    {
                        return Number(first[same] < second[same] ? -1 : 1);
                    }

                    a += (ulong)first.Length;
                    b += (ulong)first.Length;
                    count -= first.Length;
                }

                return 0;
            });
            Add("_memicmp", c =>
            {
                ulong a = c.Pointer(), b = c.Pointer();
                long count = c.Size();
                return Number(Compare(Encoding.Latin1.GetString(c.Memory.ReadBytes(a, count)), Encoding.Latin1.GetString(c.Memory.ReadBytes(b, count))));
            });
            Add("memchr", c =>
            {
                ulong place = c.Pointer();
                byte letter = (byte)c.Int();
                long count = c.Size();
                while (count > 0)
                {
                    ReadOnlySpan<byte> part = c.Memory.Part(place, count, false);
                    int found = part.IndexOf(letter);
                    if (found >= 0)
                    {
                        return place + (ulong)found;
                    }

                    place += (ulong)part.Length;
                    count -= part.Length;
                }

                return NotFound;
            });
        }

        private static string Letters(WindowsCall c, ulong address, bool isWide)
            => isWide ? c.Memory.ReadWide(address) : Encoding.Latin1.GetString(c.Memory.ReadBytes(address, c.Memory.LengthOf(address)));

        /// <summary>Text with one char for every unit of it, so that places in it are places in the memory.</summary>
        private static string Letters(WindowsCall c, bool isWide) => Letters(c, c.Pointer(), isWide);

        /// <summary>The first letters of a text that may go on, or have no end.</summary>
        private static string FirstLetters(WindowsCall c, ulong address, long most, bool isWide)
        {
            StringBuilder text = new StringBuilder();
            while (text.Length < most)
            {
                char letter = isWide ? (char)c.Memory.Read<ushort>(address) : (char)c.Memory.Read<byte>(address);
                if (letter == 0)
                {
                    break;
                }

                text.Append(letter);
                address += isWide ? 2ul : 1;
            }

            return text.ToString();
        }

        private static void Put(WindowsCall c, ulong address, string text, bool isWide)
            => c.Memory.Write(address, isWide ? Encoding.Unicode.GetBytes(text) : Encoding.Latin1.GetBytes(text));

        private static void AddText(bool isWide)
        {
            string name = isWide ? "wcs" : "str";
            ulong width = isWide ? 2ul : 1;
            ulong Found(ulong start, int place) => place < 0 ? NotFound : start + (ulong)place * width;

            Add(name + "len", c => (ulong)Letters(c, isWide).Length);
            Add(name + "nlen " + name + "nlen_s", c =>
            {
                ulong text = c.Pointer();
                return text == 0 ? 0 : (ulong)FirstLetters(c, text, c.Size(), isWide).Length;
            });
            Add(name + "cpy", c =>
            {
                ulong target = c.Pointer();
                Put(c, target, Letters(c, isWide) + "\0", isWide);
                return target;
            });
            Add(name + "cat", c =>
            {
                ulong target = c.Pointer();
                string text = Letters(c, isWide);
                Put(c, target + (ulong)Letters(c, target, isWide).Length * width, text + "\0", isWide);
                return target;
            });
            Add(name + "ncpy", c =>
            {
                ulong target = c.Pointer(), source = c.Pointer();
                long count = Math.Min(c.Size(), int.MaxValue / 4);
                string text = FirstLetters(c, source, count, isWide);
                Put(c, target, text, isWide);
                c.Memory.Fill(target + (ulong)text.Length * width, 0, (count - text.Length) * (long)width);
                return target;
            });
            Add(name + "ncat", c =>
            {
                ulong target = c.Pointer(), source = c.Pointer();
                string text = FirstLetters(c, source, c.Size(), isWide);
                Put(c, target + (ulong)Letters(c, target, isWide).Length * width, text + "\0", isWide);
                return target;
            });
            Add(name + "cpy_s", c =>
            {
                ulong target = c.Pointer();
                long room = c.Size();
                return PutChecked(c, target, room, Letters(c, isWide), isWide);
            });
            Add(name + "cat_s", c =>
            {
                ulong target = c.Pointer();
                long room = c.Size();
                return PutChecked(c, target, room, Letters(c, target, isWide) + Letters(c, isWide), isWide);
            });
            Add(name + "ncpy_s", c =>
            {
                ulong target = c.Pointer();
                long room = c.Size();
                ulong source = c.Pointer();
                long count = c.Size();
                return PutChecked(c, target, room, FirstLetters(c, source, count < 0 ? room - 1 : count, isWide), isWide);
            });
            Add(name + "ncat_s", c =>
            {
                ulong target = c.Pointer();
                long room = c.Size();
                ulong source = c.Pointer();
                long count = c.Size();
                string start = Letters(c, target, isWide);
                return PutChecked(c, target, room, start + FirstLetters(c, source, count < 0 ? room - start.Length - 1 : count, isWide), isWide);
            });
            Add(name + "cmp " + name + "coll _" + name + "coll", c => Number(Math.Sign(string.CompareOrdinal(Letters(c, isWide), Letters(c, isWide)))));
            Add(name + "ncmp _" + name + "ncoll", c =>
            {
                ulong a = c.Pointer(), b = c.Pointer();
                long count = c.Size();
                return Number(Math.Sign(string.CompareOrdinal(FirstLetters(c, a, count, isWide), FirstLetters(c, b, count, isWide))));
            });
            string ignoring = isWide ? "_wcsicmp wcsicmp _wcsicoll" : "_stricmp stricmp strcasecmp _strcmpi _stricoll";
            Add(ignoring, c => Number(Compare(Letters(c, isWide), Letters(c, isWide))));
            Add(isWide ? "_wcsnicmp wcsnicmp" : "_strnicmp strnicmp strncasecmp", c =>
            {
                ulong a = c.Pointer(), b = c.Pointer();
                long count = c.Size();
                return Number(Compare(FirstLetters(c, a, count, isWide), FirstLetters(c, b, count, isWide)));
            });
            Add(name + "chr", c => FindLetter(c, false, isWide));
            Add(name + "rchr", c => FindLetter(c, true, isWide));
            Add(name + "str", c =>
            {
                ulong text = c.Pointer();
                return Found(text, Letters(c, text, isWide).IndexOf(Letters(c, isWide), StringComparison.Ordinal));
            });
            Add(name + "pbrk", c =>
            {
                ulong text = c.Pointer();
                return Found(text, Letters(c, text, isWide).AsSpan().IndexOfAny(Letters(c, isWide)));
            });
            Add(name + "cspn", c =>
            {
                string text = Letters(c, isWide);
                int place = text.AsSpan().IndexOfAny(Letters(c, isWide));
                return (ulong)(place < 0 ? text.Length : place);
            });
            Add(name + "spn", c =>
            {
                string text = Letters(c, isWide), wanted = Letters(c, isWide);
                int count = 0;
                while (count < text.Length && wanted.Contains(text[count]))
                {
                    count++;
                }

                return (ulong)count;
            });
            Add(isWide ? "wcstok_s" : "strtok_s strtok_r", c =>
            {
                ulong text = c.Pointer();
                string ends = Letters(c, isWide);
                ulong rest = c.Pointer();
                ulong found = NextToken(c, text == 0 ? c.ReadPointer(rest) : text, ends, isWide, out ulong after);
                c.WritePointer(rest, after);
                return found;
            });
            Add(name + "tok", c =>
            {
                ulong text = c.Pointer();
                string ends = Letters(c, isWide);
                ulong found = NextToken(c, text == 0 ? c.Thread.Rest : text, ends, isWide, out ulong after);
                c.Thread.Rest = after;
                return found;
            });
            Add("_" + name + "dup " + name + "dup", c =>
            {
                string text = Letters(c, isWide) + "\0";
                ulong copy = c.Program.Heap.Allocate((ulong)text.Length * width, false);
                if (copy != 0)
                {
                    Put(c, copy, text, isWide);
                }

                return copy;
            });
            Add("_" + name + "rev", c => Change(c, isWide, text =>
            {
                char[] letters = text.ToCharArray();
                Array.Reverse(letters);
                return new string(letters);
            }));
            Add("_" + name + "upr " + name + "upr", c => Change(c, isWide, text => text.ToUpperInvariant()));
            Add("_" + name + "lwr " + name + "lwr", c => Change(c, isWide, text => text.ToLowerInvariant()));
            Add("_" + name + "upr_s", c => Change(c, isWide, text => text.ToUpperInvariant()) * 0);
            Add("_" + name + "lwr_s", c => Change(c, isWide, text => text.ToLowerInvariant()) * 0);
            Add(name + "xfrm", c =>
            {
                ulong target = c.Pointer();
                string text = Letters(c, isWide);
                if (c.Size() > text.Length)
                {
                    Put(c, target, text + "\0", isWide);
                }

                return (ulong)text.Length;
            });
            Add(isWide ? "_wgetenv" : "getenv", c =>
            {
                string variable = c.AnyText(isWide);
                return c.Program.Environment.TryGetValue(variable, out string value) ? c.Program.AllocateText(value, isWide) : 0;
            });
            Add(isWide ? "_wgetenv_s" : "getenv_s", c =>
            {
                ulong length = c.Pointer(), buffer = c.Pointer();
                long room = c.Size();
                bool isThere = c.Program.Environment.TryGetValue(c.AnyText(isWide), out string value);
                c.WritePointer(length, isThere ? (ulong)value.Length + 1 : 0);
                return isThere && buffer != 0 ? PutChecked(c, buffer, room, value, isWide) : 0;
            });
            Add(isWide ? "_wputenv" : "_putenv putenv", c =>
            {
                string[] parts = c.AnyText(isWide).Split('=', 2);
                c.Program.Environment[parts[0]] = parts.Length > 1 ? parts[1] : "";
                return 0;
            });
            Add(isWide ? "_wsystem" : "system", c => c.Pointer() == 0 ? 0 : CFileFunctions.SetError(c, 2));
            Add(isWide ? "_wsplitpath" : "_splitpath", c =>
            {
                SplitPath(c, isWide, false);
                return 0;
            });
            Add(isWide ? "_wsplitpath_s" : "_splitpath_s", c =>
            {
                SplitPath(c, isWide, true);
                return 0;
            });
            Add(isWide ? "_wcserror" : "strerror", c =>
            {
                string text = DescribeError(c.Int());
                return c.Program.AllocateText(text, isWide);
            });
            Add(isWide ? "_wcserror_s" : "strerror_s", c =>
            {
                ulong buffer = c.Pointer();
                long room = c.Size();
                return PutChecked(c, buffer, room, DescribeError(c.Int()), isWide);
            });
        }

        private static int Compare(string a, string b) => Math.Sign(string.Compare(a, b, StringComparison.OrdinalIgnoreCase));

        private static ulong PutChecked(WindowsCall c, ulong target, long room, string text, bool isWide)
        {
            if (target == 0 || room <= 0)
            {
                return 22;
            }

            bool fits = text.Length < room;
            Put(c, target, fits ? text + "\0" : "\0", isWide);
            return fits ? 0ul : OutOfRange;
        }

        private static ulong FindLetter(WindowsCall c, bool isLast, bool isWide)
        {
            ulong start = c.Pointer();
            string text = Letters(c, start, isWide) + "\0"; // the 0 at the end can be found too
            char letter = isWide ? (char)c.Int() : (char)(byte)c.Int();
            int place = isLast ? text.LastIndexOf(letter) : text.IndexOf(letter);
            return place < 0 ? NotFound : start + (ulong)(place * (isWide ? 2 : 1));
        }

        private static ulong NextToken(WindowsCall c, ulong start, string ends, bool isWide, out ulong after)
        {
            after = start;
            if (start == 0)
            {
                return 0;
            }

            string text = Letters(c, start, isWide);
            int width = isWide ? 2 : 1, first = 0;
            while (first < text.Length && ends.Contains(text[first]))
            {
                first++;
            }

            int last = first;
            while (last < text.Length && !ends.Contains(text[last]))
            {
                last++;
            }

            after = start + (ulong)(last * width);
            if (first == last)
            {
                return 0;
            }

            if (last < text.Length)
            {
                c.Memory.Fill(after, 0, width);
                after += (ulong)width;
            }

            return start + (ulong)(first * width);
        }

        private static ulong Change(WindowsCall c, bool isWide, Func<string, string> work)
        {
            ulong text = c.Pointer();
            Put(c, text, work(Letters(c, text, isWide)), isWide);
            return text;
        }

        private static void SplitPath(WindowsCall c, bool isWide, bool hasSizes)
        {
            string path = c.AnyText(isWide);
            int start = path.Length > 1 && path[1] == ':' ? 2 : 0;
            int name = Math.Max(start, path.LastIndexOfAny(new[] { '\\', '/' }) + 1), dot = path.LastIndexOf('.');
            dot = dot < name ? path.Length : dot;
            foreach (string part in new[] { path.Substring(0, start), path.Substring(start, name - start), path.Substring(name, dot - name), path.Substring(dot) })
            {
                ulong place = c.Pointer();
                if (hasSizes)
                {
                    c.Size();
                }

                if (place != 0)
                {
                    SystemFunctions.Fill(c, place, 260, part, isWide);
                }
            }
        }

        private static void AddNumbers(bool isWide)
        {
            string from = isWide ? "wcsto" : "strto";
            Add(isWide ? "_wtoi _wtol" : "atoi atol", c => (ulong)(int)ReadLong(c.TextOrNull(isWide) ?? "", 10, out _));
            Add(isWide ? "_wtoi64 _wtoll" : "_atoi64 atoll", c => c.ReturnLong(ReadLong(c.TextOrNull(isWide) ?? "", 10, out _)));
            Add(isWide ? "_wtof" : "atof", c =>
            {
                CNumbers.ReadDouble(c.TextOrNull(isWide) ?? "", out double value);
                return c.ReturnDouble(value);
            });
            Add($"{from}l", c => ReadWhole(c, isWide, true, false));
            Add($"{from}ul", c => ReadWhole(c, isWide, false, false));
            Add($"_{from}i64 {from}ll {from}imax", c => ReadWhole(c, isWide, true, true));
            Add($"_{from}ui64 {from}ull {from}umax", c => ReadWhole(c, isWide, false, true));
            Add($"{from}d {from}ld", c => c.ReturnDouble(ReadDecimal(c, isWide)));
            Add($"{from}f", c => c.ReturnSingle((float)ReadDecimal(c, isWide)));
            string mark = isWide ? "w" : "a";
            foreach ((string name, bool isSigned, bool isLong) in new[] { ($"_ito{mark}", true, false), ($"_lto{mark}", true, false), ($"_ulto{mark}", false, false), ($"_i64to{mark}", true, true), ($"_ui64to{mark}", false, true) })
            {
                Add(name + (name == "_itoa" ? " itoa" : ""), c =>
                {
                    long value = isLong ? c.Long() : isSigned ? c.Int() : c.UInt();
                    ulong buffer = c.Pointer();
                    SystemFunctions.Fill(c, buffer, 80, InRadix(value, c.Int(), isSigned), isWide);
                    return buffer;
                });
                Add(name + "_s", c =>
                {
                    long value = isLong ? c.Long() : isSigned ? c.Int() : c.UInt();
                    ulong buffer = c.Pointer();
                    long room = c.Size();
                    return PutChecked(c, buffer, room, InRadix(value, c.Int(), isSigned), isWide);
                });
            }
        }

        private static string InRadix(long value, int radix, bool isSigned)
        {
            bool isNegative = isSigned && radix == 10 && value < 0;
            ulong rest = isNegative ? 0 - (ulong)value : (ulong)value;
            if (isSigned && radix != 10 && value is < 0 and >= int.MinValue)
            {
                rest = (uint)value;
            }

            radix = Math.Clamp(radix, 2, 36);
            string text = "";
            do
            {
                text = "0123456789abcdefghijklmnopqrstuvwxyz"[(int)(rest % (ulong)radix)] + text;
                rest /= (ulong)radix;
            }
            while (rest != 0);
            return isNegative ? "-" + text : text;
        }

        private static long ReadLong(string text, int radix, out int length)
        {
            CNumbers.TryReadWhole(text, radix, out ulong value, out length, out _);
            return (long)value;
        }

        private static ulong ReadWhole(WindowsCall c, bool isWide, bool isSigned, bool isLong)
        {
            ulong start = c.Pointer(), end = c.Pointer();
            string text = Letters(c, start, isWide);
            CNumbers.TryReadWhole(text, c.Int(), out ulong value, out int length, out bool isTooLarge);
            if (end != 0)
            {
                c.WritePointer(end, start + (ulong)(length * (isWide ? 2 : 1)));
            }

            bool isNegative = text.AsSpan(0, length).TrimStart().StartsWith("-");
            ulong size = isNegative ? 0 - value : value;
            ulong most = isLong ? isSigned ? long.MaxValue : ulong.MaxValue : isSigned ? int.MaxValue : uint.MaxValue;
            if (isTooLarge || size > most + (isSigned && isNegative ? 1ul : 0))
            {
                CFileFunctions.SetError(c, OutOfRange);
                value = isSigned && isNegative ? 0 - most - 1 : most;
            }

            return isLong ? c.ReturnLong((long)value) : isSigned ? (ulong)(int)value : (uint)value;
        }

        private static double ReadDecimal(WindowsCall c, bool isWide)
        {
            ulong start = c.Pointer(), end = c.Pointer();
            int length = CNumbers.ReadDouble(Letters(c, start, isWide), out double value);
            if (end != 0)
            {
                c.WritePointer(end, start + (ulong)(length * (isWide ? 2 : 1)));
            }

            if (double.IsInfinity(value))
            {
                CFileFunctions.SetError(c, OutOfRange);
            }

            return value;
        }

        private static void AddLetters()
        {
            foreach ((string name, int types) in new[]
            {
                ("alpha", 0x103), ("digit", 4), ("alnum", 0x107), ("upper", 1), ("lower", 2), ("space", 8), ("punct", 0x10), ("cntrl", 0x20),
                ("xdigit", 0x80), ("print", 0x157), ("graph", 0x117),
            })
            {
                Add("is" + name, c => c.Int() is var letter and >= 0 and < 128 ? (ulong)(TextFunctions.TypeOf((char)letter) & types & (name == "print" && letter == '\t' ? 0 : 0xFFFF)) : 0);
                Add("isw" + name, c => (ulong)(TextFunctions.TypeOf((char)c.Int()) & types));
            }

            Add("isblank iswblank", c => c.Int() is ' ' or '\t' ? 1ul : 0);
            Add("iswctype", c =>
            {
                int type = TextFunctions.TypeOf((char)c.Int());
                return (ulong)(type & c.Int());
            });
            Add("_isctype", c =>
            {
                int letter = c.Int();
                return letter is >= 0 and < 128 ? (ulong)(TextFunctions.TypeOf((char)letter) & c.Int()) : 0;
            });
            Add("__isascii isascii", c => c.UInt() < 128 ? 1ul : 0);
            Add("toupper _toupper", c => ChangeLetter(c.Int(), 'a', -32));
            Add("tolower _tolower", c => ChangeLetter(c.Int(), 'A', 32));
            Add("towupper", c => char.ToUpperInvariant((char)c.Int()));
            Add("towlower", c => char.ToLowerInvariant((char)c.Int()));
        }

        private static ulong ChangeLetter(int letter, char first, int distance) => (ulong)(letter >= first && letter < first + 26 ? letter + distance : letter);

        /// <summary>Between text of one byte per letter and text of two. Every letter is UTF-8 on the short side.</summary>
        private static void AddConversions()
        {
            Add("mbstowcs", c =>
            {
                ulong target = c.Pointer();
                string text = c.Text();
                return PutPart(c, target, text, c.Size(), true);
            });
            Add("wcstombs", c =>
            {
                ulong target = c.Pointer();
                string text = c.Wide();
                return PutPart(c, target, text, c.Size(), false);
            });
            Add("mbstowcs_s", c => ConvertChecked(c, true));
            Add("wcstombs_s", c => ConvertChecked(c, false));
            Add("mbtowc mbrtowc", c =>
            {
                ulong target = c.Pointer(), source = c.Pointer();
                long most = c.Size();
                if (source == 0 || most <= 0)
                {
                    return 0;
                }

                byte first = c.Memory.Read<byte>(source);
                int length = first < 0x80 ? 1 : first >= 0xF0 ? 4 : first >= 0xE0 ? 3 : 2;
                string letter = Encoding.UTF8.GetString(c.Memory.ReadBytes(source, Math.Min(length, most)));
                if (target != 0)
                {
                    c.Memory.Write(target, (ushort)letter[0]);
                }

                return first == 0 ? 0 : (ulong)length;
            });
            Add("wctomb wcrtomb", c =>
            {
                ulong target = c.Pointer();
                byte[] bytes = Encoding.UTF8.GetBytes(((char)c.Int()).ToString());
                if (target == 0)
                {
                    return 0;
                }

                c.Memory.Write(target, bytes);
                return (ulong)bytes.Length;
            });
            Add("btowc", c => c.Int() is var letter and >= 0 and < 128 ? (ulong)letter : 0xFFFF);
            Add("wctob", c => c.Int() is var letter and >= 0 and < 128 ? (ulong)letter : ulong.MaxValue);
            Add("mblen", c => c.Pointer() is var text && text == 0 || c.Memory.Read<byte>(text) == 0 ? 0ul : 1);
            Add("___mb_cur_max_func", c => 1);
            Add("___lc_codepage_func", c => 0);
            Add("___lc_handle_func ___lc_collate_cp_func", c => 0);
            Add("_getmbcp _setmbcp _ismbblead _ismbclead", c => 0);
        }

        private static ulong PutPart(WindowsCall c, ulong target, string text, long room, bool isWide)
        {
            int length = isWide ? text.Length : Encoding.UTF8.GetByteCount(text);
            if (target == 0)
            {
                return (ulong)length;
            }

            byte[] bytes = isWide ? Encoding.Unicode.GetBytes(text + "\0") : Encoding.UTF8.GetBytes(text + "\0");
            c.Memory.Write(target, bytes.AsSpan(0, (int)Math.Min(bytes.Length, room * (isWide ? 2 : 1))));
            return (ulong)Math.Min(length, room);
        }

        private static ulong ConvertChecked(WindowsCall c, bool isWide)
        {
            ulong count = c.Pointer(), target = c.Pointer();
            long room = c.Size();
            string text = isWide ? c.Text() : c.Wide();
            int length = isWide ? text.Length : Encoding.UTF8.GetByteCount(text);
            if (count != 0)
            {
                c.WritePointer(count, (ulong)length + 1);
            }

            return target == 0 ? 0 : length >= room ? OutOfRange : PutPart(c, target, text, room, isWide) * 0;
        }

        private static void AddTime()
        {
            Add("time _time32", c => StoreTime(c, c.Is64));
            Add("_time64", c => StoreTime(c, true));
            Add("clock", c => (uint)c.Program.RunningMs);
            Add("difftime _difftime32", c =>
            {
                long end = c.Size();
                return c.ReturnDouble(end - c.Size());
            });
            Add("_difftime64", c =>
            {
                long end = c.Long();
                return c.ReturnDouble(end - c.Long());
            });
            foreach (string name in new[] { "localtime", "gmtime" })
            {
                Add(name + " _" + name + "32", c => SplitTime(c, c.Pointer(), 0, c.Is64));
                Add("_" + name + "64", c => SplitTime(c, c.Pointer(), 0, true));
                Add("_" + name + "32_s", c =>
                {
                    ulong target = c.Pointer();
                    return SplitTime(c, c.Pointer(), target, false) == 0 ? 22ul : 0;
                });
                Add("_" + name + "64_s", c =>
                {
                    ulong target = c.Pointer();
                    return SplitTime(c, c.Pointer(), target, true) == 0 ? 22ul : 0;
                });
            }

            Add("mktime _mktime32 _mkgmtime32", c =>
            {
                long seconds = JoinTime(c, c.Pointer());
                return c.Is64 ? (ulong)seconds : (uint)seconds;
            });
            Add("_mktime64 _mkgmtime64 _mkgmtime", c => c.ReturnLong(JoinTime(c, c.Pointer())));
            Add("_ftime64 _ftime64_s _ftime", c =>
            {
                ulong target = c.Pointer();
                c.Memory.Write(target, ToSeconds(c.Program.Host.Now));
                c.Memory.Write(target + 8, (ushort)c.Program.Host.Now.Millisecond);
                c.Memory.Write(target + 10, 0u);
                return 0;
            });
            Add("_timespec64_get timespec_get", c =>
            {
                ulong target = c.Pointer();
                DateTime now = c.Program.Host.Now;
                c.Memory.Write(target, ToSeconds(now));
                c.Memory.Write(target + 8, (int)(now.Ticks % TimeSpan.TicksPerSecond) * 100);
                return (ulong)c.Int();
            });
            Add("_tzset tzset", c => 0);
            Add("_get_timezone _get_daylight _get_dstbias", c =>
            {
                c.Memory.Write(c.Pointer(), 0);
                return 0;
            });
            Add("_tzname __tzname", c => c.Program.C.AllocateList(new List<string> { "UTC", "UTC" }, false));
        }

        private static ulong StoreTime(WindowsCall c, bool isLong)
        {
            ulong target = c.Pointer();
            long now = ToSeconds(c.Program.Host.Now);
            if (target != 0)
            {
                if (isLong)
                {
                    c.Memory.Write(target, now);
                }
                else
                {
                    c.Memory.Write(target, (int)now);
                }
            }

            return c.ReturnLong(now);
        }

        /// <summary>A place for the results of functions that give a pointer to something they keep themselves.</summary>
        private static ulong OwnPlace(WindowsCall c)
        {
            if (c.Thread.TextPlace == 0)
            {
                c.Thread.TextPlace = c.Program.Heap.Allocate(LineSize * 4, true);
            }

            return c.Thread.TextPlace;
        }

        private static ulong SplitTime(WindowsCall c, ulong source, ulong target, bool isLong)
        {
            long seconds = source == 0 ? -1 : isLong ? c.Memory.Read<long>(source) : c.Memory.Read<int>(source);
            if (seconds is < 0 or > 250_000_000_000)
            {
                return 0;
            }

            target = target == 0 ? OwnPlace(c) : target;
            DateTime time = DateTime.UnixEpoch.AddSeconds(seconds);
            int[] parts = { time.Second, time.Minute, time.Hour, time.Day, time.Month - 1, time.Year - 1900, (int)time.DayOfWeek, time.DayOfYear - 1, 0 };
            for (int n = 0; n < parts.Length; n++)
            {
                c.Memory.Write(target + (ulong)n * 4, parts[n]);
            }

            return target;
        }

        private static DateTime ReadTime(WindowsCall c, ulong source)
        {
            int Part(int n) => c.Memory.Read<int>(source + (ulong)n * 4);
            long months = (Part(5) + 1900L) * 12 + Part(4);
            return new DateTime((int)Math.Clamp(months / 12, 1, 9998), (int)(months % 12) + 1, 1)
                .AddDays(Part(3) - 1).AddHours(Part(2)).AddMinutes(Part(1)).AddSeconds(Part(0));
        }

        private static long JoinTime(WindowsCall c, ulong source)
        {
            DateTime time = ReadTime(c, source);
            long seconds = ToSeconds(time);
            ulong copy = OwnPlace(c);
            c.Memory.Write(copy + LineSize * 3, seconds);
            SplitTime(c, copy + LineSize * 3, source, true); // also corrects days such as the 32nd
            return seconds;
        }

        private static void AddTimeText(bool isWide)
        {
            Add(isWide ? "wcsftime" : "strftime", c =>
            {
                ulong target = c.Pointer();
                long room = c.Size();
                string format = c.AnyText(isWide), text = FormatTime(format, ReadTime(c, c.Pointer()));
                return PutChecked(c, target, room, text, isWide) == 0 ? (ulong)text.Length : 0;
            });
            string mark = isWide ? "_w" : "";
            Add(mark + "asctime", c => PutTime(c, ReadTime(c, c.Pointer()), isWide));
            Add(isWide ? "_wctime _wctime32" : "ctime _ctime32", c => ReadPlainTime(c, c.Is64, isWide));
            Add(isWide ? "_wctime64" : "_ctime64", c => ReadPlainTime(c, true, isWide));
            Add(isWide ? "_wstrdate" : "_strdate", c =>
            {
                ulong target = c.Pointer();
                Put(c, target, c.Program.Host.Now.ToString("MM'/'dd'/'yy", CultureInfo.InvariantCulture) + "\0", isWide);
                return target;
            });
            Add(isWide ? "_wstrtime" : "_strtime", c =>
            {
                ulong target = c.Pointer();
                Put(c, target, c.Program.Host.Now.ToString("HH':'mm':'ss", CultureInfo.InvariantCulture) + "\0", isWide);
                return target;
            });
        }

        private static ulong ReadPlainTime(WindowsCall c, bool isLong, bool isWide)
        {
            ulong source = c.Pointer();
            long seconds = isLong ? c.Memory.Read<long>(source) : c.Memory.Read<int>(source);
            return PutTime(c, DateTime.UnixEpoch.AddSeconds(Math.Clamp(seconds, 0, 250_000_000_000)), isWide);
        }

        private static ulong PutTime(WindowsCall c, DateTime time, bool isWide)
        {
            ulong place = OwnPlace(c) + LineSize;
            Put(c, place, FormatTime("%a %b %d %H:%M:%S %Y\n", time) + "\0", isWide);
            return place;
        }

        private static string FormatTime(string format, DateTime time)
        {
            StringBuilder text = new StringBuilder();
            string Two(int value) => value.ToString("00");
            for (int n = 0; n < format.Length; n++)
            {
                if (format[n] != '%' || n + 1 == format.Length)
                {
                    text.Append(format[n]);
                    continue;
                }

                n += format[n + 1] == '#' && n + 2 < format.Length ? 2 : 1;
                int weekday = (int)time.DayOfWeek, hour = time.Hour % 12 == 0 ? 12 : time.Hour % 12;
                text.Append(format[n] switch
                {
                    'a' => days[weekday].Substring(0, 3),
                    'A' => days[weekday],
                    'b' or 'h' => MonthName(time).Substring(0, 3),
                    'B' => MonthName(time),
                    'c' => FormatTime("%m/%d/%y %H:%M:%S", time),
                    'd' => Two(time.Day),
                    'D' or 'x' => FormatTime("%m/%d/%y", time),
                    'e' => time.Day.ToString().PadLeft(2),
                    'F' => FormatTime("%Y-%m-%d", time),
                    'H' => Two(time.Hour),
                    'I' => Two(hour),
                    'j' => time.DayOfYear.ToString("000"),
                    'm' => Two(time.Month),
                    'M' => Two(time.Minute),
                    'n' => "\n",
                    'p' => time.Hour < 12 ? "AM" : "PM",
                    'r' => FormatTime("%I:%M:%S %p", time),
                    'R' => FormatTime("%H:%M", time),
                    'S' => Two(time.Second),
                    't' => "\t",
                    'T' or 'X' => FormatTime("%H:%M:%S", time),
                    'u' => (weekday == 0 ? 7 : weekday).ToString(),
                    'U' => Two((time.DayOfYear + 6 - weekday) / 7),
                    'w' => weekday.ToString(),
                    'W' => Two((time.DayOfYear + 6 - (weekday + 6) % 7) / 7),
                    'y' => Two(time.Year % 100),
                    'Y' => time.Year.ToString(),
                    'z' => "+0000",
                    'Z' => "UTC",
                    '%' => "%",
                    _ => "",
                });
            }

            return text.ToString();
        }

        private static string MonthName(DateTime time) => CultureInfo.InvariantCulture.DateTimeFormat.GetMonthName(time.Month);

        /// <summary>What a program calls before and after its main function.</summary>
        private static void AddStart()
        {
            foreach (bool isWide in new[] { false, true })
            {
                Add(isWide ? "__wgetmainargs" : "__getmainargs", c =>
                {
                    ulong count = c.Pointer(), list = c.Pointer(), variables = c.Pointer();
                    CLibrary library = c.Program.C;
                    library.FillArguments(isWide);
                    c.Memory.Write(count, c.Memory.Read<int>(library.FindValue("__argc")));
                    c.WritePointer(list, c.ReadPointer(library.FindValue(isWide ? "__wargv" : "__argv")));
                    c.WritePointer(variables, c.ReadPointer(library.FindValue(isWide ? "_wenviron" : "_environ")));
                    return 0;
                });
                Add(isWide ? "_configure_wide_argv" : "_configure_narrow_argv", c =>
                {
                    c.Program.C.FillArguments(isWide);
                    return 0;
                });
                Add(isWide ? "_initialize_wide_environment" : "_initialize_narrow_environment", c =>
                {
                    c.Program.C.FillArguments(isWide);
                    return 0;
                });
                Add(isWide ? "_get_initial_wide_environment" : "_get_initial_narrow_environment", c =>
                {
                    c.Program.C.FillArguments(isWide);
                    return c.ReadPointer(c.Program.C.FindValue(isWide ? "_wenviron" : "_environ"));
                });
                Add(isWide ? "_get_wide_winmain_command_line" : "_get_narrow_winmain_command_line", c => c.Program.C.CommandLine(isWide));
            }

            foreach (string name in new[] { "_commode", "_fmode", "_environ", "_wenviron", "__initenv", "_acmdln", "_wcmdln", "_osver", "_winver", "_winmajor", "_winminor", "_pgmptr", "_wpgmptr" })
            {
                Add("__p_" + name, c => c.Program.C.FindValue(name));
            }

            Add("__p__iob", c => c.Program.C.StreamAddress(0));
            Add("__p__pctype", c => c.Program.C.FindValue("_pctype"));
            Add("__pctype_func", c => c.ReadPointer(c.Program.C.FindValue("_pctype")));
            Add("__p___mb_cur_max", c => c.Program.C.FindValue("__mb_cur_max"));
            foreach (string name in new[] { "__argc", "__argv", "__wargv" })
            {
                Add("__p_" + name, c =>
                {
                    c.Program.C.FillArguments(name == "__wargv");
                    return c.Program.C.FindValue(name);
                });
            }

            Add("_initterm", c => RunList(c, false));
            Add("_initterm_e", c => RunList(c, true));
            Add("atexit _crt_atexit _crt_at_quick_exit at_quick_exit", c =>
            {
                c.Program.C.AtExit.Push(c.Pointer());
                return 0;
            });
            Add("_onexit __dllonexit", c =>
            {
                ulong function = c.Pointer();
                c.Program.C.AtExit.Push(function);
                return function;
            });
            Add("_initialize_onexit_table", c =>
            {
                c.Memory.Fill(c.Pointer(), 0, c.Program.PointerSize * 3);
                return 0;
            });
            Add("_register_onexit_function", c =>
            {
                c.Pointer();
                c.Program.C.AtExit.Push(c.Pointer());
                return 0;
            });
            Add("_execute_onexit_table _register_thread_local_exe_atexit_callback __cxa_thread_atexit", c => 0);
            Add("exit", c =>
            {
                uint code = c.UInt();
                RunAtExit(c);
                throw new ProgramExit(code);
            });
            Add("_exit _Exit quick_exit", c => throw new ProgramExit(c.UInt()));
            Add("_cexit _c_exit", c =>
            {
                RunAtExit(c);
                return 0;
            });
            Add("_amsg_exit", c => throw new ProgramFault($"Its C library stopped it with error {c.Int()}"));
            Add("abort ?terminate@@YAXXZ terminate", c =>
            {
                c.Program.Screen.Flush();
                throw new ProgramFault("It found a mistake in itself and stopped");
            });
            Add("_purecall", c => throw new ProgramFault("It called a function that does not exist"));
            Add("_invalid_parameter_noinfo _invalid_parameter_noinfo_noreturn _invoke_watson", c => throw new ProgramFault("It gave a wrong value to its C library"));
            Add("_assert", c => throw new ProgramFault($"It found a mistake in itself: {c.Text()}"));
            Add("_wassert", c => throw new ProgramFault($"It found a mistake in itself: {c.Wide()}"));
        }

        private static ulong RunList(WindowsCall c, bool stopsAtError)
        {
            ulong place = c.Pointer(), end = c.Pointer();
            for (; place < end; place += (ulong)c.Program.PointerSize)
            {
                ulong function = c.ReadPointer(place);
                uint result = function == 0 ? 0 : (uint)c.Program.Call(c.Thread, function);
                if (stopsAtError && result != 0)
                {
                    return result;
                }
            }

            return 0;
        }

        private static void RunAtExit(WindowsCall c)
        {
            while (c.Program.C.AtExit.TryPop(out ulong function))
            {
                if (function != 0)
                {
                    c.Program.Call(c.Thread, function);
                }
            }
        }

        private static void AddSettings()
        {
            Add("_errno", c => c.Program.C.ErrorPlace(c.Thread));
            Add("__doserrno", c => c.Program.C.ErrorPlace(c.Thread) + 8);
            Add("_get_errno", c =>
            {
                c.Memory.Write(c.Pointer(), c.Memory.Read<int>(c.Program.C.ErrorPlace(c.Thread)));
                return 0;
            });
            Add("_set_errno", c =>
            {
                CFileFunctions.SetError(c, c.Int());
                return 0;
            });

            // Things that sanCore does not need to do anything for
            Add("__set_app_type _set_app_type __setusermatherr _lock _unlock _set_error_mode _configthreadlocale _set_invalid_parameter_handler "
                + "_set_thread_local_invalid_parameter_handler _set_abort_behavior _set_purecall_handler _CrtSetReportMode _CrtSetDbgFlag __vcrt_InitializeCriticalSectionEx "
                + "__security_init_cookie _fpreset _set_printf_count_output _set_se_translator __std_type_info_destroy_list __crt_debugger_hook "
                + "__telemetry_main_invoke_trigger __telemetry_main_return_trigger ??1type_info@@UEAA@XZ ??1type_info@@UAE@XZ ?_set_new_mode@@YAHH@Z", c => 0);
            Add("signal", c => 0);
            Add("raise", c => throw new ProgramFault("It stopped itself"));
            Add("_controlfp _control87 _controlfp_s __control87_2 _statusfp _clearfp", c => 0x9001F);
            Add("setlocale", c =>
            {
                c.Int();
                string wanted = c.TextOrNull(false);
                return wanted is null or "" or "C" ? c.Program.AllocateText("C", false) : 0;
            });
            Add("_wsetlocale", c =>
            {
                c.Int();
                string wanted = c.TextOrNull(true);
                return wanted is null or "" or "C" ? c.Program.AllocateText("C", true) : 0;
            });
            Add("localeconv", c =>
            {
                ulong place = c.Program.Heap.Allocate(160, true), width = (ulong)c.Program.PointerSize, empty = c.Program.AllocateText("", false);
                for (ulong n = 0; n < 10; n++)
                {
                    c.WritePointer(place + n * width, n == 0 ? c.Program.AllocateText(".", false) : empty);
                }

                c.Memory.Fill(place + width * 10, 127, 8);
                return place;
            });
            Add("getpid _getpid", c => WindowsHandles.ProcessNumber);
            Add("_beep", c => 0);
            Add("_sleep", c =>
            {
                c.Wait(c.Int());
                return 0;
            });
            Add("_beginthreadex", c =>
            {
                c.Pointer();
                uint size = c.UInt();
                ulong function = c.Pointer(), argument = c.Pointer();
                uint how = c.UInt();
                return SyncFunctions.StartThread(c, size, function, argument, how, c.Pointer());
            });
            Add("_beginthread", c =>
            {
                ulong function = c.Pointer();
                uint size = c.UInt();
                return SyncFunctions.StartThread(c, size, function, c.Pointer(), 0, 0) is var handle && handle == 0 ? ulong.MaxValue : handle;
            });
            Add("_endthreadex", c =>
            {
                SyncFunctions.EndThread(c, c.UInt());
                return 0;
            });
            Add("_endthread", c =>
            {
                SyncFunctions.EndThread(c, 0);
                return 0;
            });
        }

        private static void AddSorting()
        {
            Add("rand", c =>
            {
                c.Thread.Random = c.Thread.Random * 214013 + 2531011;
                return c.Thread.Random >> 16 & 0x7FFF;
            });
            Add("srand", c =>
            {
                c.Thread.Random = c.UInt();
                return 0;
            });
            Add("rand_s", c =>
            {
                byte[] bytes = new byte[4];
                c.Program.Host.FillRandom(bytes);
                c.Memory.Write(c.Pointer(), bytes);
                return 0;
            });
            Add("abs labs", c => (ulong)Math.Abs((long)c.Int()));
            Add("_abs64 llabs", c => c.ReturnLong(c.Long() is var value && value < 0 ? 0 - value : value));
            Add("div", c =>
            {
                int a = c.Int(), b = c.Int();
                if (b == 0)
                {
                    throw new ProgramFault("It divided by zero");
                }

                return c.ReturnLong((long)(a % b) << 32 | (uint)(a / b));
            });
            Add("_rotl _lrotl", c =>
            {
                uint value = c.UInt();
                return uint.RotateLeft(value, c.Int());
            });
            Add("_rotr _lrotr", c =>
            {
                uint value = c.UInt();
                return uint.RotateRight(value, c.Int());
            });
            Add("_rotl64", c =>
            {
                ulong value = (ulong)c.Long();
                return c.ReturnLong((long)ulong.RotateLeft(value, c.Int()));
            });
            Add("_rotr64", c =>
            {
                ulong value = (ulong)c.Long();
                return c.ReturnLong((long)ulong.RotateRight(value, c.Int()));
            });
            Add("_byteswap_ulong", c => System.Buffers.Binary.BinaryPrimitives.ReverseEndianness(c.UInt()));
            Add("_byteswap_uint64", c => c.ReturnLong(System.Buffers.Binary.BinaryPrimitives.ReverseEndianness(c.Long())));
            Add("qsort", c =>
            {
                ulong start = c.Pointer();
                long count = c.Size(), size = c.Size();
                ulong compare = c.Pointer();
                Sort(c, start, count, (ulong)size, (a, b) => (int)c.Program.Call(c.Thread, compare, a, b));
                return 0;
            });
            Add("qsort_s", c =>
            {
                ulong start = c.Pointer();
                long count = c.Size(), size = c.Size();
                ulong compare = c.Pointer(), context = c.Pointer();
                Sort(c, start, count, (ulong)size, (a, b) => (int)c.Program.Call(c.Thread, compare, context, a, b));
                return 0;
            });
            Add("bsearch", c =>
            {
                ulong key = c.Pointer(), start = c.Pointer();
                long high = c.Size() - 1, low = 0, size = c.Size();
                ulong compare = c.Pointer();
                while (low <= high)
                {
                    long middle = (low + high) / 2;
                    ulong place = start + (ulong)(middle * size);
                    int order = (int)c.Program.Call(c.Thread, compare, key, place);
                    if (order == 0)
                    {
                        return place;
                    }

                    (low, high) = order < 0 ? (low, middle - 1) : (middle + 1, high);
                }

                return NotFound;
            });
        }

        /// <summary>Sorts by merging, on a copy: the compare function of the program can be wrong without harm.</summary>
        private static void Sort(WindowsCall c, ulong start, long count, ulong size, Func<ulong, ulong, int> compare)
        {
            if (count < 2 || size == 0)
            {
                return;
            }

            if (count > 1 << 26 || size > int.MaxValue / (ulong)count || !WindowsProgram.HasMemoryFor(count * (16 + (long)size)))
            {
                throw new ProgramFault("It asked to sort a list that is too long");
            }

            ulong[] order = new ulong[count], other = new ulong[count];
            for (long n = 0; n < count; n++)
            {
                order[n] = start + (ulong)n * size;
            }

            for (long width = 1; width < count; width *= 2)
            {
                for (long first = 0; first < count; first += width * 2)
                {
                    long middle = Math.Min(first + width, count), end = Math.Min(first + width * 2, count), a = first, b = middle;
                    for (long n = first; n < end; n++)
                    {
                        bool takesFirst = a < middle && (b >= end || compare(order[a], order[b]) <= 0);
                        other[n] = takesFirst ? order[a++] : order[b++];
                    }
                }

                (order, other) = (other, order);
            }

            byte[] sorted = new byte[count * (long)size];
            for (long n = 0; n < count; n++)
            {
                c.Memory.Read(order[n], sorted.AsSpan((int)(n * (long)size), (int)size));
            }

            c.Memory.Write(start, sorted);
        }
    }
}
