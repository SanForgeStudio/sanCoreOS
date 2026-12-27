/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System;
using System.Text;

namespace sanCore.windows
{
    /// <summary>The functions of the C library that print, read and use files.</summary>
    public static class CFileFunctions
    {
        private const ulong AtEnd = ulong.MaxValue; // EOF, which is -1
        private const ulong Failed = ulong.MaxValue;
        private const int EndFlag = 0x10, ErrorFlag = 0x20;
        private const int NoEntry = 2, BadFile = 9, NoMemory = 12, NoAccess = 13, Exists = 17, BadValue = 22, TooMany = 24;

        private static void Add(string names, WindowsFunction work) => WindowsCalls.AddC(names, work);

        public static void AddAll()
        {
            AddPrinting();
            AddScanning();
            AddLetters();
            AddStreams();
            AddNumbered();
            AddFolders();
        }

        public static ulong SetError(WindowsCall c, int error)
        {
            c.Memory.Write(c.Program.C.ErrorPlace(c.Thread), error);
            return Failed;
        }

        private static ulong SetError(WindowsCall c, WindowsError error) => SetError(c, error switch
        {
            WindowsError.FileNotFound or WindowsError.PathNotFound => NoEntry,
            WindowsError.FileExists or WindowsError.AlreadyExists => Exists,
            WindowsError.NoMemory => NoMemory,
            WindowsError.FolderNotEmpty => 41,
            _ => NoAccess,
        });

        private static CStream StreamOf(WindowsCall c)
        {
            c.Program.Handles.Reader = c.Thread;
            return c.Program.C.StreamAt(c.Pointer());
        }

        private static ulong Print(WindowsCall c, CStream stream, string text)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(text);
            return stream != null && stream.Write(bytes) ? (ulong)bytes.Length : AtEnd;
        }

        /// <summary>Puts text in a buffer that may be too small. Returns the length of the whole text, or -1 when it did not fit.</summary>
        private static ulong Store(WindowsCall c, ulong buffer, long room, string text, bool isWide, bool tellsLength)
        {
            byte[] bytes = isWide ? Encoding.Unicode.GetBytes(text) : Encoding.UTF8.GetBytes(text);
            int width = isWide ? 2 : 1, length = bytes.Length / width;
            if (buffer == 0 || room <= 0)
            {
                return tellsLength || room == 0 && buffer == 0 ? (ulong)length : Failed;
            }

            bool fits = length < room;
            int stored = (int)Math.Min(length, tellsLength ? room - 1 : room);
            c.Memory.Write(buffer, bytes.AsSpan(0, stored * width));
            if (stored < room)
            {
                c.Memory.Fill(buffer + (ulong)(stored * width), 0, width);
            }

            return fits || tellsLength || length == room ? (ulong)length : Failed;
        }

        private static string Format(WindowsCall c, bool isWide, bool isList)
        {
            string format = c.AnyText(isWide);
            return CFormat.Print(format, isList ? c.List() : c, isWide, true);
        }

