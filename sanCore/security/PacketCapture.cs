/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using Cosmos.Kernel.HAL.Devices.Network;
using Cosmos.Kernel.System.Network;

namespace sanCore.security
{
    /// <summary>
    /// Records the packets this PC sends and receives. It does not put the network
    /// card in a mode where it would also pick up traffic between other devices.
    /// </summary>
    public static class PacketCapture
    {
        private const int MaxPackets = 500;
        private const int MaxPacketBytes = 1514;

        private static readonly object gate = new object();
        private static readonly Queue<PacketInfo> packets = new Queue<PacketInfo>();
        private static readonly PacketReceivedHandler tap = Received;

        private static PacketReceivedHandler next;
        private static KitNetworkDevice device;
        private static INetworkInterface card;

        public static bool IsRunning { get; private set; }

        /// <summary>How many packets were seen since the start, also those already dropped from the list.</summary>
        public static int Count { get; private set; }

        public static void Start()
        {
            if (NetworkManager.PrimaryDevice is not KitNetworkDevice found)
            {
                throw new IOException("No supported network card");
            }

            device = found;
            lock (gate)
            {
                packets.Clear();
                Count = 0;
            }

            IsRunning = true;
            ref INetworkInterface network = ref CardOf(device);
            if (network is not SendingTap)
            {
                card = network;
                network = new SendingTap(card);
            }

            KeepListening();
        }

        /// <summary>The network stack installs its own handler again after a new address, so this is called every second.</summary>
        public static void KeepListening()
        {
            if (IsRunning && device.OnPacketReceived is { } current && current != tap)
            {
                next = current;
                device.OnPacketReceived = tap;
            }
        }

        public static void Stop()
        {
            if (!IsRunning)
            {
                return;
            }

            IsRunning = false;
            CardOf(device) = card;
            if (device.OnPacketReceived == tap)
            {
                device.OnPacketReceived = next;
            }
        }

        public static PacketInfo[] Snapshot()
        {
            lock (gate)
            {
                return packets.ToArray();
            }
        }

        /// <summary>The packets as a .pcap file, which programs such as Wireshark open.</summary>
        public static byte[] ToPcap(PacketInfo[] list)
        {
            using MemoryStream file = new MemoryStream();
            using BinaryWriter writer = new BinaryWriter(file);
            writer.Write(0xA1B2C3D4u);
            writer.Write((ushort)2);
            writer.Write((ushort)4);
            writer.Write(0);
            writer.Write(0);
            writer.Write(65535);
            writer.Write(1); // Ethernet
            foreach (PacketInfo packet in list)
            {
                TimeSpan sinceEpoch = packet.Time - DateTime.UnixEpoch;
                writer.Write((uint)sinceEpoch.TotalSeconds);
                writer.Write((uint)(sinceEpoch.Ticks / 10 % 1_000_000));
                writer.Write(packet.Data.Length);
                writer.Write(packet.FullLength);
                writer.Write(packet.Data);
            }

            writer.Flush();
            return file.ToArray();
        }

        private static void Received(byte[] data, int length)
        {
            Record(data.AsSpan(0, Math.Min(length, data.Length)), false);
            next(data, length);
        }

        private static void Record(ReadOnlySpan<byte> frame, bool isOutgoing)
        {
            if (!IsRunning)
            {
                return;
            }

            byte[] copy = frame.Slice(0, Math.Min(frame.Length, MaxPacketBytes)).ToArray();
            PacketInfo packet = new PacketInfo(copy, frame.Length, DateTime.Now, isOutgoing);
            lock (gate)
            {
                Count++;
                packets.Enqueue(packet);
                if (packets.Count > MaxPackets)
                {
                    packets.Dequeue();
                }
            }
        }

        [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_network")]
        private static extern ref INetworkInterface CardOf(KitNetworkDevice device);

        /// <summary>Stands between the network stack and the card, to see what is sent.</summary>
        private sealed class SendingTap : INetworkInterface
        {
            private readonly INetworkInterface inner;

            public SendingTap(INetworkInterface inner)
            {
                this.inner = inner;
            }

            public string Name => inner.Name;
            public MacAddress MacAddress => inner.MacAddress;
            public bool LinkUp => inner.LinkUp;

            public bool Transmit(ReadOnlySpan<byte> frame)
            {
                Record(frame, true);
                return inner.Transmit(frame);
            }
        }
    }
}
