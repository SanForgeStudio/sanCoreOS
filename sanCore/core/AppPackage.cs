/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace sanCore.core
{
    /// <summary>What an app says about itself, in its app.txt.</summary>
    public sealed class AppInfo
    {
        public const string FileName = "app.txt";
        public const string DefaultMain = "main" + ProgramLibrary.Extension;

        private const int MaxIdLength = 60;
        private const int MaxNameLength = 40;

        /// <summary>Never changes, so a new version finds the old one. Like "sanforge.snake".</summary>
        public string Id;
        public string Name;
        public string Version = "1.0";
        public string Publisher = "Unknown";
        public string Description = "";
        public string Main = DefaultMain;

        /// <summary>One character on the icon, and its color as "#rrggbb".</summary>
        public string Symbol = "";
        public string Color = "";

        public static AppInfo Parse(string text)
        {
            Dictionary<string, string> values = KeyValues.Parse(text);
            AppInfo info = new AppInfo
            {
                Id = values.GetValueOrDefault("id", ""),
                Name = values.GetValueOrDefault("name", ""),
            };
            info.Version = values.GetValueOrDefault("version", info.Version);
            info.Publisher = values.GetValueOrDefault("publisher", info.Publisher);
            info.Description = values.GetValueOrDefault("description", info.Description);
            info.Main = values.GetValueOrDefault("main", info.Main);
            info.Symbol = values.GetValueOrDefault("symbol", info.Symbol);
            info.Color = values.GetValueOrDefault("color", info.Color);

            if (!IsId(info.Id))
            {
                throw new IOException("The app has no valid id in its " + FileName);
            }

            if (FileTools.CheckName(info.Name) != null || info.Name.Length > MaxNameLength)
            {
                throw new IOException("The app has no valid name in its " + FileName);
            }

            if (FileTools.CheckName(info.Main) != null || !ProgramLibrary.IsProgram(info.Main))
            {
                throw new IOException("The app does not say which program to start");
            }

            return info;
        }

        public string Write() => KeyValues.Write(new Dictionary<string, string>
        {
            ["id"] = Id,
            ["name"] = Name,
            ["version"] = Version,
            ["publisher"] = Publisher,
            ["description"] = Description,
            ["main"] = Main,
            ["symbol"] = Symbol,
            ["color"] = Color,
        });

        /// <summary>Above 0 when this version is newer than the other one.</summary>
        public int CompareVersion(string other)
        {
            string[] mine = Version.Split('.');
            string[] theirs = other.Split('.');
            for (int i = 0; i < Math.Max(mine.Length, theirs.Length); i++)
            {
                int difference = Part(mine, i).CompareTo(Part(theirs, i));
                if (difference != 0)
                {
                    return difference;
                }
            }

            return 0;
        }

        /// <summary>An id made from a name, for apps the user makes.</summary>
        public static string IdFor(string publisher, string name) => Plain(publisher) + "." + Plain(name);

        private static string Plain(string text)
        {
            StringBuilder plain = new StringBuilder();
            foreach (char c in text.ToLowerInvariant())
            {
                if (char.IsAsciiLetterOrDigit(c) && plain.Length < MaxIdLength / 2 - 1)
                {
                    plain.Append(c);
                }
            }

            return plain.Length == 0 ? "app" : plain.ToString();
        }

        private static bool IsId(string id)
        {
            foreach (char c in id)
            {
                if (!char.IsAsciiLetterOrDigit(c) && c != '.' && c != '-')
                {
                    return false;
                }
            }

            return id != "" && id.Length <= MaxIdLength;
        }

        private static int Part(string[] parts, int index) => index < parts.Length && int.TryParse(parts[index], out int number) ? number : 0;
    }

    /// <summary>
    /// An app to install: a .sanapp file, which is a ZIP file with app.txt, the
    /// program and the files it needs, all without folders.
    /// </summary>
    public sealed class AppPackage
    {
        public const string Extension = ".sanapp";

        private const int MaxFiles = 200;
        private const long MaxBytes = 8 * 1024 * 1024;

        public AppInfo Info { get; private set; }
        public Dictionary<string, byte[]> Files { get; } = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        public long Size { get; private set; }

        public static bool IsPackage(string path) => path.EndsWith(Extension, StringComparison.OrdinalIgnoreCase);

        /// <summary>Opens a package and checks all of it. Throws an <see cref="IOException"/> with a readable reason.</summary>
        public static AppPackage Read(byte[] data)
        {
            AppPackage package = new AppPackage();
            try
            {
                using ZipArchive zip = new ZipArchive(new MemoryStream(data), ZipArchiveMode.Read);
                if (zip.Entries.Count > MaxFiles)
                {
                    throw new IOException("The app has too many files");
                }

                foreach (ZipArchiveEntry entry in zip.Entries)
                {
                    package.Add(entry.FullName, ReadAll(entry, MaxBytes - package.Size));
                }
            }
            catch (InvalidDataException)
            {
                throw new IOException("This is not a sanCore app, or the file is damaged");
            }

            if (!package.Files.TryGetValue(AppInfo.FileName, out byte[] info))
            {
                throw new IOException("This is not a sanCore app: it has no " + AppInfo.FileName);
            }

            package.Info = AppInfo.Parse(Encoding.UTF8.GetString(info));
            if (!package.Files.ContainsKey(package.Info.Main))
            {
                throw new IOException("The app has no " + package.Info.Main);
            }

            return package;
        }

        /// <summary>Makes a package file from an app and its files.</summary>
        public static byte[] Write(AppInfo info, IEnumerable<KeyValuePair<string, byte[]>> files)
        {
            ZipWriter zip = new ZipWriter();
            zip.Add(AppInfo.FileName, Encoding.UTF8.GetBytes(info.Write()));
            foreach (KeyValuePair<string, byte[]> file in files)
            {
                zip.Add(file.Key, file.Value);
            }

            return zip.Finish();
        }

        private void Add(string name, byte[] data)
        {
            if (FileTools.CheckName(name) != null)
            {
                throw new IOException("The app has a file with a name that is not allowed: " + name);
            }

            if (!Files.TryAdd(name, data))
            {
                throw new IOException("The app has two files called " + name);
            }

            Size += data.Length;
        }

        /// <summary>Counts what comes out, because the size a ZIP file claims can be a lie.</summary>
        private static byte[] ReadAll(ZipArchiveEntry entry, long most)
        {
            using Stream input = entry.Open();
            using MemoryStream output = new MemoryStream();
            byte[] block = new byte[16 * 1024];
            int read;
            while ((read = input.Read(block, 0, block.Length)) > 0)
            {
                output.Write(block, 0, read);
                if (output.Length > most)
                {
                    throw new IOException("The app is larger than 8 MB");
                }
            }

            return output.ToArray();
        }
    }
}
