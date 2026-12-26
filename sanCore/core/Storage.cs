/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System;
using System.IO;
using Cosmos.Kernel.HAL.Devices.Storage;
using Cosmos.Kernel.System.FileSystem;
using Cosmos.Kernel.System.FileSystem.Fat;

namespace sanCore.core
{
    /// <summary>
    /// The writable home folder. It lives in memory, so sanCore never writes to
    /// a disk of the machine it boots on, and its contents are gone after a restart.
    /// </summary>
    public static class Storage
    {
        public const string Home = "/ram";

        private const ulong SectorSize = 512;
        private const ulong SectorCount = 32768; // 16 MiB

        public static bool IsReady { get; private set; }

        public static bool Initialize()
        {
            RamDisk disk = new RamDisk(SectorSize, SectorCount);
            IsReady = VfsManager.RegisterFileSystem("ramfat", new FatFileSystemType(disk))
                && VfsManager.TryFormat("ramfat", "", new FatFormatOptions { Type = FatType.Fat16 })
                && VfsManager.TryMount("ramfat", "", MountFlags.None, Home, out _);

            if (IsReady)
            {
                Directory.SetCurrentDirectory(Home);
            }

            return IsReady;
        }

        private sealed class RamDisk : IBlockDevice
        {
            private readonly byte[] data;

            public RamDisk(ulong blockSize, ulong blockCount)
            {
                BlockSize = blockSize;
                BlockCount = blockCount;
                data = new byte[blockSize * blockCount];
            }

            public string Name => "ramdisk";
            public ulong BlockSize { get; }
            public ulong BlockCount { get; }

            public void ReadBlock(ulong blockNo, ulong blockCount, Span<byte> target)
                => data.AsSpan((int)(blockNo * BlockSize), (int)(blockCount * BlockSize)).CopyTo(target);

            public void WriteBlock(ulong blockNo, ulong blockCount, ReadOnlySpan<byte> source)
                => source.Slice(0, (int)(blockCount * BlockSize)).CopyTo(data.AsSpan((int)(blockNo * BlockSize)));

            public void Flush()
            {
            }
        }
    }
}
