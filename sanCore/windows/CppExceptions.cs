/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System;

namespace sanCore.windows
{
    /// <summary>
    /// Finds the "catch" for errors that programs made with the C++ compiler of Microsoft throw.
    /// The compiler gives every function a table with its try blocks, and with what has to be
    /// cleaned up when it is left early. Which part of the function is busy is called its state.
    /// </summary>
    public static class CppExceptions
    {
        private const uint Thrown = 0xE06D7363;
        private const uint IsUnwinding = 6, IsTarget = 0x20;
        private const int ContinueSearch = 1;
        private const uint OldestTable = 0x19930520, NewestTable = 0x19930522;
        private const int ByReference = 8, IsSimple = 1, HasVirtualBase = 4;
        private const int Outside = -1;

        /// <summary>The table of a function, for one busy call of it.</summary>
        private struct Function
        {
            public ulong Table;
            public ulong Image; // what the places in the tables count from. 0 in 32 bits, where they are addresses.
            public ulong Frame; // where the local values are
            public bool Is64;
            public GuestMemory Memory;

            public int StateCount => Memory.Read<int>(Table + 4);
            public int TryCount => Memory.Read<int>(Table + 12);
            public int CatchSize => Is64 ? 20 : 16;

            public ulong At(ulong place) => Image + Memory.Read<uint>(place);

            public TryBlock Try(int number)
            {
                ulong place = At(Table + 16) + (ulong)number * 20;
                return new TryBlock
                {
                    Low = Memory.Read<int>(place),
                    High = Memory.Read<int>(place + 4),
                    CatchHigh = Memory.Read<int>(place + 8),
                    CatchCount = Memory.Read<int>(place + 12),
                    Catches = At(place + 16),
                };
            }

            /// <summary>The state outside of this one, and what to clean up on the way there (or 0).</summary>
            public (int Outer, ulong Action) Leave(int state)
            {
                ulong place = At(Table + 8) + (ulong)state * 8;
                uint action = Memory.Read<uint>(place + 4);
                return (Memory.Read<int>(place), action == 0 ? 0 : Image + action);
            }
        }

        private struct TryBlock
        {
            public int Low, High, CatchHigh, CatchCount;
            public ulong Catches;
        }

        /// <summary>An error on its way, or one that a catch is busy with.</summary>
        public sealed class CppError
        {
            public ulong Item;
            public ulong Kind;
            public ulong Image;
        }

        public static void AddAll()
        {
            WindowsCalls.AddC("_CxxThrowException", c =>
            {
                ulong item = c.Pointer(), kind = c.Pointer();
                if (kind == 0 && c.Thread.Caught is { } again)
                {
                    (item, kind) = (again.Item, again.Kind); // "throw;" without anything
                }

                return ExceptionFunctions.Throw(c, Thrown, c.Is64 ? new[] { OldestTable, item, kind, ExceptionFunctions.ImageStart(c, kind) } : new[] { OldestTable, item, kind });
            });
            WindowsCalls.AddC("__CxxFrameHandler __CxxFrameHandler2 __CxxFrameHandler3", c => c.Is64 ? Handle(c) : HandleOld(c));
        }

        private static ulong Handle(WindowsCall c)
        {
            ulong record = c.Pointer(), frame = c.Pointer(), context = c.Pointer(), dispatcher = c.Pointer();
            GuestMemory memory = c.Memory;
            ulong place = memory.Read<ulong>(dispatcher), image = memory.Read<ulong>(dispatcher + 8), entry = memory.Read<ulong>(dispatcher + 16);
            Function function = new Function { Image = image, Frame = frame, Is64 = true, Memory = memory };
            function.Table = function.At(memory.Read<ulong>(dispatcher + 56));
            if (!IsTable(function))
            {
                return ContinueSearch;
            }

            int state = StateAt(function, (uint)(place - image)), floor = Outside, ceiling = int.MaxValue;
            if (FindOwner(ref function, memory.Read<uint>(entry)) is { } owner)
            {
                // This is not the function itself but the inside of a catch, which counts as a function here
                (floor, ceiling) = (owner.High, owner.CatchHigh);
            }
            else if (c.Thread.CatchStates.TryGetValue(function.Frame, out int outer))
            {
                state = outer; // one of its catches is busy, and that has been here already
            }

            uint flags = memory.Read<uint>(record + 4);
            if ((flags & IsUnwinding) != 0)
            {
                if ((flags & IsTarget) == 0)
                {
                    CleanUp(c, function, state, floor);
                    if (floor == Outside)
                    {
                        c.Thread.CatchStates.Remove(function.Frame);
                    }
                }
                else if (c.Thread.CatchFrame == frame)
                {
                    c.Thread.CatchFrame = 0;
                    CleanUp(c, function, state, c.Thread.CatchState);
                }

                return ContinueSearch;
            }

            if (memory.Read<uint>(record) != Thrown || !FindCatch(c, function, record, state, floor, ceiling, out TryBlock block, out ulong handler))
            {
                return ContinueSearch;
            }

            CppError error = ErrorIn(c, record), before = c.Thread.Caught;
            (c.Thread.CatchFrame, c.Thread.CatchState) = (frame, block.Low);
            ulong target = ExceptionFunctions.LeaveUntil(c, frame, record);
            bool wasBusy = c.Thread.CatchStates.TryGetValue(function.Frame, out int stateBefore);
            if (floor == Outside)
            {
                c.Thread.CatchStates[function.Frame] = function.Leave(block.Low).Outer;
            }

            c.Thread.Caught = error;
            ulong next = ExceptionFunctions.CallIn(c, target, handler, 0, function.Frame);
            c.Thread.Caught = before;
            if (floor == Outside && wasBusy)
            {
                c.Thread.CatchStates[function.Frame] = stateBefore;
            }
            else if (floor == Outside)
            {
                c.Thread.CatchStates.Remove(function.Frame);
            }

            Destroy(c, error, before);
            return ExceptionFunctions.GoOnIn(c, target, next);
        }

