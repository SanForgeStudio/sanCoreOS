/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System.Collections.Generic;

namespace sanCore.windows
{
    /// <summary>
    /// Reads machine code of Intel and AMD processors, 32 and 64 bits, and turns it into
    /// a form that is quick to run. It stops at every jump, call and return.
    /// </summary>
    public sealed class InstructionReader
    {
        private const int LongestBlock = 64;
        private const ushort Prefix66 = 0x100;
        private const ushort PrefixF3 = 0x200;
        private const ushort PrefixF2 = 0x300;

        private readonly GuestMemory memory;
        private readonly bool is64;

        private ulong place;
        private byte rex;
        private bool hasRex;
        private bool isWord; // the 66 prefix
        private bool isShortAddress; // the 67 prefix
        private bool usesThreadBlock;
        private Repeat repeat;
        private int modRm;
        private int code; // two bytes long when it starts with 0F

        public InstructionReader(GuestMemory memory, bool is64)
        {
            this.memory = memory;
            this.is64 = is64;
        }

        private int OperandSize => (rex & 8) != 0 ? 8 : isWord ? 2 : 4;
        private int StackSize => is64 ? 8 : 4;

        /// <summary>Reads instructions up to the first one that can go somewhere else.</summary>
        public Instruction[] ReadBlock(ulong address)
        {
            List<Instruction> found = new List<Instruction>();
            place = address;
            while (true)
            {
                Instruction instruction = ReadOne();
                found.Add(instruction);
                if (EndsBlock(instruction.Op))
                {
                    break;
                }

                if (found.Count == LongestBlock)
                {
                    // The block needs an end, so jump to the instruction after it
                    found.Add(new Instruction { Op = Op.Jump, Immediate = (long)place, Next = place });
                    break;
                }
            }

            return found.ToArray();
        }

        private static bool EndsBlock(Op op) => op is Op.Jump or Op.JumpIf or Op.JumpTo or Op.Call or Op.CallTo or Op.Return
            or Op.JumpIfZeroCount or Op.Loop or Op.LoopEqual or Op.LoopNotEqual or Op.Breakpoint or Op.Illegal or Op.Interrupt;

        private Instruction ReadOne()
        {
            rex = 0;
            hasRex = false;
            isWord = false;
            isShortAddress = false;
            usesThreadBlock = false;
            repeat = Repeat.No;
            code = ReadPrefixes();

            Instruction i = new Instruction { Base = Instruction.NoRegister, Index = Instruction.NoRegister };
            if (code == 0x0F)
            {
                int second = Next8();
                code = 0x0F00 | second;
                ReadTwoByte(ref i, second);
            }
            else
            {
                ReadOneByte(ref i);
            }

            i.Repeat = repeat;
            i.IsShortAddress = isShortAddress || !is64;
            i.UsesThreadBlock = usesThreadBlock;
            i.Next = place;
            return i;
        }

        private int ReadPrefixes()
        {
            while (true)
            {
                int next = Next8();
                switch (next)
                {
                    case 0x66:
                        isWord = true;
                        break;
                    case 0x67:
                        isShortAddress = true;
                        break;
                    case 0xF0 or 0x26 or 0x2E or 0x36 or 0x3E:
                        break; // lock and segments, which change nothing here
                    case 0x64:
                        usesThreadBlock = !is64;
                        break;
                    case 0x65:
                        usesThreadBlock = is64;
                        break;
                    case 0xF2:
                        repeat = Repeat.WhileNotEqual;
                        break;
                    case 0xF3:
                        repeat = Repeat.WhileEqual;
                        break;
                    case >= 0x40 and <= 0x4F when is64:
                        // Always the last prefix
                        rex = (byte)next;
                        hasRex = true;
                        return Next8();
                    default:
                        return next;
                }
            }
        }

