/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System;
using System.Runtime.Intrinsics;

namespace sanCore.windows
{
    /// <summary>
    /// The functions of Windows for errors that a program throws and catches itself. A program of 64
    /// bits has tables that say how to leave every function, and which of them wants to know about an
    /// error. In 32 bits there is a list of those on the stack.
    /// </summary>
    public static class ExceptionFunctions
    {
        private const uint GccThrow = 0x20474343, MicrosoftThrow = 0xE06D7363, UnwindCode = 0xC0000027;
        private const uint CannotContinue = 1, IsUnwinding = 2, IsTarget = 0x20;
        private const int ContextSize = 1232, OldContextSize = 716;
        private const int RecordSize = 160;
        private const int DispatcherSize = 96;
        private const ulong EndOfList = uint.MaxValue;
        private const int MostFrames = 10000;
        private const int ContinueExecution = 0, ContinueSearch = 1;

        // Where things are in the CONTEXT of 64 bits. The registers are in the order of their numbers.
        private const ulong FlagsPlace = 0x44, RegistersPlace = 0x78, PlacePlace = 0xF8, VectorsPlace = 0x1A0;

        // And in that of 32 bits, from eax to edi
        private static readonly ulong[] oldRegisters = { 0xB0, 0xAC, 0xA8, 0xA4, 0xC4, 0xB4, 0xA0, 0x9C };
        private const ulong OldPlacePlace = 0xB8, OldFlagsPlace = 0xC0;

        private static void Add(string name, int slots, WindowsFunction work) => WindowsCalls.Add(name, slots, work);

        public static void AddAll()
        {
            Add("RaiseException", 4, Raise);
            Add("RtlCaptureContext", 1, c =>
            {
                Capture(c, c.Pointer());
                return 0;
            });
            Add("RtlRestoreContext", 2, c => Restore(c, c.Pointer()));
            Add("RtlLookupFunctionEntry", 3, c =>
            {
                ulong place = c.Pointer(), result = c.Pointer();
                ulong entry = FindEntry(c, place, out ulong image);
                c.WritePointer(result, image);
                return entry;
            });
            Add("RtlPcToFileHeader", 2, c =>
            {
                ulong image = ImageOf(c, c.Pointer())?.Base ?? 0;
                c.WritePointer(c.Pointer(), image);
                return image;
            });
            Add("RtlVirtualUnwind", 8, c =>
            {
                uint kind = c.UInt();
                ulong image = c.Pointer(), place = c.Pointer(), entry = c.Pointer(), context = c.Pointer(), data = c.Pointer(), frame = c.Pointer();
                ulong handler = LeaveFunction(c, kind, image, place, entry, context, out ulong handlerData, out ulong frameFound);
                c.Memory.Write(data, handlerData);
                c.Memory.Write(frame, frameFound);
                return handler;
            });
            Add("RtlUnwindEx", 6, UnwindEx);
            Add("RtlUnwind", 4, c => c.Is64 ? UnwindEx(c) : OldUnwind(c));
            Add("SetUnhandledExceptionFilter", 1, c => 0);
            Add("UnhandledExceptionFilter", 1, c => 1);
            Add("AddVectoredExceptionHandler", 2, c => 1);
            Add("RemoveVectoredExceptionHandler", 1, c => 1);
            Add("RtlCaptureStackBackTrace", 4, c => 0);

            WindowsCalls.AddC("__C_specific_handler", HandleC);
            WindowsCalls.AddC("__CxxFrameHandler4 _except_handler3 _except_handler4_common _except_handler4", c => ContinueSearch);
            WindowsCalls.AddC("_XcptFilter _seh_filter_exe _seh_filter_dll", c => 0);
            WindowsCalls.AddC("_setjmp _setjmpex _setjmp3 __intrinsic_setjmp __intrinsic_setjmpex", SetJump);
            WindowsCalls.AddC("longjmp __intrinsic_longjmp", LongJump);
        }

        private static ulong Raise(WindowsCall c)
        {
            uint code = c.UInt(), flags = c.UInt(), count = c.UInt();
            ulong list = c.Pointer();
            ulong[] arguments = new ulong[list == 0 ? 0 : Math.Min(count, 15)];
            for (int n = 0; n < arguments.Length; n++)
            {
                arguments[n] = c.ReadPointer(list + (ulong)(n * c.Program.PointerSize));
            }

            return Dispatch(c, code, flags, arguments);
        }

