/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System;
using sanCore.core;
using sanCore.hardware;

namespace sanCore.commands
{
    public static class HardwareProfiler
    {
        public static void RunSystemCheck()
        {
            Term.ForegroundColor = ConsoleColor.Yellow;
            Term.WriteLine("System Check Report");
            Term.WriteLine("-------------------");
            Term.ResetColor();

            Term.WriteLine($"CPU: {SystemInfo.CpuName}");
            Term.WriteLine($"Total RAM: {SystemInfo.TotalMemoryMB} MB");
            Term.WriteLine($"Free RAM: {SystemInfo.FreeMemoryMB} MB");
            Term.WriteLine($"Devices: {DeviceCatalog.Scan().Count} found");
            Term.WriteLine("-------------------");
        }

        public static void ListDevices()
        {
            foreach (DeviceEntry device in DeviceCatalog.Scan())
            {
                Term.ForegroundColor = device.IsWorking ? ConsoleColor.Green : ConsoleColor.DarkGray;
                Term.Write(device.IsWorking ? "[ok] " : "[--] ");
                Term.ResetColor();
                Term.WriteLine($"{device.Name} ({device.Path})");
            }

            Term.WriteLine("[ok] working, [--] recognised but no driver yet");
        }
    }
}
