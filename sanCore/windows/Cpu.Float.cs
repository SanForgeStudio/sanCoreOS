/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System;
using System.Numerics;

namespace sanCore.windows
{
    /// <summary>
    /// The old floating point instructions (x87), which programs of 32 bits use a lot. They count
    /// with 53 bits of precision here, like Windows sets them to, and not with the 64 they can have.
    /// </summary>
    public sealed partial class Cpu
    {
        private const ushort StartFloatControl = 0x27F;
        private const int LessBit = 0x100, UnorderedBits = 0x4500, EqualBit = 0x4000, SignBitOfStatus = 0x200;

        private readonly double[] floats = new double[8];

        // A whole number of 64 bits passes through a register without a change, although a double cannot hold it
        private readonly long[] wholes = new long[8];
        private readonly bool[] isWhole = new bool[8];
        private readonly bool[] isUsed = new bool[8];
        private int top;
        private int floatStatus;
        private ushort floatControl = StartFloatControl;

        /// <summary>Puts a value on the stack, which is where functions of 32 bits return decimals.</summary>
        public void PushFloat(double value)
        {
            top = top - 1 & 7;
            floats[top] = value;
            isWhole[top] = false;
            isUsed[top] = true;
        }

        public double PopFloat()
        {
            double value = floats[top];
            isUsed[top] = false;
            top = top + 1 & 7;
            return value;
        }

        public void ResetFloats()
        {
            Array.Clear(isUsed);
            (top, floatStatus, floatControl) = (0, 0, StartFloatControl);
        }

        private double GetFloat(int place) => floats[top + place & 7];

        private void SetFloat(int place, double value)
        {
            int register = top + place & 7;
            floats[register] = value;
            isWhole[register] = false;
            isUsed[register] = true;
        }

        private void RunFloat(ref Instruction i)
        {
            int group = i.Code >> 8, modRm = i.Code & 0xFF, field = modRm >> 3 & 7, register = modRm & 7;
            if (i.TargetKind == OperandKind.Memory)
            {
                RunFloatMemory(ref i, group, field);
                return;
            }

            switch (group)
            {
                case 0:
                    CalculateFloat(field, 0, GetFloat(0), GetFloat(register));
                    break;
                case 1:
                    RunFloatSpecial(ref i, field, register);
                    break;
                case 2 or 3 when field < 4:
                    if (Is((field == 3 ? 10 : field * 2 + 2) + group - 2))
                    {
                        CopyFloat(register, 0);
                    }

                    break;
                case 2 when modRm == 0xE9:
                    CompareFloats(GetFloat(0), GetFloat(1));
                    PopFloat();
                    PopFloat();
                    break;
                case 3 when modRm == 0xE2:
                    floatStatus = 0;
                    break;
                case 3 when modRm == 0xE3:
                    ResetFloats();
                    floatControl = 0x37F;
                    break;
                case 3 or 7 when field is 5 or 6:
                    Compare(GetFloat(0), GetFloat(register));
                    if (group == 7)
                    {
                        PopFloat();
                    }

                    break;
                case 4 or 6 when field is not (2 or 3):
                    // Here the result goes to the other register, and the two subtractions and divisions trade places
                    CalculateFloat(field >= 4 ? field ^ 1 : field, register, GetFloat(0), GetFloat(register), true);
                    if (group == 6)
                    {
                        PopFloat();
                    }

                    break;
                case 6 when modRm == 0xD9:
                    CompareFloats(GetFloat(0), GetFloat(1));
                    PopFloat();
                    PopFloat();
                    break;
                case 5 when field == 0:
                    isUsed[top + register & 7] = false;
                    break;
                case 5 when field is 2 or 3:
                    CopyFloat(0, register);
                    if (field == 3)
                    {
                        PopFloat();
                    }

                    break;
                case 5 when field is 4 or 5:
                    CompareFloats(GetFloat(0), GetFloat(register));
                    if (field == 5)
                    {
                        PopFloat();
                    }

                    break;
                case 7 when modRm == 0xE0:
                    WriteRegister(Rax, 2, (ulong)FloatStatus);
                    break;
                default:
                    throw Unknown(ref i);
            }
        }

