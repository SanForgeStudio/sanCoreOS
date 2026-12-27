/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace sanCore.core
{
    /// <summary>
    /// What the user chose in the Settings app, in sancore/settings.txt. It is
    /// read from every disk, and saved on a disk where saving is allowed.
    /// </summary>
    public static class Settings
    {
        public const string FolderName = "sancore";

        private const string FileName = "settings.txt";
        private const char ListSeparator = '|';

        private static readonly SortedDictionary<string, string> values = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private static readonly HashSet<string> readFrom = new HashSet<string>();

        /// <summary>Goes up at every change, so the desktop knows to look again.</summary>
        public static int Version { get; private set; }

        /// <summary>Whether a change stays after a restart.</summary>
        public static bool IsKept => Volumes.ForSaving is { Partition: not null };

        /// <summary>Reads the settings on disks that were not read before. What is set already stays.</summary>
        public static void Load()
        {
            foreach (Volume volume in Volumes.All)
            {
                string path = PathOn(volume);
                if (!volume.IsMounted || !readFrom.Add(volume.Path) || !File.Exists(path))
                {
                    continue;
                }

                foreach (KeyValuePair<string, string> pair in KeyValues.Parse(TextFile.Load(path).Text))
                {
                    values.TryAdd(pair.Key, pair.Value);
                }

                Version++;
            }
        }

        public static string Get(string name, string fallback) => values.GetValueOrDefault(name, fallback);

        public static bool IsOn(string name, bool fallback) => Get(name, fallback ? "on" : "off") == "on";

        public static List<string> GetList(string name, string fallback)
            => Get(name, fallback).Split(ListSeparator, StringSplitOptions.RemoveEmptyEntries).ToList();

        public static void Set(string name, string value)
        {
            values[name] = value;
            Version++;
            if (Volumes.ForSaving == null)
            {
                return;
            }

            string path = PathOn(Volumes.ForSaving);
            Directory.CreateDirectory(FileTools.Parent(path));
            File.WriteAllText(path, KeyValues.Write(values));
        }

        public static void Set(string name, bool value) => Set(name, value ? "on" : "off");

        public static void SetList(string name, IEnumerable<string> items) => Set(name, string.Join(ListSeparator, items));

        private static string PathOn(Volume volume) => FileTools.Join(FileTools.Join(volume.Path, FolderName), FileName);
    }
}