        /// <summary>
        /// The same in 32 bits. There the state is a value on the stack, and a function finds its
        /// local values from ebp, which is always 12 above the line in the list of handlers.
        /// </summary>
        private static ulong HandleOld(WindowsCall c)
        {
            ulong record = c.Pointer(), line = c.Pointer();
            GuestMemory memory = c.Memory;
            Cpu cpu = c.Cpu;
            Function function = new Function { Table = cpu[Cpu.Rax], Frame = line + 12, Memory = memory };
            if (!IsTable(function))
            {
                return ContinueSearch;
            }

            int state = memory.Read<int>(line + 8);
            if ((memory.Read<uint>(record + 4) & IsUnwinding) != 0)
            {
                CleanUp(c, function, state, Outside);
                return ContinueSearch;
            }

            if (memory.Read<uint>(record) != Thrown || !FindCatch(c, function, record, state, Outside, int.MaxValue, out TryBlock block, out ulong handler))
            {
                return ContinueSearch;
            }

            CppError error = ErrorIn(c, record), before = c.Thread.Caught;
            ExceptionFunctions.OldLeaveUntil(c, line, record);
            CleanUp(c, function, state, block.Low);
            memory.Write(line + 8, function.Leave(block.Low).Outer);
            c.Thread.Caught = error;
            ulong next = CallOld(c, function, handler);
            c.Thread.Caught = before;
            Destroy(c, error, before);
            cpu[Cpu.Rbp] = function.Frame;
            cpu[Cpu.Rsp] = memory.Read<uint>(line - 4);
            cpu.Place = next;
            return ExceptionFunctions.Jumped(c);
        }

        private static ulong CallOld(WindowsCall c, Function function, ulong place)
        {
            ulong own = c.Cpu[Cpu.Rbp];
            c.Cpu[Cpu.Rbp] = function.Frame;
            ulong result = c.Program.Call(c.Thread, place);
            c.Cpu[Cpu.Rbp] = own;
            return result;
        }

        private static bool IsTable(Function function) => function.Memory.Read<uint>(function.Table) is >= OldestTable and <= NewestTable;

        private static int StateAt(Function function, uint place)
        {
            int count = function.Memory.Read<int>(function.Table + 20), state = Outside;
            ulong map = function.At(function.Table + 24);
            for (int n = 0; n < count && function.Memory.Read<uint>(map + (ulong)n * 8) <= place; n++)
            {
                state = function.Memory.Read<int>(map + (ulong)n * 8 + 4);
            }

            return state;
        }

        /// <summary>The try block that the code starting at <paramref name="start"/> is a catch of, or null.</summary>
        private static TryBlock? FindOwner(ref Function function, uint start)
        {
            for (int n = 0; n < function.TryCount; n++)
            {
                TryBlock block = function.Try(n);
                for (int k = 0; k < block.CatchCount; k++)
                {
                    ulong place = block.Catches + (ulong)(k * function.CatchSize);
                    if (function.Memory.Read<uint>(place + 12) == start)
                    {
                        function.Frame = function.Memory.Read<ulong>(function.Frame + function.Memory.Read<uint>(place + 16));
                        return block;
                    }
                }
            }

            return null;
        }

        private static void CleanUp(WindowsCall c, Function function, int state, int until)
        {
            while (state > until && state < function.StateCount)
            {
                (int outer, ulong action) = function.Leave(state);
                if (!function.Is64)
                {
                    c.Memory.Write(function.Frame - 4, outer);
                }

                if (action != 0)
                {
                    if (function.Is64)
                    {
                        c.Program.Call(c.Thread, action, 0, function.Frame);
                    }
                    else
                    {
                        CallOld(c, function, action);
                    }
                }

                state = outer;
            }
        }