        private void ReadOneByte(ref Instruction i)
        {
            i.Size = (byte)OperandSize;
            if (code < 0x40 && (code & 7) < 6)
            {
                i.Op = (Op)(code >> 3);
                ReadArithmetic(ref i, code & 7);
                return;
            }

            switch (code)
            {
                case >= 0x40 and <= 0x4F: // only in 32 bits
                    i.Op = code < 0x48 ? Op.Inc : Op.Dec;
                    SetTarget(ref i, code & 7);
                    break;
                case >= 0x50 and <= 0x5F:
                    i.Op = code < 0x58 ? Op.Push : Op.Pop;
                    i.Size = (byte)(isWord ? 2 : StackSize);
                    SetTarget(ref i, code & 7 | (rex & 1) << 3);
                    break;
                case 0x60:
                    i.Op = Op.PushAll;
                    break;
                case 0x61:
                    i.Op = Op.PopAll;
                    break;
                case 0x63:
                    i.Op = Op.Movsx;
                    i.Condition = 4;
                    ReadModRm(ref i, false);
                    break;
                case 0x68 or 0x6A:
                    i.Op = Op.Push;
                    i.Size = (byte)(isWord ? 2 : StackSize);
                    i.TargetKind = OperandKind.Immediate;
                    i.Immediate = code == 0x6A ? (sbyte)Next8() : NextImmediate(i.Size);
                    break;
                case 0x69 or 0x6B:
                    i.Op = Op.ImulTwo;
                    i.Condition = 1; // the second factor is a number, and the first the source
                    ReadModRm(ref i, false);
                    i.Immediate = code == 0x6B ? (sbyte)Next8() : NextImmediate(i.Size);
                    break;
                case >= 0x70 and <= 0x7F:
                    i.Op = Op.JumpIf;
                    i.Condition = (byte)(code & 15);
                    SetJump(ref i, (sbyte)Next8());
                    break;
                case >= 0x80 and <= 0x83:
                    i.Size = (byte)(code is 0x80 or 0x82 ? 1 : OperandSize);
                    ReadModRm(ref i, true);
                    i.Op = (Op)Field;
                    SetImmediate(ref i, code == 0x81 ? NextImmediate(i.Size) : (sbyte)Next8());
                    break;
                case 0x84 or 0x85:
                    i.Op = Op.Test;
                    ReadArithmetic(ref i, code & 1);
                    break;
                case 0x86 or 0x87:
                    i.Op = Op.Exchange;
                    ReadArithmetic(ref i, code & 1);
                    break;
                case >= 0x88 and <= 0x8B:
                    i.Op = Op.Mov;
                    ReadArithmetic(ref i, code & 3);
                    break;
                case 0x8C:
                    i.Op = Op.ReadSegment;
                    ReadModRm(ref i, true);
                    break;
                case 0x8D:
                    i.Op = Op.Lea;
                    ReadModRm(ref i, false);
                    break;
                case 0x8E:
                    i.Op = Op.Nothing; // segments mean nothing here
                    ReadModRm(ref i, false);
                    break;
                case 0x8F:
                    i.Op = Op.Pop;
                    i.Size = (byte)(isWord ? 2 : StackSize);
                    ReadModRm(ref i, true);
                    break;
                case 0x90 when (rex & 1) == 0:
                    i.Op = Op.Nothing;
                    break;
                case >= 0x90 and <= 0x97:
                    i.Op = Op.Exchange;
                    SetTarget(ref i, 0);
                    SetSource(ref i, code & 7 | (rex & 1) << 3);
                    break;
                case 0x98:
                    i.Op = Op.Widen;
                    break;
                case 0x99:
                    i.Op = Op.WidenIntoD;
                    break;
                case 0x9B:
                    i.Op = Op.Nothing;
                    break;
                case 0x9C or 0x9D:
                    i.Op = code == 0x9C ? Op.PushFlags : Op.PopFlags;
                    i.Size = (byte)(isWord ? 2 : StackSize);
                    break;
                case 0x9E or 0x9F:
                    i.Op = code == 0x9E ? Op.LoadFlags : Op.SaveFlags;
                    break;
                case >= 0xA0 and <= 0xA3:
                    i.Op = Op.Mov;
                    ReadFixedAddress(ref i);
                    break;
                case 0xA8 or 0xA9:
                    i.Op = Op.Test;
                    ReadArithmetic(ref i, code == 0xA8 ? 4 : 5);
                    break;
                case >= 0xA4 and <= 0xAF:
                    i.Op = (code >> 1) switch
                    {
                        0x52 => Op.MoveString,
                        0x53 => Op.CompareString,
                        0x55 => Op.StoreString,
                        0x56 => Op.LoadString,
                        _ => Op.ScanString,
                    };
                    i.Size = (byte)((code & 1) == 0 ? 1 : OperandSize);
                    break;
                case >= 0xB0 and <= 0xBF:
                    i.Op = Op.Mov;
                    i.Size = (byte)(code < 0xB8 ? 1 : OperandSize);
                    SetTarget(ref i, code & 7 | (rex & 1) << 3);
                    SetImmediate(ref i, i.Size == 8 ? (long)Next64() : i.Size == 1 ? (sbyte)Next8() : NextImmediate(i.Size));
                    break;
                case 0xC0 or 0xC1 or (>= 0xD0 and <= 0xD3):
                    ReadShift(ref i);
                    break;
                case 0xC2 or 0xC3:
                    i.Op = Op.Return;
                    i.Immediate = code == 0xC2 ? Next16() : 0;
                    break;
                case 0xC6 or 0xC7:
                    i.Op = Op.Mov;
                    i.Size = (byte)(code == 0xC6 ? 1 : OperandSize);
                    ReadModRm(ref i, true);
                    SetImmediate(ref i, code == 0xC6 ? (sbyte)Next8() : NextImmediate(i.Size));
                    break;
                case 0xC8:
                    i.Op = Op.Enter;
                    i.Immediate = Next16();
                    Next8(); // nested frames, which no compiler uses
                    break;
                case 0xC9:
                    i.Op = Op.Leave;
                    break;
                case 0xCC:
                    i.Op = Op.Breakpoint;
                    break;
                case 0xCD:
                    i.Op = Op.Interrupt;
                    i.Immediate = Next8();
                    break;
                case >= 0xD8 and <= 0xDF:
                    i.Op = Op.Float;
                    ReadModRm(ref i, true);
                    i.Code = (ushort)((code & 7) << 8 | modRm);
                    break;
                case >= 0xE0 and <= 0xE3:
                    i.Op = code switch { 0xE0 => Op.LoopNotEqual, 0xE1 => Op.LoopEqual, 0xE2 => Op.Loop, _ => Op.JumpIfZeroCount };
                    SetJump(ref i, (sbyte)Next8());
                    break;
                case 0xE8 or 0xE9:
                    i.Op = code == 0xE8 ? Op.Call : Op.Jump;
                    SetJump(ref i, (int)Next32());
                    break;
                case 0xEB:
                    i.Op = Op.Jump;
                    SetJump(ref i, (sbyte)Next8());
                    break;
                case 0xF5:
                    i.Op = Op.ComplementCarry;
                    break;
                case 0xF6 or 0xF7:
                    ReadGroup3(ref i);
                    break;
                case 0xF8 or 0xF9:
                    i.Op = code == 0xF8 ? Op.ClearCarry : Op.SetCarry;
                    break;
                case 0xFC or 0xFD:
                    i.Op = code == 0xFC ? Op.ClearDirection : Op.SetDirection;
                    break;
                case 0xFE or 0xFF:
                    ReadGroup5(ref i);
                    break;
                default:
                    MakeIllegal(ref i);
                    break;
            }
        }

