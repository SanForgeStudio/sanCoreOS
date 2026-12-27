/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;

namespace sanCore.windows
{
    /// <summary>A Windows program did something that would have crashed it on Windows too, or that sanCore cannot do.</summary>
    public sealed class ProgramFault : Exception
    {
        public ProgramFault(string message) : base(message)
        {
        }
    }

    /// <summary>
    /// The memory a Windows program sees. It is made of blocks of 64 KB that have nothing
    /// to do with the memory of sanCore, so whatever the program writes, it can only break itself.
    /// </summary>
    public sealed class GuestMemory
    {
        public const int BlockSize = 1 << BlockBits;

        private const int BlockBits = 16;
        private const int BlockMask = BlockSize - 1;
        private const int BlockCount = 1 << 17; // 8 GB of addresses, most of them without memory behind them
        private const ulong FirstFree = 0x2000_0000;
        private const ulong LastFree = 0x7000_0000;

        private readonly byte[][] blocks = new byte[BlockCount][];
        private readonly bool[] isReserved = new bool[BlockCount];
        private readonly long most;
        private ulong nextFree = FirstFree;

        public GuestMemory(long most)
        {
            this.most = most;
        }

        public long Used { get; private set; }

        public bool Has(ulong address) => address >> BlockBits < BlockCount && blocks[address >> BlockBits] != null;

        /// <summary>Puts memory at an address. Returns false when there is something already, or no memory left.</summary>
        public bool Map(ulong address, long size)
        {
            ulong first = address >> BlockBits;
            ulong last = (address + (ulong)size - 1) >> BlockBits;
            long bytes = (long)(last - first + 1) * BlockSize;
            if (size <= 0 || last >= BlockCount || Used + bytes > most || !WindowsProgram.HasMemoryFor(bytes))
            {
                return false;
            }

            for (ulong i = first; i <= last; i++)
            {
                if (blocks[i] != null)
                {
                    return false;
                }
            }

            for (ulong i = first; i <= last; i++)
            {
                blocks[i] = new byte[BlockSize];
            }

            Used += bytes;
            return true;
        }

        /// <summary>Finds a free place, and puts memory there. Returns 0 when there is none left.</summary>
        public ulong Allocate(long size)
        {
            ulong place = size <= 0 || Used + size > most ? 0 : FindFree(size);
            return place != 0 && Map(place, size) ? place : 0;
        }

        /// <summary>
        /// Keeps a place for later, without memory. Returns 0 when <paramref name="wanted"/> is taken,
        /// or when it is 0 and there is no free place.
        /// </summary>
        public ulong Reserve(ulong wanted, long size)
        {
            ulong place = wanted == 0 ? FindFree(size) : wanted;
            if (place == 0 || place + (ulong)size > (ulong)BlockCount << BlockBits || wanted != 0 && FirstTaken(place, (ulong)size) != 0)
            {
                return 0;
            }

            MarkReserved(place, size, true);
            return place;
        }

        public void Unreserve(ulong place, long size)
        {
            if (place != 0)
            {
                MarkReserved(place, size, false);
            }
        }

