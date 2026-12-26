/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System;
using System.Collections.Generic;
using System.Globalization;
using Cosmos.Kernel.System.Diagnostics;
using Cosmos.Kernel.System.Graphics;

namespace sanCore.hardware
{
    public enum DeviceCategory
    {
        Usb,
        Input,
        Storage,
        Network,
        Display,
        Audio,
        System,
    }

    public sealed class DeviceEntry
    {
        public string Path;
        public string Name;
        public string Details;
        public string Driver;
        public DeviceCategory Category;
        public bool IsUsb;

        /// <summary>Why the device works without a driver of its own, or null when it does need one.</summary>
        public string WithoutDriver;

        public bool IsWorking => Driver != null || WithoutDriver != null;

        public string Status => Driver != null ? "Driver " + Driver : WithoutDriver ?? "No driver yet";
    }

    /// <summary>
    /// Turns the numbers PCI and USB devices identify themselves with into names
    /// a person can read. The list is read live, so a USB device shows up or
    /// disappears as it is plugged in or pulled out.
    /// </summary>
    public static class DeviceCatalog
    {
        public static List<DeviceEntry> Scan()
        {
            List<DeviceEntry> devices = new List<DeviceEntry>();
            for (int i = 0; DriverDiagnostics.TryGetNode(i, out DeviceNodeInfo node); i++)
            {
                if (node.State != DeviceNodeState.Retracted)
                {
                    devices.Add(Describe(node));
                }
            }

            return devices;
        }

        private static DeviceEntry Describe(DeviceNodeInfo node)
        {
            DeviceEntry device = new DeviceEntry
            {
                Path = node.Path,
                Details = node.Description,
                Driver = node.State == DeviceNodeState.Bound ? node.DriverName : null,
                Category = DeviceCategory.System,
                Name = node.Description,
            };

            switch (node.BusName)
            {
                case "pci":
                    // "8086:10d3 class 02.00.00"
                    DescribePci(device, ReadClass(node.Description, node.Description.IndexOf("class ")));
                    device.Name = WithVendor(node.Description, device.Name);
                    if (device.Category == DeviceCategory.Display && DisplayManager.Primary != null)
                    {
                        device.WithoutDriver = "Runs through the firmware";
                    }
                    else if (device.Name.EndsWith("bridge"))
                    {
                        device.WithoutDriver = "Needs no driver";
                    }

                    break;

                case "usb":
                    // "046d:c52b class 00.00.00 interface 0 class 03.01.02": the interface class says what it does
                    device.IsUsb = true;
                    DescribeUsb(device, ReadClass(node.Description, node.Description.LastIndexOf("class ")));
                    device.Name = WithVendor(node.Description, device.Name);
                    break;

                case "ps2":
                    device.Category = DeviceCategory.Input;
                    device.Name = node.Description.Contains("kbd") ? "PS/2 keyboard" : "PS/2 mouse port";
                    break;

                case "virtio":
                    device.Name = "Virtual device, " + node.Description;
                    break;

                case "platform":
                    device.Name = node.Path.Contains("i8042") ? "Keyboard and mouse controller"
                        : node.Path.Contains("pci@") ? "PCI bus"
                        : "Built-in device, " + node.Description;
                    break;
            }

            return device;
        }

        private static void DescribePci(DeviceEntry device, (int Class, int Sub, int Interface) id)
        {
            (device.Category, device.Name) = (id.Class, id.Sub) switch
            {
                (0x01, 0x01) => (DeviceCategory.Storage, "IDE controller"),
                (0x01, 0x04) => (DeviceCategory.Storage, "RAID controller"),
                (0x01, 0x06) => (DeviceCategory.Storage, "SATA controller"),
                (0x01, 0x08) => (DeviceCategory.Storage, "NVMe drive"),
                (0x01, _) => (DeviceCategory.Storage, "Storage controller"),
                (0x02, 0x00) => (DeviceCategory.Network, "Ethernet adapter"),
                (0x02, 0x80) => (DeviceCategory.Network, "Wireless adapter"),
                (0x02, _) => (DeviceCategory.Network, "Network adapter"),
                (0x03, _) => (DeviceCategory.Display, "Graphics adapter"),
                (0x04, 0x01) or (0x04, 0x03) => (DeviceCategory.Audio, "Sound card"),
                (0x04, _) => (DeviceCategory.Audio, "Multimedia device"),
                (0x05, _) => (DeviceCategory.System, "Memory controller"),
                (0x06, 0x00) => (DeviceCategory.System, "Host bridge"),
                (0x06, 0x01) => (DeviceCategory.System, "ISA bridge"),
                (0x06, 0x04) => (DeviceCategory.System, "PCI bridge"),
                (0x06, _) => (DeviceCategory.System, "Bridge"),
                (0x07, _) => (DeviceCategory.System, "Communication controller"),
                (0x08, _) => (DeviceCategory.System, "System peripheral"),
                (0x0C, 0x03) => (DeviceCategory.Usb, UsbControllerName(id.Interface)),
                (0x0C, 0x05) => (DeviceCategory.System, "SMBus controller"),
                (0x0D, _) => (DeviceCategory.Network, "Wireless controller"),
                (0x10, _) => (DeviceCategory.System, "Encryption controller"),
                (0x11, _) => (DeviceCategory.System, "Signal processing controller"),
                _ => (DeviceCategory.System, "PCI device"),
            };
        }

