/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System;
using System.Collections.Generic;

namespace sanCore.windows
{
    /// <summary>A function that a program wants from a library.</summary>
    public struct PeImport
    {
        public string Library; // in lower case, without ".dll"
        public string Name; // null when it is asked for by number
        public int Number;
        public ulong Slot; // where the program expects the address
    }

    /// <summary>An .exe or .dll file: what is in it, and where that goes in memory.</summary>
    public sealed class PeImage
    {
        private const ushort RelocationsStripped = 1;
        private const uint WindowsSubsystem = 2;
        private const int LargestImage = 256 * 1024 * 1024;

        private readonly byte[] file;
        private readonly int optional; // where the header with the sizes starts
        private readonly int directories;
        private readonly int sections;
        private readonly int sectionCount;
        private readonly bool isFixed;
        private GuestMemory memory;

        public PeImage(byte[] file, string name)
        {
            this.file = file;
            Name = name;
            if (file.Length < 0x40 || file[0] != 'M' || file[1] != 'Z')
            {
                throw new ProgramFault("This is not a Windows program");
            }

            int header = Int(0x3C);
            if (header < 0 || header > file.Length - 0x108 || Int(header) != 0x4550)
            {
                throw new ProgramFault("This is a program for DOS or an old Windows, which sanCore cannot run");
            }

            int machine = Short(header + 4);
            Is64 = machine == 0x8664;
            if (!Is64 && machine != 0x14C)
            {
                throw new ProgramFault("This program is for another kind of processor, such as ARM");
            }

            sectionCount = Short(header + 6);
            isFixed = (Short(header + 22) & RelocationsStripped) != 0;
            optional = header + 24;
            directories = optional + (Is64 ? 112 : 96);
            sections = optional + Short(header + 20);
            PreferredBase = Is64 ? Long(optional + 24) : (uint)Int(optional + 28);
            Size = Int(optional + 56);
            HasWindows = (uint)Short(optional + 68) == WindowsSubsystem;
            if (Size <= 0 || Size > LargestImage || sections + sectionCount * 40 > file.Length)
            {
                throw new ProgramFault("This file is damaged");
            }
        }

        public string Name { get; }
        public bool Is64 { get; }
        public bool HasWindows { get; }
        public ulong PreferredBase { get; }
        public int Size { get; }
        public ulong Base { get; private set; }

        /// <summary>Whether it was made with .NET, and has no code for the processor in it.</summary>
        public bool IsDotNet => Directory(14).Size != 0;

        public ulong Entry => Int(optional + 16) == 0 ? 0 : Base + (uint)Int(optional + 16);

        public ulong StackSize => Is64 ? Long(optional + 72) : (uint)Int(optional + 72);

        /// <summary>The place and size of one of the 16 tables.</summary>
        public (uint Place, int Size) Directory(int number)
            => number < Int(directories - 4) ? ((uint)Int(directories + number * 8), Int(directories + number * 8 + 4)) : (0, 0);

        /// <summary>Copies the file to its place in memory, and changes the addresses in it when it could not get the place it wants.</summary>
        public void Load(GuestMemory memory)
        {
            this.memory = memory;
            if (PreferredBase % GuestMemory.BlockSize == 0 && PreferredBase < 0x7000_0000 && memory.Map(PreferredBase, Size))
            {
                Base = PreferredBase;
            }
            else if (!isFixed)
            {
                Base = memory.Allocate(Size);
            }

            if (Base == 0)
            {
                throw new ProgramFault(isFixed ? "It has to be at a place in memory that sanCore does not have" : "There is not enough memory for it");
            }

            int headerSize = Math.Min(Int(optional + 60), Math.Min(file.Length, Size));
            memory.Write(Base, file.AsSpan(0, headerSize));
            for (int n = 0; n < sectionCount; n++)
            {
                int section = sections + n * 40;
                long place = (uint)Int(section + 12), size = (uint)Int(section + 16), from = (uint)Int(section + 20);
                size = Math.Min(Math.Min(size, file.Length - from), Size - place);
                if (from != 0 && size > 0)
                {
                    memory.Write(Base + (ulong)place, file.AsSpan((int)from, (int)size));
                }
            }

            if (Base != PreferredBase)
            {
                Relocate();
            }
        }

