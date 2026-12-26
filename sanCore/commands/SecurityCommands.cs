/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using sanCore.core;
using sanCore.security;

namespace sanCore.commands
{
    /// <summary>The security tools as commands. Only scan systems that are yours or that you may test.</summary>
    public static class SecurityCommands
    {
        private const int HexRows = 16;
        private const int PacketPollMs = 50;

        private static readonly List<(ITermOutput Output, ToolRun Run)> running = new List<(ITermOutput, ToolRun)>();

        public static void ScanNetwork() => WithPermission(Permission.LocalNetwork, () => Start(ScanTools.ScanNetwork));

        public static void ScanPorts(string argument)
        {
            string[] parts = argument.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0)
            {
                Kernel.error("Usage: portscan 'address' '(ports, such as 22,80 or 1-1000)'");
                return;
            }

            int[] ports = ScanTools.ParsePorts(parts.Length > 1 ? parts[1].Trim() : "");
            WithPermission(parts[0], () => Start(run => ScanTools.ScanPorts(run, parts[0], ports)));
        }

        public static void Ping(string host) => Start(run => ScanTools.Ping(run, host));

        public static void Lookup(string name) => Start(run => ScanTools.Lookup(run, name));

        public static void CheckWebsite(string site) => Start(run => WebsiteCheck.Run(run, site));

        /// <summary>Lists packets as they come and go, until Ctrl+C.</summary>
        public static void ShowPackets(string filter)
        {
            if (PacketCapture.IsRunning)
            {
                Kernel.error("Packets are already being recorded");
                return;
            }

            PacketCapture.Start();
            Term.WriteLine("Showing packets. Press Ctrl+C to stop.");
            Start(run => FollowPackets(run, filter), PacketCapture.Stop);
        }

        public static void Hash(string path)
        {
            ITermOutput output = Term.Output;
            string full = ExistingFile(path);
            Background.RunSteps(
                FileInspector.Hash(full, hashes =>
                {
                    foreach ((string name, string value) in hashes)
                    {
                        output.Write($"{name,-8} {value}\n", ConsoleColor.Gray);
                    }
                }),
                error =>
                {
                    if (error != null)
                    {
                        output.Write(error.Message + "\n", ConsoleColor.Red);
                    }
                });
        }

        public static void ShowHex(string path)
        {
            byte[] start = new byte[HexRows * FileInspector.BytesPerRow];
            using FileStream file = new FileStream(ExistingFile(path), FileMode.Open, FileAccess.Read);
            int length = file.ReadAtLeast(start, start.Length, false);
            for (int at = 0; at < length; at += FileInspector.BytesPerRow)
            {
                Term.WriteLine(FileInspector.HexRow(at, start.AsSpan(at, Math.Min(FileInspector.BytesPerRow, length - at))));
            }

            Term.WriteLine($"{file.Length} bytes. Looks like: {FileInspector.KindOf(start.AsSpan(0, Math.Min(length, FileInspector.BytesPerRow)))}");
        }

        private static string ExistingFile(string path)
            => path != "" && File.Exists(path) ? Path.GetFullPath(path) : throw new IOException("Type the path of a file that exists");

        /// <summary>Stops the tools that print to this terminal.</summary>
        public static void StopIn(ITermOutput output)
        {
            foreach ((ITermOutput Output, ToolRun Run) entry in running)
            {
                if (entry.Output == output)
                {
                    entry.Run.Cancel();
                }
            }
        }

        private static void Start(Action<ToolRun> work, Action done = null)
        {
            ITermOutput output = Term.Output;
            running.RemoveAll(entry => entry.Run.IsDone);
            running.Add((output, ToolRuns.Start(work, (text, color) => output.Write(text + "\n", color), done)));
        }

        private static void WithPermission(string target, Action action)
        {
            if (Permission.IsConfirmed(target))
            {
                action();
                return;
            }

            ITermOutput output = Term.Output;
            Term.WriteLine(Permission.Question(target) + " Type yes to go on.");
            Term.ReadLine(answer =>
            {
                if (answer.Trim().Equals("yes", StringComparison.OrdinalIgnoreCase))
                {
                    Permission.Confirm(target);
                    action();
                }
                else
                {
                    output.Write("Not scanned.\n", ConsoleColor.Gray);
                }
            });
        }

        private static void FollowPackets(ToolRun run, string filter)
        {
            int shown = 0;
            while (!run.IsCancelled)
            {
                int count = PacketCapture.Count;
                PacketInfo[] packets = PacketCapture.Snapshot();
                for (int i = Math.Max(0, packets.Length - (count - shown)); i < packets.Length; i++)
                {
                    PacketInfo packet = packets[i];
                    if (packet.Matches(filter))
                    {
                        run.Print($"{packet.Time:HH:mm:ss} {packet.Kind,-6} {packet.From} > {packet.To}  {packet.Info}", packet.IsOutgoing ? ConsoleColor.Cyan : ConsoleColor.Gray);
                    }
                }

                shown = count;
                Thread.Sleep(PacketPollMs);
            }
        }
    }
}
