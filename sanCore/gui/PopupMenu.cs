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
    public sealed class MenuItem
    {
        public readonly string Label;
        public readonly Action Run;

        public MenuItem(string label, Action run)
        {
            Label = label;
            Run = run;
        }
    }

    /// <summary>The menu that a right click opens.</summary>
    public sealed class PopupMenu
    {
        private const int RowHeight = 34;
        private const int SidePadding = 16;
        private const int LeastWidth = 160;

        private readonly IReadOnlyList<MenuItem> items;
        private int selected = -1;

        /// <summary>Opens at a point, and moves up or left when it would leave the screen.</summary>
        public PopupMenu(IReadOnlyList<MenuItem> items, int x, int y, int screenWidth, int screenHeight)
        {
            this.items = items;
            int width = LeastWidth;
            foreach (MenuItem item in items)
            {
                width = Math.Max(width, Theme.Sans.MeasureString(item.Label, Theme.Normal) + 2 * SidePadding);
            }

            int height = items.Count * RowHeight;
            Area = new Rectangle(Math.Max(0, Math.Min(x, screenWidth - width - 1)), Math.Max(0, Math.Min(y, screenHeight - height - 1)), width, height);
        }

        public Rectangle Area { get; }

        /// <summary>Follows the mouse. Returns whether that changed anything.</summary>
        public bool Point(int x, int y) => Select(Area.Contains(x, y) ? (y - Area.Y) / RowHeight : -1);

        /// <summary>What was chosen with the key, or null.</summary>
        public MenuItem KeyPressed(Key key)
        {
            switch (key)
            {
                case Key.DownArrow:
                    Select((selected + 1) % items.Count);
                    break;
                case Key.UpArrow:
                    Select(selected <= 0 ? items.Count - 1 : selected - 1);
                    break;
                case Key.Enter when selected >= 0:
                    return items[selected];
            }

            return null;
        }

        public MenuItem ItemAt(int x, int y) => Area.Contains(x, y) ? items[(y - Area.Y) / RowHeight] : null;

        public void Draw(Canvas canvas)
        {
            Theme.Fill(canvas, Theme.Panel, Area);
            for (int i = 0; i < items.Count; i++)
            {
                Rectangle row = new Rectangle(Area.X, Area.Y + i * RowHeight, Area.Width, RowHeight);
                if (i == selected)
                {
                    Theme.Fill(canvas, Theme.Hover, row);
                }

                Theme.TextLeft(canvas, items[i].Label, Theme.Sans, Theme.Normal, Theme.Text, row.X + SidePadding, row);
            }

            canvas.DrawRectangle(Theme.Border, Area.X, Area.Y, Area.Width, Area.Height);
        }

        private bool Select(int index)
        {
            bool changed = index != selected;
            selected = index;
            return changed;
        }
    }
}
