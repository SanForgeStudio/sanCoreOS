/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

namespace sanCore.windows
{
    /// <summary>
    /// The SSE and SSE2 instructions. The PC that sanCore runs on has them too, so each one is
    /// done by the real processor, on a copy of the registers.
    /// </summary>
    public sealed partial class Cpu
    {
        private const int P66 = 0x100, PF3 = 0x200, PF2 = 0x300;
        private const uint StartControl = 0x1F80;

        private readonly Vector128<byte>[] vectors = new Vector128<byte>[16];
        private uint control = StartControl;

        /// <summary>The lower half of an SSE register, where decimals go in and out of functions.</summary>
        public double GetDouble(int register) => vectors[register].AsDouble().ToScalar();

        public float GetSingle(int register) => vectors[register].AsSingle().ToScalar();

        public void SetDouble(int register, double value) => vectors[register] = Vector128.CreateScalar(value).AsByte();

        public void SetSingle(int register, float value) => vectors[register] = Vector128.CreateScalar(value).AsByte();

        public Vector128<byte> GetVector(int register) => vectors[register];

        public void SetVector(int register, Vector128<byte> value) => vectors[register] = value;

        private Vector128<byte> ReadVector(ref Instruction i)
            => i.SourceKind == OperandKind.Memory ? memory.Read<Vector128<byte>>(AddressOf(ref i)) : vectors[i.Source];

        private Vector128<byte> ReadLow(ref Instruction i)
            => i.SourceKind == OperandKind.Memory ? Vector128.CreateScalar(memory.Read<ulong>(AddressOf(ref i))).AsByte() : vectors[i.Source];

        private Vector128<byte> ReadLowest(ref Instruction i)
            => i.SourceKind == OperandKind.Memory ? Vector128.CreateScalar(memory.Read<uint>(AddressOf(ref i))).AsByte() : vectors[i.Source];

        private void StoreVector(ref Instruction i, Vector128<byte> value)
        {
            if (i.SourceKind == OperandKind.Memory)
            {
                memory.Write(AddressOf(ref i), value);
            }
            else
            {
                vectors[i.Source] = value;
            }
        }

        private void RunSse(ref Instruction i)
        {
            int code = i.Code & 0xFF, prefix = i.Code & 0x300;
            if (code < 0x60 || code is 0xC2 or 0xC6)
            {
                switch (prefix)
                {
                    case 0:
                        RunSingles(ref i, code);
                        break;
                    case P66:
                        RunDoubles(ref i, code);
                        break;
                    case PF3:
                        RunOneSingle(ref i, code);
                        break;
                    default:
                        RunOneDouble(ref i, code);
                        break;
                }
            }
            else
            {
                RunWhole(ref i, code, prefix);
            }
        }

