/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using Cosmos.Kernel.HAL.Devices.Network;
using Cosmos.Kernel.System.Network;
using Cosmos.Kernel.System.Network.Protocols.Arp;
using Cosmos.Kernel.System.Network.Protocols.Dns;
using Cosmos.Kernel.System.Network.Protocols.Tcp;
using Network = sanCore.core.Network;

namespace sanCore.security
{
    /// <summary>Tools that look at the network: who is there, and which doors are open. They run on a background thread.</summary>
    public static class ScanTools
    {
        public const int MaxPorts = 1024;

        private const int HostsInScan = 254;
        private const int ArpRounds = 2;
        private const int ArpBurst = 32;
        private const int ArpPauseMs = 50;
        private const int ArpAnswerMs = 1000;
        private const int PingCount = 4;
        private const int PingTimeoutMs = 2000;
        private const int PingPauseMs = 500;
        private const int DnsTimeoutMs = 4000;
        private const int ConnectionsAtOnce = 16;
        private const int ConnectTimeoutMs = 1500;
        private const int BannerTimeoutMs = 700;
        private const int BannerLength = 80;
        private const int PollMs = 10;

        private static readonly (int Port, string Name, string Advice)[] knownPorts =
        {
            (21, "FTP files", "sends passwords unencrypted"),
            (22, "SSH remote login", null),
            (23, "Telnet remote login", "sends passwords unencrypted, use SSH"),
            (25, "SMTP mail", null),
            (53, "DNS names", null),
            (80, "Web, not encrypted", null),
            (110, "POP3 mail", "often without encryption"),
            (111, "RPC", "rarely needed, close it if you can"),
            (135, "Windows RPC", "keep this off the internet"),
            (139, "Windows file sharing, old", "keep this off the internet"),
            (143, "IMAP mail", null),
            (443, "Web, encrypted", null),
            (445, "Windows file sharing", "keep this off the internet"),
            (465, "Mail, encrypted", null),
            (587, "Mail", null),
            (631, "Printer", null),
            (993, "IMAP mail, encrypted", null),
            (995, "POP3 mail, encrypted", null),
            (1433, "SQL Server database", "should not be open to others"),
            (1883, "MQTT smart home", "often without a password"),
            (2049, "NFS files", "check who may connect"),
            (3000, "Web, development", null),
            (3306, "MySQL database", "should not be open to others"),
            (3389, "Windows remote desktop", "keep this off the internet"),
            (5000, "Web or device", null),
            (5432, "PostgreSQL database", "should not be open to others"),
            (5900, "VNC remote screen", "check that it has a strong password"),
            (6379, "Redis database", "has no password unless you set one"),
            (8000, "Web, other", null),
            (8080, "Web, other", null),
            (8443, "Web, other, encrypted", null),
            (9000, "Web or device", null),
            (9100, "Printer", null),
            (9200, "Elasticsearch database", "should not be open to others"),
            (11211, "Memcached", "should not be open to others"),
            (25565, "Minecraft", null),
            (27017, "MongoDB database", "should not be open to others"),
        };

        /// <summary>Finds every device on the wired network this PC is on, by asking each address for its hardware address.</summary>
        public static void ScanNetwork(ToolRun run)
        {
            RequireConnection();
            Address own = Network.Config.Address;
            byte[] parts = own.ToBytes().ToArray();
            INetworkDevice device = NetworkManager.PrimaryDevice;
            run.StartCells(HostsInScan);
            run.Print($"Looking for devices on {parts[0]}.{parts[1]}.{parts[2]}.1 to {HostsInScan}...", ConsoleColor.DarkGray);

            Address[] hosts = new Address[HostsInScan];
            for (int i = 0; i < hosts.Length; i++)
            {
                hosts[i] = new Address4(parts[0], parts[1], parts[2], (byte)(i + 1));
                if (!hosts[i].Equals(own))
                {
                    Forget(hosts[i]);
                }
            }

            int found = 0;
            for (int round = 0; round < ArpRounds; round++)
            {
                for (int i = 0; i < hosts.Length && !run.IsCancelled; i++)
                {
                    if (run.Cells[i] == CellState.Waiting && !hosts[i].Equals(own))
                    {
                        ArpRequestEthernet request = new ArpRequestEthernet(device.MacAddress, own, MacAddress.Broadcast, hosts[i], MacAddress.None);
                        device.Send(request.RawData, request.RawData.Length);
                    }

                    if (i % ArpBurst == ArpBurst - 1)
                    {
                        Thread.Sleep(ArpPauseMs);
                        found += Collect(run, hosts, own, device);
                    }
                }

                long until = Environment.TickCount64 + ArpAnswerMs;
                while (Environment.TickCount64 < until && !run.IsCancelled)
                {
                    Thread.Sleep(ArpPauseMs);
                    found += Collect(run, hosts, own, device);
                }
            }

            for (int i = 0; i < hosts.Length; i++)
            {
                if (run.Cells[i] == CellState.Waiting)
                {
                    run.Cells[i] = CellState.Nothing;
                }
            }

            run.Print(found == 1 ? "1 device found." : found + " devices found.", ConsoleColor.Green);
        }