        /// <summary>The six ways in which two operands can be written: which of them can be in memory, and how large.</summary>
        private void ReadArithmetic(ref Instruction i, int form)
        {
            i.Size = (byte)((form & 1) == 0 ? 1 : OperandSize);
            if (form < 4)
            {
                ReadModRm(ref i, form < 2);
                return;
            }

            SetTarget(ref i, 0);
            SetImmediate(ref i, form == 4 ? (sbyte)Next8() : NextImmediate(i.Size));
        }

        private void ReadShift(ref Instruction i)
        {
            i.Size = (byte)((code & 1) == 0 ? 1 : OperandSize);
            ReadModRm(ref i, true);
            i.Op = Op.Rol + (byte)Field;
            if (code < 0xD0)
            {
                SetImmediate(ref i, Next8());
            }
            else if (code < 0xD2)
            {
                SetImmediate(ref i, 1);
            }
            else
            {
                i.SourceKind = OperandKind.Register; // cl
                i.Source = 1;
            }
        }

        private void ReadGroup3(ref Instruction i)
        {
            i.Size = (byte)(code == 0xF6 ? 1 : OperandSize);
            ReadModRm(ref i, true);
            i.Op = Field switch { 0 or 1 => Op.Test, 2 => Op.Not, 3 => Op.Neg, 4 => Op.Mul, 5 => Op.Imul, 6 => Op.Div, _ => Op.Idiv };
            if (i.Op == Op.Test)
            {
                SetImmediate(ref i, i.Size == 1 ? (sbyte)Next8() : NextImmediate(i.Size));
            }
        }

