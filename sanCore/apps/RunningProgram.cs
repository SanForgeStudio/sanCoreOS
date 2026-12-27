/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Cosmos.Kernel.System.Diagnostics;
using sanCore.core;
using sanCore.gui;
using sanCore.hardware;
using sanCore.lang;

namespace sanCore.apps
{
    /// <summary>Where a program prints, asks for input, and reports how it ended.</summary>
    public interface IProgramConsole
    {
        void Print(string text);

        void Ask(string prompt, Action<string> answer);

        /// <summary>The program is over. <paramref name="error"/> is null when nothing went wrong.</summary>
        void Ended(ScriptError error);
    }

    /// <summary>One running program: its virtual machine, its window and the events waiting for it.</summary>
    public sealed class RunningProgram : IScriptHost
    {
        private const int UpdateMs = 33;
        private const int LongestUnseenMs = 200;
        private const int MaxEvents = 100;
        private const int MaxPrintLength = 4000;
        private const int MaxFileBytes = 1024 * 1024;
        private const ulong LeastFreeMemoryMB = 32;
        private const ulong FreeAfterCollectMB = 48;

        private readonly string folder;
        private readonly Vm vm;
        private readonly Queue<(string Name, Value[] Values)> events = new Queue<(string, Value[])>();
        private ScriptWindow window;
        private long lastUpdate;
        private long lastShown;

        public RunningProgram(string source, string folder, IProgramConsole console)
        {
            this.folder = folder;
            Console = console;
            vm = new Vm(Compiler.Compile(source), this);
        }

        public IProgramConsole Console { get; }
        public bool HasEnded { get; private set; }
        public IScriptScreen Screen => window;

        public DateTime Now => SystemClock.Now;

        public void Stop() => End(null);

        public void QueueEvent(string name, params Value[] values)
        {
            if (events.Count < MaxEvents && vm.Handles(name))
            {
                events.Enqueue((name, values));
            }
        }

        /// <summary>Runs the program for about this long, or less when it has nothing to do.</summary>
        public void Step(double sliceMs)
        {
            try
            {
                if (vm.State == VmState.Idle && !StartNextEvent())
                {
                    return;
                }

                vm.Run(sliceMs);
                if (vm.State == VmState.Stopped)
                {
                    End(null);
                    return;
                }

                // Half a picture shows only when the program takes very long to finish it
                long now = Environment.TickCount64;
                if (window != null && (vm.State != VmState.Running || now - lastShown > LongestUnseenMs))
                {
                    lastShown = now;
                    window.Present();
                }
            }
            catch (ScriptError error)
            {
                End(error);
            }
            catch (Exception e)
            {
                Log.WriteString("[sanCore] program failed: " + e + "\n");
                End(new ScriptError(e.Message));
            }
        }

        /// <summary>
        /// Stops a program before it fills the memory: Cosmos halts the whole PC
        /// when an allocation fails, so it must never come to that.
        /// </summary>
        public void CheckMemory()
        {
            if (SystemInfo.FreeMemoryMB >= LeastFreeMemoryMB)
            {
                return;
            }

            // Asking for more than the limit keeps a nearly full PC from collecting all the time
            GC.Collect();
            if (SystemInfo.FreeMemoryMB < FreeAfterCollectMB)
            {
                throw new ScriptError("The memory is almost full, so the program was stopped");
            }
        }

        public void Print(string text)
            => Console.Print(text.Length > MaxPrintLength ? text.Substring(0, MaxPrintLength) + "..." : text);

        public void AskInput(string prompt) => Console.Ask(prompt, vm.Answer);

        public void OpenWindow(string title, int width, int height)
        {
            if (!Desktop.IsOpen)
            {
                throw new ScriptError("This program has a window, so start it from the desktop");
            }

            if (window != null)
            {
                throw new ScriptError("This program already has a window");
            }

            window = new ScriptWindow(this, title, width, height);
            Desktop.Current.Open(window);
        }