        public static void Ping(ToolRun run, string host)
        {
            Address address = Resolve(run, host);
            using IcmpClient client = new IcmpClient();
            client.Connect(address);
            int answers = 0;
            for (ushort number = 1; number <= PingCount && !run.IsCancelled; number++)
            {
                long start = Stopwatch.GetTimestamp();
                client.SendEcho(1, number);
                EndPoint source = new EndPoint(Address4.Zero, 0);
                if (client.Receive(ref source, PingTimeoutMs) >= 0)
                {
                    answers++;
                    run.Print($"Answer {number} from {address} in {Stopwatch.GetElapsedTime(start).TotalMilliseconds:0} ms", ConsoleColor.Green);
                }
                else
                {
                    run.Print($"No answer {number}", ConsoleColor.Red);
                }

                Thread.Sleep(PingPauseMs);
            }

            run.Print(answers == 0 ? "No answers. Some devices ignore pings, so it may still be there." : $"{answers} of {PingCount} answered.");
        }

        public static void Lookup(ToolRun run, string name)
        {
            RequireConnection();
            if (name == "")
            {
                throw new IOException("Type a name, such as example.com");
            }

            int count = 0;
            foreach ((ushort type, string label) in new[] { (DnsRecordType.A, "IPv4"), (DnsRecordType.AAAA, "IPv6") })
            {
                foreach (Address address in Query(name, type))
                {
                    run.Print($"{label}  {address}", ConsoleColor.Green);
                    count++;
                }
            }

            if (count == 0)
            {
                run.Print($"{name} has no address.", ConsoleColor.Red);
            }
        }

        /// <summary>Tries to connect to ports of one computer. An open port gets a moment to say what it is.</summary>
        public static void ScanPorts(ToolRun run, string host, int[] ports)
        {
            Address address = Resolve(run, host);
            run.StartCells(ports.Length);
            run.Print($"Trying {ports.Length} ports on {address}...", ConsoleColor.DarkGray);

            List<PortTry> busy = new List<PortTry>();
            int next = 0;
            int open = 0;
            int blocked = 0;
            try
            {
                while ((next < ports.Length || busy.Count > 0) && !run.IsCancelled)
                {
                    while (next < ports.Length && busy.Count < ConnectionsAtOnce)
                    {
                        busy.Add(new PortTry(address, ports[next], next));
                        next++;
                    }

                    Thread.Sleep(PollMs);
                    for (int i = busy.Count - 1; i >= 0; i--)
                    {
                        PortTry attempt = busy[i];
                        if (!attempt.IsFinished())
                        {
                            continue;
                        }

                        attempt.Close();
                        busy.RemoveAt(i);
                        run.Cells[attempt.Index] = attempt.Result;
                        if (attempt.Result == CellState.Found)
                        {
                            open++;
                            PrintOpen(run, attempt);
                        }
                        else if (attempt.Result == CellState.Blocked)
                        {
                            blocked++;
                        }
                    }
                }
            }
            finally
            {
                foreach (PortTry attempt in busy)
                {
                    attempt.Close();
                }
            }

            if (!run.IsCancelled)
            {
                run.Print($"{open} open, {ports.Length - open - blocked} closed, {blocked} gave no answer.");
            }
        }

        /// <summary>Reads "80", "22,80,443" or "1-1000". Nothing means the well-known ports.</summary>
        public static int[] ParsePorts(string text)
        {
            if (text == "")
            {
                return Array.ConvertAll(knownPorts, known => known.Port);
            }

            SortedSet<int> ports = new SortedSet<int>();
            foreach (string part in text.Split(','))
            {
                string[] ends = part.Split('-');
                if (ends.Length > 2 || !TryPort(ends[0], out int first) || !TryPort(ends[ends.Length - 1], out int last) || last < first)
                {
                    throw new IOException("Type ports like 80, or 22,80,443, or 1-1000");
                }

                if (last - first >= MaxPorts)
                {
                    throw new IOException($"At most {MaxPorts} ports at a time");
                }

                for (int port = first; port <= last; port++)
                {
                    ports.Add(port);
                }
            }

            if (ports.Count > MaxPorts)
            {
                throw new IOException($"At most {MaxPorts} ports at a time");
            }

            int[] result = new int[ports.Count];
            ports.CopyTo(result);
            return result;
        }

        private static bool TryPort(string text, out int port) => int.TryParse(text.Trim(), out port) && port is > 0 and <= 65535;

        private static void PrintOpen(ToolRun run, PortTry attempt)
        {
            (int _, string name, string advice) = Array.Find(knownPorts, known => known.Port == attempt.Port);
            string line = $"Port {attempt.Port} is open";
            line += name != null ? $"  {name}" : "";
            line += attempt.Banner != "" ? $"  \"{attempt.Banner}\"" : "";
            run.Print(line, ConsoleColor.Green);
            if (advice != null)
            {
                run.Print("    Advice: " + advice, ConsoleColor.Yellow);
            }
        }

