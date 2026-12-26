/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System.Drawing;
using Cosmos.Kernel.System.Graphics;
using sanCore.gui;
using sanCore.hardware;

namespace sanCore.apps
{
    public sealed class AboutApp : Window
    {
        private readonly Canvas screen = Canvas.GetFullScreen();

        public AboutApp() : base("About sanCore", 470, 270)
        {
        }

        public override void Tick() => NeedsRedraw = true;

        protected override void Draw(Canvas canvas)
        {
            canvas.Clear(Theme.Panel);
            canvas.DrawString("sanCore " + Kernel.Version, Theme.Bold, 28, Theme.Text, 24, 20);
            canvas.DrawString("Made by Sander Kerkhoff, SanForge Studio", Theme.Sans, Theme.Normal, Theme.Muted, 24, 60);

            DrawFact(canvas, 0, "Processor", SystemInfo.CpuName);
            DrawFact(canvas, 1, "Memory", $"{SystemInfo.FreeMemoryMB} MB free of {SystemInfo.TotalMemoryMB} MB");
            DrawFact(canvas, 2, "Screen", $"{screen.Width} x {screen.Height}");
            DrawFact(canvas, 3, "Running for", Kernel.GetUptime());
            DrawFact(canvas, 4, "Shortcuts", "F1 menu, Alt+Tab switch, Alt+F4 close");
        }

        private void DrawFact(Canvas canvas, int row, string label, string value)
        {
            const int ValueLeft = 130;
            int y = 104 + row * 30;
            canvas.DrawString(label, Theme.Sans, Theme.Normal, Theme.Muted, 24, y);
            canvas.DrawString(Theme.Fit(value, Theme.Sans, Theme.Normal, Width - ValueLeft - 16), Theme.Sans, Theme.Normal, Theme.Text, ValueLeft, y);
        }
    }
}