        private int FloatStatus => floatStatus & 0x4700 | top << 11;

        private void CopyFloat(int from, int to)
        {
            int source = top + from & 7, target = top + to & 7;
            floats[target] = floats[source];
            wholes[target] = wholes[source];
            isWhole[target] = isWhole[source];
            isUsed[target] = true;
        }

        private void RunFloatMemory(ref Instruction i, int group, int field)
        {
            ulong address = AddressOf(ref i);
            if ((group & 1) == 0)
            {
                double value = group switch
                {
                    0 => memory.Read<float>(address),
                    2 => memory.Read<int>(address),
                    4 => memory.Read<double>(address),
                    _ => memory.Read<short>(address),
                };
                CalculateFloat(field, 0, GetFloat(0), value);
                return;
            }

            switch (group << 3 | field)
            {
                case 1 << 3 | 0:
                    PushFloat(memory.Read<float>(address));
                    break;
                case 1 << 3 | 2 or 1 << 3 | 3:
                    memory.Write(address, (float)GetFloat(0));
                    break;
                case 5 << 3 | 0:
                    PushFloat(memory.Read<double>(address));
                    break;
                case 5 << 3 | 2 or 5 << 3 | 3:
                    memory.Write(address, GetFloat(0));
                    break;
                case 3 << 3 | 0:
                    PushFloat(memory.Read<int>(address));
                    break;
                case 7 << 3 | 0:
                    PushFloat(memory.Read<short>(address));
                    break;
                case 7 << 3 | 5:
                    long whole = memory.Read<long>(address);
                    PushFloat(whole);
                    wholes[top] = whole;
                    isWhole[top] = true;
                    break;
                case 3 << 3 | 1 or 3 << 3 | 2 or 3 << 3 | 3:
                    memory.Write(address, (uint)ToFloatInteger(4, field == 1));
                    break;
                case 7 << 3 | 1 or 7 << 3 | 2 or 7 << 3 | 3:
                    memory.Write(address, (ushort)ToFloatInteger(2, field == 1));
                    break;
                case 5 << 3 | 1:
                    memory.Write(address, ToFloatInteger(8, true));
                    break;
                case 7 << 3 | 7:
                    memory.Write(address, isWhole[top] ? (ulong)wholes[top] : ToFloatInteger(8, false));
                    break;
                case 3 << 3 | 5:
                    PushFloat(ReadExtended(address));
                    break;
                case 3 << 3 | 7:
                    WriteExtended(address, GetFloat(0));
                    break;
                case 1 << 3 | 5:
                    floatControl = memory.Read<ushort>(address);
                    break;
                case 1 << 3 | 7:
                    memory.Write(address, floatControl);
                    break;
                case 5 << 3 | 7:
                    memory.Write(address, (ushort)FloatStatus);
                    break;
                case 1 << 3 | 4:
                    floatControl = memory.Read<ushort>(address);
                    floatStatus = memory.Read<ushort>(address + 4);
                    top = floatStatus >> 11 & 7;
                    break;
                case 1 << 3 | 6:
                    memory.Fill(address, 0, 28);
                    memory.Write(address, 0xFFFF0000 | floatControl);
                    memory.Write(address + 4, 0xFFFF0000 | (uint)FloatStatus);
                    memory.Write(address + 8, 0xFFFFFFFF);
                    break;
                default:
                    throw Unknown(ref i);
            }

            if (field == 3 || field == 1 && group != 1 || field == 7 && group is (3 or 7))
            {
                PopFloat();
            }
        }

