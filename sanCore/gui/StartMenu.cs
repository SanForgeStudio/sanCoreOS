/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using Cosmos.Kernel.System.Graphics;
using Cosmos.Kernel.System.Input;
using Sys = Cosmos.Kernel.System;

namespace sanCore.gui
{
    /// <summary>The start menu: type to search, or pick an app. The buttons below it turn the PC off.</summary>
    public sealed class StartMenu
    {
        private const int Columns = 6;
        private const int CellWidth = 96;
        private const int CellHeight = 88;
        private const int IconSize = 40;
        private const int SearchHeight = 56;
        private const int FooterHeight = 52;
        private const int Margin = 12;
        private const int MostRows = 5;
        private const int FooterButtonWidth = 130;

        private readonly (string Label, Action Run)[] footer;
        private readonly int rows;
        private List<AppEntry> apps;
        private string search = "";
        private int selected;
        private int scroll;
        private int pointedFooter = -1;

        public StartMenu(int bottom, Action exitToTextMode)
        {
            footer = new (string, Action)[]
            {
                ("Text mode", exitToTextMode),
                ("Restart", Sys.Power.Reboot),
                ("Shut down", Sys.Power.Shutdown),
            };
            rows = Math.Clamp((bottom - SearchHeight - FooterHeight - Margin) / CellHeight, 1, MostRows);
            int height = SearchHeight + rows * CellHeight + FooterHeight;
            Area = new Rectangle(0, bottom - height, Columns * CellWidth + 2 * Margin, height);
            Search();
        }

        public Rectangle Area { get; }

        /// <summary>Set when the menu should close, with what to do next, if anything.</summary>
        public Action Chosen { get; private set; }

        public bool IsDone { get; private set; }

        public AppEntry AppAt(int x, int y)
        {
            int index = IndexAt(x, y);
            return index < 0 ? null : apps[index];
        }

        /// <summary>Follows the mouse. Returns whether that changed anything.</summary>
        public bool Point(int x, int y)
        {
            int index = IndexAt(x, y);
            int button = FooterAt(x, y);
            bool changed = (index >= 0 && index != selected) || button != pointedFooter;
            selected = index >= 0 ? index : selected;
            pointedFooter = button;
            return changed;
        }

        public void Click(int x, int y)
        {
            int button = FooterAt(x, y);
            if (button >= 0)
            {
                Finish(footer[button].Run);
            }
            else if (AppAt(x, y) is AppEntry app)
            {
                Finish(app.Open);
            }
        }

        public void Scrolled(int lines) => scroll = Math.Clamp(scroll + lines, 0, Math.Max(0, RowCount - rows));

        public void KeyPressed(KeyEvent key)
        {
            switch (key.Key)
            {
                case Key.RightArrow:
                    Select(selected + 1);
                    break;
                case Key.LeftArrow:
                    Select(selected - 1);
                    break;
                case Key.DownArrow:
                    Select(selected + Columns);
                    break;
                case Key.UpArrow:
                    Select(selected - Columns);
                    break;
                case Key.Enter or Key.NumEnter:
                    if (apps.Count > 0)
                    {
                        Finish(apps[selected].Open);
                    }

                    break;
                case Key.Escape or Key.F1 or Key.LWin:
                    Finish(null);
                    break;
                case Key.Backspace:
                    if (search != "")
                    {
                        search = search.Substring(0, search.Length - 1);
                        Search();
                    }

                    break;
                default:
                    if (key.KeyChar >= ' ')
                    {
                        search += key.KeyChar;
                        Search();
                    }

                    break;
            }
        }