        private void RunSingles(ref Instruction i, int code)
        {
            ref Vector128<byte> target = ref vectors[i.Target];
            Vector128<float> a = target.AsSingle();
            switch (code)
            {
                case 0x10 or 0x28:
                    target = ReadVector(ref i);
                    return;
                case 0x11 or 0x29 or 0x2B:
                    StoreVector(ref i, target);
                    return;
                case 0x12: // from memory, or the upper half of a register
                    target = target.AsUInt64().WithElement(0, i.SourceKind == OperandKind.Memory
                        ? memory.Read<ulong>(AddressOf(ref i))
                        : vectors[i.Source].AsUInt64().GetElement(1)).AsByte();
                    return;
                case 0x16:
                    target = target.AsUInt64().WithElement(1, ReadLow(ref i).AsUInt64().ToScalar()).AsByte();
                    return;
                case 0x13:
                    memory.Write(AddressOf(ref i), target.AsUInt64().ToScalar());
                    return;
                case 0x17:
                    memory.Write(AddressOf(ref i), target.AsUInt64().GetElement(1));
                    return;
                case 0x2E or 0x2F:
                    Compare(a.ToScalar(), ReadLowest(ref i).AsSingle().ToScalar());
                    return;
                case 0x50:
                    WriteRegister(i.Target, 4, (ulong)Sse.MoveMask(vectors[i.Source].AsSingle()));
                    return;
                case 0x5A:
                    target = Sse2.ConvertToVector128Double(ReadLow(ref i).AsSingle()).AsByte();
                    return;
                case 0x5B:
                    target = Sse2.ConvertToVector128Single(ReadVector(ref i).AsInt32()).AsByte();
                    return;
            }

            Vector128<float> b = ReadVector(ref i).AsSingle();
            target = (code switch
            {
                0x14 => Sse.UnpackLow(a, b),
                0x15 => Sse.UnpackHigh(a, b),
                0x51 => Sse.Sqrt(b),
                0x52 => Sse.ReciprocalSqrt(b),
                0x53 => Sse.Reciprocal(b),
                0x54 => Sse.And(a, b),
                0x55 => Sse.AndNot(a, b),
                0x56 => Sse.Or(a, b),
                0x57 => Sse.Xor(a, b),
                0x58 => Sse.Add(a, b),
                0x59 => Sse.Multiply(a, b),
                0x5C => Sse.Subtract(a, b),
                0x5D => Sse.Min(a, b),
                0x5E => Sse.Divide(a, b),
                0x5F => Sse.Max(a, b),
                0xC2 => CompareSingles(a, b, (int)i.Immediate),
                0xC6 => ShuffleSingles(a, b, (int)i.Immediate),
                _ => throw Unknown(ref i),
            }).AsByte();
        }

        private void RunDoubles(ref Instruction i, int code)
        {
            ref Vector128<byte> target = ref vectors[i.Target];
            Vector128<double> a = target.AsDouble();
            switch (code)
            {
                case 0x10 or 0x28:
                    target = ReadVector(ref i);
                    return;
                case 0x11 or 0x29 or 0x2B:
                    StoreVector(ref i, target);
                    return;
                case 0x12:
                    target = target.AsUInt64().WithElement(0, memory.Read<ulong>(AddressOf(ref i))).AsByte();
                    return;
                case 0x16:
                    target = target.AsUInt64().WithElement(1, memory.Read<ulong>(AddressOf(ref i))).AsByte();
                    return;
                case 0x13:
                    memory.Write(AddressOf(ref i), target.AsUInt64().ToScalar());
                    return;
                case 0x17:
                    memory.Write(AddressOf(ref i), target.AsUInt64().GetElement(1));
                    return;
                case 0x2E or 0x2F:
                    Compare(a.ToScalar(), ReadLow(ref i).AsDouble().ToScalar());
                    return;
                case 0x50:
                    WriteRegister(i.Target, 4, (ulong)Sse2.MoveMask(vectors[i.Source].AsDouble()));
                    return;
                case 0x5A:
                    target = Sse2.ConvertToVector128Single(ReadVector(ref i).AsDouble()).AsByte();
                    return;
                case 0x5B:
                    target = Sse2.ConvertToVector128Int32(ReadVector(ref i).AsSingle()).AsByte();
                    return;
            }

            Vector128<double> b = ReadVector(ref i).AsDouble();
            target = (code switch
            {
                0x14 => Sse2.UnpackLow(a, b),
                0x15 => Sse2.UnpackHigh(a, b),
                0x51 => Sse2.Sqrt(b),
                0x54 => Sse2.And(a, b),
                0x55 => Sse2.AndNot(a, b),
                0x56 => Sse2.Or(a, b),
                0x57 => Sse2.Xor(a, b),
                0x58 => Sse2.Add(a, b),
                0x59 => Sse2.Multiply(a, b),
                0x5C => Sse2.Subtract(a, b),
                0x5D => Sse2.Min(a, b),
                0x5E => Sse2.Divide(a, b),
                0x5F => Sse2.Max(a, b),
                0xC2 => CompareDoubles(a, b, (int)i.Immediate),
                0xC6 => Vector128.Create(a.GetElement((int)i.Immediate & 1), b.GetElement((int)i.Immediate >> 1 & 1)),
                _ => throw Unknown(ref i),
            }).AsByte();
        }