        private static void AddPrinting()
        {
            foreach (bool isList in new[] { false, true })
            {
                Add(isList ? "vsnprintf" : "snprintf", c =>
                {
                    ulong buffer = c.Pointer();
                    long room = c.Size();
                    return Store(c, buffer, room, Format(c, false, isList), false, true);
                });
            }

            foreach (bool isWide in new[] { false, true })
            {
                string mark = isWide ? "w" : "";
                foreach (bool isList in new[] { false, true })
                {
                    string start = isList ? "v" : "";
                    Add($"{start}{mark}printf _{start}{mark}printf_s {start}{mark}printf_s", c => Print(c, c.Program.C.StreamOf(1), Format(c, isWide, isList)));
                    Add($"{start}f{mark}printf {start}f{mark}printf_s", c =>
                    {
                        CStream stream = StreamOf(c);
                        return Print(c, stream, Format(c, isWide, isList));
                    });
                    string whole = isWide ? $"_{start}swprintf" : $"{start}sprintf";
                    Add(whole, c =>
                    {
                        ulong buffer = c.Pointer();
                        return Store(c, buffer, int.MaxValue, Format(c, isWide, isList), isWide, true);
                    });
                    Add(isWide ? $"_{start}snwprintf {start}swprintf" : $"_{start}snprintf", c =>
                    {
                        ulong buffer = c.Pointer();
                        long room = c.Size();
                        return Store(c, buffer, room, Format(c, isWide, isList), isWide, false);
                    });
                    Add(isWide ? $"{start}swprintf_s" : $"{start}sprintf_s", c =>
                    {
                        ulong buffer = c.Pointer();
                        long room = c.Size();
                        return Store(c, buffer, room, Format(c, isWide, isList), isWide, false);
                    });
                    Add(isWide ? $"_{start}snwprintf_s" : $"_{start}snprintf_s", c =>
                    {
                        ulong buffer = c.Pointer();
                        long room = c.Size(), most = c.Size();
                        string text = Format(c, isWide, isList);
                        bool isCut = text.Length > Math.Min(room - 1, most & long.MaxValue);
                        Store(c, buffer, room, isCut ? text.Substring(0, (int)Math.Min(room - 1, most & long.MaxValue)) : text, isWide, true);
                        return isCut ? Failed : (ulong)text.Length;
                    });
                    Add($"_{start}sc{mark}printf", c => (ulong)Format(c, isWide, isList).Length);
                }

                // The newer library has one function for each group, with the options first
                Add($"__stdio_common_vf{mark}printf __stdio_common_vf{mark}printf_s", c =>
                {
                    c.Long();
                    CStream stream = StreamOf(c);
                    return Print(c, stream, NewFormat(c, isWide));
                });
                Add($"__stdio_common_vs{mark}printf", c =>
                {
                    long options = c.Long();
                    ulong buffer = c.Pointer();
                    long room = c.Size();
                    return Store(c, buffer, buffer == 0 ? 0 : room, NewFormat(c, isWide), isWide, (options & 1) == 0);
                });
                Add($"__stdio_common_vs{mark}printf_s", c =>
                {
                    c.Long();
                    ulong buffer = c.Pointer();
                    long room = c.Size();
                    return Store(c, buffer, room, NewFormat(c, isWide), isWide, false);
                });
                Add($"__stdio_common_vsn{mark}printf_s", c =>
                {
                    c.Long();
                    ulong buffer = c.Pointer();
                    long room = c.Size(), most = c.Size() & long.MaxValue;
                    string text = NewFormat(c, isWide);
                    bool isCut = text.Length > Math.Min(room - 1, most);
                    Store(c, buffer, room, isCut ? text.Substring(0, (int)Math.Min(room - 1, most)) : text, isWide, true);
                    return isCut ? Failed : (ulong)text.Length;
                });
            }
        }

        private static string NewFormat(WindowsCall c, bool isWide)
        {
            string format = c.AnyText(isWide);
            c.Pointer(); // the language
            return CFormat.Print(format, c.List(), isWide, false);
        }

        private static void AddScanning()
        {
            Add("scanf", c => Scan(c, c.Program.C.StreamOf(0), c.Text(), c));
            Add("fscanf", c =>
            {
                CStream stream = StreamOf(c);
                return Scan(c, stream, c.Text(), c);
            });
            Add("sscanf", c =>
            {
                string text = c.Text();
                return ScanString(text, c.Text(), c, false);
            });
            Add("swscanf", c =>
            {
                string text = c.Wide();
                return ScanString(text, c.Wide(), c, true);
            });
            Add("vsscanf", c =>
            {
                string text = c.Text(), format = c.Text();
                return ScanString(text, format, c.List(), false);
            });
            Add("__stdio_common_vfscanf", c =>
            {
                c.Long();
                CStream stream = StreamOf(c);
                string format = c.Text();
                c.Pointer();
                return Scan(c, stream, format, c.List());
            });
            Add("__stdio_common_vsscanf", c =>
            {
                c.Long();
                string text = c.Text();
                c.Size();
                string format = c.Text();
                c.Pointer();
                return ScanString(text, format, c.List(), false);
            });
        }

        private static ulong Scan(WindowsCall c, CStream stream, string format, WindowsCall arguments)
        {
            c.Program.Handles.Reader = c.Thread;
            return (ulong)(long)CFormat.Scan(stream.ReadByte, stream.Return, format, arguments, false);
        }

        private static ulong ScanString(string text, string format, WindowsCall arguments, bool isWide)
        {
            int place = 0;
            return (ulong)(long)CFormat.Scan(() => place < text.Length ? text[place++] : -1, letter => place -= letter < 0 ? 0 : 1, format, arguments, isWide);
        }

