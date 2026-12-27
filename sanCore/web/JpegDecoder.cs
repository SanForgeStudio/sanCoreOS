/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System;
using System.IO;

namespace sanCore.web
{
    /// <summary>Reads JPEG pictures, both the kind that is stored from top to bottom and the "progressive" kind.</summary>
    public sealed class JpegDecoder
    {
        private const int BlockSize = 8;
        private const int BlockValues = 64;

        private static readonly byte[] zigZag =
        {
            0, 1, 8, 16, 9, 2, 3, 10, 17, 24, 32, 25, 18, 11, 4, 5, 12, 19, 26, 33, 40, 48, 41, 34, 27, 20, 13, 6, 7, 14, 21, 28,
            35, 42, 49, 56, 57, 50, 43, 36, 29, 22, 15, 23, 30, 37, 44, 51, 58, 59, 52, 45, 38, 31, 39, 46, 53, 60, 61, 54, 47, 55, 62, 63,
        };

        private static readonly float[] cosines = MakeCosines();

        /// <summary>Codes of up to 16 bits, each for one value.</summary>
        private sealed class CodeTable
        {
            private readonly int[] firstCode = new int[17];
            private readonly int[] firstIndex = new int[17];
            private readonly int[] counts = new int[17];
            private readonly byte[] values;

            public CodeTable(ReadOnlySpan<byte> lengths, byte[] values)
            {
                this.values = values;
                int code = 0;
                int index = 0;
                for (int length = 1; length <= 16; length++)
                {
                    counts[length] = lengths[length - 1];
                    firstCode[length] = code;
                    firstIndex[length] = index;
                    code = (code + counts[length]) << 1;
                    index += counts[length];
                }
            }

            public int Read(JpegDecoder from)
            {
                int code = 0;
                for (int length = 1; length <= 16; length++)
                {
                    code = code << 1 | from.ReadBit();
                    int offset = code - firstCode[length];
                    if (offset >= 0 && offset < counts[length])
                    {
                        return values[firstIndex[length] + offset];
                    }
                }

                throw new InvalidDataException("The picture is damaged");
            }
        }

        /// <summary>Brightness, or one of the two colors.</summary>
        private sealed class Component
        {
            public int Id;
            public int AcrossFactor;
            public int DownFactor;
            public int QuantTable;
            public CodeTable Dc;
            public CodeTable Ac;
            public int LastDc;
            public int BlocksAcross; // with the padding to whole units
            public int BlocksDown;
            public int RealBlocksAcross;
            public int RealBlocksDown;
            public short[] Values;
            public byte[] Samples;
        }

        private readonly byte[] data;
        private readonly int mostPixels;
        private readonly int[][] quantTables = new int[4][];
        private readonly CodeTable[] dcTables = new CodeTable[4];
        private readonly CodeTable[] acTables = new CodeTable[4];
        private Component[] components;
        private bool isProgressive;
        private int unitsAcross;
        private int unitsDown;
        private int mostAcross = 1;
        private int mostDown = 1;
        private int restartEvery;
        private int adobeTransform = -1;

        private int place;
        private int bits;
        private int bitCount;

        // The scan that is being read
        private Component[] scan;
        private int firstValue;
        private int lastValue;
        private int highBit;
        private int lowBit;
        private int emptyBlocks;

        public JpegDecoder(byte[] data, int mostPixels)
        {
            this.data = data;
            this.mostPixels = mostPixels;
        }

        public int Width { get; private set; }
        public int Height { get; private set; }