        private void ReadGroup5(ref Instruction i)
        {
            i.Size = (byte)(code == 0xFE ? 1 : OperandSize);
            ReadModRm(ref i, true);
            switch (Field)
            {
                case 0 or 1:
                    i.Op = Field == 0 ? Op.Inc : Op.Dec;
                    break;
                case 2 or 4 when code == 0xFF:
                    i.Op = Field == 2 ? Op.CallTo : Op.JumpTo;
                    i.Size = (byte)StackSize;
                    break;
                case 6 when code == 0xFF:
                    i.Op = Op.Push;
                    i.Size = (byte)(isWord ? 2 : StackSize);
                    break;
                default:
                    MakeIllegal(ref i);
                    break;
            }
        }

        private void ReadTwoByte(ref Instruction i, int second)
        {
            i.Size = (byte)OperandSize;
            switch (second)
            {
                case >= 0x80 and <= 0x8F:
                    i.Op = Op.JumpIf;
                    i.Condition = (byte)(second & 15);
                    SetJump(ref i, (int)Next32());
                    break;
                case >= 0x90 and <= 0x9F:
                    i.Op = Op.SetIf;
                    i.Size = 1;
                    i.Condition = (byte)(second & 15);
                    ReadModRm(ref i, true);
                    break;
                case >= 0x40 and <= 0x4F:
                    i.Op = Op.MoveIf;
                    i.Condition = (byte)(second & 15);
                    ReadModRm(ref i, false);
                    break;
                case 0xB6 or 0xB7 or 0xBE or 0xBF:
                    i.Op = second < 0xB8 ? Op.Movzx : Op.Movsx;
                    i.Condition = (byte)((second & 1) == 0 ? 1 : 2);
                    ReadModRm(ref i, false);
                    break;
                case 0xAF:
                    i.Op = Op.ImulTwo;
                    ReadModRm(ref i, false);
                    break;
                case 0x0B:
                    i.Op = Op.Illegal;
                    break;
                case 0x0D or (>= 0x18 and <= 0x1F):
                    i.Op = Op.Nothing; // hints for the processor
                    ReadModRm(ref i, true);
                    break;
                case 0x31:
                    i.Op = Op.TimeStamp;
                    break;
                case 0x77:
                    i.Op = Op.Nothing;
                    break;
                case 0xA2:
                    i.Op = Op.CpuId;
                    break;
                case 0xA3 or 0xAB or 0xB3 or 0xBB:
                    i.Op = Op.BitTest + (byte)(second >> 3 & 3);
                    ReadModRm(ref i, true);
                    break;
                case 0xBA:
                    ReadModRm(ref i, true);
                    i.Op = Op.BitTest + (byte)(Field & 3);
                    SetImmediate(ref i, Next8());
                    break;
                case 0xA4 or 0xA5 or 0xAC or 0xAD:
                    i.Op = second < 0xA8 ? Op.ShiftDoubleLeft : Op.ShiftDoubleRight;
                    ReadModRm(ref i, true);
                    i.Immediate = (second & 1) == 0 ? Next8() : -1; // -1: the count is in cl
                    break;
                case 0xAE:
                    ReadFences(ref i);
                    break;
                case 0xB0 or 0xB1:
                    i.Op = Op.CompareExchange;
                    ReadArithmetic(ref i, second & 1);
                    break;
                case 0xC0 or 0xC1:
                    i.Op = Op.ExchangeAdd;
                    ReadArithmetic(ref i, second & 1);
                    break;
                case 0xB8 when repeat == Repeat.WhileEqual:
                    i.Op = Op.CountBits;
                    ReadModRm(ref i, false);
                    break;
                case 0xBC or 0xBD:
                    // Without the newer tzcnt and lzcnt, a processor ignores their prefix. CpuId says that they are not there.
                    i.Op = second == 0xBC ? Op.ScanForward : Op.ScanReverse;
                    ReadModRm(ref i, false);
                    break;
                case 0xC7:
                    ReadModRm(ref i, true);
                    i.Op = Field == 1 ? Op.CompareExchangePair : Op.Illegal;
                    break;
                case >= 0xC8 and <= 0xCF:
                    i.Op = Op.SwapBytes;
                    SetTarget(ref i, second & 7 | (rex & 1) << 3);
                    break;
                case >= 0x10 and <= 0x17 or (>= 0x28 and <= 0x2F) or (>= 0x50 and <= 0x7F) or (>= 0xC2 and <= 0xC6) or >= 0xD0:
                    ReadSse(ref i, second);
                    break;
                default:
                    MakeIllegal(ref i);
                    break;
            }
        }

