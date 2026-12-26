/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System;
using System.Drawing;
using Cosmos.Kernel.System.Graphics;
using Cosmos.Kernel.System.Input;
using sanCore.gui;
using sanCore.lang;

namespace sanCore.apps
{
    /// <summary>
    /// The window of a user's program. The program draws on a hidden page, which
    /// is shown in one go when it is done, so moving pictures do not flicker.
    /// </summary>
    public sealed class ScriptWindow : Window, IScriptScreen
    {
        private const int MaxTextLength = 1000;
        private const int ScreenMargin = 80;

        private readonly RunningProgram program;
        private readonly Canvas page;
        private bool pageChanged = true;

        public ScriptWindow(RunningProgram program, string title, int width, int height)
            : base(Theme.Fit(title, Theme.Bold, Theme.Normal, LimitWidth(width) - 2 * ControlWidth - 20), LimitWidth(width), LimitHeight(height))
        {
            this.program = program;
            page = new Canvas(Surface.Width, Surface.Height);
            page.Clear(Color.Black);
        }

        int IScriptScreen.Height => page.Height;
        int IScriptScreen.MouseX => PointerX;
        int IScriptScreen.MouseY => PointerY;
        bool IScriptScreen.MouseDown => PointerIsDown;

        public void Present()
        {
            if (pageChanged)
            {
                pageChanged = false;
                NeedsRedraw = true;
                Surface.DrawArray(page.GetBuffer(), 0, 0, page.Width, page.Height);
            }
        }

        public override bool AllowClose()
        {
            program.Stop();
            return true;
        }

        public override void KeyPressed(KeyEvent key)
        {
            string name = NameOf(key);
            if (name != null)
            {
                program.QueueEvent("key", Value.Of(name));
            }
        }

        void IScriptScreen.Clear(int color)
        {
            pageChanged = true;
            page.Clear(ToColor(color));
        }

        void IScriptScreen.Rectangle(int x, int y, int width, int height, int color)
        {
            pageChanged = true;
            Theme.Fill(page, ToColor(color), new Rectangle(x, y, width, height));
        }

        void IScriptScreen.Circle(int x, int y, int radius, int color)
        {
            // Row by row, and only the rows in view, so a huge circle costs no more than a full window
            pageChanged = true;
            Color fill = ToColor(color);
            for (int row = Math.Max(0, y - radius); row <= Math.Min(page.Height - 1, y + radius); row++)
            {
                int half = (int)Math.Sqrt((double)radius * radius - (double)(row - y) * (row - y));
                Theme.Fill(page, fill, new Rectangle(x - half, row, 2 * half + 1, 1));
            }
        }

        void IScriptScreen.Line(int x1, int y1, int x2, int y2, int color)
        {
            pageChanged = true;
            page.DrawLine(ToColor(color), x1, y1, x2, y2);
        }

        void IScriptScreen.Text(string text, int x, int y, int color, int size)
        {
            pageChanged = true;
            int lineHeight = Theme.Sans.GetLineHeight(size);
            foreach (string line in (text.Length > MaxTextLength ? text.Substring(0, MaxTextLength) : text).Split('\n'))
            {
                page.DrawString(line, Theme.Sans, size, ToColor(color), x, y);
                y += lineHeight;
            }
        }

        void IScriptScreen.Button(string label, int x, int y, int width, int height)
        {
            pageChanged = true;
            Rectangle area = new Rectangle(x, y, width, height);
            Theme.Fill(page, Theme.Accent, area);
            Theme.TextCentered(page, Theme.Fit(label, Theme.Sans, Theme.Normal, width - 8), Theme.Sans, Theme.Normal, Theme.Text, area);
        }

        protected override void Clicked(int x, int y)
            => program.QueueEvent("click", Value.Of((double)x), Value.Of((double)y));

        // Everything is already on the surface
        protected override void Draw(Canvas canvas)
        {
        }

        private static int LimitWidth(int width) => Math.Min(width, Canvas.GetFullScreen().Width - ScreenMargin);
        private static int LimitHeight(int height) => Math.Min(height, Canvas.GetFullScreen().Height - ScreenMargin - TitleHeight);

        private static Color ToColor(int color) => Color.FromArgb(color >> 16 & 0xFF, color >> 8 & 0xFF, color & 0xFF);

        private static string NameOf(KeyEvent key) => key.Key switch
        {
            Key.LeftArrow => "left",
            Key.RightArrow => "right",
            Key.UpArrow => "up",
            Key.DownArrow => "down",
            Key.Spacebar => "space",
            Key.Enter or Key.NumEnter => "enter",
            Key.Backspace => "backspace",
            Key.Delete => "delete",
            Key.Escape => "escape",
            Key.Tab => "tab",
            _ => key.KeyChar > ' ' ? key.KeyChar.ToString() : null,
        };
    }
}