        public int[] Decode()
        {
            place = 2;
            while (true)
            {
                int marker = NextMarker();
                if (marker is 0xD9 or -1)
                {
                    break;
                }

                if (marker is >= 0xD0 and <= 0xD7 or 0x01)
                {
                    continue; // these have no contents
                }

                int length = Number16(place);
                int end = place + length;
                if (length < 2 || end > data.Length)
                {
                    break; // cut off: show what there is
                }

                place += 2;
                switch (marker)
                {
                    case 0xC0 or 0xC1 or 0xC2:
                        isProgressive = marker == 0xC2;
                        ReadFrame();
                        break;
                    case 0xC4:
                        ReadCodeTables(end);
                        break;
                    case 0xDB:
                        ReadQuantTables(end);
                        break;
                    case 0xDD:
                        restartEvery = Number16(place);
                        break;
                    case 0xEE when length >= 14 && data[place] == 'A' && data[place + 1] == 'd':
                        adobeTransform = data[place + 11];
                        break;
                    case 0xDA:
                        ReadScanHeader();
                        ReadScan();
                        continue; // already at the next marker
                    case 0xC3 or (>= 0xC5 and <= 0xCF and not 0xC8 and not 0xCC):
                        throw new InvalidDataException("This kind of JPEG picture cannot be shown");
                }

                place = end;
            }

            if (components == null)
            {
                throw new InvalidDataException("The picture is damaged");
            }

            foreach (Component component in components)
            {
                MakeSamples(component);
            }

            return MakePixels();
        }

        private int NextMarker()
        {
            while (place + 1 < data.Length)
            {
                if (data[place] == 0xFF && data[place + 1] is not (0x00 or 0xFF))
                {
                    place += 2;
                    return data[place - 1];
                }

                place++;
            }

            return -1;
        }

        private void ReadFrame()
        {
            if (components != null || data[place] != 8)
            {
                throw new InvalidDataException("This kind of JPEG picture cannot be shown");
            }

            Height = Number16(place + 1);
            Width = Number16(place + 3);
            int count = data[place + 5];
            if ((long)Width * Height == 0 || (long)Width * Height > mostPixels || count is not (1 or 3 or 4))
            {
                throw new InvalidDataException("The picture is too large");
            }

            components = new Component[count];
            for (int i = 0; i < count; i++)
            {
                int at = place + 6 + i * 3;
                components[i] = new Component
                {
                    Id = data[at],
                    AcrossFactor = Math.Clamp(data[at + 1] >> 4, 1, 4),
                    DownFactor = Math.Clamp(data[at + 1] & 15, 1, 4),
                    QuantTable = data[at + 2] & 3,
                };
                mostAcross = Math.Max(mostAcross, components[i].AcrossFactor);
                mostDown = Math.Max(mostDown, components[i].DownFactor);
            }

            unitsAcross = RoundUp(Width, BlockSize * mostAcross);
            unitsDown = RoundUp(Height, BlockSize * mostDown);
            foreach (Component component in components)
            {
                component.BlocksAcross = unitsAcross * component.AcrossFactor;
                component.BlocksDown = unitsDown * component.DownFactor;
                component.RealBlocksAcross = RoundUp(RoundUp(Width * component.AcrossFactor, mostAcross), BlockSize);
                component.RealBlocksDown = RoundUp(RoundUp(Height * component.DownFactor, mostDown), BlockSize);
                component.Values = new short[component.BlocksAcross * component.BlocksDown * BlockValues];
            }
        }

        private void ReadCodeTables(int end)
        {
            while (place + 17 <= end)
            {
                int kind = data[place++];
                ReadOnlySpan<byte> lengths = data.AsSpan(place, 16);
                int count = 0;
                foreach (byte length in lengths)
                {
                    count += length;
                }

                place += 16;
                CodeTable table = new CodeTable(lengths, data.AsSpan(place, count).ToArray());
                place += count;
                (kind >> 4 == 0 ? dcTables : acTables)[kind & 3] = table;
            }
        }

        private void ReadQuantTables(int end)
        {
            while (place < end)
            {
                int kind = data[place++];
                bool isWide = kind >> 4 != 0;
                int[] table = new int[BlockValues];
                for (int i = 0; i < BlockValues; i++)
                {
                    table[zigZag[i]] = isWide ? Number16(place) : data[place];
                    place += isWide ? 2 : 1;
                }

                quantTables[kind & 3] = table;
            }
        }