        private static bool FindCatch(WindowsCall c, Function function, ulong record, int state, int floor, int ceiling, out TryBlock found, out ulong handler)
        {
            GuestMemory memory = c.Memory;
            CppError error = ErrorIn(c, record);
            for (int n = 0; n < function.TryCount; n++)
            {
                found = function.Try(n);
                if (state < found.Low || state > found.High || found.Low <= floor || found.CatchHigh > ceiling)
                {
                    continue;
                }

                for (int k = 0; k < found.CatchCount; k++)
                {
                    ulong place = found.Catches + (ulong)(k * function.CatchSize);
                    int how = memory.Read<int>(place);
                    uint wanted = memory.Read<uint>(place + 4);
                    if (Fits(c, error, wanted == 0 ? 0 : function.Image + wanted, out ulong kind))
                    {
                        int local = memory.Read<int>(place + 8);
                        if (kind != 0 && wanted != 0 && local != 0)
                        {
                            Give(c, error, kind, how, function.Frame + (ulong)local);
                        }

                        handler = function.At(place + 12);
                        return true;
                    }
                }
            }

            found = default;
            handler = 0;
            return false;
        }

        private static CppError ErrorIn(WindowsCall c, ulong record)
        {
            ulong list = record + (c.Is64 ? 32ul : 20), width = (ulong)c.Program.PointerSize;
            return new CppError
            {
                Item = c.ReadPointer(list + width),
                Kind = c.ReadPointer(list + width * 2),
                Image = c.Is64 ? c.ReadPointer(list + width * 3) : 0,
            };
        }

        /// <summary>An error fits a catch when the catch is for everything, or for one of the types that the error is.</summary>
        private static bool Fits(WindowsCall c, CppError error, ulong wanted, out ulong kind)
        {
            GuestMemory memory = c.Memory;
            ulong namePlace = (ulong)c.Program.PointerSize * 2;
            kind = 0;
            if (wanted == 0 || memory.Read<byte>(wanted + namePlace) == 0)
            {
                return true;
            }

            string name = memory.ReadText(wanted + namePlace);
            ulong list = error.Kind == 0 ? 0 : error.Image + memory.Read<uint>(error.Kind + 12);
            int count = list == 0 ? 0 : memory.Read<int>(list);
            for (int n = 0; n < count; n++)
            {
                kind = error.Image + memory.Read<uint>(list + 4 + (ulong)n * 4);
                if (memory.ReadText(error.Image + memory.Read<uint>(kind + 4) + namePlace) == name)
                {
                    return true;
                }
            }

            kind = 0;
            return false;
        }

        /// <summary>Puts the error in the variable of the catch.</summary>
        private static void Give(WindowsCall c, CppError error, ulong kind, int how, ulong target)
        {
            GuestMemory memory = c.Memory;
            int traits = memory.Read<int>(kind), size = memory.Read<int>(kind + 20);
            uint copy = memory.Read<uint>(kind + 24);
            ulong item = error.Item;
            if ((how & ByReference) != 0)
            {
                c.WritePointer(target, Adjust(c, item, kind));
            }
            else if ((traits & IsSimple) != 0)
            {
                memory.Copy(target, item, size);
                if (size == c.Program.PointerSize && c.ReadPointer(target) is var pointer and not 0)
                {
                    c.WritePointer(target, Adjust(c, pointer, kind));
                }
            }
            else if (copy == 0)
            {
                memory.Copy(target, Adjust(c, item, kind), size);
            }
            else
            {
                CallMember(c, error.Image + copy, target, Adjust(c, item, kind), (traits & HasVirtualBase) != 0 ? 1ul : 0);
            }
        }

        /// <summary>The place of a base class inside of an item.</summary>
        private static ulong Adjust(WindowsCall c, ulong item, ulong kind)
        {
            GuestMemory memory = c.Memory;
            int distance = memory.Read<int>(kind + 8), table = memory.Read<int>(kind + 12), row = memory.Read<int>(kind + 16);
            if (table >= 0)
            {
                ulong place = item + (ulong)table;
                item = place + (ulong)memory.Read<int>(c.ReadPointer(place) + (ulong)row);
            }

            return item + (ulong)distance;
        }

        /// <summary>Calls a function that belongs to an item. In 32 bits those want it in ecx.</summary>
        private static void CallMember(WindowsCall c, ulong function, ulong item, params ulong[] arguments)
        {
            if (c.Is64)
            {
                ulong[] all = new ulong[arguments.Length + 1];
                all[0] = item;
                arguments.CopyTo(all, 1);
                c.Program.Call(c.Thread, function, all);
                return;
            }

            c.Cpu[Cpu.Rcx] = item;
            c.Program.Call(c.Thread, function, arguments);
        }

        private static void Destroy(WindowsCall c, CppError error, CppError outer)
        {
            uint function = error.Kind == 0 ? 0 : c.Memory.Read<uint>(error.Kind + 4);
            if (function != 0 && outer?.Item != error.Item)
            {
                CallMember(c, error.Image + function, error.Item);
            }
        }
    }
}
