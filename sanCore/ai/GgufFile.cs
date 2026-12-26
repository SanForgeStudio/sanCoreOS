/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace sanCore.ai
{
    /// <summary>Many short texts in one array, because hundreds of thousands of separate strings would slow the memory cleanup down.</summary>
    public sealed class TextTable
    {
        private byte[] bytes = new byte[1024];
        private readonly int[] starts;

        public TextTable(int capacity)
        {
            starts = new int[capacity + 1];
        }

        public int Capacity => starts.Length - 1;

        public int Count { get; private set; }

        public ReadOnlySpan<byte> this[int index] => bytes.AsSpan(starts[index], starts[index + 1] - starts[index]);

        /// <summary>Makes room for one more text, to be filled in by the caller.</summary>
        public Span<byte> Add(int length)
        {
            int start = starts[Count];
            if (start + length > bytes.Length)
            {
                Array.Resize(ref bytes, Math.Max(bytes.Length * 2, start + length));
            }

            starts[++Count] = start + length;
            return bytes.AsSpan(start, length);
        }
    }

    public sealed class TensorInfo
    {
        public string Name;
        public TensorType Type;
        public int Columns;
        public int Rows;
        public long Offset;
    }

    /// <summary>
    /// The first part of a GGUF model file: its settings, its word list and where
    /// each matrix is. The file may come from anywhere, so every length is checked.
    /// </summary>
    public sealed class GgufFile
    {
        private const uint Magic = 0x46554747; // "GGUF"
        private const int MaxTextLength = 1 << 20;
        private const int MaxArrayLength = 1 << 20;
        private const int MaxTensors = 4096;
        private const int StepSize = 2000;

        private readonly Stream file;
        private readonly byte[] buffer = new byte[64 * 1024];
        private int position;
        private int filled;
        private long bufferStart;

        private readonly Dictionary<string, double> numbers = new Dictionary<string, double>();
        private readonly Dictionary<string, string> texts = new Dictionary<string, string>();
        private readonly Dictionary<string, TextTable> tables = new Dictionary<string, TextTable>();
        private readonly Dictionary<string, int[]> lists = new Dictionary<string, int[]>();

        private enum ValueType : uint
        {
            UInt8,
            Int8,
            UInt16,
            Int16,
            UInt32,
            Int32,
            Float32,
            Bool,
            Text,
            Array,
            UInt64,
            Int64,
            Float64,
        }

        public GgufFile(Stream file)
        {
            this.file = file;
        }

        public Dictionary<string, TensorInfo> Tensors { get; } = new Dictionary<string, TensorInfo>();

        public double Number(string name, double missing = double.NaN)
        {
            if (numbers.TryGetValue(name, out double value))
            {
                return value;
            }

            return double.IsNaN(missing) ? throw new InvalidDataException("The model file does not say " + name) : missing;
        }

        public string Text(string name) => texts.GetValueOrDefault(name, "");

        public TextTable Table(string name)
            => tables.TryGetValue(name, out TextTable table) ? table : throw new InvalidDataException("The model file has no " + name);

        public int[] List(string name) => lists.GetValueOrDefault(name);

        /// <summary>Reads the start of the file, with a pause at every yield.</summary>
        public IEnumerator<bool> Read()
        {
            if (ReadUInt32() != Magic)
            {
                throw new InvalidDataException("This is not a GGUF model");
            }

            uint version = ReadUInt32();
            if (version is < 2 or > 3)
            {
                throw new InvalidDataException("This GGUF version is not supported");
            }

            int tensorCount = ReadCount(MaxTensors);
            int settingCount = ReadCount(MaxArrayLength);
            for (int i = 0; i < settingCount; i++)
            {
                string name = ReadText();
                ValueType type = (ValueType)ReadUInt32();
                if (type == ValueType.Array)
                {
                    using IEnumerator<bool> steps = ReadArray(name);
                    while (steps.MoveNext())
                    {
                        yield return true;
                    }
                }
                else if (type == ValueType.Text)
                {
                    texts[name] = ReadText();
                }
                else
                {
                    numbers[name] = ReadNumber(type);
                }
            }

            for (int i = 0; i < tensorCount; i++)
            {
                TensorInfo tensor = new TensorInfo { Name = ReadText() };
                uint dimensions = ReadUInt32();
                if (dimensions is < 1 or > 4)
                {
                    throw Damaged();
                }

                tensor.Columns = ReadCount(int.MaxValue);
                tensor.Rows = 1;
                for (int d = 1; d < dimensions; d++)
                {
                    tensor.Rows = checked(tensor.Rows * ReadCount(int.MaxValue));
                }

                tensor.Type = (TensorType)ReadUInt32();
                tensor.Offset = ReadInt64();
                Tensors[tensor.Name] = tensor;
            }

            long alignment = (long)Number("general.alignment", 32);
            if (alignment is < 1 or > 1 << 20)
            {
                throw Damaged();
            }

            long dataStart = (bufferStart + position + alignment - 1) / alignment * alignment;
            foreach (TensorInfo tensor in Tensors.Values)
            {
                tensor.Offset += dataStart;
                long size = TensorMath.SizeOf(tensor.Type, tensor.Columns) * tensor.Rows;
                if (tensor.Offset < dataStart || size < 0 || tensor.Offset + size > file.Length)
                {
                    throw new InvalidDataException("The model file is not complete. Copy it again.");
                }
            }
        }

        private IEnumerator<bool> ReadArray(string name)
        {
            ValueType type = (ValueType)ReadUInt32();
            int count = ReadCount(MaxArrayLength);
            if (type == ValueType.Text)
            {
                TextTable table = new TextTable(count);
                for (int i = 0; i < count; i++)
                {
                    ReadBytes(table.Add(ReadCount(MaxTextLength)));
                    if (i % StepSize == 0)
                    {
                        yield return true;
                    }
                }

                tables[name] = table;
                yield break;
            }

            int[] list = new int[count];
            for (int i = 0; i < count; i++)
            {
                list[i] = (int)ReadNumber(type);
                if (i % StepSize == 0)
                {
                    yield return true;
                }
            }

            lists[name] = list;
        }

        private double ReadNumber(ValueType type)
        {
            return type switch
            {
                ValueType.UInt8 or ValueType.Bool => ReadByte(),
                ValueType.Int8 => (sbyte)ReadByte(),
                ValueType.UInt16 => (ushort)ReadShort(),
                ValueType.Int16 => ReadShort(),
                ValueType.UInt32 => ReadUInt32(),
                ValueType.Int32 => (int)ReadUInt32(),
                ValueType.Float32 => BitConverter.Int32BitsToSingle((int)ReadUInt32()),
                ValueType.UInt64 => (ulong)ReadInt64(),
                ValueType.Int64 => ReadInt64(),
                ValueType.Float64 => BitConverter.Int64BitsToDouble(ReadInt64()),
                _ => throw Damaged(),
            };
        }

        private int ReadCount(int largest)
        {
            long count = ReadInt64();
            return count >= 0 && count <= largest ? (int)count : throw Damaged();
        }

        private string ReadText()
        {
            byte[] bytes = new byte[ReadCount(MaxTextLength)];
            ReadBytes(bytes);
            return Encoding.UTF8.GetString(bytes);
        }

        private byte ReadByte()
        {
            if (position == filled)
            {
                bufferStart += filled;
                position = 0;
                filled = file.Read(buffer, 0, buffer.Length);
                if (filled == 0)
                {
                    throw Damaged();
                }
            }

            return buffer[position++];
        }

        private void ReadBytes(Span<byte> bytes)
        {
            for (int i = 0; i < bytes.Length; i++)
            {
                bytes[i] = ReadByte();
            }
        }

        private short ReadShort() => (short)(ReadByte() | ReadByte() << 8);

        private uint ReadUInt32() => (ushort)ReadShort() | (uint)(ushort)ReadShort() << 16;

        private long ReadInt64() => ReadUInt32() | (long)ReadUInt32() << 32;

        private static InvalidDataException Damaged() => new InvalidDataException("The model file is damaged");
    }
}
