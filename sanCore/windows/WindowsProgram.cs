/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;

namespace sanCore.windows
{
    /// <summary>The program asked to stop, or was stopped.</summary>
    public sealed class ProgramExit : Exception
    {
        public ProgramExit(uint code)
        {
            Code = code;
        }

        public uint Code { get; }
    }

    /// <summary>
    /// A running Windows program. The processor, the memory and the functions of Windows are all
    /// software, so it cannot reach anything of sanCore except through <see cref="IWindowsHost"/>.
    /// <see cref="Run"/> takes as long as the program does, so it needs a thread of its own.
    /// </summary>
    public sealed class WindowsProgram
    {
        /// <summary>The most memory that a program asks sanCore for in one step.</summary>
        public const long LargestStep = 64L * 1024 * 1024;

        private const long MB = 1024 * 1024;
        private const long KeptFree = 96 * MB;
        private const long MostMemory = 2048 * MB;
        private const double SliceMs = 10;
        private const int MostThreads = 64;
        private const long LeastFree = 24 * MB;
        private const int CollectEveryMs = 500;
        private const int MostDepth = 40;
        private const long LeastStack = MB / 4;
        private const long MostStack = 2 * MB;
        private const int BlockBytes = 0x4000;
        private const int ThreadPointers = 0x3000; // where in the thread block the list of TLS places is

        private const ulong FirstModule = 0x7F00_0000;
        private const ulong ModuleDistance = 0x1_0000;
        private const int MissingStart = 6000; // numbers of functions that sanCore does not have

        private readonly List<PeImage> images = new List<PeImage>();
        private readonly List<GuestThread> threads = new List<GuestThread>();
        private readonly Dictionary<string, ulong> missing = new Dictionary<string, ulong>();
        private readonly List<string> missingNames = new List<string>();
        private readonly List<string> modules = new List<string>();
        private readonly CodeCache cache = new CodeCache();
        private readonly Func<bool> shouldPause;
        private volatile bool isStopping;
        private readonly long startedAt = System.Environment.TickCount64;
        private long pauseAt;
        private static long collectedAt = -CollectEveryMs;

        private int lastThread;

        /// <param name="file">The content of the .exe file.</param>
        /// <param name="path">Where it is, as the program should see it, such as C:\tools\a.exe.</param>
        public WindowsProgram(byte[] file, string path, string arguments, WindowsPaths paths, IWindowsHost host, long freeMemory)
        {
            shouldPause = ShouldPause;
            Host = host;
            Paths = paths;
            Path = path;
            CommandLine = "\"" + path + "\"" + (arguments == "" ? "" : " " + arguments);
            Main = new PeImage(file, PeImage.LibraryName(path));
            if (Main.IsDotNet)
            {
                throw new ProgramFault("This program was made with .NET, and needs a Windows with .NET on it");
            }

            Is64 = Main.Is64;
            Memory = new GuestMemory(Math.Clamp(freeMemory - KeptFree, 0, MostMemory));
            Heap = new GuestHeap(Memory);
            Screen = new WindowsScreen(host);
            Handles = new WindowsHandles(this);
            C = new CLibrary(this);
        }

        public static Func<long> FreeMemory { get; set; } = () => long.MaxValue;

        public IWindowsHost Host { get; }
        public WindowsPaths Paths { get; }
        public string Path { get; }
        public string CommandLine { get; }
        public bool Is64 { get; }
        public GuestMemory Memory { get; }
        public GuestHeap Heap { get; }
        public WindowsScreen Screen { get; }
        public WindowsHandles Handles { get; }
        public CLibrary C { get; }
        public PeImage Main { get; }
        public IReadOnlyList<PeImage> Images => images;
        public IReadOnlyList<GuestThread> Threads => threads;
        public int PointerSize => Is64 ? 8 : 4;
        public bool[] UsedTls { get; } = new bool[64];
        public ulong[] TlsCleanups { get; } = new ulong[128];
        public ulong ProcessBlock { get; private set; }