        /// <summary>Throws an error that the program does not go on after.</summary>
        public static ulong Throw(WindowsCall c, uint code, ulong[] arguments) => Dispatch(c, code, CannotContinue, arguments);

        public static ulong ImageStart(WindowsCall c, ulong place) => ImageOf(c, place)?.Base ?? 0;

        /// <summary>Goes through the functions that are busy, from the last to the first, until one wants the error.</summary>
        private static ulong Dispatch(WindowsCall c, uint code, uint flags, ulong[] arguments)
        {
            // Everything below goes on the stack of the program, under what it uses itself
            Cpu cpu = c.Cpu;
            ulong stack = cpu[Cpu.Rsp], space = stack - 4096 & ~63ul;
            ulong context = space, record = context + ContextSize, dispatcher = record + RecordSize, work = dispatcher + DispatcherSize;
            Capture(c, context);
            cpu[Cpu.Rsp] = space;
            WriteRecord(c, record, code, flags & CannotContinue, c.ReturnPlace, arguments);
            bool isHandled = c.Is64 ? Search(c, record, context, dispatcher, work) : OldSearch(c, record, context);
            if (isHandled)
            {
                return Restore(c, context);
            }

            if (code == GccThrow && (flags & CannotContinue) == 0)
            {
                // The C++ library of GCC has its own way to end the program
                cpu[Cpu.Rsp] = stack;
                return 0;
            }

            string what = code == MicrosoftThrow || code == GccThrow ? "an error of C++" : $"error {code:X8}";
            throw new ProgramFault($"It stopped because of {what}, which nothing in the program catches");
        }

