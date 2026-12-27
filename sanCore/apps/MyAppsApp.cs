/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text;
using Cosmos.Kernel.System.Graphics;
using Cosmos.Kernel.System.Input;
using sanCore.core;
using sanCore.gui;

namespace sanCore.apps
{
    /// <summary>The user's own programs and the examples. Click selects, clicking again starts.</summary>
    public sealed class MyAppsApp : Window
    {
        private const int RowHeight = 34;
        private const int FooterHeight = 46;
        private const int PlaceLeft = 280;
        private const int VisibleRows = 11;

        private List<ProgramEntry> entries;
        private int selected;
        private int scroll;
        private int seenVersion;
        private int seenVolumes;

        public MyAppsApp() : base("My apps", 520, VisibleRows * RowHeight + FooterHeight)
        {
            int y = Surface.Height - FooterHeight + 8;
            Buttons.Add(new Button { Label = "Run", Area = new Rectangle(8, y, 90, 30), Color = Theme.Accent, HoverColor = Theme.AccentHover, OnClick = Run });
            Buttons.Add(new Button { Label = "Edit", Area = new Rectangle(106, y, 90, 30), OnClick = () => CodeApp.Open(entries[selected]) });
            Buttons.Add(new Button { Label = "Make app file", Area = new Rectangle(204, y, 130, 30), OnClick = MakePackage });
            Buttons.Add(new Button { Label = "New program", Area = new Rectangle(Width - 138, y, 130, 30), OnClick = () => Desktop.Current.Open(new CodeApp()) });
            Refresh();
        }

        public override void Tick()
        {
            if (seenVersion != ProgramLibrary.Version || seenVolumes != Volumes.All.Count)
            {
                Refresh();
            }
        }

        public override void Scrolled(int lines)
        {
            scroll = Math.Clamp(scroll + lines, 0, Math.Max(0, entries.Count - VisibleRows));
            NeedsRedraw = true;
        }

        public override void KeyPressed(KeyEvent key)
        {
            switch (key.Key)
            {
                case Key.DownArrow:
                    Select(selected + 1);
                    break;
                case Key.UpArrow:
                    Select(selected - 1);
                    break;
                case Key.Enter:
                case Key.NumEnter:
                    Run();
                    break;
                case Key.F5:
                    Refresh();
                    break;
            }
        }

        protected override void Clicked(int x, int y)
        {
            int index = scroll + y / RowHeight;
            if (y >= VisibleRows * RowHeight || index >= entries.Count)
            {
                return;
            }

            if (index == selected)
            {
                Run();
            }
            else
            {
                Select(index);
            }
        }

        protected override void Draw(Canvas canvas)
        {
            canvas.Clear(Theme.Panel);
            for (int row = 0; row < VisibleRows && scroll + row < entries.Count; row++)
            {
                ProgramEntry entry = entries[scroll + row];
                Rectangle area = new Rectangle(0, row * RowHeight, Width, RowHeight);
                if (scroll + row == selected)
                {
                    Theme.Fill(canvas, Theme.Hover, area);
                }

                Theme.TextLeft(canvas, Theme.Fit(entry.Name, Theme.Sans, Theme.Normal, PlaceLeft - 24), Theme.Sans, Theme.Normal, Theme.Text, 14, area);
                Theme.TextLeft(canvas, entry.Place, Theme.Sans, Theme.Small, Theme.Muted, PlaceLeft, area);
            }
        }

        private void Run()
        {
            ProgramEntry entry = entries[selected];
            try
            {
                string folder = entry.Path != null ? FileTools.Parent(entry.Path) : ProgramLibrary.DefaultFolder;
                ProgramConsole.Start(entry.Name, ProgramLibrary.Open(entry).Text, folder);
            }
            catch (Exception e)
            {
                Desktop.Current.ShowToast(e.Message);
            }
        }

        /// <summary>Turns a program into a .sanapp file, which anyone with sanCore can install.</summary>
        private void MakePackage()
        {
            ProgramEntry entry = entries[selected];
            try
            {
                if (entry.App != null)
                {
                    Desktop.Current.ShowToast(entry.Name + " is an app already");
                    return;
                }

                AppInfo info = new AppInfo { Id = AppInfo.IdFor("me", entry.Name), Name = entry.Name, Publisher = "Made with sanCore", Description = "Made with sanCore Code" };
                byte[] source = Encoding.UTF8.GetBytes(ProgramLibrary.Open(entry).Text);
                string folder = Volumes.ForSaving.Path;
                string path = FileTools.FreePath(folder, entry.Name + AppPackage.Extension);
                File.WriteAllBytes(path, AppPackage.Write(info, new Dictionary<string, byte[]> { [info.Main] = source }));
                Desktop.Current.ShowToast("Made " + path + ". Open it in Files to install it.");
            }
            catch (Exception e)
            {
                Desktop.Current.ShowToast(e.Message);
            }
        }

        private void Select(int index)
        {
            selected = Math.Clamp(index, 0, entries.Count - 1);
            scroll = Math.Clamp(scroll, Math.Max(0, selected - VisibleRows + 1), selected);
            NeedsRedraw = true;
        }

        private void Refresh()
        {
            entries = ProgramLibrary.List();
            seenVersion = ProgramLibrary.Version;
            seenVolumes = Volumes.All.Count;
            scroll = 0;
            Select(selected);
        }
    }
}