        private void ReadSse(ref Instruction i, int second)
        {
            i.Op = Op.Sse;
            ushort prefix = repeat == Repeat.WhileEqual ? PrefixF3 : repeat == Repeat.WhileNotEqual ? PrefixF2 : isWord ? Prefix66 : (ushort)0;
            i.Code = (ushort)(prefix | second);
            i.Size = (byte)((rex & 8) != 0 ? 8 : 4); // of the integer in conversions
            ReadModRm(ref i, false);
            i.TargetKind = OperandKind.Register;
            i.Target = (byte)(modRm >> 3 & 7 | (rex & 4) << 1);
            if (i.SourceKind == OperandKind.HighByte)
            {
                i.SourceKind = OperandKind.Register;
            }

            if (second is 0x70 or 0x71 or 0x72 or 0x73 or 0xC2 or 0xC4 or 0xC5 or 0xC6)
            {
                i.Immediate = Next8();
            }

            repeat = Repeat.No;
        }

        private void ReadFences(ref Instruction i)
        {
            ReadModRm(ref i, true);
            i.Op = i.TargetKind != OperandKind.Memory
                ? Op.Nothing
                : Field switch { 0 => Op.SaveAll, 1 => Op.RestoreAll, 2 => Op.LoadControl, 3 => Op.SaveControl, 7 => Op.Nothing, _ => Op.Illegal };
        }

        private void ReadFixedAddress(ref Instruction i)
        {
            i.Size = (byte)((code & 1) == 0 ? 1 : OperandSize);
            long address = is64 && !isShortAddress ? (long)Next64() : Next32();
            i.Displacement = address;
            if (code < 0xA2)
            {
                SetTarget(ref i, 0);
                i.SourceKind = OperandKind.Memory;
            }
            else
            {
                i.TargetKind = OperandKind.Memory;
                SetSource(ref i, 0);
            }
        }

        /// <summary>The middle bits of the byte after the code, which are a register or a part of the code.</summary>
        private int Field => modRm >> 3 & 7;

        private void ReadModRm(ref Instruction i, bool isTargetFlexible)
        {
            modRm = Next8();
            int mode = modRm >> 6;
            int low = modRm & 7;
            int register = Field | (rex & 4) << 1;
            byte flexible = 0;
            OperandKind kind = OperandKind.Memory;
            if (mode == 3)
            {
                kind = OperandKind.Register;
                flexible = (byte)(low | (rex & 1) << 3);
            }
            else if (low == 4)
            {
                ReadScaled(ref i, mode);
            }
            else if (mode == 0 && low == 5)
            {
                i.Displacement = (int)Next32();
                if (is64)
                {
                    // Counts from the end of the instruction, which can have a number behind this
                    i.Displacement += (long)place + BytesAfterAddress();
                }
                else
                {
                    i.Displacement = (uint)i.Displacement;
                }
            }
            else
            {
                i.Base = (byte)(low | (rex & 1) << 3);
                ReadDisplacement(ref i, mode);
            }

            if (isTargetFlexible)
            {
                i.TargetKind = kind;
                i.Target = flexible;
                SetSource(ref i, register);
                FixHighByte(ref i.TargetKind, ref i.Target, i.Size);
            }
            else
            {
                i.SourceKind = kind;
                i.Source = flexible;
                SetTarget(ref i, register);
                int sourceSize = i.Op is Op.Movzx or Op.Movsx ? i.Condition : i.Size;
                FixHighByte(ref i.SourceKind, ref i.Source, sourceSize);
            }
        }