        private void RunOneSingle(ref Instruction i, int code)
        {
            ref Vector128<byte> target = ref vectors[i.Target];
            Vector128<float> a = target.AsSingle();
            switch (code)
            {
                case 0x10:
                    target = i.SourceKind == OperandKind.Memory ? ReadLowest(ref i) : Sse.MoveScalar(a, vectors[i.Source].AsSingle()).AsByte();
                    return;
                case 0x11 when i.SourceKind == OperandKind.Memory:
                    memory.Write(AddressOf(ref i), a.ToScalar());
                    return;
                case 0x11:
                    vectors[i.Source] = Sse.MoveScalar(vectors[i.Source].AsSingle(), a).AsByte();
                    return;
                case 0x2A:
                    target = a.WithElement(0, (float)Signed(ReadSource(ref i), i.Size)).AsByte();
                    return;
                case 0x2C or 0x2D:
                    WriteRegister(i.Target, i.Size, ToInteger(ReadLowest(ref i).AsSingle().ToScalar(), i.Size, code == 0x2D));
                    return;
                case 0x5A:
                    target = target.AsDouble().WithElement(0, ReadLowest(ref i).AsSingle().ToScalar()).AsByte();
                    return;
                case 0x5B:
                    target = Sse2.ConvertToVector128Int32WithTruncation(ReadVector(ref i).AsSingle()).AsByte();
                    return;
            }

            Vector128<float> b = ReadLowest(ref i).AsSingle();
            target = (code switch
            {
                0x51 => Sse.SqrtScalar(a, b),
                0x52 => Sse.ReciprocalSqrtScalar(a, b),
                0x53 => Sse.ReciprocalScalar(a, b),
                0x58 => Sse.AddScalar(a, b),
                0x59 => Sse.MultiplyScalar(a, b),
                0x5C => Sse.SubtractScalar(a, b),
                0x5D => Sse.MinScalar(a, b),
                0x5E => Sse.DivideScalar(a, b),
                0x5F => Sse.MaxScalar(a, b),
                0xC2 => Sse.MoveScalar(a, CompareSingles(a, b, (int)i.Immediate)),
                _ => throw Unknown(ref i),
            }).AsByte();
        }

        private void RunOneDouble(ref Instruction i, int code)
        {
            ref Vector128<byte> target = ref vectors[i.Target];
            Vector128<double> a = target.AsDouble();
            switch (code)
            {
                case 0x10:
                    target = i.SourceKind == OperandKind.Memory ? ReadLow(ref i) : Sse2.MoveScalar(a, vectors[i.Source].AsDouble()).AsByte();
                    return;
                case 0x11 when i.SourceKind == OperandKind.Memory:
                    memory.Write(AddressOf(ref i), a.ToScalar());
                    return;
                case 0x11:
                    vectors[i.Source] = Sse2.MoveScalar(vectors[i.Source].AsDouble(), a).AsByte();
                    return;
                case 0x2A:
                    target = a.WithElement(0, (double)Signed(ReadSource(ref i), i.Size)).AsByte();
                    return;
                case 0x2C or 0x2D:
                    WriteRegister(i.Target, i.Size, ToInteger(ReadLow(ref i).AsDouble().ToScalar(), i.Size, code == 0x2D));
                    return;
                case 0x5A:
                    target = target.AsSingle().WithElement(0, (float)ReadLow(ref i).AsDouble().ToScalar()).AsByte();
                    return;
            }

            Vector128<double> b = ReadLow(ref i).AsDouble();
            target = (code switch
            {
                0x51 => Sse2.SqrtScalar(a, b),
                0x58 => Sse2.AddScalar(a, b),
                0x59 => Sse2.MultiplyScalar(a, b),
                0x5C => Sse2.SubtractScalar(a, b),
                0x5D => Sse2.MinScalar(a, b),
                0x5E => Sse2.DivideScalar(a, b),
                0x5F => Sse2.MaxScalar(a, b),
                0xC2 => Sse2.MoveScalar(a, CompareDoubles(a, b, (int)i.Immediate)),
                _ => throw Unknown(ref i),
            }).AsByte();
        }

