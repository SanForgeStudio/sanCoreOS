/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.ExceptionServices;
using System.Threading;
using Org.BouncyCastle.Security;
using sanCore.core;
using sanCore.gui;
using sanCore.hardware;
using sanCore.windows;

namespace sanCore.apps
{
    /// <summary>
    /// A Windows program that is running, and the terminal it runs in. It has its own thread.
    /// Its text and its work with files wait here until the main thread gets to them in <see cref="Poll"/>.
    /// </summary>
    public sealed class WindowsRun : IWindowsHost
    {
        private const string Extension = ".exe";
        private const char FirstLetter = 'C';
        private const long BytesPerMB = 1024 * 1024;
        private const int ReadSize = 256 * 1024;
        private const int MostWaitingText = 16 * 1024;
        private const int FileBudgetMs = 6;
        private const string StoppedByUser = "Stopped";

        private static readonly List<WindowsRun> runs = new List<WindowsRun>();

        private readonly object gate = new object();
        private readonly Queue<(string Text, ConsoleColor Color)> texts = new Queue<(string, ConsoleColor)>();
        private readonly Queue<string> lines = new Queue<string>();
        private readonly SecureRandom random = new SecureRandom();
        private readonly ITermOutput output;
        private readonly string path;
        private readonly string arguments;
        private readonly string folder; // where the program starts, and the only place where it may change something
        private readonly bool hasOwnWindow;
        private Action fileWork;
        private int waitingText;
        private bool shouldClear;
        private bool hasEnded;
        private volatile bool isStopping;
        private volatile WindowsProgram program;

        static WindowsRun()
        {
            WindowsProgram.FreeMemory = () => (long)SystemInfo.FreeMemoryMB * BytesPerMB;
        }

        private WindowsRun(string path, string arguments, string folder, ITermOutput output, bool hasOwnWindow)
        {
            this.path = path;
            this.arguments = arguments;
            this.folder = folder;
            this.output = output;
            this.hasOwnWindow = hasOwnWindow;
            Drives = ListDrives();
        }

        public static bool IsBusy => runs.Count > 0;

        public DateTime Now => DateTime.Now;

        public (int Columns, int Rows) TextSize => (TerminalApp.Columns, TerminalApp.Rows);

        public WindowsDrive[] Drives { get; }

        public static bool IsWindowsProgram(string path) => path.EndsWith(Extension, StringComparison.OrdinalIgnoreCase);

        /// <summary>Starts a program from Files, in a window of its own.</summary>
        public static void OpenFile(string path)
        {
            if (InstallerApp.Sources == AppSources.StoreOnly)
            {
                Desktop.Current.ShowToast("Settings only allows apps from the App Store.");
                return;
            }

            TerminalApp window = new TerminalApp(FileTools.NameOf(path));
            Desktop.Current.Open(window);
            new WindowsRun(path, "", FileTools.Parent(path), window, true).Start();
        }

        /// <summary>Starts a program with a line such as "7za a new.7z photos". Returns false when it does not name an .exe file.</summary>
        public static bool TryStart(string line, ITermOutput output)
        {
            (string name, string arguments) = Split(line);
            string path = name == "" ? null
                : IsWindowsProgram(name) && File.Exists(name) ? Path.GetFullPath(name)
                : File.Exists(name + Extension) ? Path.GetFullPath(name + Extension)
                : null;
            if (path == null)
            {
                return false;
            }

            if (InstallerApp.Sources == AppSources.StoreOnly)
            {
                Kernel.error("Settings only allows apps from the App Store.");
                return true;
            }

            string current = Directory.GetCurrentDirectory();
            string folder = Volumes.Of(current) == null ? FileTools.Parent(path) : current;
            new WindowsRun(path, arguments, folder, output, false).Start();
            return true;
        }

        public static bool IsRunningIn(ITermOutput output) => runs.Exists(run => run.output == output);

        /// <summary>Gives a program the line that the user typed, or null for the end of all input.</summary>
        public static void Type(ITermOutput output, string line)
        {
            if (runs.Find(run => run.output == output) is { } typed)
            {
                lock (typed.gate)
                {
                    typed.lines.Enqueue(line);
                }
            }
        }

        public static void StopIn(ITermOutput output) => runs.FindAll(run => run.output == output).ForEach(run => run.Stop());

        public static void StopAll() => runs.ForEach(run => run.Stop());

        /// <summary>Shows what the programs printed, and does their work with files. Only for the main thread.</summary>
        public static void Poll()
        {
            for (int i = runs.Count - 1; i >= 0; i--)
            {
                runs[i].DoFileWork();
                if (runs[i].ShowText())
                {
                    ITermOutput output = runs[i].output;
                    runs.RemoveAt(i);
                    output.Write("", ConsoleColor.Gray); // shows the prompt again
                }
            }
        }

        public void FillRandom(byte[] bytes) => random.NextBytes(bytes);

        public void Write(string text, ConsoleColor color)
        {
            // A program that prints faster than the screen can show has to wait
            while (!isStopping)
            {
                lock (gate)
                {
                    if (waitingText < MostWaitingText)
                    {
                        texts.Enqueue((text, color));
                        waitingText += text.Length;
                        return;
                    }
                }

                Thread.Sleep(1);
            }
        }

        public void ClearText()
        {
            lock (gate)
            {
                texts.Clear();
                waitingText = 0;
                shouldClear = true;
            }
        }

