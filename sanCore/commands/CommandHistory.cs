/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System;
using System.Collections.Generic;
using sanCore.core;

namespace sanCore
{
    public static class CommandHistory
    {
        private static List<string> history = new List<string>();

        public static void Add(string command)
        {
            if (!string.IsNullOrWhiteSpace(command))
                history.Add(command);
        }

        public static IReadOnlyList<string> Entries => history;

        public static void Show()
        {
            if (history.Count == 0)
            {
                Term.WriteLine("No commands in history.");
                return;
            }

            Term.WriteLine("Command History:");
            for (int i = 0; i < history.Count; i++)
            {
                Term.WriteLine($"[{i + 1}] {history[i]}");
            }
        }
    }
}