        /// <summary>The instructions for whole numbers, and the moves that go with them.</summary>
        private void RunWhole(ref Instruction i, int code, int prefix)
        {
            ref Vector128<byte> target = ref vectors[i.Target];
            Vector128<byte> a = target;
            switch (prefix | code)
            {
                case P66 | 0x6E:
                    target = Vector128.CreateScalar(ReadSource(ref i)).AsByte();
                    return;
                case P66 | 0x7E:
                    WriteWidth(i.SourceKind, i.Source, i.Size, a.AsUInt64().ToScalar(), ref i);
                    return;
                case PF3 | 0x7E:
                    target = Vector128.CreateScalar(ReadLow(ref i).AsUInt64().ToScalar()).AsByte();
                    return;
                case P66 | 0xD6 when i.SourceKind == OperandKind.Memory:
                    memory.Write(AddressOf(ref i), a.AsUInt64().ToScalar());
                    return;
                case P66 | 0xD6:
                    vectors[i.Source] = Vector128.CreateScalar(a.AsUInt64().ToScalar()).AsByte();
                    return;
                case P66 | 0x6F or PF3 | 0x6F:
                    target = ReadVector(ref i);
                    return;
                case P66 | 0x7F or PF3 | 0x7F or P66 | 0xE7:
                    StoreVector(ref i, a);
                    return;
                case 0xC3:
                    WriteMemory(AddressOf(ref i), i.Size, registers[i.Target]);
                    return;
                case P66 | 0x70:
                    target = ShuffleSingles(ReadVector(ref i).AsSingle(), (int)i.Immediate).AsByte();
                    return;
                case PF2 | 0x70 or PF3 | 0x70:
                    target = ShuffleWords(ReadVector(ref i).AsUInt16(), (int)i.Immediate, prefix == PF3 ? 4 : 0).AsByte();
                    return;
                case P66 | 0x71 or P66 | 0x72 or P66 | 0x73:
                    // The register that changes is where others have their source
                    vectors[i.Source] = ShiftByNumber(ref i, code, vectors[i.Source]);
                    return;
                case P66 | 0xC4:
                    target = a.AsUInt16().WithElement((int)i.Immediate & 7, i.SourceKind == OperandKind.Memory
                        ? memory.Read<ushort>(AddressOf(ref i))
                        : (ushort)registers[i.Source]).AsByte();
                    return;
                case P66 | 0xC5:
                    WriteRegister(i.Target, 4, vectors[i.Source].AsUInt16().GetElement((int)i.Immediate & 7));
                    return;
                case P66 | 0xD7:
                    WriteRegister(i.Target, 4, (ulong)Sse2.MoveMask(vectors[i.Source]));
                    return;
                case PF3 | 0xE6:
                    target = Sse2.ConvertToVector128Double(ReadLow(ref i).AsInt32()).AsByte();
                    return;
                case P66 | 0xE6:
                    target = Sse2.ConvertToVector128Int32WithTruncation(ReadVector(ref i).AsDouble()).AsByte();
                    return;
                case PF2 | 0xE6:
                    target = Sse2.ConvertToVector128Int32(ReadVector(ref i).AsDouble()).AsByte();
                    return;
            }

            if (prefix != P66)
            {
                throw Unknown(ref i);
            }

            Vector128<byte> b = ReadVector(ref i);
            target = code < 0xD0 ? Pack(ref i, code, a, b) : Calculate(ref i, code, a, b);
        }

