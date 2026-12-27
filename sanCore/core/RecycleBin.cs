/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace sanCore.core
{
    public sealed class DeletedItem
    {
        public string OriginalPath;
        public DateTime When;
        public bool IsFolder;

        /// <summary>Where it is now, and the note next to it that says where it came from.</summary>
        internal string DataPath;
        internal string NotePath;

        public string Name => FileTools.NameOf(OriginalPath);
    }

    /// <summary>
    /// Deleted files, until the user empties the bin. Every disk has its own
    /// bin, so deleting never copies anything and works on a full disk too.
    /// </summary>
    public static class RecycleBin
    {
        public const string FolderName = "recycle.bin";

        private const string DataExtension = ".item";
        private const string NoteExtension = ".txt";
        private const string DateFormat = "yyyy-MM-dd HH:mm:ss";

        /// <summary>Goes up at every change, so windows know to look again.</summary>
        public static int Version { get; private set; }

        public static bool IsBin(string path) => FileTools.NameOf(path) == FolderName;

        public static bool IsInside(string path) => path.Contains("/" + FolderName + "/", StringComparison.Ordinal) || IsBin(path);

        /// <summary>Moves a file or folder to the bin of its disk.</summary>
        public static void Put(string path)
        {
            Volume volume = Writable(path);
            string bin = FileTools.Join(volume.Path, FolderName);
            Directory.CreateDirectory(bin);

            int number = 1;
            while (FileTools.Exists(DataPath(bin, number)) || File.Exists(NotePath(bin, number)))
            {
                number++;
            }

            // The note first: a note without an item is harmless, an item without a note is lost
            Dictionary<string, string> note = new Dictionary<string, string>
            {
                ["path"] = path,
                ["when"] = SystemClock.Now.ToString(DateFormat, CultureInfo.InvariantCulture),
            };
            File.WriteAllText(NotePath(bin, number), KeyValues.Write(note));
            try
            {
                Move(path, DataPath(bin, number));
            }
            catch
            {
                File.Delete(NotePath(bin, number));
                throw;
            }

            Version++;
        }

        /// <summary>Everything in the bins of all disks, the last deleted first.</summary>
        public static List<DeletedItem> List()
        {
            List<DeletedItem> items = new List<DeletedItem>();
            foreach (Volume volume in Volumes.All)
            {
                string bin = FileTools.Join(volume.Path, FolderName);
                if (!volume.IsMounted || !Directory.Exists(bin))
                {
                    continue;
                }

                foreach (string notePath in Directory.GetFiles(bin))
                {
                    string dataPath = notePath.Substring(0, Math.Max(0, notePath.Length - NoteExtension.Length)) + DataExtension;
                    if (!notePath.EndsWith(NoteExtension, StringComparison.Ordinal) || !FileTools.Exists(dataPath))
                    {
                        continue;
                    }

                    Dictionary<string, string> note = KeyValues.Parse(File.ReadAllText(notePath));
                    DateTime.TryParseExact(note.GetValueOrDefault("when", ""), DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime when);
                    items.Add(new DeletedItem
                    {
                        OriginalPath = note.GetValueOrDefault("path", FileTools.Join(volume.Path, "Unknown")),
                        When = when,
                        IsFolder = Directory.Exists(dataPath),
                        DataPath = dataPath,
                        NotePath = notePath,
                    });
                }
            }

            items.Sort((a, b) => b.When.CompareTo(a.When));
            return items;
        }

        /// <summary>Puts an item back. Returns where, which is next to the old place when that is taken.</summary>
        public static string Restore(DeletedItem item)
        {
            Volume volume = Writable(item.DataPath);
            string folder = FileTools.Parent(item.OriginalPath);

            // A USB stick can have another path than when the file was deleted
            if (Volumes.Of(folder) != volume)
            {
                folder = volume.Path;
            }

            Directory.CreateDirectory(folder);
            string target = FileTools.FreePath(folder, item.Name);
            Move(item.DataPath, target);
            File.Delete(item.NotePath);
            Version++;
            return target;
        }

        /// <summary>Deletes an item for good.</summary>
        public static void Delete(DeletedItem item)
        {
            Writable(item.DataPath);
            if (item.IsFolder)
            {
                Directory.Delete(item.DataPath, true);
            }
            else
            {
                File.Delete(item.DataPath);
            }

            File.Delete(item.NotePath);
            Version++;
        }

        private static string DataPath(string bin, int number) => FileTools.Join(bin, number + DataExtension);

        private static string NotePath(string bin, int number) => FileTools.Join(bin, number + NoteExtension);

        private static Volume Writable(string path)
            => Volumes.Of(path) is { CanWrite: true } volume ? volume : throw new IOException("This disk is read-only. Press 'Allow saving' in Files first");

        private static void Move(string source, string target)
        {
            if (Directory.Exists(source))
            {
                Directory.Move(source, target);
            }
            else
            {
                File.Move(source, target);
            }
        }
    }
}
