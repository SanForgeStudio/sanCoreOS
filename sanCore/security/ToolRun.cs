/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System;
using System.Collections.Generic;
using sanCore.core;

namespace sanCore.security
{
    public enum CellState : byte
    {
        Waiting,
        Nothing,
        Blocked,
        Found,
    }

    /// <summary>
    /// One tool at work on its own thread. It reports lines and, for scans, a
    /// cell for each thing it tries; both are picked up on the main thread.
    /// </summary>
    public sealed class ToolRun
    {
        private readonly object gate = new object();
        private readonly Queue<(string Text, ConsoleColor Color)> lines = new Queue<(string, ConsoleColor)>();
        private volatile bool isCancelled;

        public bool IsCancelled => isCancelled;

        public bool IsDone { get; internal set; }

        /// <summary>What a scan has found so far, or null for tools that do not scan.</summary>
        public CellState[] Cells { get; private set; }

        public void Cancel() => isCancelled = true;

        public void StartCells(int count) => Cells = new CellState[count];

        public void Print(string text, ConsoleColor color = ConsoleColor.Gray)
        {
            lock (gate)
            {
                lines.Enqueue((text, color));
            }
        }

        internal bool TryTakeLine(out (string Text, ConsoleColor Color) line)
        {
            lock (gate)
            {
                return lines.TryDequeue(out line);
            }
        }
    }

    /// <summary>All tools at work. Only used from the main thread.</summary>
    public static class ToolRuns
    {
        private sealed class Entry
        {
            public ToolRun Run;
            public Action<string, ConsoleColor> Print;
        }

        private static readonly List<Entry> entries = new List<Entry>();

        /// <summary>Starts a tool. <paramref name="print"/> and <paramref name="done"/> are called on the main thread.</summary>
        public static ToolRun Start(Action<ToolRun> work, Action<string, ConsoleColor> print, Action done = null)
        {
            Entry entry = new Entry { Run = new ToolRun(), Print = print };
            entries.Add(entry);
            Background.Run(
                () =>
                {
                    work(entry.Run);
                    return true;
                },
                (_, error) =>
                {
                    PrintLines(entry);
                    entries.Remove(entry);
                    entry.Run.IsDone = true;
                    if (error != null)
                    {
                        print(Network.Explain(error), ConsoleColor.Red);
                    }
                    else if (entry.Run.IsCancelled)
                    {
                        print("Stopped.", ConsoleColor.DarkGray);
                    }

                    done?.Invoke();
                });
            return entry.Run;
        }

        public static void Poll()
        {
            foreach (Entry entry in entries)
            {
                PrintLines(entry);
            }
        }

        public static void CancelAll()
        {
            foreach (Entry entry in entries)
            {
                entry.Run.Cancel();
            }
        }

        private static void PrintLines(Entry entry)
        {
            while (entry.Run.TryTakeLine(out (string Text, ConsoleColor Color) line))
            {
                entry.Print(line.Text, line.Color);
            }
        }
    }
}
