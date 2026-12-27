/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System;
using System.Collections.Generic;

namespace sanCore.windows
{
    /// <summary>Does what a function of Windows would do, and returns what it would return.</summary>
    public delegate ulong WindowsFunction(WindowsCall call);

    /// <summary>
    /// The functions of Windows that sanCore has. A program finds them at addresses without memory,
    /// so when it gets to one, sanCore takes over for a moment.
    /// </summary>
    public static class WindowsCalls
    {
        public const int CallbackDone = 0;
        public const int ThreadDone = 1;

        private const ulong First = 0x7FFF_0000;
        private const int Distance = 8;

        private static readonly List<Entry> entries = new List<Entry>();
        private static readonly Dictionary<string, int> numbers = new Dictionary<string, int>();

        private struct Entry
        {
            public string Name;
            public int Slots;
            public WindowsFunction Work;
        }

        static WindowsCalls()
        {
            entries.Add(new Entry { Name = "end of a callback" });
            entries.Add(new Entry { Name = "end of a thread" });
            SystemFunctions.AddAll();
            SyncFunctions.AddAll();
            FileFunctions.AddAll();
            TextFunctions.AddAll();
            ExceptionFunctions.AddAll();
            CppExceptions.AddAll();
            CFunctions.AddAll();
            CFileFunctions.AddAll();
            CMathFunctions.AddAll();
        }

        public static bool IsCall(ulong place) => place >> 16 == First >> 16;

        public static ulong PlaceOf(int number) => First + (ulong)(number * Distance);

        public static int NumberAt(ulong place) => (int)(place - First) / Distance;

        public static string NameOf(int number) => entries[number].Name;

        /// <summary>How many places on the stack the arguments take in a program of 32 bits. The function itself removes them.</summary>
        public static int SlotsOf(int number) => entries[number].Slots;

        public static WindowsFunction WorkOf(int number) => entries[number].Work;

        /// <param name="isC">Functions of the C library can have the same name as one of Windows.</param>
        public static bool TryFind(bool isC, string name, out ulong place)
        {
            bool isFound = numbers.TryGetValue(isC ? "c:" + name : name, out int number);
            place = isFound ? PlaceOf(number) : 0;
            return isFound;
        }

        public static void Add(string name, int slots, WindowsFunction work)
        {
            numbers.Add(name, entries.Count);
            entries.Add(new Entry { Name = name, Slots = slots, Work = work });
        }

        /// <summary>Adds a function of the C library. Those leave their arguments on the stack.</summary>
        public static void AddC(string names, WindowsFunction work)
        {
            foreach (string name in names.Split(' '))
            {
                numbers.Add("c:" + name, entries.Count);
            }

            entries.Add(new Entry { Name = names.Split(' ')[0], Slots = 0, Work = work });
        }
    }

    /// <summary>
    /// One call of such a function. It reads the arguments from left to right: from registers and
    /// the stack, or from a list that the program made for functions such as vprintf.
    /// </summary>
    public sealed class WindowsCall
    {
        private readonly ulong start;
        private readonly bool isList;
        private int slot;

        public WindowsCall(WindowsProgram program, GuestThread thread)
        {
            Program = program;
            Thread = thread;
            start = thread.Cpu[Cpu.Rsp] + (program.Is64 ? 8ul : 4ul);
        }

        private WindowsCall(WindowsCall owner, ulong list)
        {
            Program = owner.Program;
            Thread = owner.Thread;
            start = list;
            isList = true;
        }

        public WindowsProgram Program { get; }
        public GuestThread Thread { get; }
        public GuestMemory Memory => Program.Memory;
        public Cpu Cpu => Thread.Cpu;
        public bool Is64 => Program.Is64;

        /// <summary>Set when the function cannot go on yet. It is then called again later, with the same arguments.</summary>
        public bool HasToWait { get; private set; }

        /// <summary>Set when the function changed the registers itself, so that there is nothing to return.</summary>
        public bool HasJumped { get; set; }

        /// <summary>The address the program goes on at after this function.</summary>
        public ulong ReturnPlace => Is64 ? Memory.Read<ulong>(start - 8) : Memory.Read<uint>(start - 4);

        /// <summary>A pointer, a handle, or a number that is as wide as those.</summary>
        public ulong Pointer()
        {
            int number = slot++;
            if (!Is64)
            {
                return Memory.Read<uint>(start + (ulong)number * 4);
            }

            return isList || number > 3 ? Memory.Read<ulong>(start + (ulong)number * 8) : number switch
            {
                0 => Cpu[Cpu.Rcx],
                1 => Cpu[Cpu.Rdx],
                2 => Cpu[8],
                _ => Cpu[9],
            };
        }

