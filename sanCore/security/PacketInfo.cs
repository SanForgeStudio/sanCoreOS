/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System;
using System.Text;

namespace sanCore.security
{
    /// <summary>One network packet, with its headers read. Packets come from strangers, so nothing in them is trusted.</summary>
    public sealed class PacketInfo
    {
        private const int EthernetHeader = 14;
        private const int MaxInfoLength = 100;

        public readonly byte[] Data;
        public readonly int FullLength;
        public readonly DateTime Time;
        public readonly bool IsOutgoing;

        public PacketInfo(byte[] data, int fullLength, DateTime time, bool isOutgoing)
        {
            Data = data;
            FullLength = fullLength;
            Time = time;
            IsOutgoing = isOutgoing;
            Read();
        }

        public string Kind { get; private set; } = "Other";
        public string From { get; private set; } = "";
        public string To { get; private set; } = "";
        public string Info { get; private set; } = "";

        public bool Matches(string filter)
            => filter == ""
            || Kind.Contains(filter, StringComparison.OrdinalIgnoreCase)
            || From.Contains(filter, StringComparison.OrdinalIgnoreCase)
            || To.Contains(filter, StringComparison.OrdinalIgnoreCase)
            || Info.Contains(filter, StringComparison.OrdinalIgnoreCase);

        private void Read()
        {
            if (!Has(0, EthernetHeader))
            {
                return;
            }

            To = Hardware(0);
            From = Hardware(6);
            switch (Word(12))
            {
                case 0x0806 when Has(EthernetHeader, 28):
                    ReadArp();
                    break;
                case 0x0800 when Has(EthernetHeader, 20):
                    ReadIPv4();
                    break;
                case 0x86DD when Has(EthernetHeader, 40):
                    Kind = "IPv6";
                    From = IPv6(EthernetHeader + 8);
                    To = IPv6(EthernetHeader + 24);
                    ReadInner(Data[EthernetHeader + 6], EthernetHeader + 40, true);
                    break;
                default:
                    Info = $"Type {Word(12):X4}";
                    break;
            }
        }

        private void ReadArp()
        {
            Kind = "ARP";
            string sender = IPv4(EthernetHeader + 14);
            string target = IPv4(EthernetHeader + 24);
            Info = Word(EthernetHeader + 6) == 1 ? $"Who has {target}? Tell {sender}" : $"{sender} is at {Hardware(EthernetHeader + 8)}";
        }

        private void ReadIPv4()
        {
            Kind = "IPv4";
            From = IPv4(EthernetHeader + 12);
            To = IPv4(EthernetHeader + 16);
            int headerLength = (Data[EthernetHeader] & 0x0F) * 4;
            bool isLaterFragment = (Word(EthernetHeader + 6) & 0x1FFF) != 0;
            if (headerLength >= 20 && !isLaterFragment)
            {
                ReadInner(Data[EthernetHeader + 9], EthernetHeader + headerLength, false);
            }
            else
            {
                Info = "Part of a larger packet";
            }
        }

        private void ReadInner(byte protocol, int at, bool isIPv6)
        {
            switch (protocol)
            {
                case 1 when !isIPv6 && Has(at, 2):
                    Kind = "ICMP";
                    Info = Data[at] switch
                    {
                        0 => "Ping answer",
                        3 => "Cannot be reached",
                        8 => "Ping",
                        11 => "Took too many steps",
                        _ => "Type " + Data[at],
                    };
                    break;
                case 58 when isIPv6 && Has(at, 2):
                    Kind = "ICMPv6";
                    Info = "Type " + Data[at];
                    break;
                case 6 when Has(at, 20):
                    ReadTcp(at);
                    break;
                case 17 when Has(at, 8):
                    ReadUdp(at);
                    break;
                default:
                    Info = "Protocol " + protocol;
                    break;
            }
        }

        private void ReadTcp(int at)
        {
            Kind = "TCP";
            byte flags = Data[at + 13];
            StringBuilder names = new StringBuilder();
            string[] flagNames = { "FIN", "SYN", "RST", "PSH", "ACK" };
            for (int i = 0; i < flagNames.Length; i++)
            {
                if ((flags & (1 << i)) != 0)
                {
                    names.Append(names.Length > 0 ? " " : "").Append(flagNames[i]);
                }
            }

            int payload = at + (Data[at + 12] >> 4) * 4;
            Info = $"{Word(at)} to {Word(at + 2)}  {names}";
            string line = FirstLine(payload);
            if (line.StartsWith("GET ", StringComparison.Ordinal) || line.StartsWith("POST ", StringComparison.Ordinal) || line.StartsWith("HTTP/", StringComparison.Ordinal))
            {
                Kind = "HTTP";
                Info = line;
            }
            else if (Has(payload, 3) && Data[payload] is >= 20 and <= 23 && Data[payload + 1] == 3)
            {
                Kind = "TLS";
                Info += Data[payload] == 23 ? "  encrypted data" : "  handshake";
            }
        }

        private void ReadUdp(int at)
        {
            Kind = "UDP";
            int from = Word(at);
            int to = Word(at + 2);
            Info = $"{from} to {to}";
            if ((from == 53 || to == 53) && Has(at + 8, 12))
            {
                Kind = "DNS";
                bool isAnswer = (Data[at + 10] & 0x80) != 0;
                Info = (isAnswer ? "Answer for " : "Where is ") + DomainName(at + 20);
            }
            else if (from is 67 or 68)
            {
                Kind = "DHCP";
                Info = from == 68 ? "Asking for an address" : "Address from the router";
            }
        }

        private string DomainName(int at)
        {
            StringBuilder name = new StringBuilder();
            while (Has(at, 1) && Data[at] is > 0 and < 64 && Has(at, Data[at] + 1) && name.Length < MaxInfoLength)
            {
                name.Append(name.Length > 0 ? "." : "");
                for (int i = 1; i <= Data[at]; i++)
                {
                    name.Append(Printable(Data[at + i]));
                }

                at += Data[at] + 1;
            }

            return name.ToString();
        }

        private string FirstLine(int at)
        {
            StringBuilder line = new StringBuilder();
            while (Has(at, 1) && Data[at] is not ((byte)'\r' or (byte)'\n') && line.Length < MaxInfoLength)
            {
                line.Append(Printable(Data[at++]));
            }

            return line.ToString();
        }

        private static char Printable(byte value) => value is >= 32 and < 127 ? (char)value : '.';

        private bool Has(int at, int count) => at >= 0 && at + count <= Data.Length;

        private int Word(int at) => (Data[at] << 8) | Data[at + 1];

        private string IPv4(int at) => $"{Data[at]}.{Data[at + 1]}.{Data[at + 2]}.{Data[at + 3]}";

        private string IPv6(int at)
        {
            StringBuilder text = new StringBuilder();
            for (int i = 0; i < 16; i += 2)
            {
                text.Append(i > 0 ? ":" : "").Append(Word(at + i).ToString("x"));
            }

            return text.ToString();
        }

        private string Hardware(int at) => BitConverter.ToString(Data, at, 6).Replace('-', ':');
    }
}
