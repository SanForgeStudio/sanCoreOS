/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System;
using System.Drawing;
using System.Globalization;
using Cosmos.Kernel.System.Graphics;
using Cosmos.Kernel.System.Graphics.Fonts;
using sanCore.core;

namespace sanCore.gui
{
    public enum IconShape
    {
        /// <summary>A colored tile with a symbol or a few letters on it.</summary>
        Tile,
        Folder,
        Bin,
        Globe,
        Bag,
        Lock,
    }

    /// <summary>A picture for an app, drawn at any size.</summary>
    public sealed class Icon
    {
        private static readonly Color[] tileColors =
        {
            Color.FromArgb(196, 60, 72), Color.FromArgb(200, 110, 40), Color.FromArgb(60, 140, 80),
            Color.FromArgb(40, 130, 150), Color.FromArgb(60, 100, 190), Color.FromArgb(130, 80, 180),
        };

        private readonly IconShape shape;
        private readonly string symbol;
        private readonly Color color;

        public Icon(IconShape shape)
        {
            this.shape = shape;
        }

        public Icon(string symbol, Color color)
        {
            this.symbol = symbol;
            this.color = color;
        }

        /// <summary>The icon an installed app asks for, or one made from its name.</summary>
        public static Icon For(AppInfo info)
        {
            string symbol = info.Symbol.Length is 1 or 2 ? info.Symbol : info.Name.Substring(0, 1).ToUpperInvariant();
            return new Icon(symbol, ParseColor(info.Color) ?? tileColors[SumOf(info.Id) % tileColors.Length]);
        }

        public void Draw(Canvas canvas, int x, int y, int size)
        {
            switch (shape)
            {
                case IconShape.Folder:
                    DrawFolder(canvas, x, y, size);
                    break;
                case IconShape.Bin:
                    DrawBin(canvas, x, y, size);
                    break;
                case IconShape.Globe:
                    DrawGlobe(canvas, x, y, size);
                    break;
                case IconShape.Bag:
                    DrawBag(canvas, x, y, size);
                    break;
                case IconShape.Lock:
                    DrawLock(canvas, x, y, size);
                    break;
                default:
                    DrawTile(canvas, x, y, size);
                    break;
            }
        }

        private void DrawTile(Canvas canvas, int x, int y, int size)
        {
            Rectangle area = new Rectangle(x, y, size, size);
            Theme.FillRounded(canvas, color, area, size / 6);
            bool isSymbol = symbol.Length == 1 && Theme.Symbols.HasGlyph(symbol[0]);
            TrueTypeFont font = isSymbol ? Theme.Symbols : Theme.Bold;
            Theme.TextCentered(canvas, symbol, font, isSymbol ? size * 2 / 3 : size / 2, Color.White, area);
        }

        private static void DrawFolder(Canvas canvas, int x, int y, int size)
        {
            int unit = size / 8;
            Theme.FillRounded(canvas, Color.FromArgb(200, 150, 50), new Rectangle(x, y + unit, size / 2, size / 2), unit / 2);
            Theme.FillRounded(canvas, Color.FromArgb(200, 150, 50), new Rectangle(x, y + 2 * unit, size, size - 3 * unit), unit / 2);
            Theme.FillRounded(canvas, Color.FromArgb(240, 196, 92), new Rectangle(x, y + 3 * unit, size, size - 4 * unit), unit / 2);
        }

        private static void DrawBin(Canvas canvas, int x, int y, int size)
        {
            Color body = Color.FromArgb(150, 170, 190);
            Color dark = Color.FromArgb(96, 114, 134);
            int unit = size / 8;
            Theme.Fill(canvas, dark, new Rectangle(x + 3 * unit, y, 2 * unit, unit));
            Theme.FillRounded(canvas, body, new Rectangle(x + unit / 2, y + unit, size - unit, unit + unit / 2), unit / 2);
            Theme.FillRounded(canvas, body, new Rectangle(x + unit, y + 3 * unit, size - 2 * unit, size - 3 * unit), unit);
            for (int i = 0; i < 3; i++)
            {
                Theme.Fill(canvas, dark, new Rectangle(x + (2 + i) * unit + i * unit / 3 + unit / 4, y + 4 * unit, Math.Max(1, unit / 2), size - 5 * unit - unit / 2));
            }
        }

        private static void DrawGlobe(Canvas canvas, int x, int y, int size)
        {
            int radius = size / 2 - 1;
            int middleX = x + size / 2;
            int middleY = y + size / 2;
            canvas.DrawFilledCircle(Color.FromArgb(40, 120, 200), middleX, middleY, radius);
            Color line = Color.FromArgb(190, 224, 255);
            canvas.DrawEllipse(line, middleX, middleY, radius / 2, radius - 1);
            canvas.DrawLine(line, middleX, middleY - radius + 1, middleX, middleY + radius - 1);
            canvas.DrawLine(line, middleX - radius + 1, middleY, middleX + radius - 1, middleY);
            int half = radius * 7 / 8;
            canvas.DrawLine(line, middleX - half, middleY - radius / 2, middleX + half, middleY - radius / 2);
            canvas.DrawLine(line, middleX - half, middleY + radius / 2, middleX + half, middleY + radius / 2);
        }

        private static void DrawBag(Canvas canvas, int x, int y, int size)
        {
            int unit = size / 8;
            for (int i = 0; i < Math.Max(1, unit / 2); i++)
            {
                canvas.DrawRectangle(Color.FromArgb(150, 210, 250), x + 5 * unit / 2 + i, y + i, 3 * unit - 2 * i, 3 * unit);
            }

            Theme.FillRounded(canvas, Color.FromArgb(30, 130, 190), new Rectangle(x + unit / 2, y + 2 * unit, size - unit, size - 2 * unit), unit);
            Theme.TextCentered(canvas, "★", Theme.Symbols, size / 2, Color.FromArgb(255, 210, 80), new Rectangle(x, y + 2 * unit, size, size - 2 * unit));
        }

        private static void DrawLock(Canvas canvas, int x, int y, int size)
        {
            int unit = size / 8;
            int middle = x + size / 2;
            for (int i = 0; i < Math.Max(2, unit); i++)
            {
                canvas.DrawCircle(Color.FromArgb(170, 176, 190), middle, y + 3 * unit, 2 * unit + unit / 2 - i);
            }

            Theme.FillRounded(canvas, Color.FromArgb(214, 160, 40), new Rectangle(x + unit, y + 3 * unit, size - 2 * unit, size - 3 * unit), unit);
            canvas.DrawFilledCircle(Color.FromArgb(70, 50, 10), middle, y + 5 * unit, unit / 2 + 1);
            Theme.Fill(canvas, Color.FromArgb(70, 50, 10), new Rectangle(middle - unit / 4, y + 5 * unit, Math.Max(2, unit / 2), 3 * unit / 2));
        }

        private static Color? ParseColor(string text)
        {
            if (text.Length != 7 || text[0] != '#' || !int.TryParse(text.AsSpan(1), NumberStyles.HexNumber, null, out int value))
            {
                return null;
            }

            return Color.FromArgb(value >> 16 & 0xFF, value >> 8 & 0xFF, value & 0xFF);
        }

        private static int SumOf(string text)
        {
            int sum = 0;
            foreach (char c in text)
            {
                sum += c;
            }

            return sum;
        }
    }
}
