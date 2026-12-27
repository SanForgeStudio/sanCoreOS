/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;

namespace sanCore.windows
{
    /// <summary>The functions of Windows about memory, libraries, time, settings and the program itself.</summary>
    public static class SystemFunctions
    {
        private const uint Reserve = 0x2000, Commit = 0x1000, Release = 0x8000;
        private const uint ReadWrite = 4;
        private const long TicksTo1601 = 504911232000000000;
        private const uint NoFolder = 0x80070002; // a program then uses its own folder
        private const int PageSize = 4096;

        private static void Add(string name, int slots, WindowsFunction work) => WindowsCalls.Add(name, slots, work);

        public static void AddAll()
        {
            AddMemory();
            AddLibraries();
            AddTime();
            AddProcess();
            AddOther();
        }

        public static void WriteTime(GuestMemory memory, ulong address, DateTime time)
        {
            memory.Write(address, (ushort)time.Year);
            memory.Write(address + 2, (ushort)time.Month);
            memory.Write(address + 4, (ushort)time.DayOfWeek);
            memory.Write(address + 6, (ushort)time.Day);
            memory.Write(address + 8, (ushort)time.Hour);
            memory.Write(address + 10, (ushort)time.Minute);
            memory.Write(address + 12, (ushort)time.Second);
            memory.Write(address + 14, (ushort)time.Millisecond);
        }

        /// <summary>Time as Windows counts it: steps of 100 nanoseconds since the year 1601.</summary>
        public static long ToFileTime(DateTime time) => time.Ticks - TicksTo1601;

        public static DateTime FromFileTime(long time) => new DateTime(Math.Clamp(time, 0, DateTime.MaxValue.Ticks - TicksTo1601) + TicksTo1601);

        private static void AddMemory()
        {
            Add("GetProcessHeap", 0, c => WindowsHandles.Heap);
            Add("HeapCreate", 3, c => WindowsHandles.Heap);
            Add("HeapDestroy", 1, c => 1);
            Add("HeapSetInformation", 4, c => 1);
            Add("HeapValidate", 3, c => 1);
            Add("HeapCompact", 2, c => 1 << 20);
            Add("HeapLock", 1, c => 1);
            Add("HeapUnlock", 1, c => 1);
            Add("HeapAlloc", 3, c =>
            {
                c.Pointer();
                bool isCleared = (c.UInt() & 8) != 0;
                return OrNoMemory(c, c.Program.Heap.Allocate(c.Pointer(), isCleared));
            });
            Add("HeapReAlloc", 4, c =>
            {
                c.Pointer();
                uint flags = c.UInt();
                ulong address = c.Pointer(), size = c.Pointer();
                if ((flags & 0x10) != 0 && size > c.Program.Heap.SizeOf(address))
                {
                    return c.Fail(WindowsError.NoMemory); // it may not move, and here it always does
                }

                return OrNoMemory(c, c.Program.Heap.Resize(address, size, (flags & 8) != 0));
            });
            Add("HeapFree", 3, c =>
            {
                c.Pointer();
                c.Pointer();
                c.Program.Heap.Free(c.Pointer());
                return 1;
            });
            Add("HeapSize", 3, c =>
            {
                c.Pointer();
                c.Pointer();
                return c.Program.Heap.SizeOf(c.Pointer());
            });
            Add("LocalAlloc", 2, c =>
            {
                bool isCleared = (c.UInt() & 0x40) != 0;
                return OrNoMemory(c, c.Program.Heap.Allocate(c.Pointer(), isCleared));
            });
            Add("GlobalAlloc", 2, WindowsCalls.WorkOf(WindowsCalls.NumberAt(Place("LocalAlloc"))));
            Add("LocalFree", 1, Free);
            Add("GlobalFree", 1, Free);
            Add("CoTaskMemFree", 1, Free);
            Add("GlobalLock", 1, c => c.Pointer());
            Add("GlobalUnlock", 1, c => 1);
            Add("VirtualAlloc", 4, VirtualAlloc);
            Add("VirtualFree", 3, VirtualFree);
            Add("VirtualProtect", 4, c =>
            {
                c.Pointer();
                c.Pointer();
                c.Pointer();
                c.Memory.Write(c.Pointer(), ReadWrite);
                c.Program.ForgetCode();
                return 1;
            });
            Add("VirtualQuery", 3, VirtualQuery);
            Add("FlushInstructionCache", 3, c =>
            {
                c.Program.ForgetCode();
                return 1;
            });
            Add("GlobalMemoryStatusEx", 1, c =>
            {
                ulong status = c.Pointer(), free = (ulong)Math.Max(0, WindowsProgram.FreeMemory());
                c.Memory.Write(status + 4, 50u);
                for (ulong n = 0; n < 6; n++)
                {
                    c.Memory.Write(status + 8 + n * 8, n % 2 == 0 ? Math.Min(free * 2, 1ul << 40) : Math.Min(free, 1ul << 40));
                }

                return 1;
            });
        }

