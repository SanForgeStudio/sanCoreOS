/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System;
using System.Collections.Generic;
using System.Numerics;

namespace sanCore.windows
{
    /// <summary>Hands out small pieces of memory to a program, for functions such as malloc.</summary>
    public sealed class GuestHeap
    {
        private const int HeaderSize = 16;
        private const uint InUse = 0x5AFE_C0DE;
        private const uint Given = 0xF4EE_F4EE;
        private const int SmallestPiece = 32;
        private const int LargestPiece = 32 * 1024;

        private readonly GuestMemory memory;
        private readonly Stack<ulong>[] free = new Stack<ulong>[17];
        private ulong next;
        private ulong end;

        public GuestHeap(GuestMemory memory)
        {
            this.memory = memory;
            for (int n = 0; n < free.Length; n++)
            {
                free[n] = new Stack<ulong>();
            }
        }

        /// <summary>Returns 0 when there is no memory left.</summary>
        public ulong Allocate(ulong size, bool isCleared)
        {
            if (size > int.MaxValue / 2)
            {
                return 0;
            }

            int whole = (int)size + HeaderSize;
            ulong piece;
            if (whole > LargestPiece)
            {
                piece = memory.Allocate(whole);
                isCleared = false; // it is new, so it is clear already
            }
            else
            {
                int kind = KindOf(whole);
                bool isUsed = free[kind].TryPop(out piece);
                piece = isUsed ? piece : Cut(1 << kind);
                isCleared &= isUsed;
            }

            if (piece == 0)
            {
                return 0;
            }

            memory.Write(piece, size);
            memory.Write(piece + 8, InUse);
            if (isCleared)
            {
                memory.Fill(piece + HeaderSize, 0, (long)size);
            }

            return piece + HeaderSize;
        }

        public ulong SizeOf(ulong address) => memory.Read<ulong>(Check(address));

        public void Free(ulong address)
        {
            if (address == 0)
            {
                return;
            }

            ulong piece = Check(address);
            int whole = (int)memory.Read<ulong>(piece) + HeaderSize;
            memory.Write(piece + 8, Given);
            if (whole > LargestPiece)
            {
                memory.Free(piece, whole);
            }
            else
            {
                free[KindOf(whole)].Push(piece);
            }
        }

        public ulong Resize(ulong address, ulong size, bool isCleared)
        {
            if (address == 0)
            {
                return Allocate(size, isCleared);
            }

            ulong old = SizeOf(address);
            ulong moved = Allocate(size, isCleared);
            if (moved != 0)
            {
                memory.Copy(moved, address, (long)Math.Min(old, size));
                Free(address);
            }

            return moved;
        }

        private static int KindOf(int whole) => BitOperations.Log2((uint)Math.Max(whole, SmallestPiece) - 1) + 1;

        private ulong Cut(int size)
        {
            if (next + (ulong)size > end)
            {
                next = memory.Allocate(GuestMemory.BlockSize);
                end = next == 0 ? 0 : next + GuestMemory.BlockSize;
                if (next == 0)
                {
                    return 0;
                }
            }

            ulong piece = next;
            next += (ulong)size;
            return piece;
        }

        private ulong Check(ulong address)
        {
            ulong piece = address - HeaderSize;
            uint mark = memory.Has(piece) ? memory.Read<uint>(piece + 8) : 0;
            if (mark != InUse)
            {
                throw new ProgramFault(mark == Given ? "It gave the same memory back twice" : "It gave back memory that it never had");
            }

            return piece;
        }
    }
}
