/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System.IO;
using System.Text;

namespace sanCore.core
{
    /// <summary>
    /// Makes a ZIP file without compression. .NET can read ZIP files here, but writing
    /// one needs its time zones, which do not exist without an operating system below.
    /// </summary>
    public sealed class ZipWriter
    {
        private const uint FileMark = 0x04034B50;
        private const uint ListMark = 0x02014B50;
        private const uint EndMark = 0x06054B50;
        private const ushort Version = 20;
        private const ushort Utf8Names = 0x0800;
        private const ushort FirstDate = 0x21; // 1 January 1980, the first day a ZIP file can name

        private readonly MemoryStream output = new MemoryStream();
        private readonly MemoryStream list = new MemoryStream();
        private readonly BinaryWriter outputWriter;
        private readonly BinaryWriter listWriter;
        private ushort count;

        public ZipWriter()
        {
            outputWriter = new BinaryWriter(output);
            listWriter = new BinaryWriter(list);
        }

        public void Add(string name, byte[] data)
        {
            uint start = (uint)output.Position;
            byte[] nameBytes = Encoding.UTF8.GetBytes(name);
            uint checksum = Checksum(data);

            outputWriter.Write(FileMark);
            WriteDetails(outputWriter, nameBytes, data, checksum);
            outputWriter.Write(nameBytes);
            outputWriter.Write(data);

            listWriter.Write(ListMark);
            listWriter.Write(Version);
            WriteDetails(listWriter, nameBytes, data, checksum);
            listWriter.Write((ushort)0); // no remark
            listWriter.Write((ushort)0); // on the first disk
            listWriter.Write((ushort)0);
            listWriter.Write(0u); // no attributes
            listWriter.Write(start);
            listWriter.Write(nameBytes);
            count++;
        }

        public byte[] Finish()
        {
            uint start = (uint)output.Position;
            outputWriter.Write(list.ToArray());
            outputWriter.Write(EndMark);
            outputWriter.Write(0u); // all on one disk
            outputWriter.Write(count);
            outputWriter.Write(count);
            outputWriter.Write((uint)list.Length);
            outputWriter.Write(start);
            outputWriter.Write((ushort)0); // no remark
            return output.ToArray();
        }

        /// <summary>The part that is the same before each file and in the list at the end.</summary>
        private static void WriteDetails(BinaryWriter writer, byte[] name, byte[] data, uint checksum)
        {
            writer.Write(Version);
            writer.Write(Utf8Names);
            writer.Write((ushort)0); // not compressed
            writer.Write((ushort)0); // midnight
            writer.Write(FirstDate);
            writer.Write(checksum);
            writer.Write((uint)data.Length);
            writer.Write((uint)data.Length);
            writer.Write((ushort)name.Length);
            writer.Write((ushort)0); // nothing extra
        }

        /// <summary>CRC-32, as every ZIP program checks it.</summary>
        private static uint Checksum(byte[] data)
        {
            const uint Polynomial = 0xEDB88320;
            uint value = uint.MaxValue;
            foreach (byte item in data)
            {
                value ^= item;
                for (int bit = 0; bit < 8; bit++)
                {
                    value = (value & 1) != 0 ? value >> 1 ^ Polynomial : value >> 1;
                }
            }

            return ~value;
        }
    }
}
