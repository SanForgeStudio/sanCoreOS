/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System.Drawing;
using System.IO;
using Cosmos.Kernel.System.Graphics;
using Cosmos.Kernel.System.Graphics.Fonts;

namespace sanCore.gui
{
    /// <summary>Colors, fonts and the few drawing helpers every window shares.</summary>
    public static class Theme
    {
        public static readonly Color Background = Color.FromArgb(16, 16, 20);
        public static readonly Color Panel = Color.FromArgb(30, 30, 36);
        public static readonly Color Raised = Color.FromArgb(46, 46, 54);
        public static readonly Color Hover = Color.FromArgb(64, 64, 74);
        public static readonly Color Border = Color.FromArgb(70, 70, 82);
        public static readonly Color Text = Color.FromArgb(240, 240, 244);
        public static readonly Color Muted = Color.FromArgb(164, 164, 176);
        public static readonly Color Accent = Color.FromArgb(200, 36, 44);
        public static readonly Color AccentHover = Color.FromArgb(226, 62, 70);
        public static readonly Color Good = Color.FromArgb(84, 196, 120);

        public const int Small = 13;
        public const int Normal = 15;
        public const int Large = 22;
        public const int MonoSize = 15;

        public static readonly TrueTypeFont Sans = LoadFont("Sans");
        public static readonly TrueTypeFont Bold = LoadFont("SansBold");
        public static readonly TrueTypeFont Mono = LoadFont("Mono");

        public static void TextCentered(Canvas canvas, string text, TrueTypeFont font, int size, Color color, Rectangle area)
        {
            int x = area.X + (area.Width - font.MeasureString(text, size)) / 2;
            TextLeft(canvas, text, font, size, color, x, area);
        }

        /// <summary>Draws at <paramref name="x"/>, centered vertically in <paramref name="area"/>.</summary>
        public static void TextLeft(Canvas canvas, string text, TrueTypeFont font, int size, Color color, int x, Rectangle area)
        {
            int y = area.Y + (area.Height - font.GetLineHeight(size)) / 2;
            canvas.DrawString(text, font, size, color, x, y);
        }

        /// <summary>Shortens text with an ellipsis until it fits the width.</summary>
        public static string Fit(string text, TrueTypeFont font, int size, int width)
        {
            if (font.MeasureString(text, size) <= width)
            {
                return text;
            }

            int length = text.Length;
            while (length > 0 && font.MeasureString(text.Substring(0, length) + "…", size) > width)
            {
                length--;
            }

            return text.Substring(0, length) + "…";
        }

        public static void Fill(Canvas canvas, Color color, Rectangle area)
            => canvas.DrawFilledRectangle(color, area.X, area.Y, area.Width, area.Height);

        private static TrueTypeFont LoadFont(string name)
        {
            using Stream stream = typeof(Theme).Assembly.GetManifestResourceStream(name);
            return new TrueTypeFont(stream);
        }
    }
}
