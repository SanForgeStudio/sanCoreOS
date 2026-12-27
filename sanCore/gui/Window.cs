/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System;
using System.Collections.Generic;
using System.Drawing;
using Cosmos.Kernel.System.Graphics;
using Cosmos.Kernel.System.Graphics.Fonts;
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
        public TrueTypeFont Font = Theme.Sans;
        public bool Hidden;
    }

    /// <summary>A one-line text box. Click it to type in it.</summary>
    public sealed class TextField
    {
        public Rectangle Area;
        public string Text = "";
        public string Hint = "";
        public bool Hidden;
        public Action OnEnter;
        public Action OnEscape;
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

        protected readonly List<TextField> Fields = new List<TextField>();
        protected TextField Typing;

        /// <summary>The mouse inside the window, or -1 when it is somewhere else.</summary>
        protected int PointerX { get; private set; } = -1;
        protected int PointerY { get; private set; } = -1;
        protected bool PointerIsDown { get; private set; }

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
            foreach (TextField field in Fields)
            {
                if (!field.Hidden)
                {
                    DrawField(field);
                }
            }

            foreach (Button button in Buttons)
            {
                if (button.Hidden)
                {
                    continue;
                }

                Theme.Fill(Surface, IsSame(button, hovered) ? button.HoverColor : button.Color, button.Area);
                Theme.TextCentered(Surface, button.Label, button.Font, button.TextSize, Theme.Text, button.Area);
            }
        }

        public void MouseMove(int x, int y)
        {
            PointerX = x;
            PointerY = y;
            Button under = FindButton(x, y);
            if (under != hovered)
            {
                hovered = under;
                NeedsRedraw = true;
            }
        }

        public void MouseDown(int x, int y)
        {
            PointerIsDown = true;
            pressed = FindButton(x, y);
            if (pressed != null)
            {
                return;
            }

            NeedsRedraw = true;
            Typing = Fields.Find(field => !field.Hidden && field.Area.Contains(x, y));
            if (Typing == null)
            {
                Clicked(x, y);
            }
        }

        public void HandleKey(KeyEvent key)
        {
            if (Typing == null)
            {
                KeyPressed(key);
                return;
            }

            NeedsRedraw = true;
            TextField field = Typing;
            switch (key.Key)
            {
                case Key.Enter:
                case Key.NumEnter:
                    field.OnEnter?.Invoke();
                    break;
                case Key.Escape:
                    Typing = null;
                    field.OnEscape?.Invoke();
                    break;
                case Key.Backspace:
                    if (field.Text.Length > 0)
                    {
                        field.Text = field.Text.Substring(0, field.Text.Length - 1);
                    }

                    break;
                default:
                    if (key.KeyChar >= ' ')
                    {
                        field.Text += key.KeyChar;
                    }

                    break;
            }
        }

        /// <summary>Whether the window may close now. Return false to keep it open, for example with unsaved work.</summary>
        public virtual bool AllowClose() => true;

        public void MouseUp(int x, int y)
        {
            PointerIsDown = false;

            // Like on any desktop, a click counts only when it is released where it started
            Button target = FindButton(x, y);
            if (IsSame(target, pressed))
            {
                NeedsRedraw = true;
                pressed = null;
                target.OnClick();
            }

            pressed = null;
        }

        /// <summary>Called every frame, so keep it quick.</summary>
        public virtual void Frame()
        {
        }

        /// <summary>Called once a second while the window is open.</summary>
        public virtual void Tick()
        {
        }

        public virtual void KeyPressed(KeyEvent key)
        {
        }

        /// <summary>A click that did not hit a button or a text field.</summary>
        protected virtual void Clicked(int x, int y)
        {
        }

        /// <summary>A right click. Returns what the menu there should offer, or null for no menu.</summary>
        public virtual IReadOnlyList<MenuItem> RightClicked(int x, int y) => null;

        public virtual void Scrolled(int lines)
        {
        }

        protected abstract void Draw(Canvas canvas);

        /// <summary>Shows the field, with the cursor in it, until the user answers with Enter.</summary>
        protected void AskIn(TextField field, Action<string> answer)
        {
            field.Text = "";
            field.Hidden = false;
            field.OnEnter = () =>
            {
                Typing = null;
                field.Hidden = true;
                answer(field.Text);
            };
            Typing = field;
            NeedsRedraw = true;
            Desktop.Current.Focus(this);
        }

        private void DrawField(TextField field)
        {
            const int Padding = 10;
            Rectangle area = field.Area;
            Theme.Fill(Surface, Theme.Background, area);
            Surface.DrawRectangle(field == Typing ? Theme.Accent : Theme.Border, area.X, area.Y, area.Width - 1, area.Height - 1);

            if (field.Text == "" && field != Typing)
            {
                Theme.TextLeft(Surface, field.Hint, Theme.Sans, Theme.Normal, Theme.Muted, area.X + Padding, area);
                return;
            }

            // Show the end of long text, where the typing happens
            string text = field.Text + (field == Typing ? "|" : "");
            while (text.Length > 1 && Theme.Sans.MeasureString(text, Theme.Normal) > area.Width - 2 * Padding)
            {
                text = text.Substring(1);
            }

            Theme.TextLeft(Surface, text, Theme.Sans, Theme.Normal, Theme.Text, area.X + Padding, area);
        }

        /// <summary>Some windows make their buttons again every second, also halfway through a click.</summary>
        private static bool IsSame(Button button, Button other)
            => button != null && other != null && button.Area == other.Area && button.Label == other.Label;

        private Button FindButton(int x, int y)
        {
            foreach (Button button in Buttons)
            {
                if (!button.Hidden && button.Area.Contains(x, y))
                {
                    return button;
                }
            }

            return null;
        }
    }
}