        private static ulong Place(string name) => WindowsCalls.TryFind(false, name, out ulong place) ? place : 0;

        private static ulong OrNoMemory(WindowsCall c, ulong address) => address == 0 ? c.Fail(WindowsError.NoMemory) : address;

        private static ulong Free(WindowsCall c)
        {
            c.Program.Heap.Free(c.Pointer());
            return 0;
        }

        private static ulong VirtualAlloc(WindowsCall c)
        {
            ulong address = c.Pointer();
            long size = c.Size();
            uint how = c.UInt();
            Dictionary<ulong, long> regions = c.Program.Regions;
            if (size <= 0)
            {
                return c.Fail(WindowsError.BadParameter);
            }

            if (address != 0 && c.Program.RegionOf(address) != 0)
            {
                // A part of a place that it asked for before. Blocks that are there already stay as they are.
                ulong last = address + (ulong)size - 1;
                for (ulong block = address / GuestMemory.BlockSize; block <= last / GuestMemory.BlockSize; block++)
                {
                    ulong place = block * GuestMemory.BlockSize;
                    if ((how & Commit) != 0 && !c.Memory.Has(place) && !c.Memory.Map(place, GuestMemory.BlockSize))
                    {
                        return c.Fail(WindowsError.NoMemory);
                    }
                }

                return address / PageSize * PageSize;
            }

            ulong wanted = address / GuestMemory.BlockSize * GuestMemory.BlockSize;
            ulong found = c.Memory.Reserve(wanted, size);
            if (found == 0 || (how & Commit) != 0 && !c.Memory.Map(found, size))
            {
                c.Memory.Unreserve(found, size);
                return c.Fail(WindowsError.NoMemory);
            }

            regions[found] = size;
            return found;
        }

        private static ulong VirtualFree(WindowsCall c)
        {
            ulong address = c.Pointer();
            long size = c.Size();
            uint how = c.UInt();
            ulong region = c.Program.RegionOf(address);
            if (region == 0)
            {
                return c.Fail(WindowsError.BadParameter);
            }

            if ((how & Release) != 0)
            {
                size = c.Program.Regions[region];
                c.Memory.Free(region, size);
                c.Memory.Unreserve(region, size);
                c.Program.Regions.Remove(region);
            }
            else if (size >= GuestMemory.BlockSize)
            {
                // Only whole blocks can be given back
                ulong first = (address + GuestMemory.BlockSize - 1) / GuestMemory.BlockSize * GuestMemory.BlockSize;
                long whole = ((long)(address + (ulong)size - first)) / GuestMemory.BlockSize * GuestMemory.BlockSize;
                if (whole > 0)
                {
                    c.Memory.Free(first, whole);
                }
            }

            c.Program.ForgetCode();
            return 1;
        }

        private static ulong VirtualQuery(WindowsCall c)
        {
            ulong address = c.Pointer(), info = c.Pointer(), width = c.Is64 ? 8ul : 4ul;
            ulong page = address / PageSize * PageSize, start = page, size = PageSize;
            uint kind = 0x20000;
            bool isThere = c.Memory.Has(address);
            foreach (PeImage image in c.Program.Images)
            {
                if (address >= image.Base && address < image.Base + (ulong)image.Size)
                {
                    (start, kind, size) = (image.Base, 0x1000000, image.Base + (ulong)image.Size - page);
                }
            }

            foreach (GuestThread thread in c.Program.Threads)
            {
                if (address >= thread.StackLow && address < thread.StackLow + (ulong)thread.StackSize)
                {
                    (start, size) = (thread.StackLow, thread.StackLow + (ulong)thread.StackSize - page);
                }
            }

            c.Memory.Fill(info, 0, c.Is64 ? 48 : 28);
            c.WritePointer(info, page);
            c.WritePointer(info + width, isThere ? start : 0);
            c.Memory.Write(info + width * 2, 0x40u);
            c.WritePointer(info + width * 3, size);
            c.Memory.Write(info + width * 4, isThere ? Commit : 0x10000u);
            c.Memory.Write(info + width * 4 + 4, isThere ? 0x40u : 1u); // everything can be read, changed and run
            c.Memory.Write(info + width * 4 + 8, isThere ? kind : 0);
            return c.Is64 ? 48ul : 28ul;
        }