        private void ReadScaled(ref Instruction i, int mode)
        {
            int scaled = Next8();
            int index = scaled >> 3 & 7 | (rex & 2) << 2;
            if (index != 4) // the stack pointer cannot be an index
            {
                i.Index = (byte)index;
                i.Shift = (byte)(scaled >> 6);
            }

            if ((scaled & 7) == 5 && mode == 0)
            {
                i.Displacement = (int)Next32();
                return;
            }

            i.Base = (byte)(scaled & 7 | (rex & 1) << 3);
            ReadDisplacement(ref i, mode);
        }

        private void ReadDisplacement(ref Instruction i, int mode)
        {
            if (mode == 1)
            {
                i.Displacement = (sbyte)Next8();
            }
            else if (mode == 2)
            {
                i.Displacement = (int)Next32();
            }
        }

        /// <summary>How long the number behind an address is, which depends on the code before it.</summary>
        private int BytesAfterAddress()
        {
            int full = isWord && (rex & 8) == 0 ? 2 : 4;
            return code switch
            {
                0x6B or 0x80 or 0x82 or 0x83 or 0xC0 or 0xC1 or 0xC6 => 1,
                0x69 or 0x81 or 0xC7 => full,
                0xF6 when Field < 2 => 1,
                0xF7 when Field < 2 => full,
                0x0FBA or 0x0FA4 or 0x0FAC or 0x0F70 or 0x0F71 or 0x0F72 or 0x0F73 or 0x0FC2 or 0x0FC4 or 0x0FC5 or 0x0FC6 => 1,
                _ => 0,
            };
        }

        /// <summary>Without a rex prefix, the byte registers 4 to 7 are the high halves of the first four.</summary>
        private void FixHighByte(ref OperandKind kind, ref byte register, int size)
        {
            if (kind == OperandKind.Register && size == 1 && !hasRex && register is >= 4 and < 8)
            {
                kind = OperandKind.HighByte;
                register -= 4;
            }
        }

        private void SetTarget(ref Instruction i, int register)
        {
            i.TargetKind = OperandKind.Register;
            i.Target = (byte)register;
            FixHighByte(ref i.TargetKind, ref i.Target, i.Size);
        }

        private void SetSource(ref Instruction i, int register)
        {
            i.SourceKind = OperandKind.Register;
            i.Source = (byte)register;
            FixHighByte(ref i.SourceKind, ref i.Source, i.Size);
        }

        private static void SetImmediate(ref Instruction i, long value)
        {
            i.SourceKind = OperandKind.Immediate;
            i.Immediate = value;
        }

        private void SetJump(ref Instruction i, long distance)
        {
            i.Immediate = (long)place + distance;
            if (!is64)
            {
                i.Immediate = (uint)i.Immediate;
            }
        }

        private void MakeIllegal(ref Instruction i)
        {
            i.Op = Op.Illegal;
            i.Immediate = code;
        }

        private long NextImmediate(int size) => size == 2 ? (short)Next16() : (int)Next32();

        private byte Next8() => memory.Read<byte>(place++);

        private ushort Next16()
        {
            ushort value = memory.Read<ushort>(place);
            place += 2;
            return value;
        }

        private uint Next32()
        {
            uint value = memory.Read<uint>(place);
            place += 4;
            return value;
        }

        private ulong Next64()
        {
            ulong value = memory.Read<ulong>(place);
            place += 8;
            return value;
        }
    }
}
