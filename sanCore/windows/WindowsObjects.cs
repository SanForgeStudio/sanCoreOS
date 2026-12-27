/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System;
using System.Collections.Generic;
using System.Runtime.Intrinsics;

namespace sanCore.windows
{
    /// <summary>Something that a program has a handle to, and may be able to wait for.</summary>
    public abstract class WindowsObject
    {
        public int Uses = 1; // handles can be copied
        public string Name;

        /// <summary>Whether waiting for it is over. If so, it is taken.</summary>
        public virtual bool TryTake(GuestThread thread) => true;

        /// <summary>The last handle to it is gone.</summary>
        public virtual void Close()
        {
        }
    }

    public sealed class EventObject : WindowsObject
    {
        public bool IsSet;
        public bool StaysSet;

        public override bool TryTake(GuestThread thread)
        {
            bool wasSet = IsSet;
            IsSet &= StaysSet;
            return wasSet;
        }
    }

    public sealed class SemaphoreObject : WindowsObject
    {
        public int Count;
        public int Most;

        public override bool TryTake(GuestThread thread)
        {
            if (Count == 0)
            {
                return false;
            }

            Count--;
            return true;
        }
    }

    public sealed class MutexObject : WindowsObject
    {
        public GuestThread Owner;
        public int Depth;

        public override bool TryTake(GuestThread thread)
        {
            if (Owner != null && Owner != thread && !Owner.HasEnded)
            {
                return false;
            }

            Owner = thread;
            Depth++;
            return true;
        }
    }

    /// <summary>The list of files in a folder, for FindNextFile.</summary>
    public sealed class SearchObject : WindowsObject
    {
        public Queue<FileFacts> Left;
    }

    /// <summary>A file whose content can be put in memory in one go.</summary>
    public sealed class MappingObject : WindowsObject
    {
        public WindowsFile File;
        public long Size;
        public bool CanWrite;
    }

    /// <summary>One thread of a Windows program, with its own processor.</summary>
    public sealed class GuestThread : WindowsObject
    {
        public Cpu Cpu;
        public int Number;
        public ulong Block; // the TEB
        public ulong StackLow;
        public long StackSize;
        public bool HasEnded;
        public uint ExitCode;
        public int Paused;
        public ulong Variable; // the condition variable it is waiting for
        public bool HasWoken; // by a change of that variable
        public HashSet<WindowsObject> Taken; // while it waits for many things together
        public long WaitEnd = -1; // when the function it is waiting in gives up, or -1 when it is not waiting
        public bool IsWaiting;
        public int Depth; // of functions of the program that sanCore called
        public ulong CallStack; // where the stack was when the program called the function of Windows that is busy now,
        public ulong CallPlace; // and where that will return to
        public readonly List<CallbackFrame> Frames = new List<CallbackFrame>(); // one for every such function, also from before
        public ulong ErrorPlace; // what the C library keeps for every thread: errno,
        public ulong TextPlace; // the text that functions such as asctime give,
        public ulong Rest; // and where strtok goes on
        public uint Random = 1;
        public CppExceptions.CppError Caught; // what the innermost busy catch is for
        public readonly Dictionary<ulong, int> CatchStates = new Dictionary<ulong, int>(); // by frame, of functions with a busy catch
        public ulong CatchFrame; // the function that will catch what is on its way,
        public int CatchState; // and how far it has to clean up first
        public bool HasJumped; // to another place on the stack, by longjmp or an exception

        public override bool TryTake(GuestThread thread) => HasEnded;
    }

    /// <summary>How the processor was when sanCore called a function of the program.</summary>
    public sealed class CallbackFrame
    {
        public readonly ulong[] Registers = new ulong[16];
        public readonly Vector128<byte>[] Vectors = new Vector128<byte>[16];
        public ulong CallStack;
        public ulong CallPlace;

        public void Save(GuestThread thread)
        {
            CallStack = thread.CallStack;
            CallPlace = thread.CallPlace;
            for (int n = 0; n < 16; n++)
            {
                Registers[n] = thread.Cpu[n];
                Vectors[n] = thread.Cpu.GetVector(n);
            }
        }
    }

    /// <summary>What there is to know about a file without opening it.</summary>
    public struct FileFacts
    {
        public string Name;
        public bool IsFolder;
        public long Size;
        public DateTime Changed;
        public bool IsReadOnly;
        public bool IsConsole;
    }
}
