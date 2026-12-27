/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System;
using System.IO;
using System.Threading;
using Cosmos.Kernel.System.Input;
using sanCore.ai;
using sanCore.apps;
using sanCore.core;
using sanCore.lang;
using sanCore.security;

namespace sanCore.commands
{
    public static class ProgramCommands
    {
        private const int IdleMs = 2;

        public static void List()
        {
            foreach (ProgramEntry entry in ProgramLibrary.List())
            {
                Term.WriteLine((entry.Path ?? entry.Name) + "  (" + entry.Place + ")");
            }
        }

        /// <summary>Starts a program by its path, or by the name it has in 'apps'.</summary>
        public static void Run(string name)
        {
            if (name == "")
            {
                Kernel.error("No program in argument. Usage: run 'path or name'");
                return;
            }

            if (WindowsRun.TryStart(name, Term.Output))
            {
                return;
            }

            ProgramEntry entry = File.Exists(name)
                ? new ProgramEntry { Path = Path.GetFullPath(name) }
                : ProgramLibrary.List().Find(e => string.Equals(e.Name, name, StringComparison.OrdinalIgnoreCase));
            if (entry == null)
            {
                Kernel.error("There is no program called " + name + ". Type 'apps' to see them all.");
                return;
            }

            string folder = entry.Path != null ? FileTools.Parent(entry.Path) : ProgramLibrary.DefaultFolder;
            Programs.Start(ProgramLibrary.Open(entry).Text, folder, new TermConsole(Term.Output));
        }

        public static void ListStore()
        {
            foreach (CatalogApp app in AppCatalog.All)
            {
                string state = InstalledApps.Find(app.Info.Id) == null ? "" : "  (installed)";
                Term.WriteLine(app.Info.Name + "  - " + app.Info.Description + state);
            }
        }

        /// <summary>Installs a .sanapp file, or an app from the store by its name.</summary>
        public static void Install(string name)
        {
            if (File.Exists(name) && AppPackage.IsPackage(name))
            {
                if (InstallerApp.Sources == AppSources.StoreOnly)
                {
                    Kernel.error("Settings only allows apps from the App Store.");
                    return;
                }

                Install(AppPackage.Read(File.ReadAllBytes(name)));
                return;
            }

            foreach (CatalogApp app in AppCatalog.All)
            {
                if (app.Info.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                {
                    ITermOutput output = Term.Output;
                    AppCatalog.Get(app, Install, reason => output.Write(reason + "\n", ConsoleColor.Red));
                    return;
                }
            }

            Kernel.error("There is no such file, and no app called " + name + " in the store. Type 'store' to see them all.");
        }

        private static void Install(AppPackage package)
        {
            InstalledApp app = InstalledApps.Install(package, Volumes.ForSaving);
            Term.WriteLine($"{app.Info.Name} {app.Info.Version} is installed in {app.Folder}. Start it with: run {app.Info.Name}");
        }

        public static void Uninstall(string name)
        {
            foreach (InstalledApp app in InstalledApps.All)
            {
                if (app.Info.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                {
                    InstalledApps.Remove(app);
                    Term.WriteLine(app.Info.Name + " is in the Recycle Bin now.");
                    return;
                }
            }

            Kernel.error("There is no installed app called " + name + ".");
        }

        /// <summary>Stops the programs that print to this terminal.</summary>
        public static bool StopIn(ITermOutput output)
        {
            WindowsRun.StopIn(output);
            return Programs.Stop(program => program.Console is TermConsole console && console.Output == output);
        }

        /// <summary>
        /// Text mode has no frames, so programs, tools and downloads run in here until
        /// they end. It reads answers for programs itself, because Console.ReadLine
        /// would not notice Ctrl+C.
        /// </summary>
        public static void RunInTextMode()
        {
            string answer = "";
            while (Programs.IsBusy || Background.IsBusy || WindowsRun.IsBusy)
            {
                Background.Poll();
                ToolRuns.Poll();
                Assistant.Poll();
                WindowsRun.Poll();
                Programs.Step();
                while (KeyboardManager.TryReadKey(out KeyEvent key))
                {
                    if (IsStopKey(key))
                    {
                        Term.WriteLine();
                        StopIn(Term.Output);
                        ToolRuns.CancelAll();
                        Assistant.Cancel();
                    }
                    else if (IsEndKey(key))
                    {
                        WindowsRun.Type(Term.Output, null);
                    }
                    else if (Term.IsReading || WindowsRun.IsRunningIn(Term.Output))
                    {
                        TypeAnswer(key, ref answer);
                    }
                }

                Thread.Sleep(IdleMs);
            }
        }

        private static void TypeAnswer(KeyEvent key, ref string answer)
        {
            if (key.Key == Key.Enter || key.Key == Key.NumEnter)
            {
                string line = answer;
                answer = "";
                Term.WriteLine();
                if (WindowsRun.IsRunningIn(Term.Output))
                {
                    WindowsRun.Type(Term.Output, line);
                }
                else
                {
                    Term.CompleteRead(line);
                }
            }
            else if (key.Key == Key.Backspace)
            {
                if (answer.Length > 0)
                {
                    answer = answer.Substring(0, answer.Length - 1);
                    Term.Write("\b \b");
                }
            }
            else if (key.KeyChar >= ' ')
            {
                answer += key.KeyChar;
                Term.Write(key.KeyChar.ToString());
            }
        }

        /// <summary>Ctrl+Z tells a Windows program that there is no more input.</summary>
        public static bool IsEndKey(KeyEvent key) => key.Key == Key.Z && key.Modifiers == ConsoleModifiers.Control;

        public static bool IsStopKey(KeyEvent key) => key.Key == Key.C && key.Modifiers == ConsoleModifiers.Control;

        private sealed class TermConsole : IProgramConsole
        {
            public readonly ITermOutput Output;
            private bool isAsking;

            public TermConsole(ITermOutput output)
            {
                Output = output;
            }

            public void Print(string text) => Output.Write(text + "\n", ConsoleColor.Gray);

            public void Ask(string prompt, Action<string> answer)
            {
                if (prompt != "")
                {
                    Print(prompt);
                }

                isAsking = true;
                Term.ReadLine(line =>
                {
                    isAsking = false;
                    answer(line);
                });
            }

            public void Ended(ScriptError error)
            {
                if (isAsking)
                {
                    Term.CancelRead();
                }

                if (error != null)
                {
                    Output.Write(CodeApp.Describe(error) + "\n", ConsoleColor.Red);
                }
            }
        }
    }
}
