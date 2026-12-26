/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace sanCore.ai
{
    /// <summary>
    /// Turns text into the numbers that a model works with, and back. A model knows
    /// a fixed list of words and word parts; longer words are put together from
    /// parts in the order that the model file lists (byte pair encoding).
    /// </summary>
    public sealed class Tokenizer
    {
        private const int NormalToken = 1;
        private const int MaxPieceBytes = 256;
        private const int StepSize = 2000;

        /// <summary>How the model wants text to be split in words.</summary>
        private enum SplitRules
        {
            Gpt2,
            SingleDigits,
            Llama3,
            Qwen2,
        }

        private readonly TextTable tokens;
        private readonly Dictionary<string, int> special = new Dictionary<string, int>();
        private readonly int[] byteTokens = new int[256];
        private readonly SplitRules rules;
        private readonly bool takesWholeWords;

        // Open addressing tables: plain arrays, see TextTable
        private readonly int[] idSlots;
        private readonly long[] mergePairs;
        private readonly long[] mergeResults; // order << 32 | token

        private Tokenizer(GgufFile file)
        {
            if (file.Text("tokenizer.ggml.model") != "gpt2")
            {
                throw new InvalidDataException("This model uses a word list that sanCore cannot read");
            }

            string family = file.Text("tokenizer.ggml.pre");
            rules = family switch
            {
                "qwen2" => SplitRules.Qwen2,
                "llama-bpe" or "llama3" or "llama-v3" or "dbrx" => SplitRules.Llama3,
                "smollm" or "refact" => SplitRules.SingleDigits,
                "gpt-2" => SplitRules.Gpt2,
                _ => throw new InvalidDataException("This model splits words in a way that sanCore does not know"),
            };
            takesWholeWords = rules == SplitRules.Llama3 && family != "dbrx";
            tokens = new TextTable(file.Table("tokenizer.ggml.tokens").Count);
            idSlots = new int[SlotsFor(tokens.Capacity)];
            mergePairs = new long[SlotsFor(file.Table("tokenizer.ggml.merges").Count)];
            mergeResults = new long[mergePairs.Length];
        }

        public int Count => tokens.Count;

        /// <summary>Builds the tables, with a pause at every yield.</summary>
        public static IEnumerator<bool> Create(GgufFile file, Action<Tokenizer> done)
        {
            Tokenizer tokenizer = new Tokenizer(file);
            TextTable names = file.Table("tokenizer.ggml.tokens");
            int[] types = file.List("tokenizer.ggml.token_type");
            int[] byteOf = BytesOfCharacters();
            for (int i = 0; i < names.Count; i++)
            {
                tokenizer.AddToken(names[i], types == null || i >= types.Length || types[i] == NormalToken, byteOf);
                if (i % StepSize == 0)
                {
                    yield return true;
                }
            }

            for (int i = 0; i < 256; i++)
            {
                tokenizer.byteTokens[i] = tokenizer.Find(new[] { (byte)i });
            }

            TextTable merges = file.Table("tokenizer.ggml.merges");
            byte[] pair = new byte[1024];
            for (int i = 0; i < merges.Count; i++)
            {
                tokenizer.AddMerge(merges[i], i, pair, byteOf);
                if (i % StepSize == 0)
                {
                    yield return true;
                }
            }

            done(tokenizer);
        }

        /// <summary>The token for a marker such as &lt;|im_start|&gt;, or -1.</summary>
        public int Special(string name) => special.GetValueOrDefault(name, -1);

        public ReadOnlySpan<byte> BytesOf(int token) => tokens[token];

        /// <summary>
        /// Adds the tokens of a text. Markers in the text are treated as plain text,
        /// so that a file or a message cannot pretend to be another speaker.
        /// </summary>
        public void Encode(string text, List<int> result)
        {
            int[] piece = new int[MaxPieceBytes];
            Span<byte> bytes = stackalloc byte[MaxPieceBytes];
            for (int start = 0; start < text.Length;)
            {
                int end = Math.Max(NextSplit(text, start), start + 1);
                int length = 0;
                while (start < end)
                {
                    int size = start + 1 < text.Length && char.IsSurrogatePair(text[start], text[start + 1]) ? 2 : 1;
                    if (length + 4 > MaxPieceBytes)
                    {
                        break;
                    }

                    length += Encoding.UTF8.GetBytes(text.AsSpan(start, size), bytes.Slice(length));
                    start += size;
                }

                // Llama 3 takes a word that is in the list as it is, without putting it together
                int whole = takesWholeWords ? Find(bytes.Slice(0, length)) : -1;
                if (whole >= 0)
                {
                    result.Add(whole);
                    continue;
                }

                for (int i = 0; i < length; i++)
                {
                    piece[i] = byteTokens[bytes[i]];
                }

                Merge(piece, length, result);
            }
        }

        private void Merge(int[] piece, int length, List<int> result)
        {
            while (length > 1)
            {
                long best = long.MaxValue;
                int at = -1;
                for (int i = 0; i + 1 < length; i++)
                {
                    long found = FindMerge(piece[i], piece[i + 1]);
                    if (found < best)
                    {
                        best = found;
                        at = i;
                    }
                }

                if (at < 0)
                {
                    break;
                }

                piece[at] = (int)best;
                Array.Copy(piece, at + 2, piece, at + 1, length - at - 2);
                length--;
            }

            for (int i = 0; i < length; i++)
            {
                if (piece[i] >= 0)
                {
                    result.Add(piece[i]);
                }
            }
        }

        // ---- Splitting in words ----

        private int NextSplit(string text, int start)
        {
            bool isGpt2 = rules is SplitRules.Gpt2 or SplitRules.SingleDigits;
            int contraction = Contraction(text, start, !isGpt2);
            if (contraction > 0)
            {
                return start + contraction;
            }

            int at = start;
            char first = text[start];

            // Letters, with one other character in front: only a space for GPT-2
            int letters = IsLetter(text, start) ? start : start + 1;
            if (letters == start || (isGpt2 ? first == ' ' : first is not ('\r' or '\n') && !IsNumber(text, start) && !char.IsHighSurrogate(first)))
            {
                at = Skip(text, letters, IsLetter);
                if (at > letters)
                {
                    return at;
                }
            }

            int digits = rules == SplitRules.Gpt2 && first == ' ' ? start + 1 : start;
            if (digits < text.Length && IsNumber(text, digits))
            {
                int most = rules switch { SplitRules.Gpt2 => int.MaxValue, SplitRules.Llama3 => 3, _ => 1 };
                for (at = digits; at < text.Length && IsNumber(text, at) && most > 0; most--)
                {
                    at += SizeAt(text, at);
                }

                return at;
            }

            int symbols = first == ' ' ? start + 1 : start;
            at = Skip(text, symbols, IsSymbol);
            if (at > symbols)
            {
                while (!isGpt2 && at < text.Length && text[at] is '\r' or '\n')
                {
                    at++;
                }

                return at;
            }

            // Only white space is left
            int end = Skip(text, start, (t, i) => char.IsWhiteSpace(t[i]));
            if (!isGpt2)
            {
                int line = text.LastIndexOfAny(lineEnds, end - 1, end - start);
                if (line >= 0)
                {
                    return line + 1;
                }
            }

            // The last space belongs to the word after it. A digit does not take it in the single digit rules.
            bool isBeforeDigit = rules == SplitRules.SingleDigits && end < text.Length && IsNumber(text, end);
            return end == text.Length || end == start + 1 || isBeforeDigit ? end : end - 1;
        }

        private static readonly char[] lineEnds = { '\r', '\n' };

        private static int Contraction(string text, int start, bool ignoreCase)
        {
            if (text[start] != '\'' || start + 1 >= text.Length)
            {
                return 0;
            }

            char a = text[start + 1];
            char b = start + 2 < text.Length ? text[start + 2] : ' ';
            if (ignoreCase)
            {
                a = char.ToLowerInvariant(a);
                b = char.ToLowerInvariant(b);
            }

            if (a is 's' or 't' or 'm' or 'd')
            {
                return 2;
            }

            return (a, b) is ('r', 'e') or ('v', 'e') or ('l', 'l') ? 3 : 0;
        }

        private static int Skip(string text, int at, Func<string, int, bool> matches)
        {
            while (at < text.Length && matches(text, at))
            {
                at += SizeAt(text, at);
            }

            return at;
        }

        private static int SizeAt(string text, int at)
            => at + 1 < text.Length && char.IsSurrogatePair(text[at], text[at + 1]) ? 2 : 1;

        private static bool IsLetter(string text, int at) => at < text.Length && char.IsLetter(text, at);

        private static bool IsNumber(string text, int at) => CharUnicodeInfo.GetUnicodeCategory(text, at)
            is UnicodeCategory.DecimalDigitNumber or UnicodeCategory.LetterNumber or UnicodeCategory.OtherNumber;

        private static bool IsSymbol(string text, int at)
            => !char.IsWhiteSpace(text[at]) && !IsLetter(text, at) && !IsNumber(text, at);

        // ---- Tables ----

        private static int SlotsFor(int count)
        {
            int slots = 1024;
            while (slots < count * 2)
            {
                slots *= 2;
            }

            return slots;
        }

        /// <summary>Model files write every byte as a visible character; this gives the byte of each such character.</summary>
        private static int[] BytesOfCharacters()
        {
            int[] byteOf = new int[512];
            Array.Fill(byteOf, -1);
            int next = 256;
            for (int i = 0; i < 256; i++)
            {
                bool isVisible = i is >= '!' and <= '~' or >= 0xA1 and <= 0xAC or >= 0xAE;
                byteOf[isVisible ? i : next++] = i;
            }

            return byteOf;
        }

        /// <summary>Writes the real bytes of a text in the model file, and returns how many.</summary>
        private static int Unescape(ReadOnlySpan<byte> text, Span<byte> result, int[] byteOf)
        {
            int length = 0;
            for (int i = 0; i < text.Length; length++)
            {
                int character = text[i++];
                if (character >= 0xC0 && i < text.Length)
                {
                    character = (character & 31) << 6 | text[i++] & 63;
                }

                int value = character < byteOf.Length ? byteOf[character] : -1;
                result[length] = (byte)(value < 0 ? '?' : value);
            }

            return length;
        }

        private void AddToken(ReadOnlySpan<byte> name, bool isNormal, int[] byteOf)
        {
            int id = tokens.Count;
            if (!isNormal)
            {
                name.CopyTo(tokens.Add(name.Length));
                special[Encoding.UTF8.GetString(name)] = id;
                return;
            }

            byte[] bytes = new byte[name.Length];
            int length = Unescape(name, bytes, byteOf);
            bytes.AsSpan(0, length).CopyTo(tokens.Add(length));
            int slot = Hash(tokens[id]) & (idSlots.Length - 1);
            while (idSlots[slot] != 0)
            {
                slot = (slot + 1) & (idSlots.Length - 1);
            }

            idSlots[slot] = id + 1;
        }

        private void AddMerge(ReadOnlySpan<byte> text, int order, byte[] pair, int[] byteOf)
        {
            int space = text.IndexOf((byte)' ');
            if (space <= 0 || text.Length > pair.Length)
            {
                return;
            }

            int leftLength = Unescape(text.Slice(0, space), pair, byteOf);
            int length = leftLength + Unescape(text.Slice(space + 1), pair.AsSpan(leftLength), byteOf);
            int left = Find(pair.AsSpan(0, leftLength));
            int right = Find(pair.AsSpan(leftLength, length - leftLength));
            int both = Find(pair.AsSpan(0, length));
            if (left < 0 || right < 0 || both < 0)
            {
                return;
            }

            long key = Key(left, right);
            int slot = SlotOf(key);
            while (mergePairs[slot] != 0 && mergePairs[slot] != key)
            {
                slot = (slot + 1) & (mergePairs.Length - 1);
            }

            if (mergePairs[slot] == 0)
            {
                mergePairs[slot] = key;
                mergeResults[slot] = (long)order << 32 | (uint)both;
            }
        }

        private int Find(ReadOnlySpan<byte> bytes)
        {
            for (int slot = Hash(bytes) & (idSlots.Length - 1); idSlots[slot] != 0; slot = (slot + 1) & (idSlots.Length - 1))
            {
                if (tokens[idSlots[slot] - 1].SequenceEqual(bytes))
                {
                    return idSlots[slot] - 1;
                }
            }

            return -1;
        }

        private long FindMerge(int left, int right)
        {
            if (left < 0 || right < 0)
            {
                return long.MaxValue;
            }

            long key = Key(left, right);
            for (int slot = SlotOf(key); mergePairs[slot] != 0; slot = (slot + 1) & (mergePairs.Length - 1))
            {
                if (mergePairs[slot] == key)
                {
                    return mergeResults[slot];
                }
            }

            return long.MaxValue;
        }

        private static long Key(int left, int right) => (long)(left + 1) << 32 | (uint)right;

        private int SlotOf(long key) => (int)((ulong)key * 0x9E3779B97F4A7C15UL >> 32) & (mergePairs.Length - 1);

        private static int Hash(ReadOnlySpan<byte> bytes)
        {
            uint hash = 2166136261;
            foreach (byte value in bytes)
            {
                hash = (hash ^ value) * 16777619;
            }

            return (int)(hash ^ hash >> 15);
        }
    }
}
