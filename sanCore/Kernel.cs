/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System;
using System.Threading;
using Cosmos.Kernel.System.Diagnostics;
using Cosmos.Kernel.System.Graphics;
using sanCore.commands;
using sanCore.core;
using sanCore.gui;
using Sys = Cosmos.Kernel.System;

namespace sanCore
{
    public class Kernel : Sys.Kernel
    {
        public const string Version = "2.0";

        private static DateTime bootTime;

        /// <summary>True while the desktop should be on screen, false in text mode.</summary>
        public static bool DesktopRequested = true;

        public static readonly string[] Logo =
        {
            "                                        ",
            "                :-=++==-:.              ",
            "             =%@@@@@@@@@@@@*-           ",
            "          .+@@@@@@@@@@#+:.              ",
            "         *@@@@@@@@@%=.                  ",
            "        *@@@@@@@@@@.         ::---:     ",
            "       +@@@@@@@@@@#      :*%@@@@%=      ",
            "      .@@@@@@@@@@@#    :%@@@@@@-        ",
            "      =@@@@@@@@@@@@   *@@@@@@%.         ",
            "      +@@@@@@@@@@@@*.#@@@@@@@*          ",
            "      *@@@@%##*###%@@@@@@@@@@@+         ",
            "    -#@#=:          .-+*@@@@@@@#::*%-   ",
            "    +*:  .:-=+++==-:.    .-+#@@@@@*-    ",
            "     .=#@@@@@@@@@@@@@@%#=:              ",
            "   :#@@%*=-:.. ...:-=+*#@@@@#+===*@%=   ",
            "    -*-                  .=*%@@@@@#=.   ",
            "                              ...      ",
        };

        public static string GetUptime()
        {
            TimeSpan uptime = DateTime.Now - bootTime;
            return $"{(int)uptime.TotalMinutes} min {uptime.Seconds} sec";
        }

        protected override void BeforeRun()
        {
            bootTime = DateTime.Now;

            Console.ForegroundColor = ConsoleColor.Red;
            foreach (string line in Logo)
            {
                Console.WriteLine(line);
            }

            Console.WriteLine("Created By: Sander Kerkhoff");
            Console.WriteLine();
            Console.WriteLine("Starting sanCore " + Version + "...");
            Console.ResetColor();

            if (!Storage.Initialize())
            {
                error("The RAM disk could not be created. Notes and files are unavailable.");
            }

            Volumes.Refresh();
            Network.KeepConnected();

            if (DisplayManager.Primary == null)
            {
                DesktopRequested = false;
            }
        }

        protected override void Run()
        {
            if (DesktopRequested)
            {
                try
                {
                    new Desktop().Run();
                }
                catch (Exception e)
                {
                    // The text console draws on the same screen, so it always works as a fallback.
                    Log.WriteString("[sanCore] desktop failed: " + e + "\n");
                    DesktopRequested = false;
                    Console.Clear();
                    error("The desktop stopped: " + e.Message);
                }

                Term.UseConsole();
                Console.WriteLine("sanCore text mode. Type 'gui' to return to the desktop, 'help' for commands.");
                return;
            }

            Term.UseConsole();
            Console.ForegroundColor = ConsoleColor.Red;
            Console.Write(Command.Prompt);
            Console.ResetColor();
            Command.Execute(Console.ReadLine() ?? "");
            Background.Wait();
            ProgramCommands.RunInTextMode();
        }

        public static void error(string msg)
        {
            Term.ForegroundColor = ConsoleColor.Red;
            Term.WriteLine(msg);
            Term.ResetColor();
        }

        public static void WaitMS(int ms) => Thread.Sleep(ms);
    }
}