        private static bool Search(WindowsCall c, ulong record, ulong context, ulong dispatcher, ulong work)
        {
            c.Memory.Copy(work, context, ContextSize);
            int depth = c.Thread.Depth;
            for (int n = 0; n < MostFrames; n++)
            {
                LeaveCallback(c, work, ref depth);
                ulong place = c.Memory.Read<ulong>(work + PlacePlace);
                ulong entry = FindEntry(c, place, out ulong image);
                if (entry == 0 && ImageOf(c, place) == null)
                {
                    return false; // the start of the thread, or a function of sanCore
                }

                ulong handler = LeaveFunction(c, 1, image, place, entry, work, out ulong data, out ulong frame);
                if (handler == 0)
                {
                    continue;
                }

                WriteDispatcher(c, dispatcher, place, image, entry, frame, 0, context, handler, data);
                if ((int)c.Program.Call(c.Thread, handler, record, frame, context, dispatcher) == ContinueExecution)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// When the caller is sanCore itself, goes on with the function of the program that called sanCore before that.
        /// </summary>
        private static void LeaveCallback(WindowsCall c, ulong context, ref int depth)
        {
            while (depth > 0 && c.Memory.Read<ulong>(context + PlacePlace) == WindowsCalls.PlaceOf(WindowsCalls.CallbackDone))
            {
                CallbackFrame frame = c.Thread.Frames[--depth];
                for (int n = 0; n < 16; n++)
                {
                    c.Memory.Write(context + RegistersPlace + (ulong)n * 8, frame.Registers[n]);
                    c.Memory.Write(context + VectorsPlace + (ulong)n * 16, frame.Vectors[n]);
                }

                c.Memory.Write(context + RegistersPlace + Cpu.Rsp * 8, frame.CallStack + 8);
                c.Memory.Write(context + PlacePlace, frame.CallPlace);
            }
        }

        private static void WriteRecord(WindowsCall c, ulong record, uint code, uint flags, ulong place, ulong[] arguments)
        {
            ulong width = (ulong)c.Program.PointerSize;
            c.Memory.Fill(record, 0, RecordSize);
            c.Memory.Write(record, code);
            c.Memory.Write(record + 4, flags);
            c.WritePointer(record + 8 + width, place);
            c.Memory.Write(record + 8 + width * 2, arguments.Length);
            ulong list = record + (c.Is64 ? 32ul : 20);
            for (int n = 0; n < arguments.Length; n++)
            {
                c.WritePointer(list + (ulong)n * width, arguments[n]);
            }
        }

        private static void WriteDispatcher(WindowsCall c, ulong dispatcher, ulong place, ulong image, ulong entry, ulong frame, ulong target, ulong context, ulong handler, ulong data)
        {
            ulong[] values = { place, image, entry, frame, target, context, handler, data, 0, 0 };
            for (int n = 0; n < values.Length; n++)
            {
                c.Memory.Write(dispatcher + (ulong)n * 8, values[n]);
            }
        }

        /// <summary>Leaves functions one by one, letting each clean up, until the one that catches the error. Goes on there.</summary>
        private static ulong UnwindEx(WindowsCall c)
        {
            ulong target = c.Pointer(), targetPlace = c.Pointer(), record = c.Pointer(), result = c.Pointer();
            ulong context = c.Pointer();
            Cpu cpu = c.Cpu;
            ulong space = cpu[Cpu.Rsp] - 4096 & ~63ul;
            ulong own = space, ownRecord = own + ContextSize, dispatcher = ownRecord + RecordSize, work = dispatcher + DispatcherSize;
            context = context == 0 || WindowsCalls.NameOf(WindowsCalls.NumberAt(cpu.Place)) == "RtlUnwind" ? own : context;
            Capture(c, context);
            if (record == 0)
            {
                record = ownRecord;
                WriteRecord(c, record, UnwindCode, 0, c.ReturnPlace, Array.Empty<ulong>());
            }

            cpu[Cpu.Rsp] = space;
            Leave(c, target, targetPlace, record, context, dispatcher, work);
            c.Memory.Write(context + RegistersPlace, result);
            c.Memory.Write(context + PlacePlace, targetPlace);
            return Restore(c, context);
        }

        /// <summary>
        /// Leaves all functions down to the one with this frame, for a catch of C++ in it. Returns
        /// where its registers are. The stack stays as it is, because the error itself is on it.
        /// </summary>
        public static ulong LeaveUntil(WindowsCall c, ulong frame, ulong record)
        {
            ulong context = c.Cpu[Cpu.Rsp] - 4096 & ~63ul, dispatcher = context + ContextSize, work = dispatcher + DispatcherSize;
            Capture(c, context);
            c.Cpu[Cpu.Rsp] = context;
            Leave(c, frame, 0, record, context, dispatcher, work);
            return context;
        }

        /// <summary>Calls a part of the function that <paramref name="context"/> is about, as if that function did it.</summary>
        public static ulong CallIn(WindowsCall c, ulong context, ulong place, params ulong[] arguments)
        {
            ulong stack = c.Cpu[Cpu.Rsp];
            for (int n = 0; n < 16; n++)
            {
                c.Cpu[n] = n == Cpu.Rsp ? stack : c.Memory.Read<ulong>(context + RegistersPlace + (ulong)n * 8);
                c.Cpu.SetVector(n, c.Memory.Read<Vector128<byte>>(context + VectorsPlace + (ulong)n * 16));
            }

            // When another error passes here, the search goes on in that function, and not in what was left
            c.Thread.CallStack = c.Memory.Read<ulong>(context + RegistersPlace + Cpu.Rsp * 8) - 8;
            c.Thread.CallPlace = c.Memory.Read<ulong>(context + PlacePlace);
            return c.Program.Call(c.Thread, place, arguments);
        }

        public static ulong GoOnIn(WindowsCall c, ulong context, ulong place)
        {
            c.Memory.Write(context + PlacePlace, place);
            return Restore(c, context);
        }

        private static void Leave(WindowsCall c, ulong target, ulong targetPlace, ulong record, ulong context, ulong dispatcher, ulong work)
        {
            uint flags = c.Memory.Read<uint>(record + 4) & CannotContinue | IsUnwinding | (target == 0 ? 4u : 0);
            int depth = c.Thread.Depth;
            for (int n = 0; n < MostFrames; n++)
            {
                LeaveCallback(c, context, ref depth);
                c.Memory.Copy(work, context, ContextSize);
                ulong place = c.Memory.Read<ulong>(context + PlacePlace);
                ulong entry = FindEntry(c, place, out ulong image);
                if (entry == 0 && ImageOf(c, place) == null)
                {
                    break;
                }

                ulong handler = LeaveFunction(c, 2, image, place, entry, work, out ulong data, out ulong frame);
                bool isTarget = frame == target && target != 0;
                c.Memory.Write(record + 4, flags | (isTarget ? IsTarget : 0));
                if (handler != 0)
                {
                    WriteDispatcher(c, dispatcher, place, image, entry, frame, targetPlace, context, handler, data);
                    c.Program.Call(c.Thread, handler, record, frame, context, dispatcher);
                }

                if (isTarget)
                {
                    return;
                }

                c.Memory.Copy(context, work, ContextSize);
            }

            throw new ProgramFault("It tried to go back to a function that is over already");
        }

        /// <summary>
        /// Undoes what the start of a function did to the registers, so that <paramref name="context"/>
        /// becomes that of its caller. Returns the function that handles errors for it, or 0.
        /// </summary>
        private static ulong LeaveFunction(WindowsCall c, uint kind, ulong image, ulong place, ulong entry, ulong context, out ulong data, out ulong frame)
        {
            GuestMemory memory = c.Memory;
            ulong Register(int number) => context + RegistersPlace + (ulong)number * 8;
            ulong stackPlace = Register(Cpu.Rsp), handler = 0;
            data = 0;
            frame = memory.Read<ulong>(stackPlace);
            bool isFirst = true;
            while (entry != 0)
            {
                ulong info = image + memory.Read<uint>(entry + 8);
                int flags = memory.Read<byte>(info) >> 3, count = memory.Read<byte>(info + 2), frameRegister = memory.Read<byte>(info + 3) & 15;
                ulong frameOffset = (ulong)(memory.Read<byte>(info + 3) >> 4) * 16;
                ulong offset = isFirst ? place - image - memory.Read<uint>(entry) : ulong.MaxValue;
                ulong after = info + 4 + (ulong)(count + 1 & ~1) * 2;
                if (isFirst && frameRegister != 0 && offset >= memory.Read<byte>(info + 1))
                {
                    frame = memory.Read<ulong>(Register(frameRegister)) - frameOffset;
                }

                for (int n = 0; n < count;)
                {
                    ulong step = info + 4 + (ulong)n * 2;
                    int at = memory.Read<byte>(step), what = memory.Read<byte>(step + 1) & 15, detail = memory.Read<byte>(step + 1) >> 4;
                    int length = what switch { 1 => detail == 0 ? 2 : 3, 4 or 8 => 2, 5 or 9 => 3, _ => 1 };
                    if (offset >= (ulong)at)
                    {
                        UndoStep(memory, context, step, what, detail, frameRegister, frameOffset);
                    }

                    n += length;
                }

                if ((flags & 4) != 0)
                {
                    entry = after; // the rest is in another table
                    isFirst = false;
                    continue;
                }

                bool isPastStart = place - image - memory.Read<uint>(entry) >= memory.Read<byte>(info + 1);
                if ((flags & kind) != 0 && (isPastStart || !isFirst))
                {
                    handler = image + memory.Read<uint>(after);
                    data = after + 4;
                }

                break;
            }

            ulong stack = memory.Read<ulong>(stackPlace);
            memory.Write(context + PlacePlace, memory.Read<ulong>(stack));
            memory.Write(stackPlace, stack + 8);
            return handler;
        }

        private static void UndoStep(GuestMemory memory, ulong context, ulong step, int what, int detail, int frameRegister, ulong frameOffset)
        {
            ulong Register(int number) => context + RegistersPlace + (ulong)number * 8;
            ulong stackPlace = Register(Cpu.Rsp), stack = memory.Read<ulong>(stackPlace);
            switch (what)
            {
                case 0: // push
                    memory.Write(Register(detail), memory.Read<ulong>(stack));
                    memory.Write(stackPlace, stack + 8);
                    break;
                case 1: // a large piece of the stack
                    memory.Write(stackPlace, stack + (detail == 0 ? memory.Read<ushort>(step + 2) * 8ul : memory.Read<uint>(step + 2)));
                    break;
                case 2: // a small piece
                    memory.Write(stackPlace, stack + (ulong)detail * 8 + 8);
                    break;
                case 3: // the stack is where another register points
                    memory.Write(stackPlace, memory.Read<ulong>(Register(frameRegister)) - frameOffset);
                    break;
                case 4: // a register that was put on the stack with mov
                    memory.Write(Register(detail), memory.Read<ulong>(stack + memory.Read<ushort>(step + 2) * 8ul));
                    break;
                case 5:
                    memory.Write(Register(detail), memory.Read<ulong>(stack + memory.Read<uint>(step + 2)));
                    break;
                case 8: // the same for an SSE register
                    memory.Copy(context + VectorsPlace + (ulong)detail * 16, stack + memory.Read<ushort>(step + 2) * 16ul, 16);
                    break;
                case 9:
                    memory.Copy(context + VectorsPlace + (ulong)detail * 16, stack + memory.Read<uint>(step + 2), 16);
                    break;
                case 10: // an interrupt, only in drivers
                    throw new ProgramFault("It has tables for errors that sanCore does not know");
            }
        }

        private static PeImage ImageOf(WindowsCall c, ulong place)
        {
            foreach (PeImage image in c.Program.Images)
            {
                if (place >= image.Base && place < image.Base + (ulong)image.Size)
                {
                    return image;
                }
            }

            return null;
        }

        /// <summary>The line of the table that is about the function at a place, or 0.</summary>
        private static ulong FindEntry(WindowsCall c, ulong place, out ulong start)
        {
            PeImage image = ImageOf(c, place);
            start = image?.Base ?? 0;
            (uint table, int size) = image?.Directory(3) ?? default;
            uint wanted = (uint)(place - start);
            int low = 0, high = size / 12 - 1;
            while (low <= high)
            {
                int middle = (low + high) / 2;
                ulong entry = start + table + (ulong)middle * 12;
                if (wanted < c.Memory.Read<uint>(entry))
                {
                    high = middle - 1;
                }
                else if (wanted >= c.Memory.Read<uint>(entry + 4))
                {
                    low = middle + 1;
                }
                else
                {
                    return entry;
                }
            }

            return 0;
        }

        /// <summary>Writes the registers as they are for the function that made this call, after it returns.</summary>
        private static void Capture(WindowsCall c, ulong context)
        {
            Cpu cpu = c.Cpu;
            c.Memory.Fill(context, 0, c.Is64 ? ContextSize : OldContextSize);
            if (!c.Is64)
            {
                c.Memory.Write(context, 0x10007u);
                for (int n = 0; n < 8; n++)
                {
                    c.Memory.Write(context + oldRegisters[n], (uint)cpu[n]);
                }

                c.Memory.Write(context + oldRegisters[Cpu.Rsp], (uint)cpu[Cpu.Rsp] + 4);
                c.Memory.Write(context + OldPlacePlace, (uint)c.ReturnPlace);
                c.Memory.Write(context + OldFlagsPlace, cpu.Flags);
                return;
            }

            c.Memory.Write(context + 0x30, 0x10000Fu);
            c.Memory.Write(context + 0x34, 0x1F80u);
            c.Memory.Write(context + FlagsPlace, cpu.Flags);
            for (int n = 0; n < 16; n++)
            {
                c.Memory.Write(context + RegistersPlace + (ulong)n * 8, cpu[n]);
                c.Memory.Write(context + VectorsPlace + (ulong)n * 16, cpu.GetVector(n));
            }

            c.Memory.Write(context + RegistersPlace + Cpu.Rsp * 8, cpu[Cpu.Rsp] + 8);
            c.Memory.Write(context + PlacePlace, c.ReturnPlace);
        }

        private static ulong Restore(WindowsCall c, ulong context)
        {
            Cpu cpu = c.Cpu;
            if (c.Is64)
            {
                for (int n = 0; n < 16; n++)
                {
                    cpu[n] = c.Memory.Read<ulong>(context + RegistersPlace + (ulong)n * 8);
                    cpu.SetVector(n, c.Memory.Read<Vector128<byte>>(context + VectorsPlace + (ulong)n * 16));
                }

                cpu.Flags = c.Memory.Read<uint>(context + FlagsPlace);
                cpu.Place = c.Memory.Read<ulong>(context + PlacePlace);
            }
            else
            {
                for (int n = 0; n < 8; n++)
                {
                    cpu[n] = c.Memory.Read<uint>(context + oldRegisters[n]);
                }

                cpu.Flags = c.Memory.Read<uint>(context + OldFlagsPlace);
                cpu.Place = c.Memory.Read<uint>(context + OldPlacePlace);
            }

            return Jumped(c);
        }

        public static ulong Jumped(WindowsCall c)
        {
            c.HasJumped = true;
            c.Thread.HasJumped = c.Thread.Depth > 0;
            return 0;
        }

        /// <summary>For __try in C. A table says which part of the function each handler is for.</summary>
        private static ulong HandleC(WindowsCall c)
        {
            ulong record = c.Pointer(), frame = c.Pointer(), context = c.Pointer(), dispatcher = c.Pointer();
            ulong place = c.Memory.Read<ulong>(dispatcher), image = c.Memory.Read<ulong>(dispatcher + 8), table = c.Memory.Read<ulong>(dispatcher + 56);
            uint offset = (uint)(place - image), flags = c.Memory.Read<uint>(record + 4);
            uint target = (uint)(c.Memory.Read<ulong>(dispatcher + 32) - image);
            uint count = c.Memory.Read<uint>(table);
            for (uint n = c.Memory.Read<uint>(dispatcher + 72); n < count; n++)
            {
                ulong line = table + 4 + n * 16;
                uint begin = c.Memory.Read<uint>(line), end = c.Memory.Read<uint>(line + 4), handler = c.Memory.Read<uint>(line + 8), jump = c.Memory.Read<uint>(line + 12);
                if (offset < begin || offset >= end)
                {
                    continue;
                }

                if ((flags & IsUnwinding) != 0)
                {
                    if ((flags & IsTarget) != 0 && target >= begin && target < end)
                    {
                        break; // it goes on inside this part
                    }

                    if (jump == 0)
                    {
                        c.Memory.Write(dispatcher + 72, n + 1);
                        c.Program.Call(c.Thread, image + handler, 1, frame);
                    }

                    continue;
                }

                if (jump == 0)
                {
                    continue;
                }

                int answer = 1;
                if (handler != 1)
                {
                    ulong pointers = c.Cpu[Cpu.Rsp] - 256 & ~15ul, stack = c.Cpu[Cpu.Rsp];
                    c.Memory.Write(pointers, record);
                    c.Memory.Write(pointers + 8, context);
                    c.Cpu[Cpu.Rsp] = pointers;
                    answer = (int)c.Program.Call(c.Thread, image + handler, pointers, frame);
                    c.Cpu[Cpu.Rsp] = stack;
                }

                if (answer < 0)
                {
                    return ContinueExecution;
                }

                if (answer > 0)
                {
                    // Runs the unwinder as if the program called it, and that never comes back
                    WindowsCalls.TryFind(false, "RtlUnwindEx", out ulong unwind);
                    c.Program.Call(c.Thread, unwind, frame, image + jump, record, c.Memory.Read<uint>(record), 0, 0);
                }
            }

            return ContinueSearch;
        }

        private static bool OldSearch(WindowsCall c, ulong record, ulong context)
        {
            ulong frame = c.Memory.Read<uint>(c.Thread.Block);
            for (int n = 0; n < MostFrames && frame != EndOfList && frame != 0; n++)
            {
                ulong handler = c.Memory.Read<uint>(frame + 4);
                if ((int)c.Program.Call(c.Thread, handler, record, frame, context, 0) == ContinueExecution)
                {
                    return true;
                }

                frame = c.Memory.Read<uint>(frame);
            }

            return false;
        }

        private static ulong OldUnwind(WindowsCall c)
        {
            ulong target = c.Pointer(), place = c.Pointer(), record = c.Pointer(), result = c.Pointer();
            Cpu cpu = c.Cpu;
            ulong stack = cpu[Cpu.Rsp], returnPlace = c.ReturnPlace, space = stack - 2048 & ~15ul, context = space;
            Capture(c, context);
            if (record == 0)
            {
                record = context + OldContextSize;
                WriteRecord(c, record, UnwindCode, 0, returnPlace, Array.Empty<ulong>());
            }

            OldLeave(c, target, record, context);

            // The place to go on at is nearly always the one right after the call
            c.Memory.Write(stack, (uint)(place == 0 ? returnPlace : place));
            return result;
        }

        /// <summary>Lets everything in the list of handlers clean up, down to one line, and removes it from the list.</summary>
        private static void OldLeave(WindowsCall c, ulong target, ulong record, ulong context)
        {
            Cpu cpu = c.Cpu;
            ulong[] kept = new ulong[8];
            for (int n = 0; n < 8; n++)
            {
                kept[n] = cpu[n];
            }

            cpu[Cpu.Rsp] = context;
            c.Memory.Write(record + 4, c.Memory.Read<uint>(record + 4) | IsUnwinding | (target == 0 ? 4u : 0));
            ulong frame = c.Memory.Read<uint>(c.Thread.Block);
            for (int n = 0; n < MostFrames && frame != EndOfList && frame != 0 && frame != target; n++)
            {
                c.Program.Call(c.Thread, c.Memory.Read<uint>(frame + 4), record, frame, context, 0);
                frame = c.Memory.Read<uint>(frame);
                c.Memory.Write(c.Thread.Block, (uint)frame);
            }

            for (int n = 0; n < 8; n++)
            {
                cpu[n] = kept[n];
            }
        }

        public static void OldLeaveUntil(WindowsCall c, ulong line, ulong record)
        {
            ulong context = c.Cpu[Cpu.Rsp] - 2048 & ~15ul;
            Capture(c, context);
            OldLeave(c, line, record, context);
        }

        private static ulong SetJump(WindowsCall c)
        {
            ulong buffer = c.Pointer();
            Cpu cpu = c.Cpu;
            if (c.Is64)
            {
                ulong[] values = { 0, cpu[Cpu.Rbx], cpu[Cpu.Rsp] + 8, cpu[Cpu.Rbp], cpu[Cpu.Rsi], cpu[Cpu.Rdi], cpu[12], cpu[13], cpu[14], cpu[15], c.ReturnPlace, 0 };
                for (int n = 0; n < values.Length; n++)
                {
                    c.Memory.Write(buffer + (ulong)n * 8, values[n]);
                }

                for (int n = 6; n < 16; n++)
                {
                    c.Memory.Write(buffer + (ulong)n * 16, cpu.GetVector(n));
                }

                return 0;
            }

            uint[] old = { (uint)cpu[Cpu.Rbp], (uint)cpu[Cpu.Rbx], (uint)cpu[Cpu.Rdi], (uint)cpu[Cpu.Rsi], (uint)cpu[Cpu.Rsp] + 4, (uint)c.ReturnPlace, c.Memory.Read<uint>(c.Thread.Block) };
            for (int n = 0; n < old.Length; n++)
            {
                c.Memory.Write(buffer + (ulong)n * 4, old[n]);
            }

            return 0;
        }

        private static ulong LongJump(WindowsCall c)
        {
            ulong buffer = c.Pointer();
            uint value = Math.Max(1, c.UInt());
            Cpu cpu = c.Cpu;
            int[] registers = c.Is64
                ? new[] { -1, Cpu.Rbx, Cpu.Rsp, Cpu.Rbp, Cpu.Rsi, Cpu.Rdi, 12, 13, 14, 15 }
                : new[] { Cpu.Rbp, Cpu.Rbx, Cpu.Rdi, Cpu.Rsi, Cpu.Rsp };
            ulong width = (ulong)c.Program.PointerSize;
            for (int n = 0; n < registers.Length; n++)
            {
                if (registers[n] >= 0)
                {
                    cpu[registers[n]] = c.ReadPointer(buffer + (ulong)n * width);
                }
            }

            cpu.Place = c.ReadPointer(buffer + (ulong)registers.Length * width);
            if (c.Is64)
            {
                for (int n = 6; n < 16; n++)
                {
                    cpu.SetVector(n, c.Memory.Read<Vector128<byte>>(buffer + (ulong)n * 16));
                }
            }
            else
            {
                c.Memory.Write(c.Thread.Block, c.Memory.Read<uint>(buffer + 24));
            }

            cpu[Cpu.Rax] = value;
            return Jumped(c);
        }
    }
}
