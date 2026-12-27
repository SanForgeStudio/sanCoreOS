/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System;
using System.Drawing;
using System.Globalization;
using Cosmos.Kernel.System.Graphics;
using sanCore.core;
using sanCore.gui;

namespace sanCore.apps
{
    public sealed class ClockApp : Window
    {
        private const int Radius = 104;
        private const int CenterX = 150;
        private const int CenterY = 126;

        public ClockApp() : base("Clock", 2 * CenterX, 356)
        {
        }

        public override void Tick() => NeedsRedraw = true;

        protected override void Draw(Canvas canvas)
        {
            DateTime now = SystemClock.Now;
            canvas.Clear(Theme.Panel);
            canvas.DrawFilledCircle(Theme.Background, CenterX, CenterY, Radius);

            for (int mark = 0; mark < 60; mark++)
            {
                bool hour = mark % 5 == 0;
                double turn = mark / 60.0;
                Hand(canvas, hour ? Theme.Text : Theme.Border, turn, Radius - (hour ? 14 : 8), Radius - 4, hour ? 3 : 1);
            }

            double minutes = now.Minute + now.Second / 60.0;
            Hand(canvas, Theme.Text, (now.Hour % 12 + minutes / 60) / 12, 0, 56, 6);
            Hand(canvas, Theme.Text, minutes / 60, 0, 80, 4);
            Hand(canvas, Theme.Accent, now.Second / 60.0, -16, 86, 2);
            canvas.DrawFilledCircle(Theme.Accent, CenterX, CenterY, 6);

            Center(canvas, now.ToString("HH:mm:ss"), Theme.Bold, 30, Theme.Text, 244);
            Center(canvas, now.ToString("dddd d MMMM yyyy", CultureInfo.InvariantCulture), Theme.Sans, Theme.Normal, Theme.Text, 288);
            Center(canvas, "Running for " + Kernel.GetUptime(), Theme.Sans, Theme.Small, Theme.Muted, 318);
        }

        private void Center(Canvas canvas, string text, Cosmos.Kernel.System.Graphics.Fonts.TrueTypeFont font, int size, Color color, int y)
            => Theme.TextCentered(canvas, text, font, size, color, new Rectangle(0, y, Width, font.GetLineHeight(size)));

        /// <summary>Draws a hand or mark. <paramref name="turn"/> runs from 0 to 1, clockwise from twelve.</summary>
        private static void Hand(Canvas canvas, Color color, double turn, int from, int to, int thickness)
        {
            double angle = turn * 2 * Math.PI;
            double sin = Math.Sin(angle);
            double cos = Math.Cos(angle);

            // Overlapping dots along the line give a solid hand of any thickness
            for (double distance = from; distance <= to; distance += 0.5)
            {
                double x = CenterX + sin * distance - (thickness - 1) / 2.0;
                double y = CenterY - cos * distance - (thickness - 1) / 2.0;
                canvas.DrawFilledRectangle(color, (int)Math.Round(x), (int)Math.Round(y), thickness, thickness);
            }
        }
    }
}
