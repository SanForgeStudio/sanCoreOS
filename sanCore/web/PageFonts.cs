/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System.Collections.Generic;
using Cosmos.Kernel.System.Graphics.Fonts;
using sanCore.gui;

namespace sanCore.web
{
    /// <summary>Picks a font for each letter, because no font has them all.</summary>
    public static class PageFonts
    {
        private const char Unknown = '□';
        private const int TestSize = 16;

        private static readonly Dictionary<TrueTypeFont, Dictionary<char, bool>> known = new Dictionary<TrueTypeFont, Dictionary<char, bool>>();

        public static TrueTypeFont For(PageFont font) => font switch
        {
            PageFont.Bold => Theme.Bold,
            PageFont.Mono => Theme.Mono,
            _ => Theme.Sans,
        };

        /// <summary>Splits text into pieces that one font can draw. Letters that no font has become a small box.</summary>
        public static IEnumerable<(string Text, TrueTypeFont Font)> Split(string text, TrueTypeFont font)
        {
            int start = 0;
            TrueTypeFont current = font;
            char[] letters = text.ToCharArray();
            int count = 0;
            foreach (char letter in text)
            {
                if (IsInvisible(letter))
                {
                    continue;
                }

                char shown = letter;
                TrueTypeFont needed = font;
                if (letter > '~' && !Has(font, letter))
                {
                    needed = Theme.Symbols;
                    shown = Has(Theme.Symbols, letter) ? letter : Unknown;
                }

                if (needed != current && count > start)
                {
                    yield return (new string(letters, start, count - start), current);
                    start = count;
                }

                current = needed;
                letters[count++] = shown;
            }

            if (count > start)
            {
                yield return (new string(letters, start, count - start), current);
            }
        }

        /// <summary>Marks that only steer other letters, and the first half of an emoji.</summary>
        private static bool IsInvisible(char letter)
            => letter < ' ' || letter is '\u00AD' or (>= '\u200B' and <= '\u200F') or '\u2060' or '\uFEFF' or (>= '\uFE00' and <= '\uFE0F') || char.IsHighSurrogate(letter);

        private static bool Has(TrueTypeFont font, char letter)
        {
            if (!known.TryGetValue(font, out Dictionary<char, bool> letters))
            {
                known[font] = letters = new Dictionary<char, bool>();
            }

            if (!letters.TryGetValue(letter, out bool has))
            {
                letters[letter] = has = font.MeasureString(letter.ToString(), TestSize) > 0;
            }

            return has;
        }
    }
}
