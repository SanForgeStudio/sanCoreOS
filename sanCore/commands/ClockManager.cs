/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System;
using sanCore.core;

namespace sanCore.commands
{
    public static class ClockManager
    {
        public static void ShowClock()
        {
            DateTime now = SystemClock.Now;
            string time = now.ToString("HH:mm:ss");
            string date = now.ToString("dd-MM-yyyy");

            Term.ForegroundColor = ConsoleColor.Yellow;
            Term.WriteLine("System Clock");
            Term.ResetColor();
            Term.WriteLine("-------------------");
            Term.WriteLine($"Time: {time}");
            Term.WriteLine($"Date: {date}");
            Term.WriteLine("-------------------");
        }
    }
}
