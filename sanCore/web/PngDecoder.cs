/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System;
using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;

namespace sanCore.web
{
    /// <summary>
    /// Reads PNG pictures from the internet. It never unpacks more than the size in the
    /// file asks for, because running out of memory would stop the whole PC.
    /// </summary>
    public sealed class PngDecoder
    {
        private const int HeaderLength = 8;
        private const int ChunkExtra = 12; // length, name and checksum
        private const int Gray = 0;
        private const int Rgb = 2;
        private const int Palette = 3;
        private const int GrayAlpha = 4;
        private const int RgbAlpha = 6;

        // An interlaced picture is stored as seven smaller ones
        private static readonly (int X, int Y, int StepX, int StepY)[] passes =
        {
            (0, 0, 8, 8), (4, 0, 8, 8), (0, 4, 4, 8), (2, 0, 4, 4), (0, 2, 2, 4), (1, 0, 2, 2), (0, 1, 1, 2),
        };

        private readonly byte[] data;
        private readonly int depth;
        private readonly int kind;
        private readonly int channels;
        private readonly bool isInterlaced;
        private readonly int[] palette = new int[256];
        private int[] pixels;
        private int clearColor = -1; // the color that counts as see-through, in a picture without its own transparency

        public PngDecoder(byte[] data, int mostPixels)
        {
            this.data = data;
            const int SizePlace = 16;
            uint width = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(SizePlace));
            uint height = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(SizePlace + 4));
            if (width == 0 || height == 0 || (ulong)width * height > (ulong)mostPixels)
            {
                throw new InvalidDataException("The picture is too large");
            }