        private void ReadScanHeader()
        {
            if (components == null)
            {
                throw new InvalidDataException("The picture is damaged");
            }

            int count = data[place++];
            scan = new Component[count];
            for (int i = 0; i < count; i++)
            {
                int id = data[place++];
                int tables = data[place++];
                Component component = Array.Find(components, c => c.Id == id) ?? throw new InvalidDataException("The picture is damaged");
                component.Dc = dcTables[tables >> 4 & 3];
                component.Ac = acTables[tables & 3];
                scan[i] = component;
            }

            firstValue = data[place];
            lastValue = Math.Min((int)data[place + 1], BlockValues - 1);
            highBit = data[place + 2] >> 4;
            lowBit = data[place + 2] & 15;
            place += 3;
            if (!isProgressive)
            {
                firstValue = 0;
                lastValue = BlockValues - 1;
                highBit = 0;
                lowBit = 0;
            }
        }

        private void ReadScan()
        {
            StartPart();
            bool isAlone = scan.Length == 1;
            int across = isAlone ? scan[0].RealBlocksAcross : unitsAcross;
            int down = isAlone ? scan[0].RealBlocksDown : unitsDown;
            int total = across * down;
            for (int unit = 0; unit < total; unit++)
            {
                if (restartEvery > 0 && unit > 0 && unit % restartEvery == 0)
                {
                    SkipToRestart();
                }

                if (isAlone)
                {
                    ReadBlock(scan[0], unit % across, unit / across);
                    continue;
                }

                foreach (Component component in scan)
                {
                    for (int y = 0; y < component.DownFactor; y++)
                    {
                        for (int x = 0; x < component.AcrossFactor; x++)
                        {
                            ReadBlock(component, unit % across * component.AcrossFactor + x, unit / across * component.DownFactor + y);
                        }
                    }
                }
            }

            bitCount = 0;
        }

        private void StartPart()
        {
            bitCount = 0;
            emptyBlocks = 0;
            foreach (Component component in scan)
            {
                component.LastDc = 0;
            }
        }

        private void SkipToRestart()
        {
            StartPart();
            int before = place;
            if (NextMarker() is not (>= 0xD0 and <= 0xD7))
            {
                place = before;
            }
        }

        private void ReadBlock(Component component, int x, int y)
        {
            Span<short> block = component.Values.AsSpan((y * component.BlocksAcross + x) * BlockValues, BlockValues);
            if (!isProgressive)
            {
                ReadWholeBlock(component, block);
            }
            else if (firstValue == 0)
            {
                if (highBit == 0)
                {
                    component.LastDc += ReadSigned(NeedTable(component.Dc).Read(this));
                    block[0] = (short)(component.LastDc << lowBit);
                }
                else if (ReadBit() == 1)
                {
                    block[0] |= (short)(1 << lowBit);
                }
            }
            else if (highBit == 0)
            {
                ReadFirstDetails(component, block);
            }
            else
            {
                ReadMoreDetails(component, block);
            }
        }

        private void ReadWholeBlock(Component component, Span<short> block)
        {
            component.LastDc += ReadSigned(NeedTable(component.Dc).Read(this));
            block[0] = (short)component.LastDc;
            CodeTable table = NeedTable(component.Ac);
            for (int i = 1; i < BlockValues; i++)
            {
                int code = table.Read(this);
                int size = code & 15;
                int zeros = code >> 4;
                if (size == 0 && zeros < 15)
                {
                    return;
                }

                i += zeros;
                if (size > 0 && i < BlockValues)
                {
                    block[zigZag[i]] = (short)ReadSigned(size);
                }
            }
        }

        private void ReadFirstDetails(Component component, Span<short> block)
        {
            if (emptyBlocks > 0)
            {
                emptyBlocks--;
                return;
            }

            CodeTable table = NeedTable(component.Ac);
            for (int i = firstValue; i <= lastValue; i++)
            {
                int code = table.Read(this);
                int size = code & 15;
                int zeros = code >> 4;
                if (size == 0 && zeros < 15)
                {
                    emptyBlocks = (1 << zeros) - 1 + ReadBits(zeros);
                    return;
                }

                i += zeros;
                if (size > 0 && i < BlockValues)
                {
                    block[zigZag[i]] = (short)(ReadSigned(size) << lowBit);
                }
            }
        }

