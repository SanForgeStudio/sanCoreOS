/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System;
using System.Collections.Generic;
using System.Drawing;
using Cosmos.Kernel.System.Graphics;
using Cosmos.Kernel.System.Input;
using sanCore.core;

namespace sanCore.gui
{
    /// <summary>The icons on the desktop. They fill it column by column, like on Windows.</summary>
    public sealed class DesktopIcons
    {
        private const int CellWidth = 100;
        private const int CellHeight = 96;
        private const int IconSize = 48;
        private const int Margin = 8;
        private const int DoubleClickMs = 500;

        private readonly int rows;
        private List<AppEntry> apps = new List<AppEntry>();
        private int seenSettings = -1;
        private int seenPrograms = -1;
        private int seenVolumes = -1;
        private AppEntry selected;
        private long lastClick;

        public DesktopIcons(int height)
        {
            rows = Math.Max(1, (height - Margin) / CellHeight);
        }

        /// <summary>Looks for new icons. Returns whether anything changed.</summary>
        public bool Refresh()
        {
            if (seenSettings == Settings.Version && seenPrograms == ProgramLibrary.Version && seenVolumes == Volumes.Version)
            {
                return false;
            }

            seenSettings = Settings.Version;
            seenPrograms = ProgramLibrary.Version;
            seenVolumes = Volumes.Version;
            apps = AppList.OnDesktop();
            selected = apps.Find(app => app.Key == selected?.Key);
            return true;
        }

        public AppEntry At(int x, int y)
        {
            int column = (x - Margin) / CellWidth;
            int row = (y - Margin) / CellHeight;
            int index = column * rows + row;
            return x >= Margin && y >= Margin && row < rows && index < apps.Count ? apps[index] : null;
        }

        public void Select(AppEntry app) => selected = app;

        /// <summary>One click selects, a second one soon after it opens.</summary>
        public void Click(int x, int y)
        {
            AppEntry app = At(x, y);
            long now = Environment.TickCount64;
            bool isDouble = app != null && app == selected && now - lastClick < DoubleClickMs;
            selected = app;
            lastClick = isDouble ? 0 : now;
            if (isDouble)
            {
                app.Open();
            }
        }

        /// <summary>Keys go here when no window is open or on top.</summary>
        public void KeyPressed(Key key)
        {
            int step = key switch
            {
                Key.DownArrow => 1,
                Key.UpArrow => -1,
                Key.RightArrow => rows,
                Key.LeftArrow => -rows,
                _ => 0,
            };
            if (step != 0 && apps.Count > 0)
            {
                selected = apps[Math.Clamp(apps.IndexOf(selected) + step, 0, apps.Count - 1)];
            }
            else if (key is Key.Enter or Key.NumEnter)
            {
                selected?.Open();
            }
        }

        public void Draw(Canvas canvas)
        {
            for (int i = 0; i < apps.Count; i++)
            {
                Rectangle cell = new Rectangle(Margin + i / rows * CellWidth, Margin + i % rows * CellHeight, CellWidth, CellHeight);
                if (apps[i] == selected)
                {
                    Theme.FillRounded(canvas, Theme.Raised, new Rectangle(cell.X + 2, cell.Y + 2, cell.Width - 4, cell.Height - 4), 6);
                }

                apps[i].Icon.Draw(canvas, cell.X + (cell.Width - IconSize) / 2, cell.Y + 10, IconSize);
                string name = Theme.Fit(apps[i].Name, Theme.Sans, Theme.Small, cell.Width - 6);
                Rectangle label = new Rectangle(cell.X, cell.Y + 62, cell.Width, 26);

                // A dark copy below the text keeps it readable on any wallpaper
                Theme.TextCentered(canvas, name, Theme.Sans, Theme.Small, Color.Black, new Rectangle(label.X + 1, label.Y + 1, label.Width, label.Height));
                Theme.TextCentered(canvas, name, Theme.Sans, Theme.Small, Theme.Text, label);
            }
        }
    }
}
