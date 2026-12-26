/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System;
using System.Collections.Generic;
using System.Drawing;
using Cosmos.Kernel.System.Graphics;
using Cosmos.Kernel.System.Input;
using sanCore.gui;
using sanCore.hardware;

namespace sanCore.apps
{
    /// <summary>The device manager. The list refreshes every second, so plugging in USB shows up live.</summary>
    public sealed class DevicesApp : Window
    {
        private const int SidebarWidth = 150;
        private const int FilterHeight = 34;
        private const int RowHeight = 52;
        private const int HeaderHeight = 40;

        private static readonly (string Label, DeviceCategory? Category)[] filters =
        {
            ("All devices", null),
            ("USB", DeviceCategory.Usb),
            ("Input", DeviceCategory.Input),
            ("Storage", DeviceCategory.Storage),
            ("Network", DeviceCategory.Network),
            ("Display", DeviceCategory.Display),
            ("Sound", DeviceCategory.Audio),
            ("System", DeviceCategory.System),
        };

        private List<DeviceEntry> devices = new List<DeviceEntry>();
        private int filter;
        private int scroll;

        public DevicesApp() : base("Devices", 680, 440)
        {
            for (int i = 0; i < filters.Length; i++)
            {
                int index = i;
                Buttons.Add(new Button
                {
                    Label = filters[i].Label,
                    Area = new Rectangle(6, 6 + i * (FilterHeight + 4), SidebarWidth - 12, FilterHeight),
                    OnClick = () => ShowFilter(index),
                });
            }

            ShowFilter(0);
        }

        private int VisibleRows => (Surface.Height - HeaderHeight) / RowHeight;

        public override void Tick() => Refresh();

        public override void Scrolled(int lines) => ScrollBy(lines);

        public override void KeyPressed(KeyEvent key)
        {
            switch (key.Key)
            {
                case Key.DownArrow:
                    ScrollBy(1);
                    break;
                case Key.UpArrow:
                    ScrollBy(-1);
                    break;
                case Key.PageDown:
                    ScrollBy(VisibleRows);
                    break;
                case Key.PageUp:
                    ScrollBy(-VisibleRows);
                    break;
                case Key.Tab:
                    ShowFilter((filter + 1) % filters.Length);
                    break;
            }
        }

        protected override void Draw(Canvas canvas)
        {
            canvas.Clear(Theme.Panel);
            Theme.Fill(canvas, Theme.Background, new Rectangle(SidebarWidth, 0, Width - SidebarWidth, Surface.Height));

            int working = 0;
            foreach (DeviceEntry device in devices)
            {
                working += device.IsWorking ? 1 : 0;
            }

            Rectangle header = new Rectangle(SidebarWidth, 0, Width - SidebarWidth, HeaderHeight);
            string summary = devices.Count == 0
                ? "Nothing found here"
                : $"{devices.Count} found, {working} working";
            Theme.TextLeft(canvas, summary, Theme.Bold, Theme.Normal, Theme.Text, header.X + 16, header);

            for (int i = 0; i < VisibleRows && scroll + i < devices.Count; i++)
            {
                DrawRow(canvas, devices[scroll + i], HeaderHeight + i * RowHeight);
            }

            if (devices.Count > VisibleRows)
            {
                int track = VisibleRows * RowHeight;
                int thumb = track * VisibleRows / devices.Count;
                int top = HeaderHeight + (track - thumb) * scroll / (devices.Count - VisibleRows);
                Theme.Fill(canvas, Theme.Border, new Rectangle(Width - 8, top, 4, thumb));
            }
        }

        private void DrawRow(Canvas canvas, DeviceEntry device, int y)
        {
            int left = SidebarWidth + 16;
            int textWidth = Width - left - 40;
            canvas.DrawFilledCircle(device.IsWorking ? Theme.Good : Theme.Border, left + 5, y + 16, 5);

            string details = device.Status + "  •  " + device.Path + "  •  " + device.Details;
            canvas.DrawString(Theme.Fit(device.Name, Theme.Sans, Theme.Normal, textWidth), Theme.Sans, Theme.Normal, Theme.Text, left + 22, y + 6);
            canvas.DrawString(Theme.Fit(details, Theme.Sans, 12, textWidth), Theme.Sans, 12, Theme.Muted, left + 22, y + 27);
        }

        private void ShowFilter(int index)
        {
            filter = index;
            scroll = 0;
            for (int i = 0; i < Buttons.Count; i++)
            {
                Buttons[i].Color = i == index ? Theme.Accent : Theme.Raised;
                Buttons[i].HoverColor = i == index ? Theme.AccentHover : Theme.Hover;
            }

            Refresh();
        }

        private void Refresh()
        {
            DeviceCategory? wanted = filters[filter].Category;
            devices = DeviceCatalog.Scan();
            devices.RemoveAll(d => wanted != null && d.Category != wanted && !(wanted == DeviceCategory.Usb && d.IsUsb));
            ScrollBy(0);
        }

        private void ScrollBy(int rows)
        {
            scroll = Math.Clamp(scroll + rows, 0, Math.Max(0, devices.Count - VisibleRows));
            NeedsRedraw = true;
        }
    }
}