        /// <summary>Adds one more bit to values that are already there, and new values of one bit in between.</summary>
        private void ReadMoreDetails(Component component, Span<short> block)
        {
            int i = firstValue;
            if (emptyBlocks == 0)
            {
                CodeTable table = NeedTable(component.Ac);
                while (i <= lastValue)
                {
                    int code = table.Read(this);
                    int zeros = code >> 4;
                    int added = 0;
                    if ((code & 15) != 0)
                    {
                        added = ReadBit() == 1 ? 1 << lowBit : -(1 << lowBit);
                    }
                    else if (zeros < 15)
                    {
                        emptyBlocks = (1 << zeros) + ReadBits(zeros);
                        break;
                    }

                    while (i <= lastValue)
                    {
                        ref short value = ref block[zigZag[i++]];
                        if (value != 0)
                        {
                            Refine(ref value);
                        }
                        else if (zeros-- == 0)
                        {
                            value = (short)added;
                            break;
                        }
                    }
                }
            }

            if (emptyBlocks > 0)
            {
                for (; i <= lastValue; i++)
                {
                    ref short value = ref block[zigZag[i]];
                    if (value != 0)
                    {
                        Refine(ref value);
                    }
                }

                emptyBlocks--;
            }
        }

        private void Refine(ref short value)
        {
            if (ReadBit() == 1 && (value & 1 << lowBit) == 0)
            {
                value += (short)(value > 0 ? 1 << lowBit : -(1 << lowBit));
            }
        }

        private static CodeTable NeedTable(CodeTable table) => table ?? throw new InvalidDataException("The picture is damaged");

        private int ReadBit()
        {
            if (bitCount == 0)
            {
                bits = 0; // past the end, a picture that is cut off goes on with zeros
                if (place < data.Length)
                {
                    bool isMarker = data[place] == 0xFF && place + 1 < data.Length && data[place + 1] != 0;
                    if (!isMarker)
                    {
                        bits = data[place];
                        place += bits == 0xFF ? 2 : 1;
                    }
                }

                bitCount = 8;
            }

            bitCount--;
            return bits >> bitCount & 1;
        }

        private int ReadBits(int count)
        {
            int value = 0;
            for (int i = 0; i < count; i++)
            {
                value = value << 1 | ReadBit();
            }

            return value;
        }

        private int ReadSigned(int size)
        {
            if (size == 0)
            {
                return 0;
            }

            int value = ReadBits(size);
            return value < 1 << (size - 1) ? value - (1 << size) + 1 : value;
        }

        private void MakeSamples(Component component)
        {
            int[] table = quantTables[component.QuantTable] ?? throw new InvalidDataException("The picture is damaged");
            int stride = component.BlocksAcross * BlockSize;
            component.Samples = new byte[stride * component.BlocksDown * BlockSize];
            float[] input = new float[BlockValues];
            float[] halfway = new float[BlockValues];
            for (int y = 0; y < component.BlocksDown; y++)
            {
                for (int x = 0; x < component.BlocksAcross; x++)
                {
                    ReadOnlySpan<short> block = component.Values.AsSpan((y * component.BlocksAcross + x) * BlockValues, BlockValues);
                    int corner = (y * stride + x) * BlockSize;
                    MakeBlock(block, table, input, halfway, component.Samples, corner, stride);
                }
            }

            component.Values = null;
        }