        public void Free(ulong address, long size)
        {
            ulong last = (address + (ulong)size - 1) >> BlockBits;
            for (ulong i = address >> BlockBits; i <= last && i < BlockCount; i++)
            {
                if (blocks[i] != null)
                {
                    blocks[i] = null;
                    Used -= BlockSize;
                }
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public T Read<T>(ulong address) where T : unmanaged
        {
            ulong block = address >> BlockBits;
            int offset = (int)address & BlockMask;
            if (block < BlockCount && offset <= BlockSize - Unsafe.SizeOf<T>())
            {
                byte[] data = blocks[block];
                if (data != null)
                {
                    return Unsafe.ReadUnaligned<T>(ref Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(data), offset));
                }
            }

            return ReadAcross<T>(address);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Write<T>(ulong address, T value) where T : unmanaged
        {
            ulong block = address >> BlockBits;
            int offset = (int)address & BlockMask;
            if (block < BlockCount && offset <= BlockSize - Unsafe.SizeOf<T>())
            {
                byte[] data = blocks[block];
                if (data != null)
                {
                    Unsafe.WriteUnaligned(ref Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(data), offset), value);
                    return;
                }
            }

            WriteAcross(address, value);
        }

        public void Read(ulong address, Span<byte> target)
        {
            while (target.Length > 0)
            {
                ReadOnlySpan<byte> part = Part(address, target.Length, false);
                part.CopyTo(target);
                target = target.Slice(part.Length);
                address += (ulong)part.Length;
            }
        }

        public void Write(ulong address, ReadOnlySpan<byte> source)
        {
            while (source.Length > 0)
            {
                Span<byte> part = Part(address, source.Length, true);
                source.Slice(0, part.Length).CopyTo(part);
                source = source.Slice(part.Length);
                address += (ulong)part.Length;
            }
        }

        public byte[] ReadBytes(ulong address, long count)
        {
            if (count < 0 || count > most || count > BlockSize && !WindowsProgram.HasMemoryFor(count))
            {
                throw new ProgramFault("It used a piece of memory that is too large");
            }

            if (count > 0)
            {
                // Finds out that the end is not there before making room for all of it
                Part(address + (ulong)count - 1, 1, false);
            }

            byte[] data = new byte[count];
            Read(address, data);
            return data;
        }

        /// <summary>The part of a range that lies in one block, to work on directly.</summary>
        public Span<byte> Part(ulong address, long length, bool isWrite)
        {
            ulong block = address >> BlockBits;
            byte[] data = block < BlockCount ? blocks[block] : null;
            if (data == null)
            {
                throw Fault(address, isWrite);
            }

            int offset = (int)address & BlockMask;
            return data.AsSpan(offset, (int)Math.Min(length, BlockSize - offset));
        }

        public void Fill(ulong address, byte value, long count)
        {
            while (count > 0)
            {
                Span<byte> part = Part(address, count, true);
                part.Fill(value);
                address += (ulong)part.Length;
                count -= part.Length;
            }
        }

        /// <summary>Copies like memmove: the two places may overlap.</summary>
        public void Copy(ulong target, ulong source, long count)
        {
            if (count > 0)
            {
                Write(target, ReadBytes(source, count));
            }
        }

        /// <summary>How many bytes there are before the first 0.</summary>
        public int LengthOf(ulong address)
        {
            int length = 0;
            while (true)
            {
                ReadOnlySpan<byte> part = Part(address, BlockSize, false);
                int end = part.IndexOf((byte)0);
                if (end >= 0)
                {
                    return length + end;
                }

                length += part.Length;
                address += (ulong)part.Length;
            }
        }

        public string ReadText(ulong address, int count = -1)
        {
            count = count < 0 ? LengthOf(address) : count;
            return Encoding.UTF8.GetString(ReadBytes(address, count));
        }

        public string ReadWide(ulong address, int count = -1)
        {
            if (count > 0)
            {
                return Encoding.Unicode.GetString(ReadBytes(address, count * 2L));
            }

            StringBuilder text = new StringBuilder();
            while (count < 0)
            {
                char letter = (char)Read<ushort>(address);
                if (letter == 0)
                {
                    break;
                }

                text.Append(letter);
                address += 2;
            }

            return text.ToString();
        }

        /// <summary>Writes text with a 0 behind it, and returns the number of bytes without that 0.</summary>
        public int WriteText(ulong address, string text)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(text);
            Write(address, bytes);
            Write(address + (ulong)bytes.Length, (byte)0);
            return bytes.Length;
        }

        public void WriteWide(ulong address, string text)
        {
            Write(address, MemoryMarshal.AsBytes(text.AsSpan()));
            Write(address + (ulong)text.Length * 2, (ushort)0);
        }

        private ulong FindFree(long size)
        {
            ulong bytes = ((ulong)size + BlockMask) & ~(ulong)BlockMask;
            for (int attempt = 0; attempt < 2; attempt++)
            {
                while (nextFree + bytes <= LastFree)
                {
                    ulong start = nextFree, taken = FirstTaken(start, bytes);
                    if (taken == 0)
                    {
                        nextFree = start + bytes;
                        return start;
                    }

                    nextFree = taken + BlockSize;
                }

                nextFree = FirstFree; // memory that was given back earlier
            }

            return 0;
        }

        private ulong FirstTaken(ulong start, ulong bytes)
        {
            for (ulong block = start >> BlockBits; block <= (start + bytes - 1) >> BlockBits; block++)
            {
                if (blocks[block] != null || isReserved[block])
                {
                    return block << BlockBits;
                }
            }

            return 0;
        }

        private void MarkReserved(ulong place, long size, bool isTaken)
        {
            for (ulong block = place >> BlockBits; block <= (place + (ulong)size - 1) >> BlockBits; block++)
            {
                isReserved[block] = isTaken;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private T ReadAcross<T>(ulong address) where T : unmanaged
        {
            T value = default;
            Read(address, MemoryMarshal.AsBytes(new Span<T>(ref value)));
            return value;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private void WriteAcross<T>(ulong address, T value) where T : unmanaged
            => Write(address, MemoryMarshal.AsBytes(new Span<T>(ref value)));

        private static ProgramFault Fault(ulong address, bool isWrite)
            => new ProgramFault($"It tried to {(isWrite ? "write" : "read")} memory that it does not have, at {address:x}");
    }
}
