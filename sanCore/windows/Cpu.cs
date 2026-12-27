/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace sanCore.windows
{
    /// <summary>
    /// A processor made of software. It runs the instructions of a Windows program one by one,
    /// on the memory of that program only. This part has the registers, the flags and the ordinary
    /// instructions; Cpu.Sse.cs and Cpu.Float.cs have those for numbers with decimals.
    /// </summary>
    public sealed partial class Cpu
    {
        public const int Rax = 0, Rcx = 1, Rdx = 2, Rbx = 3, Rsp = 4, Rbp = 5, Rsi = 6, Rdi = 7;

        private const uint CarryFlag = 1, ParityFlag = 4, AdjustFlag = 0x10, ZeroFlag = 0x40, SignFlag = 0x80;
        private const uint DirectionFlag = 0x400, OverflowFlag = 0x800;
        private const uint StatusFlags = CarryFlag | ParityFlag | AdjustFlag | ZeroFlag | SignFlag | OverflowFlag;
        private const uint AlwaysSet = 0x202;

        private const int BlocksPerCheck = 256;
        private const int MostBlocks = 200_000;

        private readonly GuestMemory memory;
        private readonly InstructionReader decoder;
        private readonly CodeCache cache;
        private readonly bool is64;

        // The last one is always 0. An address without a base or an index uses it.
        private readonly ulong[] registers = new ulong[Instruction.NoRegister + 1];

        // Most results are never asked for their flags, so those are only worked out on demand
        private uint flags = AlwaysSet;
        private Pending pending;
        private ulong pendingA;
        private ulong pendingB;
        private ulong pendingResult;
        private int pendingSize;

        private enum Pending : byte
        {
            None,
            Add,
            Sub,
            Logic,
        }

        public Cpu(GuestMemory memory, CodeCache cache, bool is64)
        {
            this.memory = memory;
            this.cache = cache;
            this.is64 = is64;
            decoder = new InstructionReader(memory, is64);
        }

        /// <summary>The address of the next instruction.</summary>
        public ulong Place { get; set; }

        /// <summary>Where the thread block (TEB) is.</summary>
        public ulong ThreadBlock { get; set; }

        /// <summary>How many instructions have run, roughly.</summary>
        public long Count { get; private set; }

        public ulong this[int register]
        {
            get => registers[register];
            set => registers[register] = is64 ? value : (uint)value;
        }

        public uint Flags
        {
            get
            {
                SettleFlags();
                return flags;
            }
            set
            {
                pending = Pending.None;
                flags = value & (StatusFlags | DirectionFlag) | AlwaysSet;
            }
        }

        public void Push(ulong value)
        {
            if (is64)
            {
                registers[Rsp] -= 8;
                memory.Write(registers[Rsp], value);
            }
            else
            {
                registers[Rsp] = (uint)registers[Rsp] - 4;
                memory.Write(registers[Rsp], (uint)value);
            }
        }

        public ulong Pop()
        {
            ulong value;
            if (is64)
            {
                value = memory.Read<ulong>(registers[Rsp]);
                registers[Rsp] += 8;
            }
            else
            {
                value = memory.Read<uint>(registers[Rsp]);
                registers[Rsp] = (uint)registers[Rsp] + 4;
            }

            return value;
        }

        /// <summary>
        /// Runs until the program reaches one of the addresses that stand for a Windows function,
        /// or until <paramref name="shouldPause"/> says so, which is asked now and then.
        /// </summary>
        public void Run(Func<bool> shouldPause)
        {
            CodeBlock block = Find(Place);
            int left = BlocksPerCheck;
            while (!WindowsCalls.IsCall(Place))
            {
                if (--left == 0)
                {
                    left = BlocksPerCheck;
                    if (shouldPause())
                    {
                        return;
                    }
                }

                int version = cache.Version;
                RunBlock(block.Code);
                Count += block.Code.Length;
                ulong next = Place;
                if (block.NextPlace == next && block.Next != null && cache.Version == version)
                {
                    block = block.Next;
                }
                else if (block.OtherPlace == next && block.Other != null && cache.Version == version)
                {
                    block = block.Other;
                }
                else if (!WindowsCalls.IsCall(next))
                {
                    CodeBlock found = Find(next);
                    if (cache.Version == version)
                    {
                        // The last two places a block went to are where it will go next, most of the time
                        block.Other = block.Next;
                        block.OtherPlace = block.NextPlace;
                        block.Next = found;
                        block.NextPlace = next;
                    }

                    block = found;
                }
            }
        }

        private CodeBlock Find(ulong place)
        {
            if (WindowsCalls.IsCall(place))
            {
                return null;
            }

            if (!cache.Blocks.TryGetValue(place, out CodeBlock block))
            {
                if (cache.Blocks.Count >= MostBlocks)
                {
                    cache.Clear();
                }

                if (!memory.Has(place))
                {
                    throw new ProgramFault($"It jumped to {place:x}, where there is no program");
                }

                block = new CodeBlock { Code = decoder.ReadBlock(place) };
                cache.Blocks.Add(place, block);
            }

            return block;
        }

        private void RunBlock(Instruction[] code)
        {
            for (int n = 0; n < code.Length; n++)
            {
                ref Instruction i = ref code[n];
                int size = i.Size;
                switch (i.Op)
                {
                    case Op.Add:
                    {
                        ulong a = ReadTarget(ref i), b = ReadSource(ref i), result = Cut(a + b, size);
                        SetPending(Pending.Add, a, b, result, size);
                        WriteTarget(ref i, result);
                        break;
                    }
                    case Op.Sub:
                    {
                        ulong a = ReadTarget(ref i), b = ReadSource(ref i), result = Cut(a - b, size);
                        SetPending(Pending.Sub, a, b, result, size);
                        WriteTarget(ref i, result);
                        break;
                    }
                    case Op.Cmp:
                    {
                        ulong a = ReadTarget(ref i), b = ReadSource(ref i);
                        SetPending(Pending.Sub, a, b, Cut(a - b, size), size);
                        break;
                    }
                    case Op.And:
                    {
                        ulong result = ReadTarget(ref i) & ReadSource(ref i);
                        SetPending(Pending.Logic, 0, 0, result, size);
                        WriteTarget(ref i, result);
                        break;
                    }
                    case Op.Or:
                    {
                        ulong result = ReadTarget(ref i) | ReadSource(ref i);
                        SetPending(Pending.Logic, 0, 0, result, size);
                        WriteTarget(ref i, result);
                        break;
                    }
                    case Op.Xor:
                    {
                        ulong result = ReadTarget(ref i) ^ ReadSource(ref i);
                        SetPending(Pending.Logic, 0, 0, result, size);
                        WriteTarget(ref i, result);
                        break;
                    }
                    case Op.Test:
                        SetPending(Pending.Logic, 0, 0, ReadTarget(ref i) & ReadSource(ref i), size);
                        break;
                    case Op.Adc:
                        AddWithCarry(ref i);
                        break;
                    case Op.Sbb:
                        SubtractWithBorrow(ref i);
                        break;
                    case >= Op.Rol and <= Op.Sar:
                        ShiftOrRotate(ref i);
                        break;
                    case Op.Mov:
                        WriteTarget(ref i, ReadSource(ref i));
                        break;
                    case Op.Lea:
                    {
                        ulong address = registers[i.Base] + (registers[i.Index] << i.Shift) + (ulong)i.Displacement;
                        WriteRegister(i.Target, size, i.IsShortAddress ? (uint)address : address);
                        break;
                    }
                    case Op.Movzx:
                        WriteRegister(i.Target, size, ReadWidth(i.SourceKind, i.Source, i.Condition, ref i));
                        break;
                    case Op.Movsx:
                        WriteRegister(i.Target, size, (ulong)Signed(ReadWidth(i.SourceKind, i.Source, i.Condition, ref i), i.Condition));
                        break;
                    case Op.Push:
                        PushSized(i.TargetKind == OperandKind.Immediate ? (ulong)i.Immediate : ReadTarget(ref i), size);
                        break;
                    case Op.Pop:
                        PopInto(ref i);
                        break;
                    case Op.Inc or Op.Dec:
                        Step(ref i);
                        break;
                    case Op.Not:
                        WriteTarget(ref i, Cut(~ReadTarget(ref i), size));
                        break;
                    case Op.Neg:
                    {
                        ulong b = ReadTarget(ref i), result = Cut(0 - b, size);
                        SetPending(Pending.Sub, 0, b, result, size);
                        WriteTarget(ref i, result);
                        break;
                    }
                    case Op.Mul or Op.Imul:
                        Multiply(ref i);
                        break;
                    case Op.ImulTwo:
                        MultiplyInto(ref i);
                        break;
                    case Op.Div or Op.Idiv:
                        Divide(ref i);
                        break;
                    case Op.Jump:
                        Place = (ulong)i.Immediate;
                        return;
                    case Op.JumpIf:
                        Place = Is(i.Condition) ? (ulong)i.Immediate : i.Next;
                        return;
                    case Op.JumpTo:
                        Place = ReadTarget(ref i);
                        return;
                    case Op.Call:
                        Push(i.Next);
                        Place = (ulong)i.Immediate;
                        return;
                    case Op.CallTo:
                    {
                        ulong target = ReadTarget(ref i);
                        Push(i.Next);
                        Place = target;
                        return;
                    }
                    case Op.Return:
                        Place = Pop();
                        this[Rsp] += (ulong)i.Immediate;
                        return;
                    case Op.JumpIfZeroCount:
                        Place = ReadCount(ref i) == 0 ? (ulong)i.Immediate : i.Next;
                        return;
                    case Op.Loop or Op.LoopEqual or Op.LoopNotEqual:
                    {
                        ulong count = ReadCount(ref i) - 1;
                        WriteRegister(Rcx, i.IsShortAddress ? 4 : 8, count);
                        bool goesOn = (i.IsShortAddress ? (uint)count : count) != 0
                            && (i.Op == Op.Loop || Is(4) == (i.Op == Op.LoopEqual));
                        Place = goesOn ? (ulong)i.Immediate : i.Next;
                        return;
                    }
                    case Op.Leave:
                        registers[Rsp] = registers[Rbp];
                        registers[Rbp] = Pop();
                        break;
                    case Op.Enter:
                        Push(registers[Rbp]);
                        registers[Rbp] = registers[Rsp];
                        this[Rsp] -= (ulong)i.Immediate;
                        break;
                    case Op.SetIf:
                        WriteTarget(ref i, Is(i.Condition) ? 1ul : 0);
                        break;
                    case Op.MoveIf:
                    {
                        // A move of 32 bits clears the upper half, also when it does not move
                        ulong value = ReadSource(ref i);
                        WriteRegister(i.Target, size, Is(i.Condition) ? value : registers[i.Target]);
                        break;
                    }
                    case Op.Exchange:
                    {
                        ulong a = ReadTarget(ref i), b = ReadSource(ref i);
                        WriteTarget(ref i, b);
                        WriteWidth(i.SourceKind, i.Source, size, a, ref i);
                        break;
                    }
                    case Op.ExchangeAdd:
                    {
                        ulong a = ReadTarget(ref i), b = ReadSource(ref i), result = Cut(a + b, size);
                        SetPending(Pending.Add, a, b, result, size);
                        if (i.TargetKind == OperandKind.Memory)
                        {
                            // First, because the address can use the other register
                            WriteTarget(ref i, result);
                            WriteWidth(i.SourceKind, i.Source, size, a, ref i);
                        }
                        else
                        {
                            WriteWidth(i.SourceKind, i.Source, size, a, ref i);
                            WriteTarget(ref i, result);
                        }

                        break;
                    }
                    case Op.CompareExchange:
                    {
                        ulong a = ReadWidth(OperandKind.Register, Rax, size, ref i), b = ReadTarget(ref i);
                        SetPending(Pending.Sub, a, b, Cut(a - b, size), size);
                        if (a == b)
                        {
                            WriteTarget(ref i, ReadSource(ref i));
                        }
                        else
                        {
                            WriteRegister(Rax, size, b);
                        }

                        break;
                    }
                    case Op.CompareExchangePair:
                        CompareExchangePair(ref i);
                        break;
                    case Op.Widen:
                        WriteRegister(Rax, size, (ulong)Signed(registers[Rax], size / 2));
                        break;
                    case Op.WidenIntoD:
                        WriteRegister(Rdx, size, Signed(registers[Rax], size) < 0 ? ulong.MaxValue : 0);
                        break;
                    case >= Op.MoveString and <= Op.ScanString:
                        RunString(ref i);
                        break;
                    case >= Op.BitTest and <= Op.BitComplement:
                        TestBit(ref i);
                        break;
                    case Op.ScanForward or Op.ScanReverse:
                    {
                        ulong value = ReadSource(ref i);
                        SettleFlags();
                        flags = value == 0 ? flags | ZeroFlag : flags & ~ZeroFlag;
                        if (value != 0)
                        {
                            int bit = i.Op == Op.ScanForward ? BitOperations.TrailingZeroCount(value) : BitOperations.Log2(value);
                            WriteRegister(i.Target, size, (ulong)bit);
                        }

                        break;
                    }
                    case Op.CountBits:
                    {
                        ulong value = ReadSource(ref i);
                        Flags = flags & DirectionFlag | (value == 0 ? ZeroFlag : 0);
                        WriteRegister(i.Target, size, (ulong)BitOperations.PopCount(value));
                        break;
                    }
                    case Op.SwapBytes:
                        WriteRegister(i.Target, size, size == 8
                            ? BinaryReverse(registers[i.Target])
                            : (uint)(BinaryReverse(registers[i.Target]) >> 32));
                        break;
                    case Op.ShiftDoubleLeft or Op.ShiftDoubleRight:
                        ShiftDouble(ref i);
                        break;
                    case Op.PushFlags:
                        PushSized(Flags, size);
                        break;
                    case Op.PopFlags:
                        Flags = (uint)Pop();
                        break;
                    case Op.SaveFlags:
                        WriteWidth(OperandKind.HighByte, Rax, 1, Flags & 0xFF, ref i);
                        break;
                    case Op.LoadFlags:
                        SettleFlags();
                        flags = flags & ~0xFFu | (uint)(registers[Rax] >> 8) & 0xD5 | 2;
                        break;
                    case Op.SetCarry:
                        SettleFlags();
                        flags |= CarryFlag;
                        break;
                    case Op.ClearCarry:
                        SettleFlags();
                        flags &= ~CarryFlag;
                        break;
                    case Op.ComplementCarry:
                        SettleFlags();
                        flags ^= CarryFlag;
                        break;
                    case Op.SetDirection:
                        flags |= DirectionFlag;
                        break;
                    case Op.ClearDirection:
                        flags &= ~DirectionFlag;
                        break;
                    case Op.PushAll:
                    {
                        ulong stack = registers[Rsp];
                        for (int register = 0; register < 8; register++)
                        {
                            Push(register == Rsp ? stack : registers[register]);
                        }

                        break;
                    }
                    case Op.PopAll:
                        for (int register = 7; register >= 0; register--)
                        {
                            ulong value = Pop();
                            registers[register] = register == Rsp ? registers[Rsp] : value;
                        }

                        break;
                    case Op.CpuId:
                        TellFeatures();
                        break;
                    case Op.TimeStamp:
                    {
                        ulong now = (ulong)System.Diagnostics.Stopwatch.GetTimestamp();
                        registers[Rax] = (uint)now;
                        registers[Rdx] = now >> 32;
                        break;
                    }
                    case Op.ReadSegment:
                        WriteTarget(ref i, Cut(0x2B, size));
                        break;
                    case Op.Nothing:
                        break;
                    case Op.Sse:
                        RunSse(ref i);
                        break;
                    case Op.Float:
                        RunFloat(ref i);
                        break;
                    case Op.LoadControl or Op.SaveControl or Op.SaveAll or Op.RestoreAll:
                        MoveSseState(ref i);
                        break;
                    case Op.Interrupt when i.Immediate == 0x29:
                        throw new ProgramFault("It found a mistake in itself and stopped");
                    case Op.Breakpoint or Op.Interrupt:
                        throw new ProgramFault("It stopped itself with a breakpoint");
                    default:
                        throw new ProgramFault($"It uses an instruction that sanCore does not know ({i.Immediate:x})");
                }
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private ulong AddressOf(ref Instruction i)
        {
            ulong address = registers[i.Base] + (registers[i.Index] << i.Shift) + (ulong)i.Displacement;
            if (i.UsesThreadBlock)
            {
                address += ThreadBlock;
            }

            return i.IsShortAddress ? (uint)address : address;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private ulong ReadTarget(ref Instruction i) => ReadWidth(i.TargetKind, i.Target, i.Size, ref i);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private ulong ReadSource(ref Instruction i)
            => i.SourceKind == OperandKind.Immediate ? Cut((ulong)i.Immediate, i.Size) : ReadWidth(i.SourceKind, i.Source, i.Size, ref i);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void WriteTarget(ref Instruction i, ulong value) => WriteWidth(i.TargetKind, i.Target, i.Size, value, ref i);

        /// <summary>Reads an operand. The bits above its size are 0.</summary>
        private ulong ReadWidth(OperandKind kind, int register, int size, ref Instruction i)
        {
            if (kind == OperandKind.Register)
            {
                return Cut(registers[register], size);
            }

            if (kind == OperandKind.HighByte)
            {
                return registers[register] >> 8 & 0xFF;
            }

            return ReadMemory(AddressOf(ref i), size);
        }

        private void WriteWidth(OperandKind kind, int register, int size, ulong value, ref Instruction i)
        {
            if (kind == OperandKind.Register)
            {
                WriteRegister(register, size, value);
            }
            else if (kind == OperandKind.HighByte)
            {
                registers[register] = registers[register] & ~0xFF00ul | (value & 0xFF) << 8;
            }
            else
            {
                WriteMemory(AddressOf(ref i), size, value);
            }
        }

        private ulong ReadMemory(ulong address, int size) => size switch
        {
            8 => memory.Read<ulong>(address),
            4 => memory.Read<uint>(address),
            2 => memory.Read<ushort>(address),
            _ => memory.Read<byte>(address),
        };

        private void WriteMemory(ulong address, int size, ulong value)
        {
            switch (size)
            {
                case 8:
                    memory.Write(address, value);
                    break;
                case 4:
                    memory.Write(address, (uint)value);
                    break;
                case 2:
                    memory.Write(address, (ushort)value);
                    break;
                default:
                    memory.Write(address, (byte)value);
                    break;
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void WriteRegister(int register, int size, ulong value)
        {
            ref ulong target = ref registers[register];
            target = size switch
            {
                4 => (uint)value, // clears the upper half
                8 => value,
                2 => target & ~0xFFFFul | (ushort)value,
                _ => target & ~0xFFul | (byte)value,
            };
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static ulong Cut(ulong value, int size) => size switch
        {
            4 => (uint)value,
            8 => value,
            2 => (ushort)value,
            _ => (byte)value,
        };

        private static long Signed(ulong value, int size) => size switch
        {
            4 => (int)value,
            8 => (long)value,
            2 => (short)value,
            _ => (sbyte)value,
        };

        private static ulong SignBit(int size) => 1ul << size * 8 - 1;

        private static ulong BinaryReverse(ulong value) => System.Buffers.Binary.BinaryPrimitives.ReverseEndianness(value);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void SetPending(Pending kind, ulong a, ulong b, ulong result, int size)
        {
            pending = kind;
            pendingA = a;
            pendingB = b;
            pendingResult = result;
            pendingSize = size;
        }

        private void SettleFlags()
        {
            if (pending == Pending.None)
            {
                return;
            }

            ulong a = pendingA, b = pendingB, result = pendingResult, sign = SignBit(pendingSize);
            uint found = ResultFlags(result, pendingSize);
            if (pending == Pending.Add)
            {
                found |= result < a ? CarryFlag : 0;
                found |= ((a ^ result) & (b ^ result) & sign) != 0 ? OverflowFlag : 0;
            }
            else if (pending == Pending.Sub)
            {
                found |= a < b ? CarryFlag : 0;
                found |= ((a ^ b) & (a ^ result) & sign) != 0 ? OverflowFlag : 0;
            }

            found |= pending == Pending.Logic ? 0 : (uint)(a ^ b ^ result) & AdjustFlag;
            flags = flags & ~StatusFlags | found;
            pending = Pending.None;
        }

        private static uint ResultFlags(ulong result, int size)
            => (result == 0 ? ZeroFlag : 0)
                | ((result & SignBit(size)) != 0 ? SignFlag : 0)
                | ((BitOperations.PopCount(result & 0xFF) & 1) == 0 ? ParityFlag : 0);

        private void SetFlags(uint status)
        {
            pending = Pending.None;
            flags = flags & ~StatusFlags | status;
        }

        private bool Is(int condition)
        {
            bool isTrue;
            if (pending == Pending.Sub)
            {
                // By far the most common: a compare with a jump behind it
                switch (condition >> 1)
                {
                    case 1:
                        isTrue = pendingA < pendingB;
                        return isTrue != ((condition & 1) != 0);
                    case 2:
                        isTrue = pendingResult == 0;
                        return isTrue != ((condition & 1) != 0);
                    case 3:
                        isTrue = pendingA <= pendingB;
                        return isTrue != ((condition & 1) != 0);
                    case 6:
                        isTrue = Signed(pendingA, pendingSize) < Signed(pendingB, pendingSize);
                        return isTrue != ((condition & 1) != 0);
                    case 7:
                        isTrue = Signed(pendingA, pendingSize) <= Signed(pendingB, pendingSize);
                        return isTrue != ((condition & 1) != 0);
                }
            }
            else if (pending != Pending.None && condition >> 1 == 2)
            {
                return pendingResult == 0 != ((condition & 1) != 0);
            }

            SettleFlags();
            bool isLess = (flags & SignFlag) != 0 != ((flags & OverflowFlag) != 0);
            isTrue = (condition >> 1) switch
            {
                0 => (flags & OverflowFlag) != 0,
                1 => (flags & CarryFlag) != 0,
                2 => (flags & ZeroFlag) != 0,
                3 => (flags & (CarryFlag | ZeroFlag)) != 0,
                4 => (flags & SignFlag) != 0,
                5 => (flags & ParityFlag) != 0,
                6 => isLess,
                _ => isLess || (flags & ZeroFlag) != 0,
            };
            return isTrue != ((condition & 1) != 0);
        }

        private void AddWithCarry(ref Instruction i)
        {
            SettleFlags();
            ulong a = ReadTarget(ref i), b = ReadSource(ref i), carry = flags & CarryFlag;
            ulong result = Cut(a + b + carry, i.Size);
            bool hasCarry = result < a || carry != 0 && result == a;
            SetFlags(ResultFlags(result, i.Size)
                | (hasCarry ? CarryFlag : 0)
                | (uint)(a ^ b ^ result) & AdjustFlag
                | (((a ^ result) & (b ^ result) & SignBit(i.Size)) != 0 ? OverflowFlag : 0));
            WriteTarget(ref i, result);
        }

        private void SubtractWithBorrow(ref Instruction i)
        {
            SettleFlags();
            ulong a = ReadTarget(ref i), b = ReadSource(ref i), borrow = flags & CarryFlag;
            ulong result = Cut(a - b - borrow, i.Size);
            SetFlags(ResultFlags(result, i.Size)
                | (a < b || borrow != 0 && a == b ? CarryFlag : 0)
                | (uint)(a ^ b ^ result) & AdjustFlag
                | (((a ^ b) & (a ^ result) & SignBit(i.Size)) != 0 ? OverflowFlag : 0));
            WriteTarget(ref i, result);
        }

        /// <summary>Adds or subtracts 1, which leaves the carry flag alone.</summary>
        private void Step(ref Instruction i)
        {
            SettleFlags();
            ulong a = ReadTarget(ref i);
            bool isUp = i.Op == Op.Inc;
            ulong result = Cut(isUp ? a + 1 : a - 1, i.Size);
            ulong overflowed = isUp ? SignBit(i.Size) : SignBit(i.Size) - 1;
            SetFlags(ResultFlags(result, i.Size)
                | flags & CarryFlag
                | (uint)(a ^ 1 ^ result) & AdjustFlag
                | (result == overflowed ? OverflowFlag : 0));
            WriteTarget(ref i, result);
        }

        private void ShiftOrRotate(ref Instruction i)
        {
            int size = i.Size, bits = size * 8;
            int count = (int)(i.SourceKind == OperandKind.Immediate ? i.Immediate : (long)registers[Rcx]) & (size == 8 ? 63 : 31);
            ulong a = ReadTarget(ref i);
            if (count == 0)
            {
                WriteTarget(ref i, a); // clears the upper half of a register of 64 bits
                return;
            }

            SettleFlags();
            ulong sign = SignBit(size), result;
            bool carry, overflow;
            switch (i.Op)
            {
                case Op.Shl or Op.Sal:
                    result = Cut(a << count, size);
                    carry = count <= bits && (a >> bits - count & 1) != 0;
                    overflow = (result & sign) != 0 != carry;
                    break;
                case Op.Shr:
                    result = a >> count;
                    carry = (a >> count - 1 & 1) != 0;
                    overflow = (a & sign) != 0;
                    break;
                case Op.Sar:
                    result = Cut((ulong)(Signed(a, size) >> count), size);
                    carry = (Signed(a, size) >> count - 1 & 1) != 0;
                    overflow = false;
                    break;
                default:
                    Rotate(ref i, a, count);
                    return;
            }

            SetFlags(ResultFlags(result, size) | (carry ? CarryFlag : 0) | (overflow ? OverflowFlag : 0));
            WriteTarget(ref i, result);
        }

        private void Rotate(ref Instruction i, ulong a, int count)
        {
            int size = i.Size, bits = size * 8;
            ulong sign = SignBit(size), result = a;
            bool carry = (flags & CarryFlag) != 0, overflow;
            if (i.Op is Op.Rol or Op.Ror)
            {
                count %= bits;
                if (i.Op == Op.Rol)
                {
                    result = count == 0 ? a : Cut(a << count | a >> bits - count, size);
                    carry = (result & 1) != 0;
                    overflow = (result & sign) != 0 != carry;
                }
                else
                {
                    result = count == 0 ? a : Cut(a >> count | a << bits - count, size);
                    carry = (result & sign) != 0;
                    overflow = carry != ((result & sign >> 1) != 0);
                }
            }
            else
            {
                for (int n = 0; n < count; n++)
                {
                    bool last = carry;
                    if (i.Op == Op.Rcl)
                    {
                        carry = (result & sign) != 0;
                        result = Cut(result << 1, size) | (last ? 1ul : 0);
                    }
                    else
                    {
                        carry = (result & 1) != 0;
                        result = result >> 1 | (last ? sign : 0);
                    }
                }

                bool top = (result & sign) != 0;
                overflow = i.Op == Op.Rcl ? top != carry : top != ((result & sign >> 1) != 0);
            }

            flags = flags & ~(CarryFlag | OverflowFlag) | (carry ? CarryFlag : 0) | (overflow ? OverflowFlag : 0);
            WriteTarget(ref i, result);
        }

        private void ShiftDouble(ref Instruction i)
        {
            int size = i.Size, bits = size * 8;
            int count = (int)(i.Immediate >= 0 ? i.Immediate : (long)registers[Rcx]) & (size == 8 ? 63 : 31);
            ulong a = ReadTarget(ref i), b = ReadSource(ref i);
            if (count == 0 || count > bits)
            {
                WriteTarget(ref i, a);
                return;
            }

            bool isLeft = i.Op == Op.ShiftDoubleLeft;
            ulong rest = count == bits ? b : isLeft ? b >> bits - count : b << bits - count;
            ulong kept = count == bits ? 0 : isLeft ? a << count : a >> count;
            ulong result = Cut(kept | rest, size);
            bool carry = (isLeft ? a >> bits - count & 1 : a >> count - 1 & 1) != 0;
            SetFlags(ResultFlags(result, size)
                | (carry ? CarryFlag : 0)
                | (((a ^ result) & SignBit(size)) != 0 ? OverflowFlag : 0));
            WriteTarget(ref i, result);
        }

        /// <summary>Multiplies a, and puts the result in d and a.</summary>
        private void Multiply(ref Instruction i)
        {
            int size = i.Size;
            ulong a = Cut(registers[Rax], size), b = ReadTarget(ref i), low, high;
            bool isSigned = i.Op == Op.Imul;
            if (size == 8)
            {
                high = isSigned ? (ulong)Math.BigMul((long)a, (long)b, out long signedLow) : Math.BigMul(a, b, out _);
                low = a * b;
            }
            else
            {
                ulong product = isSigned ? (ulong)(Signed(a, size) * Signed(b, size)) : a * b;
                low = Cut(product, size);
                high = Cut(product >> size * 8, size);
            }

            if (size == 1)
            {
                WriteRegister(Rax, 2, low | high << 8);
            }
            else
            {
                WriteRegister(Rax, size, low);
                WriteRegister(Rdx, size, high);
            }

            bool isLarge = isSigned ? high != Cut(Signed(low, size) < 0 ? ulong.MaxValue : 0, size) : high != 0;
            SetFlags(ResultFlags(low, size) | (isLarge ? CarryFlag | OverflowFlag : 0));
        }

        private void MultiplyInto(ref Instruction i)
        {
            int size = i.Size;
            long a = i.Condition == 1 ? i.Immediate : Signed(registers[i.Target], size);
            long b = Signed(ReadSource(ref i), size);
            long high = Math.BigMul(a, b, out long low);
            bool isLarge = high != low >> 63 || Signed((ulong)low, size) != low;
            ulong result = Cut((ulong)low, size);
            WriteRegister(i.Target, size, result);
            SetFlags(ResultFlags(result, size) | (isLarge ? CarryFlag | OverflowFlag : 0));
        }

        private void Divide(ref Instruction i)
        {
            int size = i.Size;
            ulong divisor = ReadTarget(ref i);
            if (divisor == 0)
            {
                throw new ProgramFault("It divided by zero");
            }

            ulong a = Cut(registers[Rax], size), d = Cut(registers[Rdx], size), quotient, rest;
            if (size == 8)
            {
                DivideWide(i.Op == Op.Idiv, d, a, divisor, out quotient, out rest);
            }
            else
            {
                ulong whole = size == 1 ? registers[Rax] & 0xFFFF : a | d << size * 8;
                if (i.Op == Op.Div)
                {
                    quotient = whole / divisor;
                    rest = whole % divisor;
                    CheckQuotient(quotient == Cut(quotient, size));
                }
                else
                {
                    long dividend = Signed(whole, size * 2), by = Signed(divisor, size);
                    CheckQuotient(dividend != long.MinValue || by != -1);
                    long result = dividend / by;
                    CheckQuotient(result == Signed((ulong)result, size));
                    quotient = (ulong)result;
                    rest = (ulong)(dividend % by);
                }
            }

            if (size == 1)
            {
                WriteRegister(Rax, 2, quotient & 0xFF | (rest & 0xFF) << 8);
            }
            else
            {
                WriteRegister(Rax, size, quotient);
                WriteRegister(Rdx, size, rest);
            }
        }

        private static void DivideWide(bool isSigned, ulong high, ulong low, ulong divisor, out ulong quotient, out ulong rest)
        {
            if (isSigned)
            {
                bool isNegative = (long)high < 0, isDivisorNegative = (long)divisor < 0;
                if (isNegative)
                {
                    low = 0 - low;
                    high = ~high + (low == 0 ? 1ul : 0);
                }

                DivideWide(false, high, low, isDivisorNegative ? 0 - divisor : divisor, out quotient, out rest);
                bool isResultNegative = isNegative != isDivisorNegative;
                CheckQuotient(quotient <= long.MaxValue || isResultNegative && quotient == 1ul << 63);
                quotient = isResultNegative ? 0 - quotient : quotient;
                rest = isNegative ? 0 - rest : rest;
                return;
            }

            CheckQuotient(high < divisor);
            if (high == 0)
            {
                quotient = low / divisor;
                rest = low % divisor;
                return;
            }

            quotient = 0;
            rest = high;
            for (int bit = 63; bit >= 0; bit--)
            {
                bool isFull = rest >> 63 != 0;
                rest = rest << 1 | low >> bit & 1;
                if (isFull || rest >= divisor)
                {
                    rest -= divisor;
                    quotient |= 1ul << bit;
                }
            }
        }

        private static void CheckQuotient(bool fits)
        {
            if (!fits)
            {
                throw new ProgramFault("The result of a division is too large");
            }
        }

        private void TestBit(ref Instruction i)
        {
            int size = i.Size, bits = size * 8;
            ulong address = 0, value;
            long bit = i.SourceKind == OperandKind.Immediate ? i.Immediate & bits - 1 : Signed(ReadSource(ref i), size);
            bool isMemory = i.TargetKind == OperandKind.Memory;
            if (isMemory)
            {
                // A register can point to a bit far from the address
                address = AddressOf(ref i) + (ulong)((bit >> BitOperations.Log2((uint)bits)) * size);
                value = ReadMemory(i.IsShortAddress ? (uint)address : address, size);
            }
            else
            {
                value = ReadTarget(ref i);
            }

            ulong mask = 1ul << (int)(bit & bits - 1);
            SettleFlags();
            flags = (value & mask) != 0 ? flags | CarryFlag : flags & ~CarryFlag;
            if (i.Op == Op.BitTest)
            {
                return;
            }

            value = i.Op switch { Op.BitSet => value | mask, Op.BitReset => value & ~mask, _ => value ^ mask };
            if (isMemory)
            {
                WriteMemory(i.IsShortAddress ? (uint)address : address, size, value);
            }
            else
            {
                WriteTarget(ref i, value);
            }
        }

        private void CompareExchangePair(ref Instruction i)
        {
            ulong address = AddressOf(ref i);
            int size = i.Size == 8 ? 8 : 4;
            ulong low = ReadMemory(address, size), high = ReadMemory(address + (ulong)size, size);
            SettleFlags();
            if (low == Cut(registers[Rax], size) && high == Cut(registers[Rdx], size))
            {
                flags |= ZeroFlag;
                WriteMemory(address, size, registers[Rbx]);
                WriteMemory(address + (ulong)size, size, registers[Rcx]);
            }
            else
            {
                flags &= ~ZeroFlag;
                WriteRegister(Rax, size, low);
                WriteRegister(Rdx, size, high);
            }
        }

        private void PushSized(ulong value, int size)
        {
            if (size == 2)
            {
                this[Rsp] -= 2;
                memory.Write(registers[Rsp], (ushort)value);
            }
            else
            {
                Push(value);
            }
        }

        private void PopInto(ref Instruction i)
        {
            ulong value;
            if (i.Size == 2)
            {
                value = memory.Read<ushort>(registers[Rsp]);
                this[Rsp] += 2;
            }
            else
            {
                value = Pop();
            }

            WriteTarget(ref i, value);
        }

        private ulong ReadCount(ref Instruction i) => i.IsShortAddress ? (uint)registers[Rcx] : registers[Rcx];

        private void RunString(ref Instruction i)
        {
            int size = i.Size;
            bool isBackward = (flags & DirectionFlag) != 0;
            ulong step = isBackward ? (ulong)-size : (ulong)size;
            ulong count = i.Repeat == Repeat.No ? 1 : ReadCount(ref i);
            ulong source = Address(registers[Rsi], ref i), target = Address(registers[Rdi], ref i);
            if (count > 16 && !isBackward && RunQuickString(ref i, source, target, count))
            {
                return;
            }

            bool isCompare = i.Op is Op.CompareString or Op.ScanString;
            while (count > 0)
            {
                count--;
                switch (i.Op)
                {
                    case Op.MoveString:
                        WriteMemory(target, size, ReadMemory(source, size));
                        break;
                    case Op.StoreString:
                        WriteMemory(target, size, registers[Rax]);
                        break;
                    case Op.LoadString:
                        WriteRegister(Rax, size, ReadMemory(source, size));
                        break;
                    default:
                    {
                        ulong a = i.Op == Op.CompareString ? ReadMemory(source, size) : Cut(registers[Rax], size);
                        ulong b = ReadMemory(target, size);
                        SetPending(Pending.Sub, a, b, Cut(a - b, size), size);
                        break;
                    }
                }

                source = i.Op is Op.StoreString or Op.ScanString ? source : Address(source + step, ref i);
                target = i.Op == Op.LoadString ? target : Address(target + step, ref i);
                if (isCompare && i.Repeat != Repeat.No && pendingResult == 0 != (i.Repeat == Repeat.WhileEqual))
                {
                    break;
                }
            }

            FinishString(ref i, source, target, count);
        }

        /// <summary>Large copies and fills go much faster in one piece.</summary>
        private bool RunQuickString(ref Instruction i, ulong source, ulong target, ulong count)
        {
            ulong bytes = count * i.Size;
            if (bytes > int.MaxValue)
            {
                return false;
            }

            if (i.Op == Op.MoveString && (target <= source || target >= source + bytes))
            {
                for (ulong left = bytes, from = source, to = target; left > 0;)
                {
                    ReadOnlySpan<byte> part = memory.Part(from, (long)left, false);
                    Span<byte> place = memory.Part(to, part.Length, true);
                    if (target <= source && source < target + (ulong)place.Length)
                    {
                        // The copy overlaps, and goes on over what it already copied
                        for (int n = 0; n < place.Length; n++)
                        {
                            place[n] = part[n];
                        }
                    }
                    else
                    {
                        part.Slice(0, place.Length).CopyTo(place);
                    }

                    from += (ulong)place.Length;
                    to += (ulong)place.Length;
                    left -= (ulong)place.Length;
                }

                FinishString(ref i, source + bytes, target + bytes, 0);
                return true;
            }

            byte value = (byte)registers[Rax];
            if (i.Op == Op.StoreString && Cut(registers[Rax], i.Size) == Cut(value * 0x0101010101010101ul, i.Size))
            {
                memory.Fill(target, value, (long)bytes);
                FinishString(ref i, source, target + bytes, 0);
                return true;
            }

            return false;
        }

        private void FinishString(ref Instruction i, ulong source, ulong target, ulong count)
        {
            if (i.Op is not (Op.StoreString or Op.ScanString))
            {
                registers[Rsi] = Address(source, ref i);
            }

            if (i.Op != Op.LoadString)
            {
                registers[Rdi] = Address(target, ref i);
            }

            if (i.Repeat != Repeat.No)
            {
                registers[Rcx] = count;
            }
        }

        private static ulong Address(ulong address, ref Instruction i) => i.IsShortAddress ? (uint)address : address;

        /// <summary>Tells the program that this is a simple processor of 64 bits with SSE2, so that it uses nothing newer.</summary>
        private void TellFeatures()
        {
            uint a = 0, b = 0, c = 0, d = 0;
            switch ((uint)registers[Rax])
            {
                case 0:
                    (a, b, d, c) = (1, 0x756E6547, 0x49656E69, 0x6C65746E); // "GenuineIntel"
                    break;
                case 1:
                    a = 0x000006F0;
                    d = 1u << 0 | 1u << 4 | 1u << 8 | 1u << 15 | 1u << 19 | 1u << 24 | 1u << 25 | 1u << 26; // fpu, tsc, cx8, cmov, clflush, fxsr, sse, sse2
                    c = 1u << 13; // cx16
                    break;
                case 0x80000000:
                    a = 0x80000001;
                    break;
                case 0x80000001:
                    c = 1; // lahf
                    d = 1u << 29; // 64 bits
                    break;
            }

            (registers[Rax], registers[Rbx], registers[Rcx], registers[Rdx]) = (a, b, c, d);
        }
    }

    /// <summary>A piece of the program without jumps in it, and where it went the last two times.</summary>
    public sealed class CodeBlock
    {
        public Instruction[] Code;
        public ulong NextPlace;
        public CodeBlock Next;
        public ulong OtherPlace;
        public CodeBlock Other;
    }

    /// <summary>The pieces of the program that were read already.</summary>
    public sealed class CodeCache
    {
        public readonly Dictionary<ulong, CodeBlock> Blocks = new Dictionary<ulong, CodeBlock>();

        public int Version { get; private set; }

        /// <summary>Forgets everything, for when the program changes its own code.</summary>
        public void Clear()
        {
            Blocks.Clear();
            Version++;
        }
    }
}