        private Vector128<byte> Pack(ref Instruction i, int code, Vector128<byte> a, Vector128<byte> b) => code switch
        {
            0x60 => Sse2.UnpackLow(a, b),
            0x61 => Sse2.UnpackLow(a.AsUInt16(), b.AsUInt16()).AsByte(),
            0x62 => Sse2.UnpackLow(a.AsUInt32(), b.AsUInt32()).AsByte(),
            0x63 => Sse2.PackSignedSaturate(a.AsInt16(), b.AsInt16()).AsByte(),
            0x64 => Sse2.CompareGreaterThan(a.AsSByte(), b.AsSByte()).AsByte(),
            0x65 => Sse2.CompareGreaterThan(a.AsInt16(), b.AsInt16()).AsByte(),
            0x66 => Sse2.CompareGreaterThan(a.AsInt32(), b.AsInt32()).AsByte(),
            0x67 => Sse2.PackUnsignedSaturate(a.AsInt16(), b.AsInt16()),
            0x68 => Sse2.UnpackHigh(a, b),
            0x69 => Sse2.UnpackHigh(a.AsUInt16(), b.AsUInt16()).AsByte(),
            0x6A => Sse2.UnpackHigh(a.AsUInt32(), b.AsUInt32()).AsByte(),
            0x6B => Sse2.PackSignedSaturate(a.AsInt32(), b.AsInt32()).AsByte(),
            0x6C => Sse2.UnpackLow(a.AsUInt64(), b.AsUInt64()).AsByte(),
            0x6D => Sse2.UnpackHigh(a.AsUInt64(), b.AsUInt64()).AsByte(),
            0x74 => Sse2.CompareEqual(a, b),
            0x75 => Sse2.CompareEqual(a.AsUInt16(), b.AsUInt16()).AsByte(),
            0x76 => Sse2.CompareEqual(a.AsUInt32(), b.AsUInt32()).AsByte(),
            _ => throw Unknown(ref i),
        };

        private Vector128<byte> Calculate(ref Instruction i, int code, Vector128<byte> a, Vector128<byte> b) => code switch
        {
            0xD1 => Sse2.ShiftRightLogical(a.AsUInt16(), b.AsUInt16()).AsByte(),
            0xD2 => Sse2.ShiftRightLogical(a.AsUInt32(), b.AsUInt32()).AsByte(),
            0xD3 => Sse2.ShiftRightLogical(a.AsUInt64(), b.AsUInt64()).AsByte(),
            0xD4 => Sse2.Add(a.AsUInt64(), b.AsUInt64()).AsByte(),
            0xD5 => Sse2.MultiplyLow(a.AsUInt16(), b.AsUInt16()).AsByte(),
            0xD8 => Sse2.SubtractSaturate(a, b),
            0xD9 => Sse2.SubtractSaturate(a.AsUInt16(), b.AsUInt16()).AsByte(),
            0xDA => Sse2.Min(a, b),
            0xDB => Sse2.And(a, b),
            0xDC => Sse2.AddSaturate(a, b),
            0xDD => Sse2.AddSaturate(a.AsUInt16(), b.AsUInt16()).AsByte(),
            0xDE => Sse2.Max(a, b),
            0xDF => Sse2.AndNot(a, b),
            0xE0 => Sse2.Average(a, b),
            0xE1 => Sse2.ShiftRightArithmetic(a.AsInt16(), b.AsInt16()).AsByte(),
            0xE2 => Sse2.ShiftRightArithmetic(a.AsInt32(), b.AsInt32()).AsByte(),
            0xE3 => Sse2.Average(a.AsUInt16(), b.AsUInt16()).AsByte(),
            0xE4 => Sse2.MultiplyHigh(a.AsUInt16(), b.AsUInt16()).AsByte(),
            0xE5 => Sse2.MultiplyHigh(a.AsInt16(), b.AsInt16()).AsByte(),
            0xE8 => Sse2.SubtractSaturate(a.AsSByte(), b.AsSByte()).AsByte(),
            0xE9 => Sse2.SubtractSaturate(a.AsInt16(), b.AsInt16()).AsByte(),
            0xEA => Sse2.Min(a.AsInt16(), b.AsInt16()).AsByte(),
            0xEB => Sse2.Or(a, b),
            0xEC => Sse2.AddSaturate(a.AsSByte(), b.AsSByte()).AsByte(),
            0xED => Sse2.AddSaturate(a.AsInt16(), b.AsInt16()).AsByte(),
            0xEE => Sse2.Max(a.AsInt16(), b.AsInt16()).AsByte(),
            0xEF => Sse2.Xor(a, b),
            0xF1 => Sse2.ShiftLeftLogical(a.AsUInt16(), b.AsUInt16()).AsByte(),
            0xF2 => Sse2.ShiftLeftLogical(a.AsUInt32(), b.AsUInt32()).AsByte(),
            0xF3 => Sse2.ShiftLeftLogical(a.AsUInt64(), b.AsUInt64()).AsByte(),
            0xF4 => Sse2.Multiply(a.AsUInt32(), b.AsUInt32()).AsByte(),
            0xF5 => Sse2.MultiplyAddAdjacent(a.AsInt16(), b.AsInt16()).AsByte(),
            0xF6 => Sse2.SumAbsoluteDifferences(a, b).AsByte(),
            0xF8 => Sse2.Subtract(a, b),
            0xF9 => Sse2.Subtract(a.AsUInt16(), b.AsUInt16()).AsByte(),
            0xFA => Sse2.Subtract(a.AsUInt32(), b.AsUInt32()).AsByte(),
            0xFB => Sse2.Subtract(a.AsUInt64(), b.AsUInt64()).AsByte(),
            0xFC => Sse2.Add(a, b),
            0xFD => Sse2.Add(a.AsUInt16(), b.AsUInt16()).AsByte(),
            0xFE => Sse2.Add(a.AsUInt32(), b.AsUInt32()).AsByte(),
            _ => throw Unknown(ref i),
        };

