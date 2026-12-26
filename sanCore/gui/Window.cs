/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System;
using System.Collections.Generic;
using System.Drawing;
using Cosmos.Kernel.System.Graphics;
using Cosmos.Kernel.System.Input;

namespace sanCore.gui
{
    public sealed class Button
    {
        public Rectangle Area;
        public string Label;
        public Action OnClick;
        public Color Color = Theme.Raised;
        public Color HoverColor = Theme.Hover;
        public int TextSize = Theme.Normal;
    }

    /// <summary>
    /// Base of every app. An app draws itself on <see cref="Surface"/> with (0, 0)
    /// as its own top left corner; the desktop draws the frame and places it.
    /// </summary>
    public abstract class Window
    {
        public const int TitleHeight = 32;
        public const int ControlWidth = 40;

        public readonly string Title;
        public readonly Canvas Surface;
        public int X;
        public int Y;
        public bool Minimized;
        public bool NeedsRedraw = true;

        protected readonly List<Button> Buttons = new List<Button>();

        private Button hovered;
        private Button pressed;

        protected Window(string title, int width, int height)
        {
            Title = title;
            Surface = new Canvas(width, height);
        }

        public int Width => Surface.Width;
        public int Height => Surface.Height + TitleHeight;

        public Rectangle Bounds => new Rectangle(X, Y, Width, Height);
        public Rectangle TitleBar => new Rectangle(X, Y, Width - 2 * ControlWidth, TitleHeight);
        public Rectangle MinimizeArea => new Rectangle(X + Width - 2 * ControlWidth, Y, ControlWidth, TitleHeight);
        public Rectangle CloseArea => new Rectangle(X + Width - ControlWidth, Y, ControlWidth, TitleHeight);

        public void Render()
        {
            NeedsRedraw = false;
            Draw(Surface);
            foreach (Button button in Buttons)
            {
                Theme.Fill(Surface, button == hovered ? button.HoverColor : button.Color, button.Area);
                Theme.TextCentered(Surface, button.Label, Theme.Sans, button.TextSize, Theme.Text, button.Area);
            }
        }

        public void MouseMove(int x, int y)
        {
            Button under = FindButton(x, y);
            if (under != hovered)
            {
                hovered = under;
                NeedsRedraw = true;
            }
        }

        public void MouseDown(int x, int y) => pressed = FindButton(x, y);

        public void MouseUp(int x, int y)
        {
            // Like on any desktop, a click counts only when it is released where it started
            Button target = pressed;
            pressed = null;
            if (target != null && target == FindButton(x, y))
            {
                NeedsRedraw = true;
                target.OnClick();
            }
        }

        /// <summary>Called once a second while the window is open.</summary>
        public virtual void Tick()
        {
        }

        public virtual void KeyPressed(KeyEvent key)
        {
        }

        public virtual void Scrolled(int lines)
        {
        }

        protected abstract void Draw(Canvas canvas);

        private Button FindButton(int x, int y)
        {
            foreach (Button button in Buttons)
            {
                if (button.Area.Contains(x, y))
                {
                    return button;
                }
            }

            return null;
        }
    }
}