            Width = (int)width;
            Height = (int)height;
            depth = data[24];
            kind = data[25];
            isInterlaced = data[28] == 1;
            channels = kind switch
            {
                Gray or Palette => 1,
                GrayAlpha => 2,
                Rgb => 3,
                RgbAlpha => 4,
                _ => 0,
            };
            bool isKnown = channels > 0 && (depth == 8 || (depth == 16 && kind != Palette) || (depth is 1 or 2 or 4 && channels == 1));
            if (!isKnown)
            {
                throw new InvalidDataException("This kind of PNG picture cannot be shown");
            }
        }

        public int Width { get; }
        public int Height { get; }

        /// <summary>The pixels as alpha, red, green and blue.</summary>
        public int[] Decode()
        {
            using MemoryStream packed = CollectChunks();
            using ZLibStream unpacked = new ZLibStream(packed, CompressionMode.Decompress);
            pixels = new int[Width * Height];
            try
            {
                if (!isInterlaced)
                {
                    ReadPass(unpacked, (0, 0, 1, 1));
                    return pixels;
                }

                foreach ((int, int, int, int) pass in passes)
                {
                    ReadPass(unpacked, pass);
                }
            }
            catch (EndOfStreamException)
            {
                // Cut off: show what there is
            }

            return pixels;
        }

        private MemoryStream CollectChunks()
        {
            MemoryStream packed = new MemoryStream();
            int place = HeaderLength;
            while (place + ChunkExtra <= data.Length)
            {
                uint length = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(place));
                if (length > data.Length - place - ChunkExtra)
                {
                    length = (uint)(data.Length - place - ChunkExtra);
                }

                ReadOnlySpan<byte> name = data.AsSpan(place + 4, 4);
                ReadOnlySpan<byte> contents = data.AsSpan(place + 8, (int)length);
                if (name.SequenceEqual("IDAT"u8))
                {
                    packed.Write(contents);
                }
                else if (name.SequenceEqual("PLTE"u8))
                {
                    for (int i = 0; i < Math.Min(palette.Length, contents.Length / 3); i++)
                    {
                        palette[i] = Pack(255, contents[i * 3], contents[i * 3 + 1], contents[i * 3 + 2]);
                    }
                }
                else if (name.SequenceEqual("tRNS"u8))
                {
                    ReadTransparency(contents);
                }

                place += (int)length + ChunkExtra;
            }

            packed.Position = 0;
            return packed;
        }

        private void ReadTransparency(ReadOnlySpan<byte> contents)
        {
            if (kind == Palette)
            {
                for (int i = 0; i < Math.Min(palette.Length, contents.Length); i++)
                {
                    palette[i] = palette[i] & 0xFFFFFF | contents[i] << 24;
                }
            }
            else if (kind == Gray && contents.Length >= 2)
            {
                int gray = Shown(BinaryPrimitives.ReadUInt16BigEndian(contents));
                clearColor = Pack(255, gray, gray, gray) & 0xFFFFFF;
            }
            else if (kind == Rgb && contents.Length >= 6)
            {
                clearColor = Pack(
                    255,
                    Shown(BinaryPrimitives.ReadUInt16BigEndian(contents)),
                    Shown(BinaryPrimitives.ReadUInt16BigEndian(contents.Slice(2))),
                    Shown(BinaryPrimitives.ReadUInt16BigEndian(contents.Slice(4)))) & 0xFFFFFF;
            }
        }

        private void ReadPass(Stream source, (int X, int Y, int StepX, int StepY) pass)
        {
            int columns = (Width - pass.X + pass.StepX - 1) / pass.StepX;
            int rows = (Height - pass.Y + pass.StepY - 1) / pass.StepY;
            if (columns <= 0 || rows <= 0)
            {
                return;
            }

            int bytesBack = Math.Max(1, channels * depth / 8);
            int length = (int)(((long)columns * channels * depth + 7) / 8);
            byte[] line = new byte[length];
            byte[] above = new byte[length];
            for (int row = 0; row < rows; row++)
            {
                int filter = source.ReadByte();
                if (filter < 0)
                {
                    throw new EndOfStreamException();
                }

                source.ReadExactly(line);
                Unfilter(filter, line, above, bytesBack);
                int target = (pass.Y + row * pass.StepY) * Width + pass.X;
                for (int column = 0; column < columns; column++)
                {
                    pixels[target + column * pass.StepX] = PixelAt(line, column);
                }

                (line, above) = (above, line);
            }
        }

        /// <summary>Lines are stored as the difference with the pixels to the left and above.</summary>
        private static void Unfilter(int filter, byte[] line, byte[] above, int bytesBack)
        {
            for (int i = 0; i < line.Length; i++)
            {
                int left = i >= bytesBack ? line[i - bytesBack] : 0;
                int up = above[i];
                int corner = i >= bytesBack ? above[i - bytesBack] : 0;
                line[i] += (byte)(filter switch
                {
                    1 => left,
                    2 => up,
                    3 => (left + up) / 2,
                    4 => Nearest(left, up, corner),
                    _ => 0,
                });
            }
        }

        private static int Nearest(int left, int up, int corner)
        {
            int guess = left + up - corner;
            int fromLeft = Math.Abs(guess - left);
            int fromUp = Math.Abs(guess - up);
            int fromCorner = Math.Abs(guess - corner);
            if (fromLeft <= fromUp && fromLeft <= fromCorner)
            {
                return left;
            }

            return fromUp <= fromCorner ? up : corner;
        }

        private int PixelAt(byte[] line, int column)
        {
            if (depth < 8)
            {
                int bit = column * depth;
                int value = line[bit / 8] >> (8 - depth - bit % 8) & (1 << depth) - 1;
                int gray = Shown(value);
                return kind == Palette ? palette[value] : WithClear(Pack(255, gray, gray, gray));
            }

            // Of 16 bits, the first 8 are all that a screen shows
            int size = depth / 8;
            int at = column * channels * size;
            return kind switch
            {
                Palette => palette[line[at]],
                Gray => WithClear(Pack(255, line[at], line[at], line[at])),
                GrayAlpha => Pack(line[at + size], line[at], line[at], line[at]),
                Rgb => WithClear(Pack(255, line[at], line[at + size], line[at + 2 * size])),
                _ => Pack(line[at + 3 * size], line[at], line[at + size], line[at + 2 * size]),
            };
        }

        /// <summary>A stored value as 0 to 255.</summary>
        private int Shown(int value) => depth switch
        {
            16 => value >> 8,
            8 => value & 0xFF,
            _ => value * 255 / ((1 << depth) - 1) & 0xFF,
        };

        private int WithClear(int pixel) => (pixel & 0xFFFFFF) == clearColor ? 0 : pixel;

        private static int Pack(int alpha, int red, int green, int blue) => alpha << 24 | red << 16 | green << 8 | blue;
    }
}
