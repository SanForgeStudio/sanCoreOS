/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System;
using System.Collections.Generic;
using System.IO;
using Cosmos.Kernel.System.Diagnostics;
using Cosmos.Kernel.System.FileSystem;
using Cosmos.Kernel.System.FileSystem.Fat;
using Cosmos.Kernel.System.Storage;

namespace sanCore.core
{
    /// <summary>A place files can live: the RAM disk, or a partition of a disk or USB stick.</summary>
    public sealed class Volume
    {
        public string Path;
        public string Label;
        public Partition Partition; // null for the RAM disk
        public bool IsMounted;
        public bool CanWrite;
    }

    /// <summary>
    /// Finds disks and USB sticks and opens them read-only. Nothing is written to
    /// a real disk until the user allows it for that volume, and that permission
    /// lasts until it is withdrawn, the disk is pulled out, or the PC restarts.
    /// </summary>
    public static class Volumes
    {
        private const string FatName = "fat";
        private const ulong BytesPerMB = 1024 * 1024;
        private const string AlwaysFileName = "always-allow-saving.txt";

        private static readonly List<Volume> volumes = new List<Volume>();
        private static bool initialized;

        public static IReadOnlyList<Volume> All => volumes;

        /// <summary>Goes up when disks come or go.</summary>
        public static int Version { get; private set; }

        /// <summary>Picks up disks that came or went. Returns true when the list changed.</summary>
        public static bool Refresh()
        {
            bool changed = false;
            if (!initialized)
            {
                initialized = true;
                VfsManager.RegisterFileSystem(FatName, new FatFileSystemType());
                if (Storage.IsReady)
                {
                    volumes.Add(new Volume { Path = Storage.Home, Label = "Memory (temporary)", IsMounted = true, CanWrite = true });
                }

                changed = true;
            }

            IReadOnlyList<Partition> partitions = StorageManager.Partitions;
            for (int i = volumes.Count - 1; i >= 0; i--)
            {
                if (volumes[i].Partition != null && !Contains(partitions, volumes[i].Partition))
                {
                    if (volumes[i].IsMounted)
                    {
                        VfsManager.TryUnmount(volumes[i].Path);
                    }

                    volumes.RemoveAt(i);
                    changed = true;
                }
            }

            foreach (Partition partition in partitions)
            {
                // The CD sanCore started from has nothing on it for the user
                if (partition.Host.Name.StartsWith("cdrom") || volumes.Exists(v => v.Partition == partition))
                {
                    continue;
                }

                Volume volume = new Volume { Partition = partition, Path = "/" + partition.Name, Label = Describe(partition) };
                volume.IsMounted = Mount(volume, MountFlags.ReadOnly);
                volumes.Add(volume);
                changed = true;
                if (IsAlwaysWritable(volume))
                {
                    SetWritable(volume, true);
                }
            }

            Version += changed ? 1 : 0;
            return changed;
        }

        /// <summary>Where new files go: a disk that may be written to, or else memory.</summary>
        public static Volume ForSaving
            => volumes.Find(v => v.Partition != null && v.CanWrite) ?? volumes.Find(v => v.Path == Storage.Home);

        /// <summary>The volume a path is on, or null.</summary>
        public static Volume Of(string path)
            => volumes.Find(v => path == v.Path || path.StartsWith(v.Path + "/", StringComparison.Ordinal));

        /// <summary>Allows or stops saving. Stopping writes everything out, so the disk can be pulled out safely.</summary>
        public static bool SetWritable(Volume volume, bool writable)
        {
            if (volume.Partition == null || !volume.IsMounted)
            {
                return false;
            }

            VfsManager.TryUnmount(volume.Path);
            volume.CanWrite = writable && Mount(volume, MountFlags.None);
            volume.IsMounted = volume.CanWrite || Mount(volume, MountFlags.ReadOnly);
            return volume.CanWrite == writable && volume.IsMounted;
        }

        /// <summary>Whether the user allowed saving on this disk after every restart. The disk itself remembers it.</summary>
        public static bool IsAlwaysWritable(Volume volume) => volume.Partition != null && volume.IsMounted && File.Exists(AlwaysPath(volume));

        public static void SetAlwaysWritable(Volume volume, bool always)
        {
            if (!always)
            {
                File.Delete(AlwaysPath(volume));
                return;
            }

            Directory.CreateDirectory(FileTools.Parent(AlwaysPath(volume)));
            File.WriteAllText(AlwaysPath(volume), "sanCore may save on this disk after every restart. Delete this file to stop that.\n");
        }

        /// <summary>Free and total space in MB, or null when the volume cannot tell.</summary>
        public static (ulong Free, ulong Total)? Space(Volume volume)
        {
            if (!volume.IsMounted || !VfsManager.TryStatFs(volume.Path, out VfsStatFs stats))
            {
                return null;
            }

            return (stats.AvailableBlocks * stats.BlockSize / BytesPerMB, stats.Blocks * stats.BlockSize / BytesPerMB);
        }

        private static string AlwaysPath(Volume volume) => FileTools.Join(FileTools.Join(volume.Path, Settings.FolderName), AlwaysFileName);

        private static bool Mount(Volume volume, MountFlags flags)
        {
            try
            {
                return VfsManager.TryMount(FatName, volume.Partition, flags, volume.Path, out _);
            }
            catch (Exception e)
            {
                Log.WriteString("[sanCore] " + volume.Path + " could not be opened: " + e.Message + "\n");
                return false;
            }
        }

        private static bool Contains(IReadOnlyList<Partition> partitions, Partition wanted)
        {
            foreach (Partition partition in partitions)
            {
                if (partition == wanted)
                {
                    return true;
                }
            }

            return false;
        }

        private static string Describe(Partition partition)
        {
            ulong megabytes = partition.BlockCount * partition.BlockSize / BytesPerMB;
            string size = megabytes >= 10240 ? megabytes / 1024 + " GB" : megabytes + " MB";
            return (partition.Host.Name.StartsWith("usb") ? "USB stick, " : "Disk, ") + size;
        }
    }
}