        /// <summary>The inverse cosine transform: first over the rows, then over the columns.</summary>
        private static void MakeBlock(ReadOnlySpan<short> block, int[] table, float[] input, float[] halfway, byte[] samples, int corner, int stride)
        {
            const float Middle = 128.5f; // rounds as well
            bool isFlat = true;
            for (int i = 0; i < BlockValues; i++)
            {
                input[i] = block[i] * table[i];
                isFlat &= i == 0 || block[i] == 0;
            }

            if (isFlat)
            {
                byte value = (byte)Math.Clamp(input[0] / BlockSize + Middle, 0, 255);
                for (int y = 0; y < BlockSize; y++)
                {
                    samples.AsSpan(corner + y * stride, BlockSize).Fill(value);
                }

                return;
            }

            for (int row = 0; row < BlockSize; row++)
            {
                for (int x = 0; x < BlockSize; x++)
                {
                    float sum = 0;
                    for (int i = 0; i < BlockSize; i++)
                    {
                        sum += input[row * BlockSize + i] * cosines[x * BlockSize + i];
                    }

                    halfway[row * BlockSize + x] = sum;
                }
            }

            for (int x = 0; x < BlockSize; x++)
            {
                for (int y = 0; y < BlockSize; y++)
                {
                    float sum = 0;
                    for (int i = 0; i < BlockSize; i++)
                    {
                        sum += halfway[i * BlockSize + x] * cosines[y * BlockSize + i];
                    }

                    samples[corner + y * stride + x] = (byte)Math.Clamp(sum + Middle, 0, 255);
                }
            }
        }

        private int[] MakePixels()
        {
            int[] pixels = new int[Width * Height];
            bool isGray = components.Length == 1;
            bool isPlain = adobeTransform == 0 && components.Length >= 3;
            for (int y = 0; y < Height; y++)
            {
                for (int x = 0; x < Width; x++)
                {
                    int first = Sample(components[0], x, y);
                    int pixel;
                    if (isGray)
                    {
                        pixel = first << 16 | first << 8 | first;
                    }
                    else
                    {
                        int second = Sample(components[1], x, y);
                        int third = Sample(components[2], x, y);
                        pixel = isPlain ? first << 16 | second << 8 | third : FromBrightnessAndColor(first, second - 128, third - 128);
                    }

                    if (components.Length == 4)
                    {
                        pixel = WithBlack(pixel, Sample(components[3], x, y));
                    }

                    pixels[y * Width + x] = unchecked((int)0xFF000000) | pixel;
                }
            }

            return pixels;
        }

        private int Sample(Component component, int x, int y)
        {
            int row = y * component.DownFactor / mostDown;
            int column = x * component.AcrossFactor / mostAcross;
            return component.Samples[row * component.BlocksAcross * BlockSize + column];
        }

        private static int FromBrightnessAndColor(int brightness, int blueness, int redness)
        {
            int red = Math.Clamp(brightness + (int)(1.402f * redness), 0, 255);
            int green = Math.Clamp(brightness - (int)(0.344136f * blueness + 0.714136f * redness), 0, 255);
            int blue = Math.Clamp(brightness + (int)(1.772f * blueness), 0, 255);
            return red << 16 | green << 8 | blue;
        }

        /// <summary>Pictures for print have a fourth color. Photoshop stores all four upside down, so 255 means no ink.</summary>
        private static int WithBlack(int pixel, int black)
        {
            int red = (pixel >> 16 & 0xFF) * black / 255;
            int green = (pixel >> 8 & 0xFF) * black / 255;
            int blue = (pixel & 0xFF) * black / 255;
            return red << 16 | green << 8 | blue;
        }

        private static float[] MakeCosines()
        {
            float[] table = new float[BlockValues];
            for (int x = 0; x < BlockSize; x++)
            {
                for (int i = 0; i < BlockSize; i++)
                {
                    double scale = i == 0 ? Math.Sqrt(0.125) : 0.5;
                    table[x * BlockSize + i] = (float)(scale * Math.Cos((2 * x + 1) * i * Math.PI / 16));
                }
            }

            return table;
        }

        private static int RoundUp(int value, int step) => (value + step - 1) / step;

        private int Number16(int at) => at + 1 < data.Length ? data[at] << 8 | data[at + 1] : 0;
    }
}