        public void Draw(Canvas canvas)
        {
            Theme.Fill(canvas, Theme.Panel, Area);
            Rectangle field = new Rectangle(Area.X + Margin, Area.Y + Margin, Area.Width - 2 * Margin, SearchHeight - 2 * Margin + 4);
            Theme.Fill(canvas, Theme.Background, field);
            canvas.DrawRectangle(Theme.Accent, field.X, field.Y, field.Width - 1, field.Height - 1);
            bool isEmpty = search == "";
            Theme.TextLeft(canvas, isEmpty ? "Type to search" : search + "|", Theme.Sans, Theme.Normal, isEmpty ? Theme.Muted : Theme.Text, field.X + 12, field);

            for (int i = scroll * Columns; i < Math.Min(apps.Count, (scroll + rows) * Columns); i++)
            {
                DrawApp(canvas, apps[i], CellOf(i), i == selected);
            }

            if (apps.Count == 0)
            {
                Theme.TextCentered(canvas, "No app has this name", Theme.Sans, Theme.Normal, Theme.Muted, new Rectangle(Area.X, Area.Y + SearchHeight, Area.Width, CellHeight));
            }

            Rectangle bottom = new Rectangle(Area.X, Area.Bottom - FooterHeight, Area.Width, FooterHeight);
            Theme.Fill(canvas, Theme.Raised, bottom);
            Theme.TextLeft(canvas, "sanCore " + Kernel.Version, Theme.Sans, Theme.Small, Theme.Muted, bottom.X + 16, bottom);
            for (int i = 0; i < footer.Length; i++)
            {
                Rectangle button = FooterButton(i);
                Theme.Fill(canvas, i == pointedFooter ? Theme.Hover : Theme.Raised, button);
                Theme.TextCentered(canvas, footer[i].Label, Theme.Sans, Theme.Normal, Theme.Text, button);
            }

            canvas.DrawRectangle(Theme.Border, Area.X, Area.Y, Area.Width, Area.Height);
        }

        private int RowCount => (apps.Count + Columns - 1) / Columns;

        private static void DrawApp(Canvas canvas, AppEntry app, Rectangle cell, bool isSelected)
        {
            if (isSelected)
            {
                Theme.FillRounded(canvas, Theme.Hover, new Rectangle(cell.X + 2, cell.Y + 2, cell.Width - 4, cell.Height - 4), 6);
            }

            app.Icon.Draw(canvas, cell.X + (cell.Width - IconSize) / 2, cell.Y + 12, IconSize);
            string name = Theme.Fit(app.Name, Theme.Sans, Theme.Small, cell.Width - 8);
            Theme.TextCentered(canvas, name, Theme.Sans, Theme.Small, Theme.Text, new Rectangle(cell.X, cell.Y + 56, cell.Width, 24));
        }

        private Rectangle CellOf(int index) => new Rectangle(
            Area.X + Margin + index % Columns * CellWidth,
            Area.Y + SearchHeight + (index / Columns - scroll) * CellHeight,
            CellWidth,
            CellHeight);

        private Rectangle FooterButton(int index) => new Rectangle(
            Area.Right - (footer.Length - index) * FooterButtonWidth,
            Area.Bottom - FooterHeight,
            FooterButtonWidth,
            FooterHeight);

        private int IndexAt(int x, int y)
        {
            int column = (x - Area.X - Margin) / CellWidth;
            int row = (y - Area.Y - SearchHeight) / CellHeight;
            if (x < Area.X + Margin || y < Area.Y + SearchHeight || column >= Columns || row >= rows)
            {
                return -1;
            }

            int index = (scroll + row) * Columns + column;
            return index < apps.Count ? index : -1;
        }

        private int FooterAt(int x, int y)
        {
            for (int i = 0; i < footer.Length; i++)
            {
                if (FooterButton(i).Contains(x, y))
                {
                    return i;
                }
            }

            return -1;
        }

        private void Search()
        {
            string wanted = search.Trim();
            apps = AppList.All.Where(app => app.Name.Contains(wanted, StringComparison.OrdinalIgnoreCase)).ToList();
            scroll = 0;
            selected = 0;
        }

        private void Select(int index)
        {
            if (index < 0 || index >= apps.Count)
            {
                return;
            }

            selected = index;
            int row = index / Columns;
            scroll = Math.Clamp(scroll, Math.Max(0, row - rows + 1), row);
        }

        private void Finish(Action chosen)
        {
            Chosen = chosen;
            IsDone = true;
        }
    }
}
