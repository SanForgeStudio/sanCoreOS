/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System;
using System.Collections.Generic;
using System.Drawing;
using Cosmos.Kernel.System.Graphics;

namespace sanCore.gui
{
    /// <summary>A scrolling area of printed lines. Long lines wrap; old lines fall off the top.</summary>
    public sealed class OutputPane
    {
        private const int Padding = 8;
        private const int MaxLines = 500;

        private static readonly int cellWidth = Theme.Mono.GetAdvance('M', Theme.MonoSize);
        private static readonly int cellHeight = Theme.Mono.GetLineHeight(Theme.MonoSize);

        private readonly Rectangle area;
        private readonly int columns;
        private readonly int rows;
        private readonly List<(string Text, Color Color)> lines = new List<(string, Color)>();
        private int scrollBack;

        public OutputPane(Rectangle area)
        {
            this.area = area;
            columns = (area.Width - 2 * Padding) / cellWidth;
            rows = (area.Height - 2 * Padding) / cellHeight;
        }

        public bool Contains(int x, int y) => area.Contains(x, y);

        public void Clear()
        {
            lines.Clear();
            scrollBack = 0;
        }

        public void Add(string text, Color color)
        {
            foreach (string line in text.Replace('\t', ' ').Split('\n'))
            {
                for (int start = 0; start == 0 || start < line.Length; start += columns)
                {
                    lines.Add((line.Substring(start, Math.Min(columns, line.Length - start)), color));
                }
            }

            if (lines.Count > MaxLines)
            {
                lines.RemoveRange(0, lines.Count - MaxLines);
            }

            scrollBack = 0;
        }

        public void Scrolled(int amount) => scrollBack = Math.Clamp(scrollBack - amount * 3, 0, Math.Max(0, lines.Count - rows));

        public void Draw(Canvas canvas)
        {
            Theme.Fill(canvas, Theme.Background, area);
            int first = Math.Max(0, lines.Count - rows - scrollBack);
            for (int row = 0; row < rows && first + row < lines.Count; row++)
            {
                (string text, Color color) = lines[first + row];
                canvas.DrawString(text, Theme.Mono, Theme.MonoSize, color, area.X + Padding, area.Y + Padding + row * cellHeight);
            }
        }
    }
}