        private static void AddLibraries()
        {
            foreach (bool isWide in new[] { false, true })
            {
                string end = isWide ? "W" : "A";
                Add("GetModuleHandle" + end, 1, c => ModuleOf(c, c.TextOrNull(isWide), false));
                Add("GetModuleHandleEx" + end, 3, c =>
                {
                    uint how = c.UInt();
                    ulong name = c.Pointer(), result = c.Pointer(), module = c.Program.Main.Base;
                    if ((how & 4) != 0)
                    {
                        module = 0;
                        foreach (PeImage image in c.Program.Images)
                        {
                            module = name >= image.Base && name < image.Base + (ulong)image.Size ? image.Base : module;
                        }
                    }
                    else if (name != 0)
                    {
                        module = ModuleOf(c, isWide ? c.Memory.ReadWide(name) : c.Memory.ReadText(name), false);
                    }

                    c.WritePointer(result, module);
                    return module == 0 ? c.Fail(WindowsError.ModuleNotFound) : 1;
                });
                Add("LoadLibrary" + end, 1, c => ModuleOf(c, c.TextOrNull(isWide), true));
                Add("LoadLibraryEx" + end, 3, c => ModuleOf(c, c.TextOrNull(isWide), true));
                Add("GetModuleFileName" + end, 3, c =>
                {
                    ulong module = c.Pointer(), buffer = c.Pointer();
                    string path = c.Program.Path;
                    foreach (PeImage image in c.Program.Images)
                    {
                        if (image.Base == module && image != c.Program.Main)
                        {
                            path = path.Substring(0, path.LastIndexOf('\\') + 1) + image.Name + ".dll";
                        }
                    }

                    return Fill(c, buffer, c.UInt(), path, isWide);
                });
            }

            Add("FreeLibrary", 1, c => 1);
            Add("DisableThreadLibraryCalls", 1, c => 1);
            Add("SetDefaultDllDirectories", 1, c => 1);
            Add("SetDllDirectoryW", 1, c => 1);
            Add("GetProcAddress", 2, c =>
            {
                ulong module = c.Pointer(), name = c.Pointer();
                string text = name >> 16 == 0 ? null : c.Memory.ReadText(name);
                ulong found = 0;
                foreach (PeImage image in c.Program.Images)
                {
                    if (image.Base == module)
                    {
                        found = image.FindExport(text, (int)name, out _);
                    }
                }

                if (found == 0 && c.Program.NameOfModule(module) is { } library)
                {
                    found = c.Program.FindFunction(library, text ?? WindowsLibraries.NameOf(library, (int)name));
                }

                return found == 0 ? c.Fail(WindowsError.FunctionNotFound) : found;
            });
        }

        private static ulong ModuleOf(WindowsCall c, string name, bool isLoading)
        {
            if (name == null)
            {
                return c.Program.Main.Base;
            }

            string library = PeImage.LibraryName(name);
            foreach (PeImage image in c.Program.Images)
            {
                if (image.Name == library || image == c.Program.Main && library == image.Name + ".exe")
                {
                    return image.Base;
                }
            }

            if (WindowsLibraries.Has(library))
            {
                return c.Program.ModuleFor(library);
            }

            PeImage loaded = isLoading ? c.Program.LoadLibrary(library, c.Thread) : null;
            return loaded == null ? c.Fail(WindowsError.ModuleNotFound) : loaded.Base;
        }

        /// <summary>Puts text in a buffer of the program. Returns its length, or how large the buffer has to be.</summary>
        public static ulong Fill(WindowsCall c, ulong buffer, uint size, string text, bool isWide)
        {
            int length = isWide ? text.Length : Encoding.UTF8.GetByteCount(text);
            if (length >= size)
            {
                c.Program.SetLastError(c.Thread, WindowsError.BufferTooSmall);
                return (ulong)length + 1;
            }

            if (isWide)
            {
                c.Memory.WriteWide(buffer, text);
            }
            else
            {
                c.Memory.WriteText(buffer, text);
            }

            return (ulong)length;
        }