        public int Int() => (int)Pointer();

        public uint UInt() => (uint)Pointer();

        public bool Bool() => Int() != 0;

        /// <summary>A number of 64 bits, also in a program of 32 bits.</summary>
        public long Long()
        {
            ulong low = Pointer();
            return Is64 ? (long)low : (long)(low | Pointer() << 32);
        }

        /// <summary>A number as wide as a pointer, with a sign.</summary>
        public long Size() => Is64 ? (long)Pointer() : Int();

        public double Double()
        {
            if (Is64 && !isList && slot < 4)
            {
                return Cpu.GetDouble(slot++);
            }

            return BitConverter.Int64BitsToDouble(Long());
        }

        /// <summary>A decimal number behind the "..." of a function, which is not in the usual register.</summary>
        public double LooseDouble() => BitConverter.Int64BitsToDouble(Long());

        public float Single()
        {
            if (Is64 && slot < 4)
            {
                return Cpu.GetSingle(slot++);
            }

            return BitConverter.Int32BitsToSingle(Int());
        }

        /// <summary>Text of one byte per letter. Without any, the program stops, like it would on Windows.</summary>
        public string Text() => Memory.ReadText(Pointer());

        /// <summary>Text of two bytes per letter.</summary>
        public string Wide() => Memory.ReadWide(Pointer());

        public string AnyText(bool isWide) => isWide ? Wide() : Text();

        /// <summary>Text that a program may leave out. Then this is null.</summary>
        public string TextOrNull(bool isWide)
        {
            ulong address = Pointer();
            return address == 0 ? null : isWide ? Memory.ReadWide(address) : Memory.ReadText(address);
        }

        public WindowsCall List() => new WindowsCall(this, Pointer());

        /// <summary>Says why the function failed. Returns 0, which is what most functions then return.</summary>
        public ulong Fail(WindowsError error)
        {
            Program.SetLastError(Thread, error);
            return 0;
        }

        public ulong ReturnDouble(double value)
        {
            if (Is64)
            {
                Cpu.SetDouble(0, value);
            }
            else
            {
                Cpu.PushFloat(value);
            }

            return Cpu[Cpu.Rax];
        }

        public ulong ReturnSingle(float value)
        {
            if (Is64)
            {
                Cpu.SetSingle(0, value);
            }
            else
            {
                Cpu.PushFloat(value);
            }

            return Cpu[Cpu.Rax];
        }

        public ulong ReturnLong(long value)
        {
            if (!Is64)
            {
                Cpu[Cpu.Rdx] = (uint)(value >> 32);
            }

            return (ulong)value;
        }

        public void WritePointer(ulong address, ulong value)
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

        public ulong ReadPointer(ulong address) => Is64 ? Memory.Read<ulong>(address) : Memory.Read<uint>(address);

        /// <summary>
        /// Lets other threads go first, and tries this function again later. Returns false when it
        /// has waited for <paramref name="milliseconds"/> already. Below 0 it waits as long as it takes.
        /// </summary>
        public bool Wait(int milliseconds)
        {
            long now = Environment.TickCount64;
            if (!Thread.IsWaiting)
            {
                Thread.IsWaiting = true;
                Thread.WaitEnd = milliseconds < 0 ? long.MaxValue : now + milliseconds;
            }

            HasToWait = now < Thread.WaitEnd;
            return HasToWait;
        }

        /// <summary>Tries this function again later, however long it has waited already.</summary>
        public void KeepWaiting() => HasToWait = Thread.IsWaiting = true;
    }

    /// <summary>The numbers that Windows has for what can go wrong.</summary>
    public enum WindowsError
    {
        None = 0,
        NoFunction = 1,
        FileNotFound = 2,
        PathNotFound = 3,
        AccessDenied = 5,
        BadHandle = 6,
        NoMemory = 8,
        NotReady = 21,
        NoMoreFiles = 18,
        WriteProtected = 19,
        EndOfFile = 38,
        NotSupported = 50,
        FileExists = 80,
        BadParameter = 87,
        BufferTooSmall = 122,
        BadName = 123,
        ModuleNotFound = 126,
        FunctionNotFound = 127,
        FolderNotEmpty = 145,
        AlreadyExists = 183,
        MoreData = 234,
        NoUnicode = 1113,
        TimedOut = 1460,
    }
}