        private Vector128<byte> ShiftByNumber(ref Instruction i, int code, Vector128<byte> value)
        {
            // The middle bits that say which shift it is were read as the number of the target
            Vector128<ulong> count = Vector128.CreateScalar((ulong)i.Immediate);
            return ((code & 3) << 3 | i.Target & 7) switch
            {
                1 << 3 | 2 => Sse2.ShiftRightLogical(value.AsUInt16(), count.AsUInt16()).AsByte(),
                1 << 3 | 4 => Sse2.ShiftRightArithmetic(value.AsInt16(), count.AsInt16()).AsByte(),
                1 << 3 | 6 => Sse2.ShiftLeftLogical(value.AsUInt16(), count.AsUInt16()).AsByte(),
                2 << 3 | 2 => Sse2.ShiftRightLogical(value.AsUInt32(), count.AsUInt32()).AsByte(),
                2 << 3 | 4 => Sse2.ShiftRightArithmetic(value.AsInt32(), count.AsInt32()).AsByte(),
                2 << 3 | 6 => Sse2.ShiftLeftLogical(value.AsUInt32(), count.AsUInt32()).AsByte(),
                3 << 3 | 2 => Sse2.ShiftRightLogical(value.AsUInt64(), count).AsByte(),
                3 << 3 | 6 => Sse2.ShiftLeftLogical(value.AsUInt64(), count).AsByte(),
                3 << 3 | 3 => MoveBytes(value, (int)i.Immediate),
                3 << 3 | 7 => MoveBytes(value, -(int)i.Immediate),
                _ => throw Unknown(ref i),
            };
        }

        /// <summary>Moves the bytes down, or up when the distance is negative, with zeros behind them.</summary>
        private static Vector128<byte> MoveBytes(Vector128<byte> value, int distance)
        {
            Span<byte> from = stackalloc byte[16], to = stackalloc byte[16];
            value.CopyTo(from);
            to.Clear();
            for (int n = 0; n < 16; n++)
            {
                int place = n + distance;
                to[n] = place is >= 0 and < 16 ? from[place] : (byte)0;
            }

            return Vector128.Create<byte>(to);
        }

        private static Vector128<float> ShuffleSingles(Vector128<float> a, int order) => ShuffleSingles(a, a, order);