        private static void AddTime()
        {
            Add("GetTickCount", 0, c => (uint)Environment.TickCount64);
            Add("GetTickCount64", 0, c => c.ReturnLong(Environment.TickCount64));
            Add("timeGetTime", 0, c => (uint)Environment.TickCount64);
            Add("timeBeginPeriod", 1, c => 0);
            Add("timeEndPeriod", 1, c => 0);
            Add("QueryPerformanceCounter", 1, c =>
            {
                c.Memory.Write(c.Pointer(), Stopwatch.GetTimestamp());
                return 1;
            });
            Add("QueryPerformanceFrequency", 1, c =>
            {
                c.Memory.Write(c.Pointer(), Stopwatch.Frequency);
                return 1;
            });
            WindowsFunction fileTime = c =>
            {
                c.Memory.Write(c.Pointer(), ToFileTime(c.Program.Host.Now));
                return 0;
            };
            Add("GetSystemTimeAsFileTime", 1, fileTime);
            Add("GetSystemTimePreciseAsFileTime", 1, fileTime);
            WindowsFunction time = c =>
            {
                WriteTime(c.Memory, c.Pointer(), c.Program.Host.Now);
                return 0;
            };
            Add("GetLocalTime", 1, time);
            Add("GetSystemTime", 1, time); // sanCore has one time: that of the clock on the screen
            Add("GetTimeZoneInformation", 1, c =>
            {
                c.Memory.Fill(c.Pointer(), 0, 172);
                return 0;
            });
            Add("GetDynamicTimeZoneInformation", 1, c =>
            {
                c.Memory.Fill(c.Pointer(), 0, 432);
                return 0;
            });
            Add("FileTimeToSystemTime", 2, c =>
            {
                long value = c.Memory.Read<long>(c.Pointer());
                WriteTime(c.Memory, c.Pointer(), FromFileTime(value));
                return 1;
            });
            Add("SystemTimeToFileTime", 2, c =>
            {
                ulong from = c.Pointer();
                int[] parts = new int[8];
                for (int n = 0; n < 8; n++)
                {
                    parts[n] = c.Memory.Read<ushort>(from + (ulong)n * 2);
                }

                if (parts[0] is < 1601 or > 9999 || parts[1] is < 1 or > 12 || parts[3] < 1 || parts[3] > DateTime.DaysInMonth(parts[0], parts[1])
                    || parts[4] > 23 || parts[5] > 59 || parts[6] > 59 || parts[7] > 999)
                {
                    return c.Fail(WindowsError.BadParameter);
                }

                c.Memory.Write(c.Pointer(), ToFileTime(new DateTime(parts[0], parts[1], parts[3], parts[4], parts[5], parts[6], parts[7])));
                return 1;
            });
            WindowsFunction copyTime = c =>
            {
                long value = c.Memory.Read<long>(c.Pointer());
                c.Memory.Write(c.Pointer(), value);
                return 1;
            };
            Add("FileTimeToLocalFileTime", 2, copyTime);
            Add("LocalFileTimeToFileTime", 2, copyTime);
            WindowsFunction copySystemTime = c =>
            {
                c.Pointer();
                ulong from = c.Pointer();
                c.Memory.Copy(c.Pointer(), from, 16);
                return 1;
            };
            Add("SystemTimeToTzSpecificLocalTime", 3, copySystemTime);
            Add("TzSpecificLocalTimeToSystemTime", 3, copySystemTime);
            Add("CompareFileTime", 2, c =>
            {
                long a = c.Memory.Read<long>(c.Pointer());
                return (ulong)(long)a.CompareTo(c.Memory.Read<long>(c.Pointer()));
            });
            Add("FileTimeToDosDateTime", 3, c =>
            {
                DateTime value = FromFileTime(c.Memory.Read<long>(c.Pointer()));
                c.Memory.Write(c.Pointer(), (ushort)(Math.Max(0, value.Year - 1980) << 9 | value.Month << 5 | value.Day));
                c.Memory.Write(c.Pointer(), (ushort)(value.Hour << 11 | value.Minute << 5 | value.Second / 2));
                return 1;
            });
            Add("DosDateTimeToFileTime", 3, c =>
            {
                int date = c.Int() & 0xFFFF, clock = c.Int() & 0xFFFF;
                int year = 1980 + (date >> 9), month = Math.Clamp(date >> 5 & 15, 1, 12);
                DateTime value = new DateTime(year, month, Math.Clamp(date & 31, 1, DateTime.DaysInMonth(year, month)))
                    .AddHours(clock >> 11).AddMinutes(clock >> 5 & 63).AddSeconds((clock & 31) * 2);
                c.Memory.Write(c.Pointer(), ToFileTime(value));
                return 1;
            });
        }