        private static string UsbControllerName(int programmingInterface) => programmingInterface switch
        {
            0x00 => "USB 1.1 controller (UHCI)",
            0x10 => "USB 1.1 controller (OHCI)",
            0x20 => "USB 2.0 controller (EHCI)",
            0x30 => "USB 3 controller (xHCI)",
            0x40 => "USB4 controller",
            _ => "USB controller",
        };

        private static void DescribeUsb(DeviceEntry device, (int Class, int Sub, int Interface) id)
        {
            // Every USB device is listed under USB as well, whatever its own category
            (device.Category, device.Name) = (id.Class, id.Sub, id.Interface) switch
            {
                (0x01, _, _) => (DeviceCategory.Audio, "USB audio"),
                (0x02, _, _) or (0x0A, _, _) => (DeviceCategory.Network, "USB communication device"),
                (0x03, 0x01, 0x01) => (DeviceCategory.Input, "USB keyboard"),
                (0x03, 0x01, 0x02) => (DeviceCategory.Input, "USB mouse"),
                (0x03, _, _) => (DeviceCategory.Input, "USB input device"),
                (0x06, _, _) => (DeviceCategory.Usb, "USB camera or phone"),
                (0x07, _, _) => (DeviceCategory.Usb, "USB printer"),
                (0x08, _, _) => (DeviceCategory.Storage, "USB storage"),
                (0x09, _, _) => (DeviceCategory.Usb, "USB hub"),
                (0x0B, _, _) => (DeviceCategory.Usb, "USB smart card reader"),
                (0x0E, _, _) => (DeviceCategory.Usb, "USB webcam"),
                (0xE0, 0x01, 0x01) => (DeviceCategory.Network, "USB Bluetooth adapter"),
                (0xE0, _, _) => (DeviceCategory.Network, "USB wireless adapter"),
                _ => (DeviceCategory.Usb, "USB device"),
            };
        }

        /// <summary>Reads "class 0c.03.30" starting at <paramref name="start"/>; all -1 when it is not there.</summary>
        private static (int, int, int) ReadClass(string description, int start)
        {
            const int PrefixLength = 6;
            const int CodeLength = 8;

            if (start < 0 || description.Length < start + PrefixLength + CodeLength)
            {
                return (-1, -1, -1);
            }

            int code = start + PrefixLength;
            return (ReadHex(description, code, 2), ReadHex(description, code + 3, 2), ReadHex(description, code + 6, 2));
        }

        private static int ReadHex(string text, int start, int length)
            => int.TryParse(text.AsSpan(start, length), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int value) ? value : -1;

        /// <summary>Puts the maker in front of the name when the vendor number is a known one.</summary>
        private static string WithVendor(string description, string name)
        {
            string vendor = description.Length < 4 ? null : ReadHex(description, 0, 4) switch
            {
                0x8086 or 0x8087 => "Intel",
                0x1022 or 0x1002 => "AMD",
                0x10DE => "NVIDIA",
                0x10EC or 0x0BDA => "Realtek",
                0x14E4 or 0x0A5C => "Broadcom",
                0x168C => "Qualcomm Atheros",
                0x14C3 or 0x0E8D => "MediaTek",
                0x144D or 0x04E8 => "Samsung",
                0x15B7 or 0x0781 => "SanDisk",
                0x1912 or 0x045B => "Renesas",
                0x1B21 or 0x174C => "ASMedia",
                0x15AD or 0x0E0F => "VMware",
                0x80EE => "VirtualBox",
                0x1234 or 0x1B36 or 0x0627 or 0x46F4 => "QEMU",
                0x1AF4 => "Virtio",
                0x046D => "Logitech",
                0x045E => "Microsoft",
                0x05AC => "Apple",
                0x0951 => "Kingston",
                0x1532 => "Razer",
                0x1B1C => "Corsair",
                0x1038 => "SteelSeries",
                0x0930 => "Toshiba",
                0x05E3 => "Genesys Logic",
                0x413C => "Dell",
                0x03F0 => "HP",
                0x17EF => "Lenovo",
                _ => null,
            };

            return vendor == null ? name : vendor + " " + name;
        }
    }
}