        private ulong ToFloatInteger(int size, bool isTruncated)
        {
            double value = Round(GetFloat(0), isTruncated ? 3 : floatControl >> 10 & 3);
            double limit = size switch { 8 => 9223372036854775808.0, 4 => 2147483648.0, _ => 32768.0 };
            return value >= -limit && value < limit ? (ulong)(long)value : SignBit(size);
        }

        /// <summary>The eight things that every kind of operand can be used for. Two of them only compare.</summary>
        private void CalculateFloat(int field, int target, double a, double b, bool isOther = false)
        {
            switch (field)
            {
                case 0:
                    SetFloat(target, a + b);
                    break;
                case 1:
                    SetFloat(target, a * b);
                    break;
                case 2 or 3:
                    CompareFloats(a, b);
                    if (field == 3)
                    {
                        PopFloat();
                    }

                    break;
                case 4:
                    SetFloat(target, isOther ? b - a : a - b);
                    break;
                case 5:
                    SetFloat(target, isOther ? a - b : b - a);
                    break;
                case 6:
                    SetFloat(target, isOther ? b / a : a / b);
                    break;
                default:
                    SetFloat(target, isOther ? a / b : b / a);
                    break;
            }
        }

        private void CompareFloats(double a, double b)
            => floatStatus = double.IsNaN(a) || double.IsNaN(b) ? UnorderedBits : a < b ? LessBit : a == b ? EqualBit : 0;

        private void RunFloatSpecial(ref Instruction i, int field, int register)
        {
            double value = GetFloat(0);
            switch (field << 3 | register)
            {
                case < 1 << 3:
                {
                    int source = top + register & 7;
                    (double copied, long whole, bool wasWhole) = (floats[source], wholes[source], isWhole[source]);
                    PushFloat(copied);
                    (wholes[top], isWhole[top]) = (whole, wasWhole);
                    break;
                }
                case < 2 << 3:
                {
                    int other = top + register & 7;
                    (floats[top], floats[other]) = (floats[other], floats[top]);
                    (wholes[top], wholes[other]) = (wholes[other], wholes[top]);
                    (isWhole[top], isWhole[other]) = (isWhole[other], isWhole[top]);
                    break;
                }
                case 2 << 3:
                    break;
                case 4 << 3 | 0:
                    SetFloat(0, -value);
                    break;
                case 4 << 3 | 1:
                    SetFloat(0, Math.Abs(value));
                    break;
                case 4 << 3 | 4:
                    CompareFloats(value, 0);
                    break;
                case 4 << 3 | 5:
                    Examine(value);
                    break;
                case 5 << 3 | 0:
                    PushFloat(1);
                    break;
                case 5 << 3 | 1:
                    PushFloat(Math.Log2(10));
                    break;
                case 5 << 3 | 2:
                    PushFloat(1 / Math.Log(2));
                    break;
                case 5 << 3 | 3:
                    PushFloat(Math.PI);
                    break;
                case 5 << 3 | 4:
                    PushFloat(Math.Log10(2));
                    break;
                case 5 << 3 | 5:
                    PushFloat(Math.Log(2));
                    break;
                case 5 << 3 | 6:
                    PushFloat(0);
                    break;
                case 6 << 3 | 0:
                    SetFloat(0, Math.Pow(2, value) - 1);
                    break;
                case 6 << 3 | 1:
                    PopFloat();
                    SetFloat(0, GetFloat(0) * Math.Log2(value));
                    break;
                case 6 << 3 | 2:
                    SetFloat(0, Math.Tan(value));
                    PushFloat(1);
                    floatStatus &= ~0x400;
                    break;
                case 6 << 3 | 3:
                    PopFloat();
                    SetFloat(0, Math.Atan2(GetFloat(0), value));
                    break;
                case 6 << 3 | 4:
                {
                    double exponent = value == 0 ? double.NegativeInfinity : Math.ILogB(value);
                    SetFloat(0, exponent);
                    PushFloat(value == 0 ? value : Math.ScaleB(value, -(int)exponent));
                    break;
                }
                case 6 << 3 | 5:
                    TakeRest(Math.IEEERemainder(value, GetFloat(1)), value, true);
                    break;
                case 6 << 3 | 6:
                    top = top - 1 & 7;
                    break;
                case 6 << 3 | 7:
                    top = top + 1 & 7;
                    break;
                case 7 << 3 | 0:
                    TakeRest(value % GetFloat(1), value, false);
                    break;
                case 7 << 3 | 1:
                    PopFloat();
                    SetFloat(0, GetFloat(0) * Math.Log2(value + 1));
                    break;
                case 7 << 3 | 2:
                    SetFloat(0, Math.Sqrt(value));
                    break;
                case 7 << 3 | 3:
                    SetFloat(0, Math.Sin(value));
                    PushFloat(Math.Cos(value));
                    floatStatus &= ~0x400;
                    break;
                case 7 << 3 | 4:
                    SetFloat(0, Round(value, floatControl >> 10 & 3));
                    break;
                case 7 << 3 | 5:
                    SetFloat(0, Math.ScaleB(value, (int)Math.Clamp(Math.Truncate(GetFloat(1)), -5000, 5000)));
                    break;
                case 7 << 3 | 6:
                    SetFloat(0, Math.Sin(value));
                    floatStatus &= ~0x400;
                    break;
                case 7 << 3 | 7:
                    SetFloat(0, Math.Cos(value));
                    floatStatus &= ~0x400;
                    break;
                default:
                    throw Unknown(ref i);
            }
        }

