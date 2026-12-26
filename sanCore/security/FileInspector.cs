/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Org.BouncyCastle.Crypto;
using Org.BouncyCastle.Crypto.Digests;

namespace sanCore.security
{
    /// <summary>Hashes, file kinds and hex, for looking inside any file.</summary>
    public static class FileInspector
    {
        public const int BytesPerRow = 16;

        private const int BlockSize = 32 * 1024;

        private static readonly (string Start, string Kind)[] kinds =
        {
            ("4D5A", "Windows program"),
            ("7F454C46", "Linux program"),
            ("89504E47", "PNG picture"),
            ("FFD8FF", "JPEG picture"),
            ("47494638", "GIF picture"),
            ("25504446", "PDF document"),
            ("504B0304", "ZIP archive, or an Office or Android file"),
            ("52617221", "RAR archive"),
            ("377ABCAF", "7-Zip archive"),
            ("1F8B", "GZIP archive"),
            ("47475546", "GGUF AI model"),
            ("494433", "MP3 music"),
            ("52494646", "WAV sound, AVI video or WebP picture"),
            ("D4C3B2A1", "Packet capture"),
        };

        /// <summary>Works out the hashes of a file a block at a time, and hands over "name, value" pairs at the end.</summary>
        public static IEnumerator<bool> Hash(string path, Action<List<(string Name, string Value)>> done)
        {
            IDigest[] digests = { new MD5Digest(), new Sha1Digest(), new Sha256Digest(), new Sha512Digest() };
            using (FileStream file = new FileStream(path, FileMode.Open, FileAccess.Read))
            {
                byte[] block = new byte[BlockSize];
                int read;
                while ((read = file.Read(block, 0, block.Length)) > 0)
                {
                    foreach (IDigest digest in digests)
                    {
                        digest.BlockUpdate(block, 0, read);
                        yield return true;
                    }
                }
            }

            List<(string, string)> hashes = new List<(string, string)>();
            foreach (IDigest digest in digests)
            {
                byte[] value = new byte[digest.GetDigestSize()];
                digest.DoFinal(value, 0);
                hashes.Add((digest.AlgorithmName, Convert.ToHexString(value).ToLowerInvariant()));
            }

            done(hashes);
        }

        /// <summary>What the first bytes say the file is, whatever its name says.</summary>
        public static string KindOf(ReadOnlySpan<byte> start)
        {
            string hex = Convert.ToHexString(start);
            foreach ((string known, string kind) in kinds)
            {
                if (hex.StartsWith(known, StringComparison.Ordinal))
                {
                    return kind;
                }
            }

            return start.IndexOf((byte)0) < 0 ? "Text, or unknown" : "Unknown";
        }

        /// <summary>One row of a hex view: "00000010  48 65 6C ...  Hel...".</summary>
        public static string HexRow(long offset, ReadOnlySpan<byte> data)
        {
            StringBuilder row = new StringBuilder();
            row.Append(offset.ToString("X8")).Append("  ");
            for (int i = 0; i < BytesPerRow; i++)
            {
                row.Append(i < data.Length ? data[i].ToString("X2") + " " : "   ");
                row.Append(i == BytesPerRow / 2 - 1 ? " " : "");
            }

            row.Append(' ');
            foreach (byte value in data)
            {
                row.Append(value is >= 32 and < 127 ? (char)value : '.');
            }

            return row.ToString();
        }
    }
}
