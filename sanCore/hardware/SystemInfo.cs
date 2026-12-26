/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics.X86;
using System.Text;
using Cosmos.Kernel.System.Diagnostics;

namespace sanCore.hardware
{
    public static class SystemInfo
    {
        private const uint ExtendedLeaf = 0x80000000;
        private const uint BrandLeafFirst = 0x80000002;
        private const int BrandLeafCount = 3;
        private const ulong BytesPerMB = 1024 * 1024;

        private static string cpuName;

        public static string CpuName => cpuName ??= ReadCpuName();

        public static ulong TotalMemoryMB => MemoryDiagnostics.TotalPages * MemoryDiagnostics.PageSizeBytes / BytesPerMB;

        public static ulong FreeMemoryMB => MemoryDiagnostics.FreePages * MemoryDiagnostics.PageSizeBytes / BytesPerMB;

        private static string ReadCpuName()
        {
            uint highestLeaf = (uint)X86Base.CpuId(unchecked((int)ExtendedLeaf), 0).Eax;
            if (highestLeaf < BrandLeafFirst + BrandLeafCount - 1)
            {
                return "Unknown processor";
            }

            Span<int> brand = stackalloc int[BrandLeafCount * 4];
            for (int i = 0; i < BrandLeafCount; i++)
            {
                (brand[i * 4], brand[i * 4 + 1], brand[i * 4 + 2], brand[i * 4 + 3]) = X86Base.CpuId(unchecked((int)(BrandLeafFirst + i)), 0);
            }

            return Encoding.ASCII.GetString(MemoryMarshal.AsBytes(brand)).Trim('\0', ' ');
        }
    }
}