        private static void AddLetters()
        {
            Add("puts", c => PrintLine(c, c.TextOrNull(false)));
            Add("_putws", c => PrintLine(c, c.TextOrNull(true)));
            Add("putchar _fputchar", c => PutByte(c, c.Int(), c.Program.C.StreamOf(1)));
            Add("putwchar _fputwchar", c =>
            {
                int letter = c.Int();
                Print(c, c.Program.C.StreamOf(1), ((char)letter).ToString());
                return (ulong)letter;
            });
            Add("fputc putc _putc_nolock _fputc_nolock", c =>
            {
                int letter = c.Int();
                return PutByte(c, letter, StreamOf(c));
            });
            Add("_flsbuf", c =>
            {
                int letter = c.Int();
                return PutByte(c, letter, StreamOf(c));
            });
            Add("fputwc putwc", c =>
            {
                int letter = c.Int();
                return Print(c, StreamOf(c), ((char)letter).ToString()) == AtEnd ? 0xFFFF : (ulong)letter;
            });
            Add("fputs", c =>
            {
                ulong text = c.Pointer();
                byte[] bytes = c.Memory.ReadBytes(text, c.Memory.LengthOf(text));
                return StreamOf(c) is { } stream && stream.Write(bytes) ? 0 : AtEnd;
            });
            Add("fputws", c =>
            {
                string text = c.Wide();
                return Print(c, StreamOf(c), text) == AtEnd ? AtEnd : 0;
            });
            Add("fgetc getc _getc_nolock _fgetc_nolock _filbuf", c => GetByte(c, StreamOf(c)));
            Add("getchar _fgetchar", c =>
            {
                c.Program.Handles.Reader = c.Thread;
                return GetByte(c, c.Program.C.StreamOf(0));
            });
            Add("fgetwc getwc", c => GetByte(c, StreamOf(c)) is var letter && letter == AtEnd ? 0xFFFF : letter);
            Add("getwchar", c => GetByte(c, c.Program.C.StreamOf(0)) is var letter && letter == AtEnd ? 0xFFFF : letter);
            Add("ungetc ungetwc", c =>
            {
                int letter = c.Int();
                StreamOf(c)?.Return(letter);
                return (ulong)letter;
            });
            Add("fgets", c =>
            {
                ulong buffer = c.Pointer();
                int room = c.Int();
                return GetLine(c, StreamOf(c), buffer, room, false, true);
            });
            Add("fgetws", c =>
            {
                ulong buffer = c.Pointer();
                int room = c.Int();
                return GetLine(c, StreamOf(c), buffer, room, true, true);
            });
            Add("gets", c =>
            {
                c.Program.Handles.Reader = c.Thread;
                return GetLine(c, c.Program.C.StreamOf(0), c.Pointer(), int.MaxValue, false, false);
            });
            Add("gets_s", c =>
            {
                c.Program.Handles.Reader = c.Thread;
                ulong buffer = c.Pointer();
                return GetLine(c, c.Program.C.StreamOf(0), buffer, (int)Math.Min(c.Size(), int.MaxValue), false, false);
            });
            Add("perror", c =>
            {
                string text = c.TextOrNull(false);
                string what = CFunctions.DescribeError(c.Memory.Read<int>(c.Program.C.ErrorPlace(c.Thread)));
                Print(c, c.Program.C.StreamOf(2), (string.IsNullOrEmpty(text) ? "" : text + ": ") + what + "\n");
                return 0;
            });

            // One key without Enter: sanCore only gives whole lines, so this is the first letter of one
            Add("_getch _getche _getwch getch", c =>
            {
                c.Program.Handles.Reader = c.Thread;
                ulong letter = GetByte(c, c.Program.C.StreamOf(0));
                return letter == '\n' ? '\r' : letter;
            });
            Add("_kbhit kbhit", c => c.Program.Handles.Get<KeyboardFile>(c.Program.Handles.Input, null) is { HasText: true } ? 1ul : 0);
            Add("_putch putch", c => PutByte(c, c.Int(), c.Program.C.StreamOf(1)));
        }

        private static ulong PrintLine(WindowsCall c, string text) => Print(c, c.Program.C.StreamOf(1), (text ?? "(null)") + "\n");

