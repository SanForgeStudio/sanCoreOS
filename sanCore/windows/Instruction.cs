/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

namespace sanCore.windows
{
    /// <summary>What an instruction does. The names are those of Intel.</summary>
    public enum Op : byte
    {
        // The order of these eight is the one in the machine code
        Add, Or, Adc, Sbb, And, Sub, Xor, Cmp,

        // And of these
        Rol, Ror, Rcl, Rcr, Shl, Shr, Sal, Sar,

        Mov, Lea, Test, Movzx, Movsx, Push, Pop, Inc, Dec, Not, Neg, Mul, Imul, ImulTwo, Div, Idiv,
        Jump, JumpIf, JumpTo, Call, CallTo, Return, Leave, Enter, JumpIfZeroCount, Loop, LoopEqual, LoopNotEqual,
        SetIf, MoveIf, Exchange, ExchangeAdd, CompareExchange, CompareExchangePair,
        Widen, WidenIntoD, // cbw/cwde/cdqe and cwd/cdq/cqo
        MoveString, CompareString, StoreString, LoadString, ScanString,
        BitTest, BitSet, BitReset, BitComplement, ScanForward, ScanReverse, SwapBytes, CountBits,
        ShiftDoubleLeft, ShiftDoubleRight,
        PushFlags, PopFlags, SaveFlags, LoadFlags, SetCarry, ClearCarry, ComplementCarry, SetDirection, ClearDirection,
        PushAll, PopAll, CpuId, TimeStamp, Breakpoint, Illegal, Nothing, Interrupt,
        ReadSegment, SaveControl, LoadControl, SaveAll, RestoreAll,
        Sse, Float,
    }

    public enum OperandKind : byte
    {
        None,
        Register,
        HighByte, // ah, ch, dh and bh
        Memory,
        Immediate,
    }

    public enum Repeat : byte
    {
        No,
        WhileEqual, // also plain "rep"
        WhileNotEqual,
    }

    /// <summary>One instruction, ready to run. At most one of the two operands is in memory.</summary>
    public struct Instruction
    {
        public const byte NoRegister = 16;

        public Op Op;
        public byte Size; // of the operands: 1, 2, 4 or 8 bytes
        public OperandKind TargetKind;
        public byte Target;
        public OperandKind SourceKind;
        public byte Source;

        // Where the operand in memory is: base + index << shift + displacement
        public byte Base;
        public byte Index;
        public byte Shift;
        public bool IsShortAddress; // only 32 bits of the address count
        public bool UsesThreadBlock; // counts from the thread block, with an fs or gs prefix

        public byte Condition; // of jumps, and the size of what movzx and movsx read
        public Repeat Repeat;
        public ushort Code; // which SSE or floating point instruction
        public long Displacement;
        public long Immediate;
        public ulong Next; // the address after this instruction
    }
}
