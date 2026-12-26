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
        private string paragraph = "";
        private int paragraphStart;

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
            paragraph = "";
            scrollBack = 0;
        }

        public void Add(string text, Color color)
        {
            paragraph = "";
            Append(text, color);
        }

        /// <summary>Goes on with the text that was added last, for text that comes in pieces.</summary>
        public void Append(string text, Color color)
        {
            if (paragraph == "")
            {
                paragraphStart = lines.Count;
            }

            // Lines that are finished stay as they are; only the last one can still change
            paragraph += text.Replace('\t', ' ');
            lines.RemoveRange(paragraphStart, lines.Count - paragraphStart);
            foreach (string line in paragraph.Split('\n'))
            {
                paragraphStart = lines.Count;
                AddWrapped(line, color);
            }

            paragraph = paragraph.Substring(paragraph.LastIndexOf('\n') + 1);
            if (lines.Count > MaxLines)
            {
                paragraphStart = Math.Max(0, paragraphStart - (lines.Count - MaxLines));
                lines.RemoveRange(0, lines.Count - MaxLines);
            }

            scrollBack = 0;
        }

        private void AddWrapped(string line, Color color)
        {
            while (line.Length > columns)
            {
                int space = line.LastIndexOf(' ', columns);
                int end = space > columns / 2 ? space : columns;
                lines.Add((line.Substring(0, end), color));
                line = line.Substring(space == end ? end + 1 : end);
            }

            lines.Add((line, color));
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