        private static ulong PutByte(WindowsCall c, int letter, CStream stream)
        {
            bool isDone = stream != null && stream.Write(new[] { (byte)letter });
            return isDone ? (ulong)(letter & 0xFF) : AtEnd;
        }

        private static ulong GetByte(WindowsCall c, CStream stream)
        {
            int letter = stream?.ReadByte() ?? -1;
            MarkState(c, stream);
            return (ulong)(long)letter;
        }

        private static ulong GetLine(WindowsCall c, CStream stream, ulong buffer, int room, bool isWide, bool keepsEnd)
        {
            int count = 0, letter = 0, width = isWide ? 2 : 1;
            while (count < room - 1 && letter != '\n' && stream != null)
            {
                letter = stream.ReadByte();
                if (letter < 0 || letter == '\n' && !keepsEnd)
                {
                    break;
                }

                ulong place = buffer + (ulong)(count++ * width);
                if (isWide)
                {
                    c.Memory.Write(place, (ushort)letter);
                }
                else
                {
                    c.Memory.Write(place, (byte)letter);
                }
            }

            MarkState(c, stream);
            if (count == 0 && (letter < 0 || stream == null))
            {
                return 0;
            }

            c.Memory.Fill(buffer + (ulong)(count * width), 0, width);
            return buffer;
        }

        /// <summary>Old programs look in the FILE themselves to see whether it is at its end.</summary>
        private static void MarkState(WindowsCall c, CStream stream)
        {
            if (stream is { IsAtEnd: true } or { HasFailed: true })
            {
                c.Memory.Write(stream.Address + (c.Is64 ? 24ul : 12), (stream.IsAtEnd ? EndFlag : 0) | (stream.HasFailed ? ErrorFlag : 0));
            }
        }