        public List<PeImport> ReadImports()
        {
            List<PeImport> found = new List<PeImport>();
            (uint table, int size) = Directory(1);
            for (ulong entry = Base + table; size != 0 && memory.Read<uint>(entry + 12) != 0; entry += 20)
            {
                string library = LibraryName(memory.ReadText(Base + memory.Read<uint>(entry + 12)));
                uint names = memory.Read<uint>(entry), slots = memory.Read<uint>(entry + 16);
                ReadNames(found, library, Base + (names == 0 ? slots : names), Base + slots);
            }

            // Libraries that a program only loads at the first use. Here they are ready from the start.
            (table, size) = Directory(13);
            for (ulong entry = Base + table; size != 0 && memory.Read<uint>(entry + 4) != 0; entry += 32)
            {
                if ((memory.Read<uint>(entry) & 1) != 0)
                {
                    string library = LibraryName(memory.ReadText(Base + memory.Read<uint>(entry + 4)));
                    ReadNames(found, library, Base + memory.Read<uint>(entry + 16), Base + memory.Read<uint>(entry + 12));
                }
            }

            return found;
        }

        /// <summary>The address of something in this library, or 0. It can also say that it is elsewhere, as "library.function".</summary>
        public ulong FindExport(string name, int number, out string elsewhere)
        {
            elsewhere = null;
            (uint table, int size) = Directory(0);
            if (size == 0)
            {
                return 0;
            }

            ulong exports = Base + table;
            int index = number - memory.Read<int>(exports + 16);
            if (name != null)
            {
                index = -1;
                ulong names = Base + memory.Read<uint>(exports + 32), numbers = Base + memory.Read<uint>(exports + 36);
                int low = 0, high = memory.Read<int>(exports + 24) - 1;
                while (low <= high && index < 0)
                {
                    int middle = (low + high) / 2;
                    int order = string.CompareOrdinal(memory.ReadText(Base + memory.Read<uint>(names + (ulong)middle * 4)), name);
                    (low, high) = order < 0 ? (middle + 1, high) : (low, middle - 1);
                    index = order == 0 ? memory.Read<ushort>(numbers + (ulong)middle * 2) : -1;
                }
            }

            if (index < 0 || index >= memory.Read<int>(exports + 20))
            {
                return 0;
            }

            uint place = memory.Read<uint>(Base + memory.Read<uint>(exports + 28) + (ulong)index * 4);
            if (place >= table && place < table + size)
            {
                elsewhere = memory.ReadText(Base + place);
                return 0;
            }

            return place == 0 ? 0 : Base + place;
        }

        public static string LibraryName(string name)
        {
            name = name.Substring(name.LastIndexOfAny(new[] { '\\', '/' }) + 1).ToLowerInvariant();
            return name.EndsWith(".dll") ? name.Substring(0, name.Length - 4) : name;
        }

        private void ReadNames(List<PeImport> found, string library, ulong names, ulong slots)
        {
            ulong width = Is64 ? 8ul : 4ul;
            while (true)
            {
                ulong entry = Is64 ? memory.Read<ulong>(names) : memory.Read<uint>(names);
                if (entry == 0)
                {
                    return;
                }

                bool isNumber = (Is64 ? entry >> 63 : entry >> 31) != 0;
                found.Add(new PeImport
                {
                    Library = library,
                    Name = isNumber ? null : memory.ReadText(Base + (uint)entry + 2),
                    Number = isNumber ? (ushort)entry : 0,
                    Slot = slots,
                });
                names += width;
                slots += width;
            }
        }

        private void Relocate()
        {
            ulong moved = Base - PreferredBase;
            (uint table, int size) = Directory(5);
            ulong block = Base + table, end = block + (ulong)size;
            while (block + 8 <= end)
            {
                ulong page = Base + memory.Read<uint>(block);
                uint length = memory.Read<uint>(block + 4);
                if (length < 8)
                {
                    return;
                }

                for (ulong entry = block + 8; entry + 2 <= block + length; entry += 2)
                {
                    int value = memory.Read<ushort>(entry);
                    ulong place = page + (ulong)(value & 0xFFF);
                    if (value >> 12 == 3)
                    {
                        memory.Write(place, memory.Read<uint>(place) + (uint)moved);
                    }
                    else if (value >> 12 == 10)
                    {
                        memory.Write(place, memory.Read<ulong>(place) + moved);
                    }
                }

                block += length;
            }
        }

        private int Short(int place) => BitConverter.ToUInt16(file, place);

        private int Int(int place) => BitConverter.ToInt32(file, place);

        private ulong Long(int place) => BitConverter.ToUInt64(file, place);
    }
}