        /// <summary>The places in memory that the program asked for itself, with their sizes.</summary>
        public Dictionary<ulong, long> Regions { get; } = new Dictionary<ulong, long>();
        public Dictionary<string, string> Environment { get; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>For tests: hears about every function before it is called.</summary>
        public Action<GuestThread, int> Trace { get; set; }

        /// <summary>How long it has been running.</summary>
        public long RunningMs => System.Environment.TickCount64 - startedAt;

        /// <summary>
        /// Whether sanCore can spare this much memory. Cosmos stops the whole PC when it runs out.
        /// Memory that nobody uses any more only comes back after collecting it, which takes a while.
        /// </summary>
        public static bool HasMemoryFor(long bytes)
        {
            if (FreeMemory() - bytes > KeptFree / 2)
            {
                return true;
            }

            long now = System.Environment.TickCount64;
            if (now - collectedAt < CollectEveryMs)
            {
                return false;
            }

            GC.Collect();
            collectedAt = System.Environment.TickCount64;
            return FreeMemory() - bytes > KeptFree / 2;
        }

        /// <summary>Can be called from any thread. The program ends soon after it.</summary>
        public void Stop() => isStopping = true;

        /// <summary>Runs the program from start to end, and returns its exit code.</summary>
        public uint Run()
        {
            uint code;
            try
            {
                Prepare();
                GuestThread main = AddThread(Main.Entry, 0, (long)Main.StackSize);
                StartImages(main);
                while (!main.HasEnded || threads.Exists(thread => !thread.HasEnded))
                {
                    if (!RunOthers(null))
                    {
                        Rest();
                    }
                }

                code = main.ExitCode;
            }
            catch (ProgramExit exit)
            {
                code = exit.Code;
            }
            catch (ProgramFault)
            {
                Finish();
                throw;
            }
            catch (Exception e)
            {
                // It gave a value that no real program gives, and that sanCore did not expect
                Finish();
                throw new ProgramFault($"sanCore could not do what it asked: {e.Message}");
            }

            Finish();
            return code;
        }

        /// <summary>
        /// Calls a function of the program, and waits until it returns. Use it for functions that
        /// a program gives to Windows, such as the one that compares for qsort.
        /// </summary>
        public ulong Call(GuestThread thread, ulong function, params ulong[] arguments)
        {
            Cpu cpu = thread.Cpu;
            ulong place = cpu.Place, stack = cpu[Cpu.Rsp];
            if (++thread.Depth > MostDepth)
            {
                throw new ProgramFault("Too many of its functions wait for each other");
            }

            if (thread.Frames.Count < thread.Depth)
            {
                thread.Frames.Add(new CallbackFrame());
            }

            thread.Frames[thread.Depth - 1].Save(thread);

            ulong width = (ulong)PointerSize;
            ulong bytes = (ulong)Math.Max(arguments.Length, 4) * width;
            cpu[Cpu.Rsp] = (stack - bytes - 128 & ~15ul);
            for (int n = 0; n < arguments.Length; n++)
            {
                WritePointer(cpu[Cpu.Rsp] + (ulong)n * width, arguments[n]);
            }

            if (Is64)
            {
                SetArguments(cpu, arguments);
            }

            cpu.Push(WindowsCalls.PlaceOf(WindowsCalls.CallbackDone));
            cpu.Place = function;
            RunCallback(thread, stack);
            ulong result = cpu[Cpu.Rax];
            cpu.Place = place;
            cpu[Cpu.Rsp] = stack;
            thread.Depth--;
            return result;
        }

        public GuestThread AddThread(ulong function, ulong argument, long stackSize)
        {
            if (threads.FindAll(thread => !thread.HasEnded).Count >= MostThreads)
            {
                return null;
            }

            stackSize = Math.Clamp(stackSize, LeastStack, MostStack);
            ulong stack = Memory.Allocate(stackSize), block = Memory.Allocate(BlockBytes);
            if (stack == 0 || block == 0)
            {
                return null;
            }

            Cpu cpu = new Cpu(Memory, cache, Is64) { ThreadBlock = block, Place = function };
            GuestThread thread = new GuestThread { Cpu = cpu, Number = 100 + threads.Count * 4, Block = block, StackLow = stack, StackSize = stackSize };
            FillBlock(thread);
            FillTls(thread);

            cpu[Cpu.Rsp] = stack + (ulong)stackSize - 256;
            if (Is64)
            {
                cpu[Cpu.Rcx] = argument;
            }
            else
            {
                cpu.Push(argument);
            }

            cpu.Push(WindowsCalls.PlaceOf(WindowsCalls.ThreadDone));
            threads.Add(thread);
            return thread;
        }

        public void EndThread(GuestThread thread, uint code)
        {
            thread.HasEnded = true;
            thread.ExitCode = code;
            Memory.Free(thread.StackLow, thread.StackSize);
        }

        /// <summary>Lets every other thread run for a moment. Returns false when they all wait.</summary>
        public bool RunOthers(GuestThread except)
        {
            bool hasRun = false;
            int count = threads.Count, first = lastThread + 1;
            for (int n = 0; n < count; n++)
            {
                GuestThread thread = threads[(first + n) % count];
                if (thread != except && !thread.HasEnded && thread.Paused == 0 && thread.Depth == 0)
                {
                    lastThread = (first + n) % count;
                    hasRun |= RunSlice(thread);
                }
            }

            return hasRun;
        }

        /// <summary>Waits a moment, because nothing can go on. This is also where text gets shown and a stop is noticed.</summary>
        public void Rest()
        {
            CheckLimits();
            Screen.Flush();
            Thread.Sleep(1);
        }

        /// <summary>Waits for a line from the keyboard.</summary>
        public string ReadLine(GuestThread thread)
        {
            Screen.Flush();
            string line;
            while (!Host.TryTakeLine(out line))
            {
                if (!RunOthers(thread))
                {
                    Rest();
                }
            }

            return line;
        }

        /// <summary>Forgets the code that was read, because the program changed it.</summary>
        public void ForgetCode() => cache.Clear();

        /// <summary>The address of a function, also when sanCore does not have it: then the program stops when it is called.</summary>
        public ulong Resolve(string library, string name, int number)
        {
            if (images.Find(image => image.Name == library && image != Main) is { } image)
            {
                ulong place = image.FindExport(name, number, out string elsewhere);
                if (elsewhere != null)
                {
                    int dot = elsewhere.LastIndexOf('.');
                    return Resolve(elsewhere.Substring(0, dot).ToLowerInvariant(), elsewhere.Substring(dot + 1), 0);
                }

                return place != 0 ? place : AddMissing(library, name ?? "#" + number);
            }

            name ??= WindowsLibraries.NameOf(library, number);
            return FindFunction(library, name) is ulong found and not 0 ? found : AddMissing(library, name);
        }

        /// <summary>The address of a function or a value of Windows, or 0.</summary>
        public ulong FindFunction(string library, string name)
        {
            bool isC = WindowsLibraries.IsC(library);
            if (isC && C.FindValue(name) is ulong value and not 0)
            {
                return value;
            }

            return WindowsCalls.TryFind(isC, name, out ulong place) ? place : 0;
        }

        /// <summary>Loads a library that came with the program. Returns null when there is none.</summary>
        public PeImage LoadLibrary(string name, GuestThread thread)
        {
            string library = PeImage.LibraryName(name);
            PeImage loaded = images.Find(image => image.Name == library);
            if (loaded != null || WindowsLibraries.Has(library))
            {
                return loaded;
            }

            int count = images.Count;
            loaded = LoadFile(library);
            if (loaded != null && thread != null)
            {
                foreach (GuestThread other in threads)
                {
                    FillTls(other);
                }

                StartImages(thread, count);
            }

            return loaded;
        }

        /// <summary>The files that the program has in its memory, by address.</summary>
        public Dictionary<ulong, FileView> Views { get; } = new Dictionary<ulong, FileView>();

        /// <summary>The start of the place from <see cref="Regions"/> that an address is in, or 0.</summary>
        public ulong RegionOf(ulong address)
        {
            foreach (KeyValuePair<ulong, long> region in Regions)
            {
                if (address >= region.Key && address < region.Key + (ulong)region.Value)
                {
                    return region.Key;
                }
            }

            return 0;
        }

        /// <summary>A number that stands for a library of Windows itself. There is nothing to read at that address.</summary>
        public ulong ModuleFor(string library)
        {
            if (!modules.Contains(library))
            {
                modules.Add(library);
            }

            return FirstModule + (ulong)modules.IndexOf(library) * ModuleDistance;
        }

        /// <summary>The library that such a number stands for, or null.</summary>
        public string NameOfModule(ulong module)
        {
            ulong index = (module - FirstModule) / ModuleDistance;
            return module >= FirstModule && index < (ulong)modules.Count ? modules[(int)index] : null;
        }

        public ulong AllocateText(string text, bool isWide)
        {
            ulong address = Heap.Allocate((ulong)(text.Length * 4 + 4), false);
            if (address == 0)
            {
                throw new ProgramFault("There is not enough memory for it");
            }

            if (isWide)
            {
                Memory.WriteWide(address, text);
            }
            else
            {
                Memory.WriteText(address, text);
            }

            return address;
        }

        public void SetLastError(GuestThread thread, WindowsError error) => Memory.Write(thread.Block + (Is64 ? 0x68ul : 0x34), (uint)error);

        public uint GetLastError(GuestThread thread) => Memory.Read<uint>(thread.Block + (Is64 ? 0x68ul : 0x34));

        /// <summary>Where a thread keeps the value of a number from TlsAlloc.</summary>
        public ulong TlsPlace(GuestThread thread, uint number)
            => thread.Block + (Is64 ? 0x1480ul : 0xE10) + number * (ulong)PointerSize;

        private static void SetArguments(Cpu cpu, ulong[] arguments)
        {
            int[] registers = { Cpu.Rcx, Cpu.Rdx, 8, 9 };
            for (int n = 0; n < Math.Min(4, arguments.Length); n++)
            {
                cpu[registers[n]] = arguments[n];
            }
        }

        private void Prepare()
        {
            ProcessBlock = Memory.Allocate(GuestMemory.BlockSize);
            if (ProcessBlock == 0)
            {
                throw new ProgramFault("There is not enough free memory to start it");
            }

            FillEnvironment();
            images.Add(Main);
            Main.Load(Memory);
            FillProcessBlock();
            LoadImports(Main);
        }

        private PeImage LoadFile(string library)
        {
            string path = Paths.Find(library.Contains('.') ? library : library + ".dll", Path);
            byte[] file = path == null ? null : Host.OnFiles(() => WindowsPaths.ReadAll(path));
            if (file == null)
            {
                return null;
            }

            PeImage image = new PeImage(file, library);
            if (image.Is64 != Is64)
            {
                return null;
            }

            image.Load(Memory);
            images.Add(image);
            LoadImports(image);
            return image;
        }

        private void LoadImports(PeImage image)
        {
            string looked = null;
            foreach (PeImport import in image.ReadImports())
            {
                if (import.Library != looked)
                {
                    looked = import.Library;
                    LoadLibrary(looked, null);
                }

                WritePointer(import.Slot, Resolve(import.Library, import.Name, import.Number));
            }
        }

        /// <summary>Lets libraries prepare themselves, and calls what has to run before the program does.</summary>
        private void StartImages(GuestThread thread, int first = 0)
        {
            for (int n = images.Count - 1; n >= first; n--)
            {
                PeImage image = images[n];
                (uint table, int size) = image.Directory(9);
                ulong callbacks = size == 0 ? 0 : ReadPointer(image.Base + table + (ulong)PointerSize * 3);
                for (; callbacks != 0 && ReadPointer(callbacks) != 0; callbacks += (ulong)PointerSize)
                {
                    Call(thread, ReadPointer(callbacks), image.Base, 1, 0);
                }

                if (image != Main && image.Entry != 0)
                {
                    Call(thread, image.Entry, image.Base, 1, 0);
                }
            }
        }

        private void FillEnvironment()
        {
            string folder = Path.Substring(0, Path.LastIndexOf('\\') + 1);
            Environment["OS"] = "Windows_NT";
            Environment["PATH"] = folder;
            Environment["PATHEXT"] = ".COM;.EXE;.BAT;.CMD";
            Environment["SystemDrive"] = "C:";
            Environment["SystemRoot"] = @"C:\Windows";
            Environment["windir"] = @"C:\Windows";
            Environment["TEMP"] = Paths.Current;
            Environment["TMP"] = Paths.Current;
            Environment["USERPROFILE"] = Paths.Current;
            Environment["USERNAME"] = "user";
            Environment["COMPUTERNAME"] = "SANCORE";
            Environment["NUMBER_OF_PROCESSORS"] = "1";
            Environment["PROCESSOR_ARCHITECTURE"] = Is64 ? "AMD64" : "x86";
        }

        private void FillProcessBlock()
        {
            ulong width = (ulong)PointerSize;
            WritePointer(ProcessBlock + width * 2, Main.Base);
            ulong modules = ProcessBlock + 0x1000, parameters = ProcessBlock + 0x1100;
            WritePointer(ProcessBlock + width * 3, modules);
            WritePointer(ProcessBlock + width * 4, parameters);
            WritePointer(ProcessBlock + width * 6, WindowsHandles.Heap);

            // Three lists of libraries, all empty: the first and the last are the list itself
            Memory.Write(modules, 0x58u);
            for (ulong n = 0; n < 3; n++)
            {
                ulong list = modules + 8 + width + n * width * 2;
                WritePointer(list, list);
                WritePointer(list + width, list);
            }

            ulong version = ProcessBlock + (Is64 ? 0x118ul : 0xA4);
            Memory.Write(version, 10u);
            Memory.Write(version + 8, (ushort)WindowsLibraries.Build);
            Memory.Write(version + 12, 2u);
        }

        private void FillBlock(GuestThread thread)
        {
            ulong block = thread.Block, width = (ulong)PointerSize;
            ulong basics = Is64 ? 0 : uint.MaxValue; // the end of the list of exception handlers, in 32 bits
            WritePointer(block, basics);
            WritePointer(block + width, thread.StackLow + (ulong)thread.StackSize);
            WritePointer(block + width * 2, thread.StackLow);
            WritePointer(block + width * 6, block);
            WritePointer(block + width * 8, WindowsHandles.ProcessNumber);
            WritePointer(block + width * 9, (ulong)thread.Number);
            WritePointer(block + width * 11, block + ThreadPointers);
            WritePointer(block + width * 12, ProcessBlock);
        }

        /// <summary>Gives a thread its own copy of the values that every thread has apart.</summary>
        private void FillTls(GuestThread thread)
        {
            for (int n = 0; n < images.Count; n++)
            {
                (uint table, int size) = images[n].Directory(9);
                ulong place = thread.Block + ThreadPointers + (ulong)(n * PointerSize);
                if (size == 0 || ReadPointer(place) != 0)
                {
                    continue;
                }

                ulong entry = images[n].Base + table, width = (ulong)PointerSize;
                ulong start = ReadPointer(entry), end = ReadPointer(entry + width), number = ReadPointer(entry + width * 2);
                ulong copy = Heap.Allocate(end - start + Memory.Read<uint>(entry + width * 4) + 16, true);
                if (copy == 0)
                {
                    throw new ProgramFault("There is not enough memory for it");
                }

                Memory.Copy(copy, start, (long)(end - start));
                WritePointer(place, copy);
                Memory.Write(number, n);
            }
        }

        /// <summary>Runs one thread for a moment. Returns false when it only waits.</summary>
        private bool RunSlice(GuestThread thread)
        {
            pauseAt = Stopwatch.GetTimestamp() + (long)(SliceMs / 1000 * Stopwatch.Frequency);
            bool hasRun = false;
            while (!thread.HasEnded && thread.Paused == 0 && Stopwatch.GetTimestamp() < pauseAt)
            {
                if (!RunPart(thread))
                {
                    return hasRun;
                }

                hasRun = true;
            }

            CheckLimits();
            Screen.Flush();
            return hasRun;
        }

        private void RunCallback(GuestThread thread, ulong stack)
        {
            while (thread.Cpu.Place != WindowsCalls.PlaceOf(WindowsCalls.CallbackDone))
            {
                if (!RunPart(thread) && !RunOthers(thread))
                {
                    Rest();
                }

                CheckLimits();
                if (thread.HasJumped)
                {
                    if (thread.Cpu[Cpu.Rsp] >= stack)
                    {
                        // The program jumped out of this function, so the one that called it is over too
                        thread.Depth--;
                        throw new CallbackLeft();
                    }

                    thread.HasJumped = false;
                }
            }
        }

        /// <summary>Runs up to and including the next function of Windows. Returns false when that one has to wait.</summary>
        private bool RunPart(GuestThread thread)
        {
            Cpu cpu = thread.Cpu;
            cpu.Run(shouldPause);
            if (!WindowsCalls.IsCall(cpu.Place))
            {
                return true;
            }

            int number = WindowsCalls.NumberAt(cpu.Place);
            if (number == WindowsCalls.CallbackDone)
            {
                return true;
            }

            if (number == WindowsCalls.ThreadDone)
            {
                if (thread == threads[0])
                {
                    throw new ProgramExit((uint)cpu[Cpu.Rax]);
                }

                EndThread(thread, (uint)cpu[Cpu.Rax]);
                return true;
            }

            if (number >= MissingStart)
            {
                throw new ProgramFault($"It needs {missingNames[number - MissingStart]}, which sanCore does not have");
            }

            return Answer(thread, number);
        }

        private bool Answer(GuestThread thread, int number)
        {
            Cpu cpu = thread.Cpu;
            WindowsCall call = new WindowsCall(this, thread);
            Trace?.Invoke(thread, number);
            ulong result;
            (ulong outerStack, ulong outerPlace) = (thread.CallStack, thread.CallPlace);
            (thread.CallStack, thread.CallPlace) = (cpu[Cpu.Rsp], call.ReturnPlace);
            try
            {
                result = WindowsCalls.WorkOf(number)(call);
            }
            catch (CallbackLeft)
            {
                // RunCallback looks at HasJumped again when this is inside another function
                thread.HasJumped = thread.Depth > 0;
                (thread.CallStack, thread.CallPlace) = (outerStack, outerPlace);
                return true;
            }

            (thread.CallStack, thread.CallPlace) = (outerStack, outerPlace);

            if (call.HasToWait)
            {
                return false;
            }

            thread.IsWaiting = false;
            if (!call.HasJumped)
            {
                cpu[Cpu.Rax] = result;
                cpu.Place = cpu.Pop();
                if (!Is64)
                {
                    cpu[Cpu.Rsp] += (ulong)WindowsCalls.SlotsOf(number) * 4;
                }
            }

            return true;
        }

        private bool ShouldPause() => isStopping || Stopwatch.GetTimestamp() >= pauseAt;

        /// <summary>Ends the program when the user asked for that, or before the memory runs out.</summary>
        private void CheckLimits()
        {
            if (isStopping)
            {
                throw new ProgramExit(1);
            }

            // What sanCore needs to work for the program takes memory too
            if (!HasMemoryFor(0) && FreeMemory() < LeastFree)
            {
                throw new ProgramFault("The memory of this PC is almost full");
            }
        }

        private void Finish()
        {
            Screen.Flush();
            C.FlushAll();
            Handles.CloseAll();
            Screen.Flush();
        }

        private ulong AddMissing(string library, string name)
        {
            string whole = $"the Windows function {name} of {library}.dll";
            if (!missing.TryGetValue(whole, out ulong place))
            {
                place = WindowsCalls.PlaceOf(MissingStart + missingNames.Count);
                missingNames.Add(whole);
                missing.Add(whole, place);
            }

            return place;
        }

        private ulong ReadPointer(ulong address) => Is64 ? Memory.Read<ulong>(address) : Memory.Read<uint>(address);

        private void WritePointer(ulong address, ulong value)
        {
            if (Is64)
            {
                Memory.Write(address, value);
            }
            else
            {
                Memory.Write(address, (uint)value);
            }
        }

        /// <summary>A function that sanCore called was left without a return.</summary>
        private sealed class CallbackLeft : Exception
        {
        }
    }
}
