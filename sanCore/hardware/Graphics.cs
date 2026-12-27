/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System;
using System.Collections.Generic;
using System.Linq;
using Cosmos.Kernel.HAL.Devices.Display;
using Cosmos.Kernel.System.Graphics;

namespace sanCore.hardware
{
    /// <summary>
    /// The graphics card. Cosmos has drivers for the built-in graphics of Intel
    /// Core and Ryzen 7000/9000 processors and for virtual machines; on any other
    /// card the picture comes from the PC's firmware, which works but is slower.
    /// </summary>
    public static class Graphics
    {
        private const int LeastWidth = 800;
        private const int LeastHeight = 600;

        private static IHardwareCursor cursor;

        public static bool HasDriver => DisplayManager.Primary is { IsFirmware: false };

        public static string DriverName => DisplayManager.Primary?.DriverName switch
        {
            null => "No screen",
            "IntelGraphicsDriver" => "Intel graphics driver",
            "AmdDcnDriver" => "AMD Radeon graphics driver",
            "VmwareSvgaDriver" => "VMware graphics driver",
            "VirtioGpuDriver" => "Virtio graphics driver",
            "firmware" => "Basic display driver",
            string other => other,
        };

        /// <summary>The screen sizes the driver can switch to. Most drivers keep the size the PC started with.</summary>
        public static List<Mode> Modes => Canvas.GetFullScreen().AvailableModes
            .Where(mode => mode.Width >= LeastWidth && mode.Height >= LeastHeight)
            .Distinct()
            .OrderBy(mode => mode.Width * mode.Height)
            .ToList();

        public static bool HasCursor => cursor != null;

        /// <summary>Hands the mouse pointer to the graphics card, which moves it without drawing the screen again.</summary>
        public static void SetCursor(int width, int height, uint[] pixels)
        {
            cursor = null;
            if (DisplayManager.Primary != null
                && DisplayManager.Primary.TryGetFacet(out IHardwareCursor found)
                && found.TryDefine(0, 0, width, height, pixels))
            {
                cursor = found;
            }
        }

        public static void MoveCursor(int x, int y, bool visible) => cursor?.Set(x, y, visible);
    }
}
