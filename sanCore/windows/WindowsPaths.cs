/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System;
using System.Collections.Generic;
using System.IO;

namespace sanCore.windows
{
    /// <summary>Translates between names such as C:\tools\a.txt and the folders of sanCore.</summary>
    public sealed class WindowsPaths
    {
        private const string LongPrefix = @"\\?\";

        private readonly WindowsDrive[] drives;
        private string current;

        /// <param name="folder">The folder of sanCore that the program starts in.</param>
        public WindowsPaths(WindowsDrive[] drives, string folder)
        {
            this.drives = drives;
            current = ToWindows(folder);
        }

        /// <summary>The folder where names without a folder are, without a backslash at the end except for a whole disk.</summary>
        public string Current
        {
            get => current;
            set => current = value;
        }

        public string ToWindows(string path)
        {
            foreach (WindowsDrive drive in drives)
            {
                if (path == drive.Folder || path.StartsWith(drive.Folder + "/", StringComparison.Ordinal))
                {
                    return drive.Letter + @":\" + path.Substring(drive.Folder.Length).TrimStart('/').Replace('/', '\\');
                }
            }

            return @"C:\" + path.TrimStart('/').Replace('/', '\\');
        }

        /// <summary>The whole name, with the disk and without "." and "..".</summary>
        public string Full(string name)
        {
            name = name.Replace('/', '\\');
            if (name.StartsWith(LongPrefix) || name.StartsWith(@"\\.\"))
            {
                name = name.Substring(LongPrefix.Length);
            }

            if (name.Length < 2 || name[1] != ':')
            {
                name = name.StartsWith('\\') ? current.Substring(0, 2) + name : current + "\\" + name;
            }
            else if (name.Length == 2 || name[2] != '\\')
            {
                bool isCurrent = char.ToUpperInvariant(name[0]) == char.ToUpperInvariant(current[0]);
                name = (isCurrent ? current : name.Substring(0, 2)) + "\\" + name.Substring(2);
            }

            List<string> parts = new List<string>();
            foreach (string part in name.Substring(3).Split('\\'))
            {
                if (part == "..")
                {
                    parts.RemoveRange(Math.Max(0, parts.Count - 1), Math.Min(1, parts.Count));
                }
                else if (part != "" && part != ".")
                {
                    parts.Add(part.TrimEnd(' '));
                }
            }

            return char.ToUpperInvariant(name[0]) + @":\" + string.Join('\\', parts);
        }

        /// <summary>The path in sanCore, or null when that disk is not there. Capitals do not matter to Windows, so they do not here.</summary>
        public string ToHost(string name)
        {
            string full = Full(name);
            foreach (WindowsDrive drive in drives)
            {
                if (drive.Letter == full[0])
                {
                    string path = drive.Folder;
                    foreach (string part in full.Substring(3).Split('\\', StringSplitOptions.RemoveEmptyEntries))
                    {
                        path += "/" + part;
                    }

                    return MatchCapitals(drive.Folder, path);
                }
            }

            return null;
        }

        /// <summary>Finds a library in the folder of the program or the current one. Returns a path in sanCore, or null.</summary>
        public string Find(string name, string program)
        {
            string nearProgram = ToHost(program.Substring(0, program.LastIndexOf('\\') + 1) + name);
            if (nearProgram != null && File.Exists(nearProgram))
            {
                return nearProgram;
            }

            string nearCurrent = ToHost(name);
            return nearCurrent != null && File.Exists(nearCurrent) ? nearCurrent : null;
        }

        public static byte[] ReadAll(string path)
        {
            using FileStream stream = new FileStream(path, FileMode.Open, FileAccess.Read);
            if (stream.Length > int.MaxValue / 2 || !WindowsProgram.HasMemoryFor(stream.Length))
            {
                throw new IOException("There is not enough memory to open this file");
            }

            byte[] data = new byte[stream.Length];
            stream.ReadExactly(data);
            return data;
        }

        /// <summary>What is at a path in sanCore, or null when nothing is.</summary>
        public static FileFacts? FactsOf(string path, bool canChange)
        {
            bool isFolder = Directory.Exists(path);
            if (!isFolder && !File.Exists(path))
            {
                return null;
            }

            FileSystemInfo info = isFolder ? new DirectoryInfo(path) : new FileInfo(path);
            return new FileFacts
            {
                Name = Path.GetFileName(path),
                IsFolder = isFolder,
                Size = isFolder ? 0 : ((FileInfo)info).Length,
                Changed = TimeOf(info),
                IsReadOnly = !isFolder && !canChange,
            };
        }

        /// <summary>Everything in a folder that fits a pattern such as *.txt, with "." and ".." first like Windows has them.</summary>
        public static Queue<FileFacts> List(string folder, string pattern, bool canChange)
        {
            Queue<FileFacts> found = new Queue<FileFacts>();
            foreach (string special in new[] { ".", ".." })
            {
                if (Matches(special, pattern))
                {
                    found.Enqueue(new FileFacts { Name = special, IsFolder = true, Changed = new DateTime(2026, 1, 1) });
                }
            }

            List<string> paths = new List<string>(Directory.GetDirectories(folder));
            paths.AddRange(Directory.GetFiles(folder));
            paths.Sort(StringComparer.OrdinalIgnoreCase);
            foreach (string path in paths)
            {
                if (Matches(Path.GetFileName(path), pattern) && FactsOf(path, canChange) is { } facts)
                {
                    found.Enqueue(facts);
                }
            }

            return found;
        }

        /// <summary>Whether a name fits a pattern with * and ?.</summary>
        public static bool Matches(string name, string pattern)
        {
            pattern = pattern == "*.*" ? "*" : pattern;
            int n = 0, p = 0, star = -1, retry = 0;
            while (n < name.Length)
            {
                if (p < pattern.Length && pattern[p] == '*')
                {
                    star = p++;
                    retry = n;
                }
                else if (p < pattern.Length && (pattern[p] == '?' || char.ToUpperInvariant(pattern[p]) == char.ToUpperInvariant(name[n])))
                {
                    p++;
                    n++;
                }
                else if (star >= 0)
                {
                    p = star + 1;
                    n = ++retry;
                }
                else
                {
                    return false;
                }
            }

            return pattern.AsSpan(p).Trim('*').Length == 0;
        }

        private static DateTime TimeOf(FileSystemInfo info)
        {
            try
            {
                DateTime time = info.LastWriteTime;
                return time.Year < 1980 ? new DateTime(1980, 1, 1) : time;
            }
            catch (Exception)
            {
                return new DateTime(1980, 1, 1); // not every disk in sanCore can tell
            }
        }

        private static string MatchCapitals(string root, string path)
        {
            if (path == root || File.Exists(path) || Directory.Exists(path))
            {
                return path;
            }

            int slash = path.LastIndexOf('/');
            string folder = MatchCapitals(root, path.Substring(0, slash)), name = path.Substring(slash + 1);
            if (Directory.Exists(folder))
            {
                foreach (string entry in Directory.GetFileSystemEntries(folder))
                {
                    if (Path.GetFileName(entry).Equals(name, StringComparison.OrdinalIgnoreCase))
                    {
                        return folder + "/" + Path.GetFileName(entry);
                    }
                }
            }

            return folder + "/" + name;
        }
    }
}