        private static void AddStreams()
        {
            Add("__iob_func", c => c.Program.C.StreamAddress(0));
            Add("__acrt_iob_func", c => c.Program.C.StreamAddress(c.Int()));
            foreach (bool isWide in new[] { false, true })
            {
                string mark = isWide ? "_w" : "";
                Add($"{mark}fopen", c =>
                {
                    string name = c.AnyText(isWide);
                    return OpenStream(c, name, c.AnyText(isWide))?.Address ?? 0;
                });
                Add($"{mark}fopen_s", c =>
                {
                    ulong result = c.Pointer();
                    string name = c.AnyText(isWide);
                    CStream stream = OpenStream(c, name, c.AnyText(isWide));
                    c.WritePointer(result, stream?.Address ?? 0);
                    return stream == null ? c.Memory.Read<uint>(c.Program.C.ErrorPlace(c.Thread)) : 0;
                });
                Add(isWide ? "_wfsopen" : "_fsopen", c =>
                {
                    string name = c.AnyText(isWide);
                    return OpenStream(c, name, c.AnyText(isWide))?.Address ?? 0;
                });
                Add($"{mark}freopen", c =>
                {
                    string name = c.TextOrNull(isWide), how = c.AnyText(isWide);
                    CStream stream = StreamOf(c), opened = name == null ? null : OpenStream(c, name, how);
                    if (stream == null || opened == null)
                    {
                        return 0;
                    }

                    stream.File.Uses--;
                    stream.File = opened.File;
                    stream.File.Uses++;
                    stream.IsText = opened.IsText;
                    c.Program.C.Remove(opened);
                    return stream.Address;
                });
            }

            Add("fclose", c =>
            {
                CStream stream = StreamOf(c);
                if (stream == null)
                {
                    return AtEnd;
                }

                c.Program.C.Remove(stream);
                return 0;
            });
            Add("_fcloseall", c =>
            {
                c.Program.C.FlushAll();
                return 0;
            });
            Add("fflush _flushall _fflush_nolock", c =>
            {
                // To the screen of sanCore now. Files go to the disk when they are closed, or the program would wait for it all the time.
                c.Program.Screen.Flush();
                return 0;
            });
            Add("fread _fread_nolock", c =>
            {
                ulong buffer = c.Pointer(), size = c.Pointer(), count = c.Pointer();
                return ReadMany(c, StreamOf(c), buffer, size, count);
            });
            Add("fread_s", c =>
            {
                ulong buffer = c.Pointer();
                c.Pointer();
                ulong size = c.Pointer(), count = c.Pointer();
                return ReadMany(c, StreamOf(c), buffer, size, count);
            });
            Add("fwrite _fwrite_nolock", c =>
            {
                ulong buffer = c.Pointer(), size = c.Pointer(), count = c.Pointer();
                CStream stream = StreamOf(c);
                if (size == 0 || count == 0)
                {
                    return 0;
                }

                bool isDone = stream != null && stream.Write(c.Memory.ReadBytes(buffer, (long)(size * count)));
                return isDone ? count : 0;
            });
            Add("fseek", c =>
            {
                CStream stream = StreamOf(c);
                int distance = c.Int();
                return stream != null && stream.Seek(distance, c.Int()) ? 0 : SetError(c, BadValue);
            });
            Add("_fseeki64 fseeko64", c =>
            {
                CStream stream = StreamOf(c);
                long distance = c.Long();
                return stream != null && stream.Seek(distance, c.Int()) ? 0 : SetError(c, BadValue);
            });
            Add("ftell", c => (ulong)(StreamOf(c)?.Tell() ?? -1));
            Add("_ftelli64 ftello64", c => c.ReturnLong(StreamOf(c)?.Tell() ?? -1));
            Add("fgetpos", c =>
            {
                CStream stream = StreamOf(c);
                c.Memory.Write(c.Pointer(), stream?.Tell() ?? 0);
                return stream == null ? Failed : 0;
            });
            Add("fsetpos", c =>
            {
                CStream stream = StreamOf(c);
                return stream != null && stream.Seek(c.Memory.Read<long>(c.Pointer()), 0) ? 0 : Failed;
            });
            Add("rewind", c =>
            {
                CStream stream = StreamOf(c);
                stream?.Seek(0, 0);
                if (stream != null)
                {
                    stream.HasFailed = false;
                }

                return 0;
            });
            Add("feof", c => StreamOf(c) is { IsAtEnd: true } ? 1ul : 0);
            Add("ferror", c => StreamOf(c) is { HasFailed: false } ? 0ul : 1);
            Add("clearerr", c =>
            {
                if (StreamOf(c) is { } stream)
                {
                    stream.IsAtEnd = stream.HasFailed = false;
                    c.Memory.Write(stream.Address + (c.Is64 ? 24ul : 12), 0);
                }

                return 0;
            });
            Add("setvbuf setbuf _set_fmode _setmaxstdio _lock_file _unlock_file", c => 0);
            Add("_fileno fileno", c => (ulong)(StreamOf(c)?.Number ?? -1));
            Add("tmpfile", c =>
            {
                CStream stream = OpenStream(c, "tmp" + (Environment.TickCount64 & 0xFFFFFF).ToString("x") + ".tmp", "w+b");
                if (stream?.File is DiskFile file)
                {
                    file.IsGoneAfterClose = true;
                }

                return stream?.Address ?? 0;
            });
        }

        private static ulong ReadMany(WindowsCall c, CStream stream, ulong buffer, ulong size, ulong count)
        {
            if (stream == null || size == 0 || count == 0)
            {
                return 0;
            }

            ulong total = size * count, done = 0;
            for (; done < total; done++)
            {
                int letter = stream.ReadByte();
                if (letter < 0)
                {
                    break;
                }

                c.Memory.Write(buffer + done, (byte)letter);
            }

            MarkState(c, stream);
            return done / size;
        }

        private static CStream OpenStream(WindowsCall c, string name, string mode)
        {
            bool canChange = mode.Contains('+'), isAppending = mode.StartsWith('a'), isNew = mode.StartsWith('w');
            bool isText = !mode.Contains('b') && c.Memory.Read<int>(c.Program.C.FindValue("_fmode")) != 0x8000;
            return Open(c, name, canChange || isAppending || isNew, isNew ? mode.Contains('x') ? 1 : 2 : isAppending ? 4 : 3, isText, isAppending);
        }

        private static CStream Open(WindowsCall c, string name, bool canWrite, int how, bool isText, bool isAppending)
        {
            WindowsFile file = FileFunctions.Open(c.Program, name, canWrite, how, out WindowsError error);
            if (file == null)
            {
                SetError(c, error);
                return null;
            }

            if (file is DiskFile disk)
            {
                disk.IsAppending = isAppending;
            }

            CStream stream = c.Program.C.Add(file, isText, name);
            if (stream == null)
            {
                file.Close();
                SetError(c, TooMany);
            }

            return stream;
        }