        private static void AddProcess()
        {
            Add("GetLastError", 0, c => c.Program.GetLastError(c.Thread));
            Add("SetLastError", 1, c =>
            {
                c.Program.SetLastError(c.Thread, (WindowsError)c.UInt());
                return 0;
            });
            Add("ExitProcess", 1, c => throw new ProgramExit(c.UInt()));
            Add("TerminateProcess", 2, c =>
            {
                c.Pointer();
                throw new ProgramExit(c.UInt());
            });
            Add("GetCurrentProcess", 0, c => c.Is64 ? ulong.MaxValue : uint.MaxValue);
            Add("GetCurrentProcessId", 0, c => WindowsHandles.ProcessNumber);
            Add("OpenProcess", 3, c => c.Fail(WindowsError.AccessDenied));
            Add("GetExitCodeProcess", 2, c =>
            {
                c.Pointer();
                c.Memory.Write(c.Pointer(), 259u); // still running
                return 1;
            });
            Add("GetPriorityClass", 1, c => 0x20);
            Add("SetPriorityClass", 2, c => 1);
            Add("GetProcessTimes", 5, WriteTimes);
            Add("GetThreadTimes", 5, WriteTimes);
            Add("GetCommandLineA", 0, c => c.Program.C.CommandLine(false));
            Add("GetCommandLineW", 0, c => c.Program.C.CommandLine(true));
            Add("GetStartupInfoA", 1, FillStartupInfo);
            Add("GetStartupInfoW", 1, FillStartupInfo);
            Add("GetEnvironmentStringsW", 0, c => EnvironmentText(c, true));
            Add("GetEnvironmentStrings", 0, c => EnvironmentText(c, false));
            Add("GetEnvironmentStringsA", 0, c => EnvironmentText(c, false));
            Add("FreeEnvironmentStringsW", 1, c => Free(c) + 1);
            Add("FreeEnvironmentStringsA", 1, c => Free(c) + 1);
            foreach (bool isWide in new[] { false, true })
            {
                string end = isWide ? "W" : "A";
                Add("GetEnvironmentVariable" + end, 3, c =>
                {
                    string name = c.AnyText(isWide);
                    ulong buffer = c.Pointer();
                    return c.Program.Environment.TryGetValue(name, out string value)
                        ? Fill(c, buffer, c.UInt(), value, isWide)
                        : c.Fail((WindowsError)203);
                });
                Add("SetEnvironmentVariable" + end, 2, c =>
                {
                    string name = c.AnyText(isWide), value = c.TextOrNull(isWide);
                    if (value == null)
                    {
                        c.Program.Environment.Remove(name);
                    }
                    else
                    {
                        c.Program.Environment[name] = value;
                    }

                    return 1;
                });
                Add("ExpandEnvironmentStrings" + end, 3, c =>
                {
                    string text = c.AnyText(isWide);
                    foreach (KeyValuePair<string, string> variable in c.Program.Environment)
                    {
                        text = text.Replace("%" + variable.Key + "%", variable.Value, StringComparison.OrdinalIgnoreCase);
                    }

                    ulong buffer = c.Pointer(), length = Fill(c, buffer, c.UInt(), text, isWide);
                    return length == (ulong)text.Length ? length + 1 : length;
                });
                Add("GetComputerName" + end, 2, c => FillCounted(c, "SANCORE", isWide) == 0 ? 0ul : 1);
                Add("VerifyVersionInfo" + end, 4, c => 1);
                Add("SHGetFolderPath" + end, 5, c => NoFolder);
                Add("SHGetSpecialFolderPath" + end, 4, c => 0);
                Add("GetUserProfileDirectory" + end, 3, c => c.Fail(WindowsError.NotSupported));
                Add("GetComputerNameEx" + end, 3, c =>
                {
                    c.UInt();
                    return FillCounted(c, "SANCORE", isWide) == 0 ? 0ul : 1;
                });
                Add("GetUserName" + end, 2, c => FillCounted(c, "user", isWide) == 0 ? 0ul : 1);
                Add("GetVersionEx" + end, 1, c =>
                {
                    ulong info = c.Pointer();
                    c.Memory.Write(info + 4, 10u);
                    c.Memory.Write(info + 8, 0u);
                    c.Memory.Write(info + 12, (uint)WindowsLibraries.Build);
                    c.Memory.Write(info + 16, 2u);
                    c.Memory.Write(info + 20, (ushort)0);
                    return 1;
                });
                Add("CreateProcess" + end, 10, c => c.Fail(WindowsError.NotSupported));
                Add("GetSystemDirectory" + end, 2, c => Fill(c, c.Pointer(), c.UInt(), @"C:\Windows\System32", isWide));
                Add("GetWindowsDirectory" + end, 2, c => Fill(c, c.Pointer(), c.UInt(), @"C:\Windows", isWide));
                Add("GetSystemWindowsDirectory" + end, 2, c => Fill(c, c.Pointer(), c.UInt(), @"C:\Windows", isWide));
                Add("OutputDebugString" + end, 1, c => 0);
                Add("FormatMessage" + end, 7, c => FormatMessage(c, isWide));
                Add("SetConsoleTitle" + end, 1, c => 1);
            }

            Add("GetVersion", 0, c => (uint)WindowsLibraries.Build << 16 | 10);
            Add("RtlGetVersion", 1, WindowsCalls.WorkOf(WindowsCalls.NumberAt(Place("GetVersionExW"))));
            Add("VerSetConditionMask", 4, c =>
            {
                long mask = c.Long();
                return c.ReturnLong(mask);
            });
            Add("SHGetKnownFolderPath", 4, c =>
            {
                c.Pointer();
                c.UInt();
                c.Pointer();
                c.WritePointer(c.Pointer(), 0);
                return NoFolder;
            });
        }

