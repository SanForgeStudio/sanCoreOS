/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System;
using System.Collections.Generic;
using System.IO;

namespace sanCore.core
{
    /// <summary>A program the user can start: an installed app, a file, or an example that comes with sanCore.</summary>
    public sealed class ProgramEntry
    {
        public string Name;
        public string Place;
        public string Path; // null for an example
        public InstalledApp App; // null for anything that was not installed
    }

    /// <summary>Finds programs: *.san files in the 'apps' folder of every disk, and the examples.</summary>
    public static class ProgramLibrary
    {
        public const string Extension = ".san";
        public const string FolderName = "apps";

        private const string ExamplePrefix = "example/";
        private const string GuideName = "LanguageGuide";

        private static readonly string[] examples = { "Hello", "Guess the number", "Click counter", "Paint", "Catch", "To-do list" };

        /// <summary>Goes up whenever a program is saved, so lists know to look again.</summary>
        public static int Version { get; private set; }

        /// <summary>Where new programs go: a disk that may be written to, or else memory.</summary>
        public static string DefaultFolder => FileTools.Join(Volumes.ForSaving?.Path ?? Storage.Home, FolderName);

        public static bool IsProgram(string path) => path.EndsWith(Extension, StringComparison.OrdinalIgnoreCase);

        public static List<ProgramEntry> List()
        {
            List<ProgramEntry> entries = new List<ProgramEntry>();
            foreach (InstalledApp app in InstalledApps.All)
            {
                entries.Add(new ProgramEntry { Name = app.Info.Name, Place = "App, " + app.Volume.Label, Path = app.MainPath, App = app });
            }

            foreach (Volume volume in Volumes.All)
            {
                string folder = FileTools.Join(volume.Path, FolderName);
                if (!volume.IsMounted || !Directory.Exists(folder))
                {
                    continue;
                }

                foreach (string path in Directory.GetFiles(folder))
                {
                    if (IsProgram(path))
                    {
                        entries.Add(new ProgramEntry { Name = NameOf(path), Place = volume.Label, Path = path });
                    }
                }
            }

            foreach (string name in examples)
            {
                entries.Add(new ProgramEntry { Name = name, Place = "Example" });
            }

            return entries;
        }

        public static string NameOf(string path)
        {
            string name = FileTools.NameOf(path);
            return IsProgram(name) ? name.Substring(0, name.Length - Extension.Length) : name;
        }

        public static TextFile Open(ProgramEntry entry)
            => entry.Path != null ? TextFile.Load(entry.Path) : TextFile.New(ReadExample(entry.Name));

        public static string ReadExample(string name) => ReadResource(ExamplePrefix + name);

        public static string ReadGuide() => ReadResource(GuideName);

        /// <summary>Makes the 'apps' folder when a program is saved in one for the first time.</summary>
        public static void PrepareFolder(string programPath)
        {
            string folder = FileTools.Parent(programPath);
            if (FileTools.NameOf(folder) == FolderName && !Directory.Exists(folder))
            {
                Directory.CreateDirectory(folder);
            }
        }

        public static void NoteSaved() => Version++;

        private static string ReadResource(string name)
        {
            using Stream stream = typeof(ProgramLibrary).Assembly.GetManifestResourceStream(name);
            using StreamReader reader = new StreamReader(stream);
            return reader.ReadToEnd().Replace("\r\n", "\n");
        }
    }
}
