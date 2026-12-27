/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace sanCore.windows
{
    /// <summary>The functions of Windows for files, folders, disks and the console.</summary>
    public static class FileFunctions
    {
        private const ulong Invalid = ulong.MaxValue;
        private const uint InvalidSize = uint.MaxValue;
        private const uint FolderAttribute = 0x10, ReadOnlyAttribute = 1, FileAttribute = 0x20;
        private const uint EndOfFileStatus = 0xC0000011, BadHandleStatus = 0xC0000008;
        private const uint WantsWrite = 0x40000000 | 0x10000000 | 2 | 4;

        private static void Add(string name, int slots, WindowsFunction work) => WindowsCalls.Add(name, slots, work);

        public static void AddAll()
        {
            AddOpening();
            AddUsing();
            AddFolders();
            AddDisks();
            AddMappings();
            AddConsole();
        }

        /// <summary>Does something with files. When that goes wrong, <paramref name="error"/> says why.</summary>
        public static T Try<T>(WindowsProgram program, Func<T> work, out WindowsError error)
        {
            (T result, error) = program.Host.OnFiles(() =>
            {
                try
                {
                    return (work(), WindowsError.None);
                }
                catch (FileNotFoundException)
                {
                    return (default(T), WindowsError.FileNotFound);
                }
                catch (DirectoryNotFoundException)
                {
                    return (default(T), WindowsError.PathNotFound);
                }
                catch (Exception)
                {
                    return (default(T), WindowsError.AccessDenied);
                }
            });
            return result;
        }

        /// <summary>
        /// Opens a file. <paramref name="how"/> is what Windows calls the disposition: 1 only a new one,
        /// 2 always a new one, 3 only one that exists, 4 either, 5 one that exists, and makes it empty.
        /// </summary>
        public static WindowsFile Open(WindowsProgram program, string name, bool canWrite, int how, out WindowsError error)
        {
            string device = name.Substring(name.LastIndexOf('\\') + 1).TrimEnd(':').ToUpperInvariant();
            if (device is "NUL" or "CONIN$" or "CONOUT$" or "CON")
            {
                error = WindowsError.None;
                return device == "NUL" ? new NothingFile()
                    : canWrite ? new ScreenFile(program.Screen, false)
                    : program.Handles.Get<WindowsFile>(program.Handles.Input, null);
            }

            string path = program.Host.OnFiles(() => program.Paths.ToHost(name));
            if (path == null)
            {
                error = WindowsError.PathNotFound;
                return null;
            }

            if (canWrite && !program.Host.CanChange(path))
            {
                error = WindowsError.AccessDenied;
                return null;
            }

            (DiskFile file, WindowsError found) = Try(program, () =>
            {
                bool exists = File.Exists(path);
                if (Directory.Exists(path))
                {
                    return (null, WindowsError.AccessDenied);
                }

                if (how == 1 && exists)
                {
                    return (null, WindowsError.FileExists);
                }

                if (!exists && (how is 3 or 5 || !canWrite))
                {
                    return (null, Directory.Exists(Path.GetDirectoryName(path)) ? WindowsError.FileNotFound : WindowsError.PathNotFound);
                }

                if (!exists && !Directory.Exists(Path.GetDirectoryName(path)))
                {
                    return (null, WindowsError.PathNotFound);
                }

                bool isEmpty = !exists || how is 2 or 5;
                DiskFile opened = new DiskFile(program.Host, path, isEmpty ? Array.Empty<byte>() : WindowsPaths.ReadAll(path), canWrite);
                if (isEmpty)
                {
                    // Others can see it from the start
                    File.WriteAllBytes(path, Array.Empty<byte>());
                }

                return (opened, exists && how is 2 or 4 ? WindowsError.AlreadyExists : WindowsError.None);
            }, out error);
            error = error == WindowsError.None ? found : error;
            return file;
        }

        /// <summary>What is at a name, or null.</summary>
        public static FileFacts? FactsOf(WindowsProgram program, string name)
        {
            string path = program.Host.OnFiles(() => program.Paths.ToHost(name));
            if (path == null)
            {
                return null;
            }

            bool canChange = program.Host.CanChange(path);
            return Try(program, () => WindowsPaths.FactsOf(path, canChange), out _);
        }

        /// <summary>Does something that changes a disk, when the program may do that. Returns 1, or 0 with the reason.</summary>
        private static ulong Change(WindowsCall c, string name, Func<string, WindowsError> work)
        {
            string path = c.Program.Host.OnFiles(() => c.Program.Paths.ToHost(name));
            if (path == null)
            {
                return c.Fail(WindowsError.PathNotFound);
            }

            if (!c.Program.Host.CanChange(path))
            {
                return c.Fail(WindowsError.AccessDenied);
            }

            WindowsError result = Try(c.Program, () => work(path), out WindowsError error);
            error = error == WindowsError.None ? result : error;
            return error == WindowsError.None ? 1 : c.Fail(error);
        }

        public static ulong Delete(WindowsCall c, string name) => Change(c, name, path =>
        {
            if (!File.Exists(path))
            {
                return Directory.Exists(path) ? WindowsError.AccessDenied : WindowsError.FileNotFound;
            }

            File.Delete(path);
            return WindowsError.None;
        });

        public static ulong MakeFolder(WindowsCall c, string name) => Change(c, name, path =>
        {
            if (Directory.Exists(path) || File.Exists(path))
            {
                return WindowsError.AlreadyExists;
            }

            if (!Directory.Exists(Path.GetDirectoryName(path)))
            {
                return WindowsError.PathNotFound;
            }

            Directory.CreateDirectory(path);
            return WindowsError.None;
        });

        public static ulong RemoveFolder(WindowsCall c, string name) => Change(c, name, path =>
        {
            if (!Directory.Exists(path))
            {
                return WindowsError.FileNotFound;
            }

            if (Directory.GetFileSystemEntries(path).Length > 0)
            {
                return WindowsError.FolderNotEmpty;
            }

            Directory.Delete(path);
            return WindowsError.None;
        });

        public static ulong Move(WindowsCall c, string from, string to, bool canReplace)
        {
            string target = c.Program.Host.OnFiles(() => c.Program.Paths.ToHost(to));
            if (target == null || !c.Program.Host.CanChange(target))
            {
                return c.Fail(target == null ? WindowsError.PathNotFound : WindowsError.AccessDenied);
            }

            return Change(c, from, path =>
            {
                bool isSame = path.Equals(target, StringComparison.OrdinalIgnoreCase);
                if (Directory.Exists(path))
                {
                    if (Directory.Exists(target) && !isSame)
                    {
                        return WindowsError.AlreadyExists;
                    }

                    Directory.Move(path, target);
                    return WindowsError.None;
                }

                if (!File.Exists(path))
                {
                    return WindowsError.FileNotFound;
                }

                if (File.Exists(target) && !isSame)
                {
                    if (!canReplace)
                    {
                        return WindowsError.AlreadyExists;
                    }

                    File.Delete(target);
                }

                File.Move(path, target);
                return WindowsError.None;
            });
        }

        private static WindowsFile FileOf(WindowsCall c) => c.Program.Handles.Get<WindowsFile>(c.Pointer(), c.Thread);

        private static void AddOpening()
        {
            foreach (bool isWide in new[] { false, true })
            {
                string end = isWide ? "W" : "A";
                Add("CreateFile" + end, 7, c =>
                {
                    string name = c.AnyText(isWide);
                    uint access = c.UInt();
                    c.UInt();
                    c.Pointer();
                    int how = c.Int();
                    uint flags = c.UInt();
                    if ((flags & 0x02000000) != 0 && FactsOf(c.Program, name) is { IsFolder: true })
                    {
                        string folder = c.Program.Host.OnFiles(() => c.Program.Paths.ToHost(name));
                        c.Fail(WindowsError.None);
                        return c.Program.Handles.Add(new FolderFile { Path = folder });
                    }

                    WindowsFile file = Open(c.Program, name, (access & WantsWrite) != 0, how, out WindowsError error);
                    c.Fail(error);
                    if (file is DiskFile disk)
                    {
                        disk.IsGoneAfterClose = (flags & 0x04000000) != 0;
                        disk.IsAppending = (access & 4) != 0 && (access & 2) == 0 && (access & 0x40000000) == 0;
                    }

                    return file == null ? Invalid : c.Program.Handles.Add(file);
                });
                Add("DeleteFile" + end, 1, c => Delete(c, c.AnyText(isWide)));
                Add("MoveFile" + end, 2, c =>
                {
                    string from = c.AnyText(isWide);
                    return Move(c, from, c.AnyText(isWide), false);
                });
                Add("MoveFileEx" + end, 3, c =>
                {
                    string from = c.AnyText(isWide), to = c.AnyText(isWide);
                    return Move(c, from, to, (c.UInt() & 1) != 0);
                });
                Add("CopyFile" + end, 3, c =>
                {
                    string from = c.AnyText(isWide), to = c.AnyText(isWide);
                    WindowsFile source = Open(c.Program, from, false, 3, out WindowsError error);
                    WindowsFile target = source == null ? null : Open(c.Program, to, true, c.Bool() ? 1 : 2, out error);
                    if (target == null)
                    {
                        return c.Fail(error);
                    }

                    byte[] all = new byte[source.Length];
                    source.Read(all);
                    target.Write(all);
                    target.Close();
                    return 1;
                });
                Add("GetFileAttributes" + end, 1, c =>
                {
                    FileFacts? facts = FactsOf(c.Program, c.AnyText(isWide));
                    if (facts == null)
                    {
                        c.Fail(WindowsError.FileNotFound);
                        return uint.MaxValue;
                    }

                    return AttributesOf(facts.Value);
                });
                Add("GetFileAttributesEx" + end, 3, c =>
                {
                    FileFacts? facts = FactsOf(c.Program, c.AnyText(isWide));
                    c.UInt();
                    if (facts == null)
                    {
                        return c.Fail(WindowsError.FileNotFound);
                    }

                    WriteFacts(c.Memory, c.Pointer(), facts.Value);
                    return 1;
                });
                Add("SetFileAttributes" + end, 2, c => FactsOf(c.Program, c.AnyText(isWide)) == null ? c.Fail(WindowsError.FileNotFound) : 1);
                Add("GetTempFileName" + end, 4, c =>
                {
                    string folder = c.AnyText(isWide), start = c.TextOrNull(isWide) ?? "";
                    uint number = c.UInt();
                    number = number == 0 ? (uint)Environment.TickCount64 & 0xFFFF | 1 : number;
                    string name = folder.TrimEnd('\\') + "\\" + start.Substring(0, Math.Min(3, start.Length)) + number.ToString("x") + ".tmp";
                    Open(c.Program, name, true, 1, out _)?.Close();
                    SystemFunctions.Fill(c, c.Pointer(), 260, name, isWide);
                    return number;
                });
            }

            Add("SetFileApisToOEM", 0, c => 0);
            Add("AreFileApisANSI", 0, c => 1);
            Add("GetFileSecurityW", 5, c => c.Fail(WindowsError.NotSupported));
            Add("SetFileSecurityW", 3, c => c.Fail(WindowsError.NotSupported));
        }

        private static uint AttributesOf(FileFacts facts)
            => (facts.IsFolder ? FolderAttribute : FileAttribute) | (facts.IsReadOnly ? ReadOnlyAttribute : 0);

        /// <summary>The first part of what Windows tells about a file: the attributes, three times and the size.</summary>
        private static void WriteFacts(GuestMemory memory, ulong address, FileFacts facts)
        {
            memory.Write(address, AttributesOf(facts));
            for (ulong n = 0; n < 3; n++)
            {
                memory.Write(address + 4 + n * 8, SystemFunctions.ToFileTime(facts.Changed));
            }

            memory.Write(address + 28, (uint)(facts.Size >> 32));
            memory.Write(address + 32, (uint)facts.Size);
        }

        private static void AddUsing()
        {
            Add("ReadFile", 5, c =>
            {
                c.Program.Handles.Reader = c.Thread;
                WindowsFile file = FileOf(c);
                ulong buffer = c.Pointer();
                uint size = c.UInt();
                ulong count = c.Pointer(), overlapped = c.Pointer();
                if (file == null)
                {
                    return c.Fail(WindowsError.BadHandle);
                }

                if (overlapped != 0)
                {
                    file.Position = PlaceIn(c, overlapped);
                }

                int read = ReadInto(c.Memory, file, buffer, size);
                if (count != 0)
                {
                    c.Memory.Write(count, read);
                }

                return read == 0 && size > 0 && overlapped != 0 ? c.Fail(WindowsError.EndOfFile) : 1;
            });
            Add("WriteFile", 5, c =>
            {
                WindowsFile file = FileOf(c);
                ulong buffer = c.Pointer();
                uint size = c.UInt();
                ulong count = c.Pointer(), overlapped = c.Pointer();
                if (file == null)
                {
                    return c.Fail(WindowsError.BadHandle);
                }

                if (overlapped != 0)
                {
                    file.Position = PlaceIn(c, overlapped);
                }

                if (!WriteFrom(c.Memory, file, buffer, size))
                {
                    return c.Fail(WindowsError.AccessDenied);
                }

                if (count != 0)
                {
                    c.Memory.Write(count, size);
                }

                return 1;
            });
            Add("NtReadFile", 9, c => UseDirectly(c, false));
            Add("NtWriteFile", 9, c => UseDirectly(c, true));
            Add("RtlNtStatusToDosError", 1, c => c.UInt() switch { 0 => 0ul, EndOfFileStatus => (ulong)WindowsError.EndOfFile, _ => (ulong)WindowsError.BadHandle });
            Add("SetFilePointer", 4, c =>
            {
                WindowsFile file = FileOf(c);
                int low = c.Int();
                ulong high = c.Pointer();
                int how = c.Int();
                long distance = high == 0 ? low : (long)c.Memory.Read<int>(high) << 32 | (uint)low;
                if (file is null or { IsConsole: true } || !Seek(file, distance, how))
                {
                    c.Fail(file == null ? WindowsError.BadHandle : WindowsError.BadParameter);
                    return InvalidSize;
                }

                c.Fail(WindowsError.None);
                if (high != 0)
                {
                    c.Memory.Write(high, (int)(file.Position >> 32));
                }

                return (uint)file.Position;
            });
            Add("SetFilePointerEx", 5, c =>
            {
                WindowsFile file = FileOf(c);
                long distance = c.Long();
                ulong result = c.Pointer();
                int how = c.Int();
                if (file is null or { IsConsole: true } || !Seek(file, distance, how))
                {
                    return c.Fail(file == null ? WindowsError.BadHandle : WindowsError.BadParameter);
                }

                if (result != 0)
                {
                    c.Memory.Write(result, file.Position);
                }

                return 1;
            });
            Add("SetEndOfFile", 1, c =>
            {
                WindowsFile file = FileOf(c);
                return file != null && file.SetLength(file.Position) ? 1 : c.Fail(WindowsError.AccessDenied);
            });
            Add("GetFileSize", 2, c =>
            {
                WindowsFile file = FileOf(c);
                ulong high = c.Pointer();
                c.Fail(file == null ? WindowsError.BadHandle : WindowsError.None);
                if (file == null)
                {
                    return InvalidSize;
                }

                if (high != 0)
                {
                    c.Memory.Write(high, (int)(file.Length >> 32));
                }

                return (uint)file.Length;
            });
            Add("GetFileSizeEx", 2, c =>
            {
                WindowsFile file = FileOf(c);
                if (file == null)
                {
                    return c.Fail(WindowsError.BadHandle);
                }

                c.Memory.Write(c.Pointer(), file.Length);
                return 1;
            });
            Add("GetFileType", 1, c => FileOf(c) switch { null => c.Fail(WindowsError.BadHandle), { IsConsole: true } => 2, NothingFile => 2, _ => 1 });
            Add("FlushFileBuffers", 1, c =>
            {
                WindowsFile file = FileOf(c);
                file?.Flush();
                return file == null ? c.Fail(WindowsError.BadHandle) : 1;
            });
            Add("LockFile", 5, c => 1);
            Add("LockFileEx", 6, c => 1);
            Add("UnlockFile", 5, c => 1);
            Add("UnlockFileEx", 5, c => 1);
            Add("SetFileTime", 4, c => 1); // the disks of sanCore choose the time themselves
            Add("GetFileTime", 4, c =>
            {
                c.Pointer();
                for (int n = 0; n < 3; n++)
                {
                    if (c.Pointer() is var place and not 0)
                    {
                        c.Memory.Write(place, SystemFunctions.ToFileTime(c.Program.Host.Now));
                    }
                }

                return 1;
            });
            Add("GetFileInformationByHandle", 2, c =>
            {
                WindowsFile file = FileOf(c);
                ulong info = c.Pointer();
                string path = (file as DiskFile)?.Path ?? (file as FolderFile)?.Path;
                if (path == null)
                {
                    return c.Fail(file == null ? WindowsError.BadHandle : WindowsError.NotSupported);
                }

                FileFacts facts = Try(c.Program, () => WindowsPaths.FactsOf(path, true), out _) ?? default;
                facts.Size = file.Length;
                WriteFacts(c.Memory, info, facts);
                c.Memory.Write(info + 28, 1u); // the disk
                c.Memory.Write(info + 32, (uint)(file.Length >> 32));
                c.Memory.Write(info + 36, (uint)file.Length);
                c.Memory.Write(info + 40, 1u);
                c.Memory.Write(info + 44, 0u);
                c.Memory.Write(info + 48, (uint)path.ToUpperInvariant().GetHashCode());
                return 1;
            });
            Add("GetFileInformationByHandleEx", 4, c => c.Fail(WindowsError.BadParameter));
            Add("SetFileInformationByHandle", 4, c => c.Fail(WindowsError.NotSupported));
            Add("GetFinalPathNameByHandleW", 4, c =>
            {
                WindowsFile file = FileOf(c);
                string path = (file as DiskFile)?.Path ?? (file as FolderFile)?.Path;
                ulong buffer = c.Pointer();
                return path == null ? c.Fail(WindowsError.BadHandle) : SystemFunctions.Fill(c, buffer, c.UInt(), @"\\?\" + c.Program.Paths.ToWindows(path), true);
            });
            Add("DeviceIoControl", 8, c => c.Fail(WindowsError.NoFunction));
            Add("CancelIo", 1, c => 1);
            Add("CreatePipe", 4, c => c.Fail(WindowsError.NotSupported));
            Add("PeekNamedPipe", 6, c => c.Fail(WindowsError.BadHandle));
        }

        /// <summary>The functions under ReadFile and WriteFile, which some languages call themselves.</summary>
        private static ulong UseDirectly(WindowsCall c, bool isWriting)
        {
            c.Program.Handles.Reader = c.Thread;
            WindowsFile file = FileOf(c);
            c.Pointer();
            c.Pointer();
            c.Pointer();
            ulong result = c.Pointer(), buffer = c.Pointer();
            uint size = c.UInt();
            ulong place = c.Pointer();
            if (file == null)
            {
                return BadHandleStatus;
            }

            if (place != 0 && c.Memory.Read<long>(place) >= 0)
            {
                file.Position = c.Memory.Read<long>(place);
            }

            bool isDone = true;
            int count = (int)size;
            if (isWriting)
            {
                isDone = WriteFrom(c.Memory, file, buffer, size);
            }
            else
            {
                count = ReadInto(c.Memory, file, buffer, size);
            }

            uint status = !isDone ? BadHandleStatus : !isWriting && count == 0 && size > 0 ? EndOfFileStatus : 0;
            c.WritePointer(result, status);
            c.WritePointer(result + (ulong)c.Program.PointerSize, isDone ? (ulong)count : 0);
            return status;
        }

        private static long PlaceIn(WindowsCall c, ulong overlapped) => c.Memory.Read<long>(overlapped + (ulong)c.Program.PointerSize * 2);

        public static bool Seek(WindowsFile file, long distance, int how)
        {
            long place = distance + (how == 0 ? 0 : how == 1 ? file.Position : file.Length);
            if (place < 0 || how is < 0 or > 2)
            {
                return false;
            }

            file.Position = place;
            return true;
        }

        /// <summary>Reads until there is enough, or until the end. The keyboard gives one line at a time.</summary>
        public static int ReadInto(GuestMemory memory, WindowsFile file, ulong buffer, uint size)
        {
            int total = 0;
            while (total < size)
            {
                Span<byte> part = memory.Part(buffer + (ulong)total, size - total, true);
                int read = file.Read(part);
                total += read;
                if (read == 0 || file.IsConsole)
                {
                    break;
                }
            }

            return total;
        }

        public static bool WriteFrom(GuestMemory memory, WindowsFile file, ulong buffer, long size)
        {
            for (long done = 0; done < size;)
            {
                ReadOnlySpan<byte> part = memory.Part(buffer + (ulong)done, size - done, false);
                if (!file.Write(part))
                {
                    return false;
                }

                done += part.Length;
            }

            return true;
        }

        private static void AddFolders()
        {
            foreach (bool isWide in new[] { false, true })
            {
                string end = isWide ? "W" : "A";
                Add("CreateDirectory" + end, 2, c => MakeFolder(c, c.AnyText(isWide)));
                Add("RemoveDirectory" + end, 1, c => RemoveFolder(c, c.AnyText(isWide)));
                Add("GetCurrentDirectory" + end, 2, c =>
                {
                    uint size = c.UInt();
                    return SystemFunctions.Fill(c, c.Pointer(), size, c.Program.Paths.Current, isWide);
                });
                Add("SetCurrentDirectory" + end, 1, c => SetFolder(c, c.AnyText(isWide)));
                Add("GetTempPath" + end, 2, c =>
                {
                    uint size = c.UInt();
                    return SystemFunctions.Fill(c, c.Pointer(), size, c.Program.Paths.Current.TrimEnd('\\') + "\\", isWide);
                });
                Add("GetFullPathName" + end, 4, c =>
                {
                    string given = c.AnyText(isWide), path = c.Program.Paths.Full(given);
                    path += given.Length > 0 && given[^1] is '\\' or '/' && !path.EndsWith('\\') ? "\\" : "";
                    uint size = c.UInt();
                    ulong buffer = c.Pointer(), name = c.Pointer(), length = SystemFunctions.Fill(c, buffer, size, path, isWide);
                    if (name != 0 && length < size)
                    {
                        int start = path.LastIndexOf('\\') + 1;
                        c.WritePointer(name, start == path.Length ? 0 : buffer + (ulong)(isWide ? start * 2 : Encoding.UTF8.GetByteCount(path.AsSpan(0, start))));
                    }

                    return length;
                });
                WindowsFunction samePath = c =>
                {
                    string path = c.AnyText(isWide);
                    ulong buffer = c.Pointer();
                    return FactsOf(c.Program, path) == null ? c.Fail(WindowsError.FileNotFound) : SystemFunctions.Fill(c, buffer, c.UInt(), path, isWide);
                };
                Add("GetLongPathName" + end, 3, samePath);
                Add("GetShortPathName" + end, 3, samePath);
                Add("FindFirstFile" + end, 2, c =>
                {
                    string name = c.AnyText(isWide);
                    return FindFirst(c, name, c.Pointer(), isWide);
                });
                Add("FindFirstFileEx" + end, 6, c =>
                {
                    string name = c.AnyText(isWide);
                    c.Pointer();
                    return FindFirst(c, name, c.Pointer(), isWide);
                });
                Add("FindNextFile" + end, 2, c =>
                {
                    SearchObject search = c.Program.Handles.Get<SearchObject>(c.Pointer(), c.Thread);
                    return search == null ? c.Fail(WindowsError.BadHandle) : TellNext(c, search, c.Pointer(), isWide);
                });
            }

            Add("FindClose", 1, c => c.Program.Handles.Close(c.Pointer()) ? 1 : c.Fail(WindowsError.BadHandle));
        }

        public static ulong SetFolder(WindowsCall c, string name)
        {
            if (FactsOf(c.Program, name) is not { IsFolder: true })
            {
                return c.Fail(WindowsError.FileNotFound);
            }

            c.Program.Paths.Current = c.Program.Paths.Full(name);
            return 1;
        }

        public static SearchObject Search(WindowsProgram program, string name, out WindowsError error)
        {
            string full = program.Paths.Full(name);
            string pattern = full.Substring(full.LastIndexOf('\\') + 1);
            string folder = program.Host.OnFiles(() => program.Paths.ToHost(full.Substring(0, full.LastIndexOf('\\') + 1)));
            if (folder == null || pattern == "")
            {
                error = WindowsError.PathNotFound;
                return null;
            }

            bool canChange = program.Host.CanChange(folder + "/a");
            Queue<FileFacts> found = Try(program, () => WindowsPaths.List(folder, pattern, canChange), out error);
            error = error == WindowsError.None && found.Count == 0 ? WindowsError.FileNotFound : error;
            return error == WindowsError.None ? new SearchObject { Left = found } : null;
        }

        private static ulong FindFirst(WindowsCall c, string name, ulong info, bool isWide)
        {
            SearchObject search = Search(c.Program, name, out WindowsError error);
            if (search == null)
            {
                c.Fail(error);
                return Invalid;
            }

            TellNext(c, search, info, isWide);
            return c.Program.Handles.Add(search);
        }

        private static ulong TellNext(WindowsCall c, SearchObject search, ulong info, bool isWide)
        {
            if (!search.Left.TryDequeue(out FileFacts facts))
            {
                return c.Fail(WindowsError.NoMoreFiles);
            }

            c.Memory.Fill(info, 0, isWide ? 592 : 320);
            WriteFacts(c.Memory, info, facts);
            SystemFunctions.Fill(c, info + 44, 260, facts.Name, isWide);
            return 1;
        }

        private static void AddDisks()
        {
            Add("GetLogicalDrives", 0, c =>
            {
                ulong found = 0;
                foreach (WindowsDrive drive in c.Program.Host.Drives)
                {
                    found |= 1ul << drive.Letter - 'A';
                }

                return found;
            });
            Add("GetLogicalDriveStringsW", 2, c =>
            {
                StringBuilder text = new StringBuilder();
                foreach (WindowsDrive drive in c.Program.Host.Drives)
                {
                    text.Append(drive.Letter).Append(":\\\0");
                }

                uint size = c.UInt();
                return SystemFunctions.Fill(c, c.Pointer(), size, text.ToString(), true);
            });
            Add("GetDriveTypeW", 1, c => DriveOf(c, c.TextOrNull(true)) == null ? 1ul : 3);
            Add("GetDriveTypeA", 1, c => DriveOf(c, c.TextOrNull(false)) == null ? 1ul : 3);
            Add("GetDiskFreeSpaceW", 5, c =>
            {
                WindowsDrive? drive = DriveOf(c, c.TextOrNull(true));
                if (drive == null)
                {
                    return c.Fail(WindowsError.PathNotFound);
                }

                c.Memory.Write(c.Pointer(), 8u); // sectors of 512 bytes, 8 in a cluster
                c.Memory.Write(c.Pointer(), 512u);
                c.Memory.Write(c.Pointer(), (uint)(drive.Value.Free / 4096));
                c.Memory.Write(c.Pointer(), (uint)(drive.Value.Size / 4096));
                return 1;
            });
            Add("GetDiskFreeSpaceExW", 4, c =>
            {
                WindowsDrive? drive = DriveOf(c, c.TextOrNull(true));
                if (drive == null)
                {
                    return c.Fail(WindowsError.PathNotFound);
                }

                foreach (long value in new[] { drive.Value.Free, drive.Value.Size, drive.Value.Free })
                {
                    if (c.Pointer() is var place and not 0)
                    {
                        c.Memory.Write(place, value);
                    }
                }

                return 1;
            });
            Add("GetVolumeInformationW", 8, c =>
            {
                WindowsDrive? drive = DriveOf(c, c.TextOrNull(true));
                ulong label = c.Pointer();
                uint labelSize = c.UInt();
                ulong serial = c.Pointer(), longest = c.Pointer(), flags = c.Pointer(), system = c.Pointer();
                if (drive == null)
                {
                    return c.Fail(WindowsError.PathNotFound);
                }

                if (label != 0)
                {
                    SystemFunctions.Fill(c, label, labelSize, drive.Value.Label, true);
                }

                foreach ((ulong place, uint value) in new[] { (serial, 0x5A4C0123u), (longest, 255u), (flags, 6u) })
                {
                    if (place != 0)
                    {
                        c.Memory.Write(place, value);
                    }
                }

                if (system != 0)
                {
                    SystemFunctions.Fill(c, system, c.UInt(), "FAT32", true);
                }

                return 1;
            });
        }

        private static WindowsDrive? DriveOf(WindowsCall c, string name)
        {
            char letter = char.ToUpperInvariant((name == null ? c.Program.Paths.Current : c.Program.Paths.Full(name))[0]);
            foreach (WindowsDrive drive in c.Program.Host.Drives)
            {
                if (drive.Letter == letter)
                {
                    return drive;
                }
            }

            return null;
        }

        private static void AddMappings()
        {
            foreach (bool isWide in new[] { false, true })
            {
                Add("CreateFileMapping" + (isWide ? "W" : "A"), 6, c =>
                {
                    WindowsFile file = FileOf(c);
                    c.Pointer();
                    uint how = c.UInt();
                    long size = (long)c.UInt() << 32 | c.UInt();
                    size = size == 0 && file != null ? file.Length : size;
                    if (size == 0)
                    {
                        return c.Fail(WindowsError.BadParameter);
                    }

                    c.Fail(WindowsError.None);
                    return c.Program.Handles.Add(new MappingObject { File = file, Size = size, CanWrite = (how & 0x44) != 0 });
                });
                Add("OpenFileMapping" + (isWide ? "W" : "A"), 3, c => c.Fail(WindowsError.FileNotFound));
            }

            WindowsFunction map = c =>
            {
                MappingObject mapping = c.Program.Handles.Get<MappingObject>(c.Pointer(), c.Thread);
                uint access = c.UInt();
                long start = (long)c.UInt() << 32 | c.UInt(), size = c.Size();
                if (mapping == null || start > mapping.Size)
                {
                    return c.Fail(WindowsError.BadHandle);
                }

                size = size == 0 ? mapping.Size - start : size;
                ulong address = c.Memory.Allocate(size);
                if (address == 0)
                {
                    return c.Fail(WindowsError.NoMemory);
                }

                if (mapping.File != null)
                {
                    mapping.File.Position = start;
                    ReadInto(c.Memory, mapping.File, address, (uint)Math.Min(size, uint.MaxValue));
                }

                c.Program.Views[address] = new FileView { Mapping = mapping, Start = start, Size = size, IsChanged = mapping.CanWrite && (access & 2) != 0 };
                return address;
            };
            Add("MapViewOfFile", 5, map);
            Add("MapViewOfFileEx", 6, map);
            Add("FlushViewOfFile", 2, c =>
            {
                Save(c, c.Pointer());
                return 1;
            });
            Add("UnmapViewOfFile", 1, c =>
            {
                ulong address = c.Pointer();
                if (!c.Program.Views.TryGetValue(address, out FileView view))
                {
                    return c.Fail(WindowsError.BadParameter);
                }

                Save(c, address);
                c.Program.Views.Remove(address);
                c.Memory.Free(address, view.Size);
                return 1;
            });
        }

        private static void Save(WindowsCall c, ulong address)
        {
            if (c.Program.Views.TryGetValue(address, out FileView view) && view.IsChanged && view.Mapping.File != null)
            {
                view.Mapping.File.Position = view.Start;
                WriteFrom(c.Memory, view.Mapping.File, address, view.Size);
            }
        }

        private static void AddConsole()
        {
            Add("GetStdHandle", 1, c => c.Int() switch
            {
                -10 => c.Program.Handles.Input,
                -11 => c.Program.Handles.Output,
                -12 => c.Program.Handles.Error,
                _ => Invalid,
            });
            Add("SetStdHandle", 2, c =>
            {
                int which = c.Int();
                ulong handle = c.Pointer();
                switch (which)
                {
                    case -10:
                        c.Program.Handles.Input = handle;
                        break;
                    case -11:
                        c.Program.Handles.Output = handle;
                        break;
                    default:
                        c.Program.Handles.Error = handle;
                        break;
                }

                return 1;
            });
            Add("GetConsoleMode", 2, c =>
            {
                WindowsFile file = FileOf(c);
                if (file is not { IsConsole: true })
                {
                    return c.Fail(WindowsError.BadHandle);
                }

                c.Memory.Write(c.Pointer(), 7u); // for the screen this says that it understands codes for colors
                return 1;
            });
            Add("SetConsoleMode", 2, c => FileOf(c) is { IsConsole: true } ? 1 : c.Fail(WindowsError.BadHandle));
            Add("SetConsoleCtrlHandler", 2, c => 1);
            Add("GetConsoleCP", 0, c => TextFunctions.CodePage);
            Add("GetConsoleOutputCP", 0, c => TextFunctions.CodePage);
            Add("SetConsoleCP", 1, c => 1);
            Add("SetConsoleOutputCP", 1, c => 1);
            Add("AllocConsole", 0, c => 0);
            Add("AttachConsole", 1, c => 0);
            Add("FreeConsole", 0, c => 1);
            Add("WriteConsoleW", 5, c => WriteConsole(c, true));
            Add("WriteConsoleA", 5, c => WriteConsole(c, false));
            Add("ReadConsoleW", 5, c =>
            {
                c.Program.Handles.Reader = c.Thread;
                WindowsFile file = FileOf(c);
                ulong buffer = c.Pointer();
                byte[] bytes = new byte[Math.Min(c.UInt(), 1 << 16)];
                int count = file is KeyboardFile ? file.Read(bytes) : 0;
                string text = Encoding.UTF8.GetString(bytes, 0, count);
                c.Memory.Write(buffer, System.Runtime.InteropServices.MemoryMarshal.AsBytes(text.AsSpan()));
                c.Memory.Write(c.Pointer(), text.Length);
                return 1;
            });
            Add("ReadConsoleInputW", 4, c => c.Fail(WindowsError.NotSupported));
            Add("GetNumberOfConsoleInputEvents", 2, c =>
            {
                c.Pointer();
                c.Memory.Write(c.Pointer(), 0u);
                return 1;
            });
            Add("FlushConsoleInputBuffer", 1, c => 1);
            Add("GetConsoleScreenBufferInfo", 2, c =>
            {
                if (FileOf(c) is not ScreenFile)
                {
                    return c.Fail(WindowsError.BadHandle);
                }

                ulong info = c.Pointer();
                (int columns, int rows) = c.Program.Host.TextSize;
                short[] parts = { (short)columns, (short)rows, (short)c.Program.Screen.Column, (short)(rows - 1), (short)c.Program.Screen.Attribute, 0, 0, (short)(columns - 1), (short)(rows - 1), (short)columns, (short)rows };
                for (int n = 0; n < parts.Length; n++)
                {
                    c.Memory.Write(info + (ulong)n * 2, parts[n]);
                }

                return 1;
            });
            Add("SetConsoleTextAttribute", 2, c =>
            {
                c.Pointer();
                c.Program.Screen.SetAttribute((ushort)c.UInt());
                return 1;
            });
            Add("SetConsoleCursorPosition", 2, c => 1);
            Add("GetConsoleCursorInfo", 2, c =>
            {
                c.Pointer();
                ulong info = c.Pointer();
                c.Memory.Write(info, 25u);
                c.Memory.Write(info + 4, 1u);
                return 1;
            });
            Add("SetConsoleCursorInfo", 2, c => 1);
            Add("FillConsoleOutputCharacterA", 5, FillConsole);
            Add("FillConsoleOutputCharacterW", 5, FillConsole);
            Add("FillConsoleOutputAttribute", 5, FillConsole);
        }

        /// <summary>Programs fill the whole console with spaces to clear it.</summary>
        private static ulong FillConsole(WindowsCall c)
        {
            c.Pointer();
            uint letter = c.UInt(), count = c.UInt();
            c.UInt();
            c.Memory.Write(c.Pointer(), count);
            (int columns, int rows) = c.Program.Host.TextSize;
            if (letter == ' ' && count >= columns * rows)
            {
                c.Program.Screen.Flush();
                c.Program.Host.ClearText();
            }

            return 1;
        }

        private static ulong WriteConsole(WindowsCall c, bool isWide)
        {
            WindowsFile file = FileOf(c);
            ulong buffer = c.Pointer();
            int count = c.Int();
            ulong written = c.Pointer();
            if (file is not ScreenFile)
            {
                return c.Fail(WindowsError.BadHandle);
            }

            if (isWide)
            {
                c.Program.Screen.Write(c.Memory.ReadWide(buffer, count), false);
            }
            else
            {
                WriteFrom(c.Memory, file, buffer, count);
            }

            if (written != 0)
            {
                c.Memory.Write(written, count);
            }

            return 1;
        }

        private sealed class FolderFile : WindowsFile
        {
            public string Path;

            public override int Read(Span<byte> target) => 0;

            public override bool Write(ReadOnlySpan<byte> source) => false;
        }
    }

    /// <summary>A part of a file that is in the memory of the program.</summary>
    public struct FileView
    {
        public MappingObject Mapping;
        public long Start;
        public long Size;
        public bool IsChanged;
    }
}