        private static ulong WriteTimes(WindowsCall c)
        {
            c.Pointer();
            for (int n = 0; n < 4; n++)
            {
                c.Memory.Write(c.Pointer(), n == 3 ? Environment.TickCount64 * 10000 : 0L);
            }

            return 1;
        }

        private static ulong FillStartupInfo(WindowsCall c)
        {
            ulong info = c.Pointer();
            c.Memory.Fill(info, 0, c.Is64 ? 104 : 68);
            c.Memory.Write(info, c.Is64 ? 104 : 68);
            return 0;
        }

        private static ulong EnvironmentText(WindowsCall c, bool isWide)
        {
            StringBuilder text = new StringBuilder();
            foreach (KeyValuePair<string, string> variable in c.Program.Environment)
            {
                text.Append(variable.Key).Append('=').Append(variable.Value).Append('\0');
            }

            return c.Program.AllocateText(text.ToString(), isWide);
        }

        private static ulong FillCounted(WindowsCall c, string text, bool isWide)
        {
            ulong buffer = c.Pointer(), size = c.Pointer();
            if (c.Memory.Read<uint>(size) <= text.Length)
            {
                return c.Fail(WindowsError.BufferTooSmall);
            }

            c.Memory.Write(size, (uint)text.Length);
            return Fill(c, buffer, (uint)text.Length + 1, text, isWide);
        }

        private static ulong FormatMessage(WindowsCall c, bool isWide)
        {
            uint how = c.UInt();
            ulong source = c.Pointer();
            uint number = c.UInt();
            c.UInt();
            ulong buffer = c.Pointer();
            uint size = c.UInt();
            ulong arguments = c.Pointer();
            string text;
            if ((how & 0x400) != 0)
            {
                text = isWide ? c.Memory.ReadWide(source) : c.Memory.ReadText(source);
                for (int n = 1; n < 10 && arguments != 0 && (how & 0x200) == 0; n++)
                {
                    if (text.Contains("%" + n))
                    {
                        ulong value = c.ReadPointer(arguments + (ulong)((n - 1) * c.Program.PointerSize));
                        string word = value >> 16 == 0 ? value.ToString() : isWide ? c.Memory.ReadWide(value) : c.Memory.ReadText(value);
                        text = text.Replace("%" + n + "!s!", word).Replace("%" + n, word);
                    }
                }

                text = text.Replace("%n", "\r\n");
            }
            else
            {
                text = Describe((WindowsError)number) + "\r\n";
            }

            if ((how & 0x100) != 0)
            {
                c.WritePointer(buffer, c.Program.AllocateText(text, isWide));
                return (ulong)text.Length;
            }

            ulong length = Fill(c, buffer, size, text, isWide);
            return length > (ulong)text.Length ? 0 : length;
        }

        public static string Describe(WindowsError error) => error switch
        {
            WindowsError.None => "The operation completed successfully.",
            WindowsError.NoFunction => "Incorrect function.",
            WindowsError.FileNotFound => "The system cannot find the file specified.",
            WindowsError.PathNotFound => "The system cannot find the path specified.",
            WindowsError.AccessDenied => "Access is denied.",
            WindowsError.BadHandle => "The handle is invalid.",
            WindowsError.NoMemory => "Not enough memory resources are available to process this command.",
            WindowsError.NoMoreFiles => "There are no more files.",
            WindowsError.WriteProtected => "The media is write protected.",
            WindowsError.NotSupported => "The request is not supported.",
            WindowsError.FileExists => "The file exists.",
            WindowsError.BadParameter => "The parameter is incorrect.",
            WindowsError.BadName => "The filename, directory name, or volume label syntax is incorrect.",
            WindowsError.ModuleNotFound => "The specified module could not be found.",
            WindowsError.FunctionNotFound => "The specified procedure could not be found.",
            WindowsError.FolderNotEmpty => "The directory is not empty.",
            WindowsError.AlreadyExists => "Cannot create a file when that file already exists.",
            _ => "Error " + (int)error + ".",
        };