        public bool TryTakeLine(out string line)
        {
            lock (gate)
            {
                return lines.TryDequeue(out line);
            }
        }

        public T OnFiles<T>(Func<T> work)
        {
            T result = default;
            ExceptionDispatchInfo problem = null;
            bool isDone = false;
            lock (gate)
            {
                fileWork = () =>
                {
                    try
                    {
                        result = work();
                    }
                    catch (Exception e)
                    {
                        problem = ExceptionDispatchInfo.Capture(e);
                    }

                    Volatile.Write(ref isDone, true);
                };
            }

            while (!Volatile.Read(ref isDone))
            {
                Thread.Sleep(0);
            }

            problem?.Throw();
            return result;
        }

        public bool CanChange(string target)
            => (target == folder || target.StartsWith(FileTools.Join(folder, ""), StringComparison.Ordinal)) && Volumes.Of(target) is { CanWrite: true };

        private void Start()
        {
            runs.Add(this);
            new Thread(RunToEnd).Start();
        }

        private void Stop()
        {
            isStopping = true;
            program?.Stop();
        }

        private void RunToEnd()
        {
            string problem = null;
            uint code = 0;
            try
            {
                WindowsPaths paths = new WindowsPaths(Drives, folder);
                program = new WindowsProgram(ReadFile(), paths.ToWindows(path), arguments, paths, this, WindowsProgram.FreeMemory());
                if (isStopping)
                {
                    program.Stop();
                }

                code = program.Run();
            }
            catch (Exception e)
            {
                problem = e.Message;
            }

            program = null;
            GC.Collect(); // what the program used can be a lot, and other apps look at how much is free
            lock (gate)
            {
                string name = FileTools.NameOf(path);
                if (isStopping)
                {
                    texts.Enqueue(("\n" + name + " was stopped.\n", ConsoleColor.Yellow));
                }
                else if (problem != null)
                {
                    texts.Enqueue(("\n" + name + " cannot go on. " + problem + ".\n", ConsoleColor.Red));
                }
                else if (hasOwnWindow)
                {
                    texts.Enqueue(("\n" + name + " is finished" + (code == 0 ? "" : ", with code " + (int)code) + ".\n", ConsoleColor.DarkGray));
                }

                hasEnded = true;
            }
        }

        /// <summary>Reads the program in pieces, so that the desktop goes on while a slow USB stick is busy.</summary>
        private byte[] ReadFile()
        {
            FileStream stream = OnFiles(() => new FileStream(path, FileMode.Open, FileAccess.Read));
            try
            {
                long length = OnFiles(() => stream.Length);
                if (length > int.MaxValue / 2 || !WindowsProgram.HasMemoryFor(length))
                {
                    throw new IOException("There is not enough memory for it");
                }

                byte[] file = new byte[length];
                int done = 0;
                while (done < file.Length)
                {
                    int count = OnFiles(() => stream.Read(file, done, Math.Min(ReadSize, file.Length - done)));
                    if (count == 0 || isStopping)
                    {
                        throw new IOException(isStopping ? StoppedByUser : "The file could not be read");
                    }

                    done += count;
                }

                OnFiles(() => Close(stream));
                return file;
            }
            catch
            {
                OnFiles(() => Close(stream));
                throw;
            }
        }

        private static bool Close(FileStream stream)
        {
            stream.Dispose();
            return true;
        }

        private void DoFileWork()
        {
            long end = Environment.TickCount64 + FileBudgetMs;
            do
            {
                Action work;
                lock (gate)
                {
                    work = fileWork;
                    fileWork = null;
                }

                if (work == null)
                {
                    return;
                }

                // Most programs open and read one thing right after the other, so give it a chance to
                work();
                Thread.Sleep(0);
            }
            while (Environment.TickCount64 < end);
        }

        /// <summary>Returns true when the program has ended, and all of its text is on the screen.</summary>
        private bool ShowText()
        {
            while (true)
            {
                (string Text, ConsoleColor Color) next;
                lock (gate)
                {
                    if (shouldClear)
                    {
                        shouldClear = false;
                        output.Clear();
                    }

                    if (!texts.TryDequeue(out next))
                    {
                        return hasEnded;
                    }

                    waitingText -= next.Text.Length;
                }

                output.Write(next.Text, next.Color);
            }
        }

        private static WindowsDrive[] ListDrives()
        {
            List<WindowsDrive> drives = new List<WindowsDrive>();
            foreach (Volume volume in Volumes.All)
            {
                if (volume.IsMounted && FirstLetter + drives.Count <= 'Z')
                {
                    (ulong free, ulong total) = Volumes.Space(volume) ?? (0, 0);
                    drives.Add(new WindowsDrive
                    {
                        Letter = (char)(FirstLetter + drives.Count),
                        Folder = volume.Path,
                        Label = volume.Label,
                        Free = (long)free * BytesPerMB,
                        Size = (long)total * BytesPerMB,
                    });
                }
            }

            return drives.ToArray();
        }

        /// <summary>Takes the name from the front of a line. Names with spaces are between quotes.</summary>
        private static (string Name, string Arguments) Split(string line)
        {
            line = line.Trim();
            bool hasQuotes = line.StartsWith('"');
            int end = line.IndexOf(hasQuotes ? '"' : ' ', hasQuotes ? 1 : 0);
            string name = end < 0 ? line : line.Substring(0, end);
            return (name.TrimStart('"'), end < 0 ? "" : line.Substring(end + 1).Trim());
        }
    }
}