        /// <summary>The functions that know a file by a small number.</summary>
        private static void AddNumbered()
        {
            foreach (bool isWide in new[] { false, true })
            {
                Add(isWide ? "_wopen" : "_open open", c =>
                {
                    string name = c.AnyText(isWide);
                    return OpenNumbered(c, name, c.Int());
                });
                Add(isWide ? "_wsopen" : "_sopen", c =>
                {
                    string name = c.AnyText(isWide);
                    return OpenNumbered(c, name, c.Int());
                });
                Add(isWide ? "_wsopen_s" : "_sopen_s", c =>
                {
                    ulong result = c.Pointer();
                    string name = c.AnyText(isWide);
                    ulong number = OpenNumbered(c, name, c.Int());
                    c.Memory.Write(result, (int)number);
                    return number == Failed ? c.Memory.Read<uint>(c.Program.C.ErrorPlace(c.Thread)) : 0;
                });
                Add(isWide ? "_waccess" : "_access access", c =>
                {
                    FileFacts? facts = FileFunctions.FactsOf(c.Program, c.AnyText(isWide));
                    bool wantsWrite = (c.Int() & 2) != 0;
                    return facts == null ? SetError(c, NoEntry) : wantsWrite && facts.Value.IsReadOnly ? SetError(c, NoAccess) : 0;
                });
                Add(isWide ? "_wunlink _wremove" : "_unlink unlink remove", c =>
                    FileFunctions.Delete(c, c.AnyText(isWide)) != 0 ? 0 : SetError(c, (WindowsError)c.Program.GetLastError(c.Thread)));
                Add(isWide ? "_wrename" : "rename", c =>
                {
                    string from = c.AnyText(isWide);
                    return FileFunctions.Move(c, from, c.AnyText(isWide), false) != 0 ? 0 : SetError(c, (WindowsError)c.Program.GetLastError(c.Thread));
                });
                Add(isWide ? "_wmkdir" : "_mkdir mkdir", c =>
                    FileFunctions.MakeFolder(c, c.AnyText(isWide)) != 0 ? 0 : SetError(c, (WindowsError)c.Program.GetLastError(c.Thread)));
                Add(isWide ? "_wrmdir" : "_rmdir rmdir", c =>
                    FileFunctions.RemoveFolder(c, c.AnyText(isWide)) != 0 ? 0 : SetError(c, (WindowsError)c.Program.GetLastError(c.Thread)));
                Add(isWide ? "_wchdir" : "_chdir chdir", c => FileFunctions.SetFolder(c, c.AnyText(isWide)) != 0 ? 0 : SetError(c, NoEntry));
                Add(isWide ? "_wgetcwd" : "_getcwd getcwd", c =>
                {
                    ulong buffer = c.Pointer();
                    int room = c.Int();
                    string folder = c.Program.Paths.Current;
                    return buffer == 0 ? c.Program.AllocateText(folder, isWide) : SystemFunctions.Fill(c, buffer, (uint)room, folder, isWide) < (uint)room ? buffer : 0;
                });
                Add(isWide ? "_wfullpath" : "_fullpath", c =>
                {
                    ulong buffer = c.Pointer();
                    string path = c.Program.Paths.Full(c.AnyText(isWide));
                    uint room = c.UInt();
                    return buffer == 0 ? c.Program.AllocateText(path, isWide) : SystemFunctions.Fill(c, buffer, room, path, isWide) < room ? buffer : 0;
                });
                Add(isWide ? "_wchmod" : "_chmod chmod", c => FileFunctions.FactsOf(c.Program, c.AnyText(isWide)) == null ? SetError(c, NoEntry) : 0);
            }

            Add("_close close", c =>
            {
                CStream stream = NumberedOf(c);
                if (stream == null)
                {
                    return SetError(c, BadFile);
                }

                c.Program.C.Remove(stream);
                return 0;
            });
            Add("_read read", c =>
            {
                CStream stream = NumberedOf(c);
                ulong buffer = c.Pointer();
                return stream == null ? SetError(c, BadFile) : stream.File.IsConsole
                    ? (ulong)FileFunctions.ReadInto(c.Memory, stream.File, buffer, c.UInt())
                    : ReadMany(c, stream, buffer, 1, c.UInt());
            });
            Add("_write write", c =>
            {
                CStream stream = NumberedOf(c);
                ulong buffer = c.Pointer();
                uint count = c.UInt();
                return stream != null && stream.Write(c.Memory.ReadBytes(buffer, count)) ? count : SetError(c, BadFile);
            });
            Add("_lseek lseek", c =>
            {
                CStream stream = NumberedOf(c);
                int distance = c.Int();
                return stream != null && stream.Seek(distance, c.Int()) ? (ulong)stream.Tell() : SetError(c, BadFile);
            });
            Add("_lseeki64", c =>
            {
                CStream stream = NumberedOf(c);
                long distance = c.Long();
                return stream != null && stream.Seek(distance, c.Int()) ? c.ReturnLong(stream.Tell()) : c.ReturnLong((long)SetError(c, BadFile));
            });
            Add("_tell", c => (ulong)(NumberedOf(c)?.Tell() ?? -1));
            Add("_telli64", c => c.ReturnLong(NumberedOf(c)?.Tell() ?? -1));
            Add("_filelength", c => (ulong)(NumberedOf(c)?.File.Length ?? -1));
            Add("_filelengthi64", c => c.ReturnLong(NumberedOf(c)?.File.Length ?? -1));
            Add("_eof", c => NumberedOf(c) is { } stream && stream.Tell() >= stream.File.Length ? 1ul : 0);
            Add("_isatty isatty", c => NumberedOf(c)?.File.IsConsole == true ? 0x40ul : 0);
            Add("_commit _chsize_s", c => 0);
            Add("_setmode setmode", c =>
            {
                CStream stream = NumberedOf(c);
                int mode = c.Int();
                if (stream == null)
                {
                    return SetError(c, BadFile);
                }

                bool wasText = stream.IsText;
                stream.IsText = mode != 0x8000;
                return wasText ? 0x4000ul : 0x8000;
            });
            Add("_dup", c =>
            {
                CStream stream = NumberedOf(c);
                if (stream == null)
                {
                    return SetError(c, BadFile);
                }

                stream.File.Uses++;
                return (ulong)(c.Program.C.Add(stream.File, stream.IsText, stream.Name)?.Number ?? -1);
            });
            Add("_dup2", c =>
            {
                CStream from = NumberedOf(c), to = NumberedOf(c);
                if (from == null || to == null)
                {
                    return SetError(c, BadFile);
                }

                to.File.Uses--;
                to.File = from.File;
                to.File.Uses++;
                return 0;
            });
            Add("_fdopen fdopen _wfdopen", c => NumberedOf(c)?.Address ?? 0);
            Add("_get_osfhandle", c =>
            {
                CStream stream = NumberedOf(c);
                if (stream == null)
                {
                    return SetError(c, BadFile);
                }

                return stream.Number switch
                {
                    0 => c.Program.Handles.Input,
                    1 => c.Program.Handles.Output,
                    2 => c.Program.Handles.Error,
                    _ => c.Program.Handles.HandleOf(stream.File),
                };
            });
            Add("_open_osfhandle", c =>
            {
                WindowsFile file = c.Program.Handles.Get<WindowsFile>(c.Pointer(), c.Thread);
                bool isText = (c.Int() & 0x4000) != 0;
                if (file == null)
                {
                    return SetError(c, BadFile);
                }

                return (ulong)(c.Program.C.Add(file, isText, "")?.Number ?? -1);
            });
        }