        private static void AddOther()
        {
            Add("IsProcessorFeaturePresent", 1, c => c.UInt() is 2 or 3 or 6 or 8 or 10 or 14 ? 1ul : 0);
            Add("IsDebuggerPresent", 0, c => 0);
            Add("CheckRemoteDebuggerPresent", 2, c =>
            {
                c.Pointer();
                c.Memory.Write(c.Pointer(), 0u);
                return 1;
            });
            WindowsFunction systemInfo = c =>
            {
                ulong info = c.Pointer(), width = c.Is64 ? 8ul : 4ul, after = info + 8 + width * 3;
                c.Memory.Write(info, c.Is64 ? 9u : 0u);
                c.Memory.Write(info + 4, (uint)PageSize);
                c.WritePointer(info + 8, 0x10000);
                c.WritePointer(info + 8 + width, 0x7FFEFFFF);
                c.WritePointer(info + 8 + width * 2, 1);
                c.Memory.Write(after, 1u);
                c.Memory.Write(after + 4, c.Is64 ? 8664u : 586u);
                c.Memory.Write(after + 8, (uint)GuestMemory.BlockSize);
                c.Memory.Write(after + 12, 0x0F000006u);
                return 0;
            };
            Add("GetSystemInfo", 1, systemInfo);
            Add("GetNativeSystemInfo", 1, systemInfo);
            Add("GetProcessAffinityMask", 3, c =>
            {
                c.Pointer();
                c.WritePointer(c.Pointer(), 1);
                c.WritePointer(c.Pointer(), 1);
                return 1;
            });
            Add("SetProcessAffinityMask", 2, c => 1);
            Add("GetActiveProcessorCount", 1, c => 1);
            Add("GetLogicalProcessorInformation", 2, c => c.Fail(WindowsError.NotSupported));
            Add("GetLogicalProcessorInformationEx", 3, c => c.Fail(WindowsError.NotSupported));
            Add("QueryInformationJobObject", 5, c => c.Fail(WindowsError.AccessDenied));
            Add("IsWow64Process", 2, c =>
            {
                c.Pointer();
                c.Memory.Write(c.Pointer(), c.Is64 ? 0u : 1u);
                return 1;
            });
            Add("MulDiv", 3, c =>
            {
                long a = c.Int(), b = c.Int(), d = c.Int();
                return d == 0 ? ulong.MaxValue : (ulong)(long)Math.Round((double)(a * b) / d, MidpointRounding.AwayFromZero);
            });
            Add("SetErrorMode", 1, c => 0);
            Add("GetErrorMode", 0, c => 0);
            Add("SetThreadErrorMode", 2, c => 1);
            WindowsFunction pointer = c => c.Pointer();
            foreach (string name in new[] { "EncodePointer", "DecodePointer", "EncodeSystemPointer", "DecodeSystemPointer" })
            {
                Add(name, 1, pointer);
            }

            // Settings that other programs left behind: there are none
            Add("RegOpenKeyExW", 5, c => (ulong)WindowsError.FileNotFound);
            Add("RegOpenKeyExA", 5, c => (ulong)WindowsError.FileNotFound);
            Add("RegCreateKeyExW", 9, c => (ulong)WindowsError.AccessDenied);
            Add("RegQueryValueExW", 6, c => (ulong)WindowsError.FileNotFound);
            Add("RegQueryValueExA", 6, c => (ulong)WindowsError.FileNotFound);
            Add("RegSetValueExW", 6, c => (ulong)WindowsError.AccessDenied);
            Add("RegGetValueW", 7, c => (ulong)WindowsError.FileNotFound);
            Add("RegCloseKey", 1, c => 0);
            Add("OpenProcessToken", 3, c => c.Fail(WindowsError.AccessDenied));
            Add("OpenThreadToken", 4, c => c.Fail(WindowsError.AccessDenied));
            Add("AdjustTokenPrivileges", 6, c => c.Fail(WindowsError.AccessDenied));
            Add("LookupPrivilegeValueW", 3, c => c.Fail(WindowsError.AccessDenied));
            Add("GetTokenInformation", 5, c => c.Fail(WindowsError.AccessDenied));

            // Numbers that nobody can guess
            WindowsFunction random = c =>
            {
                ulong buffer = c.Pointer();
                c.Memory.Write(buffer, SecureBytes(c, c.UInt()));
                return 1;
            };
            Add("SystemFunction036", 2, random);
            Add("ProcessPrng", 2, random);
            Add("BCryptGenRandom", 4, c =>
            {
                c.Pointer();
                ulong buffer = c.Pointer();
                c.Memory.Write(buffer, SecureBytes(c, c.UInt()));
                return 0;
            });

            WindowsFunction needsWindow = c => throw new ProgramFault(
                "It wants to open a window of its own. sanCore only runs Windows programs that work with text, like in the Command Prompt");
            Add("CreateWindowExW", 12, needsWindow);
            Add("CreateWindowExA", 12, needsWindow);
            Add("RegisterClassExW", 1, needsWindow);
            Add("RegisterClassExA", 1, needsWindow);
            Add("RegisterClassW", 1, needsWindow);
            Add("RegisterClassA", 1, needsWindow);
            Add("DialogBoxParamW", 5, needsWindow);
            Add("DialogBoxParamA", 5, needsWindow);
            Add("CreateDialogParamW", 5, needsWindow);
            Add("CreateDialogParamA", 5, needsWindow);
            Add("GetDC", 1, needsWindow);
            Add("GetActiveWindow", 0, c => 0);
            Add("GetConsoleWindow", 0, c => 0);
            Add("GetSystemMetrics", 1, c => 0);
            Add("GetProcessWindowStation", 0, c => 0);
            Add("GetUserObjectInformationW", 5, c => 0);
            Add("MessageBoxW", 4, c => ShowMessage(c, true));
            Add("MessageBoxA", 4, c => ShowMessage(c, false));
            Add("MessageBoxExW", 5, c => ShowMessage(c, true));
            Add("MessageBeep", 1, c => 1);
            Add("Beep", 2, c => 1);

            // Programs find out that there is no network for them. The browser of sanCore has one.
            const uint noNetwork = 10091;
            Add("WSAStartup", 2, c => noNetwork);
            Add("WSACleanup", 0, c => 0);
            Add("WSAGetLastError", 0, c => noNetwork);
            Add("GetAdaptersAddresses", 5, c => (ulong)WindowsError.NotSupported);

            Add("CoInitialize", 1, c => 0);
            Add("CoInitializeEx", 2, c => 0);
            Add("CoUninitialize", 0, c => 0);
            Add("CoCreateInstance", 5, c => 0x80040154);
            AddBasicStrings();
        }