        private static Vector128<float> ShuffleSingles(Vector128<float> a, Vector128<float> b, int order)
        {
            // As whole numbers, so that nothing happens to a value that is not a number
            Vector128<uint> from = a.AsUInt32(), other = b.AsUInt32();
            return Vector128.Create(
                from.GetElement(order & 3), from.GetElement(order >> 2 & 3),
                other.GetElement(order >> 4 & 3), other.GetElement(order >> 6 & 3)).AsSingle();
        }

        private static Vector128<ushort> ShuffleWords(Vector128<ushort> value, int order, int first)
        {
            Vector128<ushort> result = value;
            for (int n = 0; n < 4; n++)
            {
                result = result.WithElement(first + n, value.GetElement(first + (order >> n * 2 & 3)));
            }

            return result;
        }

        private static Vector128<float> CompareSingles(Vector128<float> a, Vector128<float> b, int how) => (how & 7) switch
        {
            0 => Sse.CompareEqual(a, b),
            1 => Sse.CompareLessThan(a, b),
            2 => Sse.CompareLessThanOrEqual(a, b),
            3 => Sse.CompareUnordered(a, b),
            4 => Sse.CompareNotEqual(a, b),
            5 => Sse.CompareNotLessThan(a, b),
            6 => Sse.CompareNotLessThanOrEqual(a, b),
            _ => Sse.CompareOrdered(a, b),
        };

        private static Vector128<double> CompareDoubles(Vector128<double> a, Vector128<double> b, int how) => (how & 7) switch
        {
            0 => Sse2.CompareEqual(a, b),
            1 => Sse2.CompareLessThan(a, b),
            2 => Sse2.CompareLessThanOrEqual(a, b),
            3 => Sse2.CompareUnordered(a, b),
            4 => Sse2.CompareNotEqual(a, b),
            5 => Sse2.CompareNotLessThan(a, b),
            6 => Sse2.CompareNotLessThanOrEqual(a, b),
            _ => Sse2.CompareOrdered(a, b),
        };

        private void Compare(double a, double b)
            => SetFlags(double.IsNaN(a) || double.IsNaN(b) ? ZeroFlag | ParityFlag | CarryFlag
                : a < b ? CarryFlag
                : a == b ? ZeroFlag : 0);

        /// <summary>Makes a whole number like a processor does: a value that does not fit gives the lowest number there is.</summary>
        private ulong ToInteger(double value, int size, bool isRounded)
        {
            value = isRounded ? Round(value, (int)(control >> 13 & 3)) : Math.Truncate(value);
            if (size == 8)
            {
                return value is >= -9223372036854775808.0 and < 9223372036854775808.0 ? (ulong)(long)value : 1ul << 63;
            }

            return value is >= -2147483648.0 and <= 2147483647.0 ? (uint)(int)value : 1ul << 31;
        }

        private static double Round(double value, int how) => how switch
        {
            0 => Math.Round(value, MidpointRounding.ToEven),
            1 => Math.Floor(value),
            2 => Math.Ceiling(value),
            _ => Math.Truncate(value),
        };

        private void MoveSseState(ref Instruction i)
        {
            ulong address = AddressOf(ref i);
            switch (i.Op)
            {
                case Op.LoadControl:
                    control = memory.Read<uint>(address);
                    break;
                case Op.SaveControl:
                    memory.Write(address, control);
                    break;
                case Op.SaveAll:
                    memory.Fill(address, 0, 512);
                    memory.Write(address, floatControl);
                    memory.Write(address + 24, control);
                    for (int n = 0; n < 16; n++)
                    {
                        memory.Write(address + 160 + (ulong)n * 16, vectors[n]);
                    }

                    break;
                default:
                    floatControl = memory.Read<ushort>(address);
                    control = memory.Read<uint>(address + 24);
                    for (int n = 0; n < 16; n++)
                    {
                        vectors[n] = memory.Read<Vector128<byte>>(address + 160 + (ulong)n * 16);
                    }

                    break;
            }
        }

        private static ProgramFault Unknown(ref Instruction i)
            => new ProgramFault($"It uses an instruction that sanCore does not know ({(i.Op == Op.Sse ? "SSE" : "float")} {i.Code:x})");
    }
}
