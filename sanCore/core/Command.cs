/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System;
using System.IO;
using sanCore.commands;
using Sys = Cosmos.Kernel.System;

namespace sanCore.core
{
    public static class Command
    {
        /// <summary>What to print before the next line of input.</summary>
        public static string Prompt => Term.IsReading || NoteManager.IsWriting()
            ? "> "
            : Directory.GetCurrentDirectory() + "> ";

        /// <summary>Runs one line of input. A command that fails prints its error and never stops the OS.</summary>
        public static void Execute(string input)
        {
            try
            {
                if (Term.IsReading)
                {
                    Term.CompleteRead(input);
                }
                else
                {
                    Run(input);
                }
            }
            catch (Exception e)
            {
                Kernel.error(e.Message);
            }
            finally
            {
                Term.ResetColor();
            }
        }

        private static void Run(string input)
        {
            Volumes.Refresh();
            CommandHistory.Add(input);
            string cmd = input.Split(" ")[0];

            // While writing a note, every line except 'note stop' and 'note read' is note content
            if (NoteManager.IsWriting() && !input.StartsWith("note stop") && !input.StartsWith("note read"))
            {
                NoteManager.WriteLine(input);
                return;
            }

            string argument = input.Contains(' ') ? input.Substring(input.IndexOf(' ') + 1).Trim() : "";

            switch (cmd)
            {
                case "shutdown":
                    Sys.Power.Shutdown();
                    break;

                case "reboot":
                    Sys.Power.Reboot();
                    break;

                case "gui":
                    Kernel.DesktopRequested = true;
                    break;

                case "hello":
                    Term.ForegroundColor = ConsoleColor.DarkMagenta;
                    Term.WriteLine("Hello User! Thanks for using sanCore!");
                    break;

                case "adminaccess":
                    Manager.AdminAccess();
                    break;

                case "adminlogout":
                    Manager.AdminLogout();
                    break;

                case "touch":
                    if (argument == "")
                    {
                        Kernel.error("No path in argument. Usage: touch 'path'");
                        break;
                    }

                    File.Create(argument).Dispose();
                    break;

                case "note":
                    RunNote(argument);
                    break;

                case "ls":
                    FileCommands.List(argument);
                    break;

                case "cat":
                    FileCommands.Show(argument);
                    break;

                case "disks":
                    FileCommands.ListDisks();
                    break;

                case "net":
                    Term.WriteLine("Network: " + Network.Status);
                    if (Network.IsConnected)
                    {
                        Term.WriteLine("Address: " + Network.Config.Address);
                    }

                    break;

                case "get":
                    FileCommands.Get(argument);
                    break;

                case "apps":
                    ProgramCommands.List();
                    break;

                case "run":
                    ProgramCommands.Run(argument);
                    break;

                case "store":
                    ProgramCommands.ListStore();
                    break;

                case "install":
                    ProgramCommands.Install(argument);
                    break;

                case "uninstall":
                    ProgramCommands.Uninstall(argument);
                    break;

                case "netscan":
                    SecurityCommands.ScanNetwork();
                    break;

                case "portscan":
                    SecurityCommands.ScanPorts(argument);
                    break;

                case "ping":
                    SecurityCommands.Ping(argument);
                    break;

                case "dns":
                    SecurityCommands.Lookup(argument);
                    break;

                case "webcheck":
                    SecurityCommands.CheckWebsite(argument);
                    break;

                case "packets":
                    SecurityCommands.ShowPackets(argument);
                    break;

                case "hash":
                    SecurityCommands.Hash(argument);
                    break;

                case "hex":
                    SecurityCommands.ShowHex(argument);
                    break;

                case "ai":
                    AssistantCommands.Ask(argument);
                    break;

                case "clock":
                    ClockManager.ShowClock();
                    break;

                case "clear":
                    Term.Clear();
                    break;

                case "echo":
                    Term.WriteLine(argument);
                    break;

                case "syscheck":
                    HardwareProfiler.RunSystemCheck();
                    break;

                case "devices":
                    HardwareProfiler.ListDevices();
                    break;

                case "cd":
                    cd.changedir(argument);
                    break;

                case "author":
                    Term.WriteLine();
                    Term.WriteLine("--------------");
                    Term.WriteLine("Made By: Sander Kerkhoff");
                    Term.WriteLine("--------------");
                    Term.WriteLine();
                    break;

                case "help":
                    Term.WriteLine("Available Commands:");
                    Term.WriteLine("-------------------");
                    Term.WriteLine("shutdown       - Turns off the computer.");
                    Term.WriteLine("reboot         - Restarts the computer.");
                    Term.WriteLine("gui            - Opens the desktop from text mode.");
                    Term.WriteLine("devices        - Lists the hardware sanCore found, USB included.");
                    Term.WriteLine("syscheck       - Runs system diagnostics.");
                    Term.WriteLine("hello          - Greets the user.");
                    Term.WriteLine("adminaccess    - Enables admin mode.");
                    Term.WriteLine("adminlogout    - Disables admin mode.");
                    Term.WriteLine("disks          - Lists disks and USB sticks, and whether saving is allowed.");
                    Term.WriteLine("ls (path)      - Lists the files in a folder.");
                    Term.WriteLine("cat (path)     - Shows a text file.");
                    Term.WriteLine("net            - Shows the internet connection.");
                    Term.WriteLine("get (address)  - Downloads a file into the current folder.");
                    Term.WriteLine("apps           - Lists your programs and the examples.");
                    Term.WriteLine("run (program)  - Starts a program. Ctrl+C stops it.");
                    Term.WriteLine("store  - Lists the apps in the App Store.");
                    Term.WriteLine("install (app or file)  - Installs an app from the store, or a .sanapp file.");
                    Term.WriteLine("uninstall (app)  - Moves an app to the Recycle Bin.");
                    Term.WriteLine("ai (question)  - Asks the assistant. Also: ai new, ai memory, ai forget (number).");
                    Term.WriteLine("netscan        - Finds the devices on your network.");
                    Term.WriteLine("portscan (address) (ports) - Finds open ports on a computer.");
                    Term.WriteLine("ping (address) - Checks if a computer answers.");
                    Term.WriteLine("dns (name)     - Finds the addresses behind a name.");
                    Term.WriteLine("webcheck (site) - Checks a site's certificate and protection.");
                    Term.WriteLine("packets (filter) - Shows network traffic of this PC. Ctrl+C stops.");
                    Term.WriteLine("hash (path)    - Shows the hashes of a file.");
                    Term.WriteLine("hex (path)     - Shows the first bytes and the kind of a file.");
                    Term.WriteLine("touch (path)   - Creates a file at specified path.");
                    Term.WriteLine("note create (name), note stop, note read (name)");
                    Term.WriteLine("               - Writes, saves and shows a note.");
                    Term.WriteLine("cd (path)      - Changes current directory to specified path.");
                    Term.WriteLine("clock          - Displays current system clock.");
                    Term.WriteLine("uptime         - Shows system uptime.");
                    Term.WriteLine("history        - Displays previously entered commands.");
                    Term.WriteLine("clear          - Clears the console.");
                    Term.WriteLine("echo (text)    - Prints the text to the console.");
                    Term.WriteLine("say (text)     - Makes the OS say something.");
                    Term.WriteLine("author         - Shows the author information.");
                    break;

                case "say":
                    Term.ForegroundColor = ConsoleColor.Cyan;
                    Term.WriteLine($"sanCore says: \"{argument}\"");
                    break;

                case "uptime":
                    Term.WriteLine("System uptime: " + Kernel.GetUptime());
                    break;

                case "history":
                    CommandHistory.Show();
                    break;

                default:
                    if (!string.IsNullOrWhiteSpace(input))
                    {
                        Kernel.error(cmd + " is not recognized as a command");
                    }

                    break;
            }
        }

        private static void RunNote(string argument)
        {
            string[] parts = argument.Split(' ', 2);
            string name = parts.Length > 1 ? parts[1].Trim() : "";

            if (parts[0] == "stop")
            {
                NoteManager.StopNote();
            }
            else if (parts[0] == "create" && name != "")
            {
                NoteManager.StartNote(name);
            }
            else if (parts[0] == "read" && name != "")
            {
                NoteManager.ReadNote(name);
            }
            else
            {
                Kernel.error("Usage: note create 'name', note stop, note read 'name'");
            }
        }
    }
}