        /// <summary>The rest of a division, with the lowest bits of the quotient in the status.</summary>
        private void TakeRest(double rest, double value, bool isNearest)
        {
            double divisor = GetFloat(1);
            double quotient = Math.Abs((value - rest) / divisor) % 8;
            int bits = double.IsNaN(quotient) ? 0 : (int)Math.Round(quotient) & 7;
            floatStatus = (bits & 1) << 9 | (bits & 2) << 13 | (bits & 4) << 6;
            SetFloat(0, rest);
        }

        private void Examine(double value)
        {
            int kind = !isUsed[top] ? 0x4100
                : double.IsNaN(value) ? 0x100
                : double.IsInfinity(value) ? 0x500
                : value == 0 ? EqualBit
                : 0x400;
            floatStatus = kind | (double.IsNegative(value) ? SignBitOfStatus : 0);
        }

        /// <summary>Numbers of 80 bits have more digits than a double, so the last ones are rounded away.</summary>
        private double ReadExtended(ulong address)
        {
            ulong digits = memory.Read<ulong>(address);
            int rest = memory.Read<ushort>(address + 8);
            bool isNegative = (rest & 0x8000) != 0;
            int exponent = rest & 0x7FFF;
            double value;
            if (digits == 0)
            {
                value = 0;
            }
            else if (exponent == 0x7FFF)
            {
                value = digits << 1 == 0 ? double.PositiveInfinity : double.NaN;
            }
            else
            {
                value = Math.ScaleB((double)digits, exponent - 16383 - 63);
            }

            return isNegative ? -value : value;
        }

        private void WriteExtended(ulong address, double value)
        {
            ulong bits = BitConverter.DoubleToUInt64Bits(value), digits = bits & 0xFFFFFFFFFFFFF;
            int exponent = (int)(bits >> 52) & 0x7FF, sign = (int)(bits >> 48) & 0x8000;
            if (exponent == 0x7FF)
            {
                digits = digits << 11 | 1ul << 63;
                exponent = 0x7FFF;
            }
            else if (exponent != 0)
            {
                digits = digits << 11 | 1ul << 63;
                exponent += 16383 - 1023;
            }
            else if (digits != 0)
            {
                int shift = BitOperations.LeadingZeroCount(digits);
                digits <<= shift;
                exponent = 16383 - 1023 + 12 - shift;
            }

            memory.Write(address, digits);
            memory.Write(address + 8, (ushort)(sign | exponent));
        }
    }
}