        private static void RequireConnection()
        {
            if (!Network.IsConnected)
            {
                throw new IOException(Network.Status);
            }
        }

        private static Address Resolve(ToolRun run, string host)
        {
            RequireConnection();
            if (host == "")
            {
                throw new IOException("Type a name or an address, such as 192.168.1.1");
            }

            Address address = Address4.Parse(host, AddressNumericStyle.Dec);
            if (address != null)
            {
                return address;
            }

            List<Address> found = Query(host, DnsRecordType.A);
            if (found.Count == 0)
            {
                throw new IOException($"I cannot find {host}");
            }

            run.Print($"{host} is {found[0]}", ConsoleColor.DarkGray);
            return found[0];
        }

        private static List<Address> Query(string name, ushort type)
        {
            if (DnsConfig.Nameservers.Count == 0)
            {
                throw new IOException("The network gave no DNS server");
            }

            using DnsClient client = new DnsClient();
            client.Connect(DnsConfig.Nameservers[0]);
            client.SendQuery(name, type);
            return client.ReceiveAll(DnsTimeoutMs) ?? new List<Address>();
        }

        private static void Forget(Address address)
        {
            using (NetworkStackLock.Enter())
            {
                ArpCache.Cache?.Remove(address);
            }
        }

        private static int Collect(ToolRun run, Address[] hosts, Address own, INetworkDevice device)
        {
            int found = 0;
            for (int i = 0; i < hosts.Length; i++)
            {
                if (run.Cells[i] != CellState.Waiting)
                {
                    continue;
                }

                bool isOwn = hosts[i].Equals(own);
                MacAddress hardware;
                using (NetworkStackLock.Enter())
                {
                    hardware = isOwn ? device.MacAddress : ArpCache.Resolve(hosts[i]);
                }

                if (hardware != null)
                {
                    found++;
                    run.Cells[i] = CellState.Found;
                    string note = isOwn ? "  this PC" : hosts[i].Equals(Network.Config?.DefaultGateway) ? "  router" : "";
                    run.Print($"{hosts[i].ToString().PadRight(16)} {hardware}{note}", ConsoleColor.Green);
                }
            }

            return found;
        }

        /// <summary>
        /// One connection attempt. It uses the TCP layer itself, because a socket
        /// always waits 5 seconds for an answer and needs a thread to wait on.
        /// </summary>
        private sealed class PortTry
        {
            public readonly int Port;
            public readonly int Index;
            private readonly TcpConnection connection;
            private long until;
            private bool isOpen;

            public PortTry(Address address, int port, int index)
            {
                const uint FirstSequence = 1000;

                Port = port;
                Index = index;
                ushort localPort = TcpConnection.GetDynamicPort();
                connection = TcpConnection.CreateConnection(localPort, (ushort)port, Network.Config.Address, address);
                connection.TCB.SndUna = FirstSequence;
                connection.TCB.SndNxt = FirstSequence;
                connection.TCB.ISS = FirstSequence;
                connection.TCB.SndWnd = TcpConnection.TcpWindowSize;
                connection.TCB.RcvWnd = TcpConnection.TcpWindowSize;
                connection.Status = Status.SYN_SENT;
                connection.SendEmptyPacket(TcpFlags.SYN);
                until = Environment.TickCount64 + ConnectTimeoutMs;
            }

            public CellState Result { get; private set; }
            public string Banner { get; private set; } = "";

            public bool IsFinished()
            {
                bool isLate = Environment.TickCount64 >= until;
                if (!isOpen)
                {
                    if (connection.Status == Status.SYN_SENT)
                    {
                        Result = CellState.Blocked;
                        return isLate;
                    }

                    if (connection.Status == Status.CLOSED)
                    {
                        Result = CellState.Nothing;
                        return true;
                    }

                    isOpen = true;
                    Result = CellState.Found;
                    until = Environment.TickCount64 + BannerTimeoutMs;
                    return false;
                }

                if (connection.DataLength > 0)
                {
                    ReadBanner();
                    return true;
                }

                return isLate || connection.Status != Status.ESTABLISHED;
            }

            public void Close()
            {
                if (connection.Status is Status.ESTABLISHED or Status.CLOSE_WAIT)
                {
                    connection.BeginClose();
                }

                if (connection.Status is Status.CLOSED or Status.SYN_SENT)
                {
                    TcpConnection.RemoveConnection(connection);
                }
                else
                {
                    // The rest of the goodbye happens by itself
                    connection.Detached = true;
                }
            }

            private void ReadBanner()
            {
                byte[] data = new byte[BannerLength];
                int length = connection.ReadData(data);
                StringBuilder text = new StringBuilder();
                for (int i = 0; i < length && data[i] != '\n'; i++)
                {
                    if (data[i] is >= 32 and < 127)
                    {
                        text.Append((char)data[i]);
                    }
                }

                Banner = text.ToString().Trim();
            }
        }
    }
}