        public string ReadFile(string name)
        {
            string path = PathOf(name);
            try
            {
                if (!File.Exists(path))
                {
                    return null;
                }

                if (new FileInfo(path).Length > MaxFileBytes)
                {
                    throw new ScriptError($"'{name}' is larger than 1 MB");
                }

                return Encoding.UTF8.GetString(File.ReadAllBytes(path)).Replace("\r\n", "\n");
            }
            catch (IOException e)
            {
                throw new ScriptError($"'{name}' could not be read: {e.Message}");
            }
        }

        public void WriteFile(string name, string text)
        {
            string path = PathOf(name);
            if (ProgramLibrary.IsProgram(name))
            {
                throw new ScriptError("A program cannot change programs");
            }

            if (Volumes.Of(path) is not { CanWrite: true })
            {
                throw new ScriptError("The disk of this program is read-only. Press 'Allow saving' in Files first");
            }

            try
            {
                Directory.CreateDirectory(folder);
                File.WriteAllText(path, text, new UTF8Encoding(false));
            }
            catch (IOException e)
            {
                throw new ScriptError($"'{name}' could not be saved: {e.Message}");
            }
        }

        private bool StartNextEvent()
        {
            if (window == null)
            {
                End(null);
                return false;
            }

            long now = Environment.TickCount64;
            if (events.Count > 0)
            {
                (string name, Value[] values) = events.Dequeue();
                vm.CallEvent(name, values);
            }
            else if (now - lastUpdate >= UpdateMs && vm.Handles("update"))
            {
                lastUpdate = now;
                vm.CallEvent("update");
            }

            return vm.State != VmState.Idle;
        }

        /// <summary>Programs only see files in their own folder, so a strange program cannot touch the rest.</summary>
        private string PathOf(string name)
        {
            string wrong = FileTools.CheckName(name);
            if (wrong != null)
            {
                throw new ScriptError($"'{name}' is not a file name. {wrong}");
            }

            return FileTools.Join(folder, name);
        }

        private void End(ScriptError error)
        {
            if (HasEnded)
            {
                return;
            }

            HasEnded = true;
            vm.Stop();
            vm.Release();
            if (SystemInfo.FreeMemoryMB < FreeAfterCollectMB)
            {
                GC.Collect();
            }

            if (window != null)
            {
                Desktop.Current.Close(window);
            }

            Console.Ended(error);
        }
    }

    /// <summary>All running programs. They take turns on the main thread, inside each frame.</summary>
    public static class Programs
    {
        private const double FrameBudgetMs = 8;

        private static readonly List<RunningProgram> running = new List<RunningProgram>();

        public static bool IsBusy => running.Count > 0;

        /// <summary>Starts a program. A mistake in it goes to its console, and gives null.</summary>
        public static RunningProgram Start(string source, string folder, IProgramConsole console)
        {
            try
            {
                RunningProgram program = new RunningProgram(source, folder, console);
                running.Add(program);
                return program;
            }
            catch (ScriptError error)
            {
                console.Ended(error);
                return null;
            }
        }

        public static void Step()
        {
            if (running.Count == 0)
            {
                return;
            }

            double slice = Math.Max(1, FrameBudgetMs / running.Count);
            foreach (RunningProgram program in running.ToArray())
            {
                if (!program.HasEnded)
                {
                    program.Step(slice);
                }
            }

            running.RemoveAll(program => program.HasEnded);
        }

        /// <summary>Stops the programs that <paramref name="wanted"/> picks. Returns whether there were any.</summary>
        public static bool Stop(Predicate<RunningProgram> wanted)
        {
            List<RunningProgram> stopping = running.FindAll(wanted);
            foreach (RunningProgram program in stopping)
            {
                program.Stop();
            }

            running.RemoveAll(program => program.HasEnded);
            return stopping.Count > 0;
        }
    }
}