        private static byte[] SecureBytes(WindowsCall c, uint count)
        {
            if (count > 1 << 20)
            {
                throw new ProgramFault("It asked for too many random numbers");
            }

            byte[] bytes = new byte[count];
            c.Program.Host.FillRandom(bytes);
            return bytes;
        }

        private static ulong ShowMessage(WindowsCall c, bool isWide)
        {
            c.Pointer();
            string text = c.TextOrNull(isWide) ?? "", title = c.TextOrNull(isWide) ?? "Error";
            c.Program.Screen.Write("[" + title + "] " + text + "\n", false);
            return 1;
        }

        /// <summary>Text with its length in front, as Visual Basic and many libraries use.</summary>
        private static void AddBasicStrings()
        {
            Add("SysAllocString", 1, c =>
            {
                string text = c.TextOrNull(true);
                return text == null ? 0 : BasicString(c, Encoding.Unicode.GetBytes(text));
            });
            Add("SysAllocStringLen", 2, c =>
            {
                ulong from = c.Pointer();
                long bytes = c.UInt() * 2L;
                return BasicString(c, from == 0 ? EmptyText(bytes) : c.Memory.ReadBytes(from, bytes));
            });
            Add("SysAllocStringByteLen", 2, c =>
            {
                ulong from = c.Pointer();
                uint bytes = c.UInt();
                return BasicString(c, from == 0 ? EmptyText(bytes) : c.Memory.ReadBytes(from, bytes));
            });
            Add("SysFreeString", 1, c =>
            {
                ulong text = c.Pointer();
                c.Program.Heap.Free(text == 0 ? 0 : text - 8);
                return 0;
            });
            Add("SysStringLen", 1, c => c.Pointer() is var text && text == 0 ? 0 : c.Memory.Read<uint>(text - 4) / 2);
            Add("SysStringByteLen", 1, c => c.Pointer() is var text && text == 0 ? 0 : c.Memory.Read<uint>(text - 4));
            Add("VariantInit", 1, c =>
            {
                c.Memory.Write(c.Pointer(), 0ul);
                return 0;
            });
            Add("VariantClear", 1, c =>
            {
                ulong variant = c.Pointer();
                if (c.Memory.Read<ushort>(variant) == 8 && c.ReadPointer(variant + 8) is var text and not 0)
                {
                    c.Program.Heap.Free(text - 8);
                }

                c.Memory.Write(variant, 0ul);
                return 0;
            });
            Add("VariantCopy", 2, c =>
            {
                ulong target = c.Pointer(), source = c.Pointer();
                c.Memory.Copy(target, source, c.Is64 ? 24 : 16);
                if (c.Memory.Read<ushort>(source) == 8 && c.ReadPointer(source + 8) is var text and not 0)
                {
                    c.WritePointer(target + 8, BasicString(c, c.Memory.ReadBytes(text, c.Memory.Read<uint>(text - 4))));
                }

                return 0;
            });
        }

        private static byte[] EmptyText(long bytes)
        {
            if (bytes > 1 << 26 || !WindowsProgram.HasMemoryFor(bytes * 2))
            {
                throw new ProgramFault("It asked for a text that is too long");
            }

            return new byte[bytes];
        }

        private static ulong BasicString(WindowsCall c, byte[] bytes)
        {
            ulong piece = c.Program.Heap.Allocate((ulong)bytes.Length + 10, true);
            if (piece == 0)
            {
                return 0;
            }

            c.Memory.Write(piece + 4, bytes.Length);
            c.Memory.Write(piece + 8, bytes);
            return piece + 8;
        }
    }
}