        private static CStream NumberedOf(WindowsCall c)
        {
            c.Program.Handles.Reader = c.Thread;
            return c.Program.C.StreamOf(c.Int());
        }

        private static ulong OpenNumbered(WindowsCall c, string name, int flags)
        {
            bool canWrite = (flags & 3) != 0, isMade = (flags & 0x100) != 0, isEmptied = (flags & 0x200) != 0, isOnlyNew = (flags & 0x400) != 0;
            int how = isMade ? isOnlyNew ? 1 : isEmptied ? 2 : 4 : isEmptied ? 5 : 3;
            CStream stream = Open(c, name, canWrite || isMade, how, (flags & 0x8000) == 0, (flags & 8) != 0);
            return stream == null ? Failed : (ulong)stream.Number;
        }

        private static void AddFolders()
        {
            // There are many of these, for each width of the time and of the size
            foreach (bool isWide in new[] { false, true })
            {
                string mark = isWide ? "_w" : "_";
                foreach ((string end, bool isNewTime, bool isSize64) in new[] { ("", false, false), ("32", false, false), ("64", true, true), ("i64", false, true), ("64i32", true, false), ("32i64", false, true) })
                {
                    // Without a number it is what was usual: a time of 32 bits in programs of 32 bits
                    bool isUsualTime = end is "" or "i64";
                    Add($"{mark}stat{end}", c =>
                    {
                        string name = c.AnyText(isWide);
                        FileFacts? facts = FileFunctions.FactsOf(c.Program, name);
                        if (facts == null)
                        {
                            return SetError(c, NoEntry);
                        }

                        WriteStat(c, c.Pointer(), facts.Value, isNewTime || isUsualTime && c.Is64, isSize64);
                        return 0;
                    });
                    if (!isWide)
                    {
                        Add($"_fstat{end}", c =>
                        {
                            CStream stream = NumberedOf(c);
                            if (stream == null)
                            {
                                return SetError(c, BadFile);
                            }

                            FileFacts facts = new FileFacts { Size = stream.File.Length, Changed = c.Program.Host.Now, IsConsole = stream.File.IsConsole };
                            WriteStat(c, c.Pointer(), facts, isNewTime || isUsualTime && c.Is64, isSize64);
                            return 0;
                        });
                    }

                    Add($"{mark}findfirst{end}", c =>
                    {
                        SearchObject search = FileFunctions.Search(c.Program, c.AnyText(isWide), out WindowsError error);
                        if (search == null)
                        {
                            return SetError(c, error);
                        }

                        WriteFound(c, search, c.Pointer(), isNewTime || isUsualTime && c.Is64, isSize64, isWide);
                        return c.Program.Handles.Add(search);
                    });
                    Add($"{mark}findnext{end}", c =>
                    {
                        SearchObject search = c.Program.Handles.Get<SearchObject>(c.Pointer(), c.Thread);
                        return search != null && WriteFound(c, search, c.Pointer(), isNewTime || isUsualTime && c.Is64, isSize64, isWide) ? 0 : SetError(c, NoEntry);
                    });
                }
            }

            Add("_findclose", c => c.Program.Handles.Close(c.Pointer()) ? 0 : Failed);
            Add("_getdrive", c => (ulong)(c.Program.Paths.Current[0] - 'A' + 1));
        }

        private static void WriteStat(WindowsCall c, ulong address, FileFacts facts, bool isTime64, bool isSize64)
        {
            int mode = facts.IsConsole ? 0x2000 : facts.IsFolder ? 0x4040 : 0x8000;
            c.Memory.Fill(address, 0, 36);
            c.Memory.Write(address + 6, (ushort)(mode | 0x100 | (facts.IsReadOnly ? 0 : 0x80)));
            c.Memory.Write(address + 8, (ushort)1);
            ulong place = address + 20;
            if (isSize64)
            {
                place += 4;
                c.Memory.Write(place, facts.Size);
                place += 8;
            }
            else
            {
                c.Memory.Write(place, (uint)facts.Size);
                place += 4;
            }

            for (int n = 0; n < 3; n++)
            {
                WriteSeconds(c, ref place, facts.Changed, isTime64);
            }
        }

        private static void WriteSeconds(WindowsCall c, ref ulong place, DateTime time, bool isTime64)
        {
            long seconds = CFunctions.ToSeconds(time);
            if (isTime64)
            {
                c.Memory.Write(place, seconds);
                place += 8;
            }
            else
            {
                c.Memory.Write(place, (int)seconds);
                place += 4;
            }
        }

        private static bool WriteFound(WindowsCall c, SearchObject search, ulong address, bool isTime64, bool isSize64, bool isWide)
        {
            if (!search.Left.TryDequeue(out FileFacts facts))
            {
                return false;
            }

            c.Memory.Write(address, facts.IsFolder ? 0x10u : 0x20u);
            ulong place = address + (isTime64 ? 8ul : 4);
            for (int n = 0; n < 3; n++)
            {
                WriteSeconds(c, ref place, facts.Changed, isTime64);
            }

            if (isSize64)
            {
                place = place + 7 & ~7ul;
                c.Memory.Write(place, facts.Size);
                place += 8;
            }
            else
            {
                c.Memory.Write(place, (uint)facts.Size);
                place += 4;
            }

            SystemFunctions.Fill(c, place, 260, facts.Name, isWide);
            return true;
        }
    }
}
