/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System;
using System.Collections.Generic;

namespace sanCore.windows
{
    /// <summary>
    /// The functions of Windows for threads, and for letting them wait for each other. Only one
    /// thread of a program runs at a time, and never stops in the middle of one of these.
    /// </summary>
    public static class SyncFunctions
    {
        private const ulong WaitTimeout = 258;
        private const uint WaitFailed = uint.MaxValue;
        private const uint NoTls = uint.MaxValue;
        private const uint StillActive = 259;
        private const uint StartPaused = 4;

        private static void Add(string name, int slots, WindowsFunction work) => WindowsCalls.Add(name, slots, work);

        public static void AddAll()
        {
            AddThreads();
            AddTls();
            AddLocks();
            AddObjects();
            AddLists();
        }

        /// <summary>Starts a thread for CreateThread and for _beginthreadex. Returns its handle, or 0.</summary>
        public static ulong StartThread(WindowsCall c, long stackSize, ulong function, ulong argument, uint how, ulong numberPlace)
        {
            GuestThread thread = c.Program.AddThread(function, argument, stackSize);
            if (thread == null)
            {
                return c.Fail(WindowsError.NoMemory);
            }

            thread.Paused = (how & StartPaused) != 0 ? 1 : 0;
            if (numberPlace != 0)
            {
                c.Memory.Write(numberPlace, thread.Number);
            }

            return c.Program.Handles.Add(thread);
        }

        private static void AddThreads()
        {
            Add("CreateThread", 6, c =>
            {
                c.Pointer();
                long size = c.Size();
                ulong function = c.Pointer(), argument = c.Pointer();
                uint how = c.UInt();
                return StartThread(c, size, function, argument, how, c.Pointer());
            });
            Add("ExitThread", 1, c =>
            {
                EndThread(c, c.UInt());
                return 0;
            });
            Add("TerminateThread", 2, c =>
            {
                GuestThread thread = c.Program.Handles.Get<GuestThread>(c.Pointer(), c.Thread);
                c.Program.EndThread(thread, c.UInt());
                return 1;
            });
            Add("GetCurrentThread", 0, c => c.Is64 ? ulong.MaxValue - 1 : uint.MaxValue - 1);
            Add("GetCurrentThreadId", 0, c => (ulong)c.Thread.Number);
            Add("GetThreadId", 1, c => (ulong)(c.Program.Handles.Get<GuestThread>(c.Pointer(), c.Thread)?.Number ?? 0));
            Add("GetExitCodeThread", 2, c =>
            {
                GuestThread thread = c.Program.Handles.Get<GuestThread>(c.Pointer(), c.Thread);
                if (thread == null)
                {
                    return c.Fail(WindowsError.BadHandle);
                }

                c.Memory.Write(c.Pointer(), thread.HasEnded ? thread.ExitCode : StillActive);
                return 1;
            });
            Add("ResumeThread", 1, c =>
            {
                GuestThread thread = c.Program.Handles.Get<GuestThread>(c.Pointer(), c.Thread);
                if (thread == null)
                {
                    c.Fail(WindowsError.BadHandle);
                    return WaitFailed;
                }

                int paused = thread.Paused;
                thread.Paused = Math.Max(0, paused - 1);
                return (ulong)paused;
            });
            Add("SuspendThread", 1, c =>
            {
                GuestThread thread = c.Program.Handles.Get<GuestThread>(c.Pointer(), c.Thread);
                return thread == null ? WaitFailed : (ulong)thread.Paused++;
            });
            Add("IsThreadAFiber", 0, c => 0);
            Add("GetThreadPriority", 1, c => 0);
            Add("SetThreadPriority", 2, c => 1);
            Add("SetThreadAffinityMask", 2, c => 1);
            Add("SetThreadDescription", 2, c => 0);
            Add("SetThreadStackGuarantee", 1, c => 1);
            Add("GetCurrentThreadStackLimits", 2, c =>
            {
                c.WritePointer(c.Pointer(), c.Thread.StackLow);
                c.WritePointer(c.Pointer(), c.Thread.StackLow + (ulong)c.Thread.StackSize);
                return 0;
            });
            Add("Sleep", 1, c =>
            {
                c.Wait(c.Int());
                return 0;
            });
            Add("SleepEx", 2, c =>
            {
                c.Wait(c.Int());
                return 0;
            });
            Add("SwitchToThread", 0, c =>
            {
                c.Wait(0);
                return 1;
            });
        }

        public static void EndThread(WindowsCall c, uint code)
        {
            if (c.Thread == c.Program.Threads[0])
            {
                throw new ProgramExit(code);
            }

            c.Program.EndThread(c.Thread, code);
            c.HasJumped = true;
        }

        private static void AddTls()
        {
            WindowsFunction allocate = c =>
            {
                bool[] used = c.Program.UsedTls;
                int number = Array.IndexOf(used, false);
                if (number < 0)
                {
                    c.Fail(WindowsError.NoMemory);
                    return NoTls;
                }

                used[number] = true;
                foreach (GuestThread thread in c.Program.Threads)
                {
                    c.WritePointer(c.Program.TlsPlace(thread, (uint)number), 0);
                }

                return (ulong)number;
            };
            Add("TlsAlloc", 0, allocate);
            Add("FlsAlloc", 1, allocate);
            WindowsFunction free = c =>
            {
                uint number = c.UInt();
                if (number < 64)
                {
                    c.Program.UsedTls[number] = false;
                }

                return 1;
            };
            Add("TlsFree", 1, free);
            Add("FlsFree", 1, free);
            WindowsFunction get = c =>
            {
                uint number = c.UInt();
                c.Fail(number < 64 ? WindowsError.None : WindowsError.BadParameter);
                return number < 64 ? c.ReadPointer(c.Program.TlsPlace(c.Thread, number)) : 0;
            };
            Add("TlsGetValue", 1, get);
            Add("FlsGetValue", 1, get);
            WindowsFunction set = c =>
            {
                uint number = c.UInt();
                if (number >= 64)
                {
                    return c.Fail(WindowsError.BadParameter);
                }

                c.WritePointer(c.Program.TlsPlace(c.Thread, number), c.Pointer());
                return 1;
            };
            Add("TlsSetValue", 2, set);
            Add("FlsSetValue", 2, set);
        }

        // A lock (CRITICAL_SECTION) starts with a pointer. After that come a counter, how often it is taken, and by whom.
        private static ulong DepthOf(WindowsCall c, ulong section) => section + (c.Is64 ? 12ul : 8);

        private static ulong OwnerOf(WindowsCall c, ulong section) => section + (c.Is64 ? 16ul : 12);

        private static void AddLocks()
        {
            WindowsFunction initialize = c =>
            {
                ulong section = c.Pointer();
                c.Memory.Fill(section, 0, c.Is64 ? 40 : 24);
                c.Memory.Write(section + (c.Is64 ? 8ul : 4), -1);
                return 1;
            };
            Add("InitializeCriticalSection", 1, initialize);
            Add("InitializeCriticalSectionAndSpinCount", 2, initialize);
            Add("InitializeCriticalSectionEx", 3, initialize);
            Add("DeleteCriticalSection", 1, c => 0);
            Add("SetCriticalSectionSpinCount", 2, c => 0);
            Add("EnterCriticalSection", 1, c =>
            {
                if (!TryEnter(c, c.Pointer()))
                {
                    c.Wait(-1);
                }

                return 0;
            });
            Add("TryEnterCriticalSection", 1, c => TryEnter(c, c.Pointer()) ? 1ul : 0);
            Add("LeaveCriticalSection", 1, c =>
            {
                Leave(c, c.Pointer());
                return 0;
            });

            // The smaller kind of lock (SRWLOCK) is one number: the readers, or -1 with one writer
            WindowsFunction clear = c =>
            {
                c.WritePointer(c.Pointer(), 0);
                return 0;
            };
            Add("InitializeSRWLock", 1, clear);
            Add("InitializeConditionVariable", 1, clear);
            Add("AcquireSRWLockExclusive", 1, c =>
            {
                if (!TryTake(c, c.Pointer(), true))
                {
                    c.Wait(-1);
                }

                return 0;
            });
            Add("AcquireSRWLockShared", 1, c =>
            {
                if (!TryTake(c, c.Pointer(), false))
                {
                    c.Wait(-1);
                }

                return 0;
            });
            Add("TryAcquireSRWLockExclusive", 1, c => TryTake(c, c.Pointer(), true) ? 1ul : 0);
            Add("TryAcquireSRWLockShared", 1, c => TryTake(c, c.Pointer(), false) ? 1ul : 0);
            Add("ReleaseSRWLockExclusive", 1, clear);
            Add("ReleaseSRWLockShared", 1, c =>
            {
                ulong place = c.Pointer();
                c.Memory.Write(place, c.Memory.Read<int>(place) - 1);
                return 0;
            });
            Add("SleepConditionVariableCS", 3, c =>
            {
                ulong variable = c.Pointer(), section = c.Pointer();
                return WaitForVariable(c, variable, c.Int(), () => Leave(c, section), () => TryEnter(c, section));
            });
            Add("SleepConditionVariableSRW", 4, c =>
            {
                ulong variable = c.Pointer(), place = c.Pointer();
                int time = c.Int();
                bool isShared = c.Int() != 0;
                return WaitForVariable(c, variable, time, () => c.Memory.Write(place, isShared ? c.Memory.Read<int>(place) - 1 : 0), () => TryTake(c, place, !isShared));
            });
            WindowsFunction wakeOne = c => Wake(c, c.Pointer(), false), wakeAll = c => Wake(c, c.Pointer(), true);
            Add("WakeConditionVariable", 1, wakeOne);
            Add("WakeAllConditionVariable", 1, wakeAll);
            Add("WakeByAddressSingle", 1, wakeOne);
            Add("WakeByAddressAll", 1, wakeAll);
            Add("WaitOnAddress", 4, c =>
            {
                ulong place = c.Pointer(), compared = c.Pointer();
                long size = c.Size();
                if (!c.Thread.IsWaiting && !c.Memory.ReadBytes(place, size).AsSpan().SequenceEqual(c.Memory.ReadBytes(compared, size)))
                {
                    return 1;
                }

                return WaitForVariable(c, place, c.Int(), () => { }, () => true);
            });
            Add("InitOnceBeginInitialize", 4, c =>
            {
                ulong once = c.Pointer();
                c.UInt();
                bool isDone = c.ReadPointer(once) == 2;
                c.Memory.Write(c.Pointer(), isDone ? 0u : 1u);
                return 1;
            });
            Add("InitOnceComplete", 3, c =>
            {
                c.WritePointer(c.Pointer(), 2);
                return 1;
            });
            Add("InitOnceExecuteOnce", 4, c =>
            {
                ulong once = c.Pointer(), function = c.Pointer(), parameter = c.Pointer(), context = c.Pointer();
                if (c.ReadPointer(once) != 2 && (uint)c.Program.Call(c.Thread, function, once, parameter, context) != 0)
                {
                    c.WritePointer(once, 2);
                }

                return c.ReadPointer(once) == 2 ? 1ul : 0;
            });
        }

        private static bool TryEnter(WindowsCall c, ulong section)
        {
            ulong depth = DepthOf(c, section), owner = OwnerOf(c, section);
            ulong holder = c.ReadPointer(owner);
            if (holder != 0 && holder != (ulong)c.Thread.Number)
            {
                return false;
            }

            c.WritePointer(owner, (ulong)c.Thread.Number);
            c.Memory.Write(depth, c.Memory.Read<int>(depth) + 1);
            return true;
        }

        private static void Leave(WindowsCall c, ulong section)
        {
            ulong depth = DepthOf(c, section);
            int left = Math.Max(0, c.Memory.Read<int>(depth) - 1);
            c.Memory.Write(depth, left);
            if (left == 0)
            {
                c.WritePointer(OwnerOf(c, section), 0);
            }
        }

        private static bool TryTake(WindowsCall c, ulong place, bool isWriter)
        {
            int state = c.Memory.Read<int>(place);
            if (state < 0 || isWriter && state != 0)
            {
                return false;
            }

            c.Memory.Write(place, isWriter ? -1 : state + 1);
            return true;
        }

        /// <summary>Gives the lock back, waits until another thread wakes this one, and takes the lock again.</summary>
        private static ulong WaitForVariable(WindowsCall c, ulong variable, int time, Action leave, Func<bool> enter)
        {
            GuestThread thread = c.Thread;
            if (!thread.IsWaiting)
            {
                thread.HasWoken = false;
                thread.Variable = variable;
                leave();
            }

            bool isLate = !thread.HasWoken && !c.Wait(time);
            if (!thread.HasWoken && !isLate)
            {
                return 0;
            }

            if (!enter())
            {
                c.KeepWaiting();
                return 0;
            }

            thread.Variable = 0;
            return isLate ? c.Fail(WindowsError.TimedOut) : 1;
        }

        private static ulong Wake(WindowsCall c, ulong variable, bool isAll)
        {
            foreach (GuestThread thread in c.Program.Threads)
            {
                if (thread.Variable == variable && !thread.HasWoken && !thread.HasEnded)
                {
                    thread.HasWoken = true;
                    if (!isAll)
                    {
                        break;
                    }
                }
            }

            return 0;
        }

        private static void AddObjects()
        {
            foreach (bool isWide in new[] { false, true })
            {
                string end = isWide ? "W" : "A";
                Add("CreateEvent" + end, 4, c =>
                {
                    c.Pointer();
                    bool stays = c.Bool(), isSet = c.Bool();
                    return Create(c, c.TextOrNull(isWide), () => new EventObject { StaysSet = stays, IsSet = isSet });
                });
                Add("CreateEventEx" + end, 4, c =>
                {
                    c.Pointer();
                    string name = c.TextOrNull(isWide);
                    uint how = c.UInt();
                    return Create(c, name, () => new EventObject { StaysSet = (how & 1) != 0, IsSet = (how & 2) != 0 });
                });
                Add("CreateSemaphore" + end, 4, c =>
                {
                    c.Pointer();
                    int count = c.Int(), most = c.Int();
                    return Create(c, c.TextOrNull(isWide), () => new SemaphoreObject { Count = count, Most = most });
                });
                Add("CreateMutex" + end, 3, c =>
                {
                    c.Pointer();
                    bool isTaken = c.Bool();
                    return Create(c, c.TextOrNull(isWide), () => new MutexObject { Owner = isTaken ? c.Thread : null, Depth = isTaken ? 1 : 0 });
                });
                Add("OpenEvent" + end, 3, c => c.Fail(WindowsError.FileNotFound));
                Add("OpenMutex" + end, 3, c => c.Fail(WindowsError.FileNotFound));
            }

            Add("SetEvent", 1, c => SetEvent(c, true));
            Add("ResetEvent", 1, c => SetEvent(c, false));
            Add("ReleaseSemaphore", 3, c =>
            {
                SemaphoreObject semaphore = c.Program.Handles.Get<SemaphoreObject>(c.Pointer(), c.Thread);
                int count = c.Int();
                ulong before = c.Pointer();
                if (semaphore == null || count <= 0 || semaphore.Count + (long)count > semaphore.Most)
                {
                    return c.Fail(semaphore == null ? WindowsError.BadHandle : (WindowsError)298);
                }

                if (before != 0)
                {
                    c.Memory.Write(before, semaphore.Count);
                }

                semaphore.Count += count;
                return 1;
            });
            Add("ReleaseMutex", 1, c =>
            {
                MutexObject mutex = c.Program.Handles.Get<MutexObject>(c.Pointer(), c.Thread);
                if (mutex == null || mutex.Owner != c.Thread)
                {
                    return c.Fail((WindowsError)288);
                }

                mutex.Owner = --mutex.Depth == 0 ? null : c.Thread;
                return 1;
            });
            WindowsFunction waitOne = c =>
            {
                WindowsObject item = c.Program.Handles.Get<WindowsObject>(c.Pointer(), c.Thread);
                int time = c.Int();
                if (item == null)
                {
                    c.Fail(WindowsError.BadHandle);
                    return WaitFailed;
                }

                return item.TryTake(c.Thread) || c.Wait(time) ? 0 : WaitTimeout;
            };
            Add("WaitForSingleObject", 2, waitOne);
            Add("WaitForSingleObjectEx", 3, waitOne);
            Add("WaitForMultipleObjects", 4, WaitForMany);
            Add("WaitForMultipleObjectsEx", 5, WaitForMany);
            Add("CloseHandle", 1, c => c.Program.Handles.Close(c.Pointer()) ? 1 : c.Fail(WindowsError.BadHandle));
            Add("DuplicateHandle", 7, c =>
            {
                c.Pointer();
                ulong handle = c.Pointer();
                c.Pointer();
                ulong copy = c.Program.Handles.Copy(handle, c.Thread);
                c.WritePointer(c.Pointer(), copy);
                return 1;
            });
            Add("GetHandleInformation", 2, c =>
            {
                c.Pointer();
                c.Memory.Write(c.Pointer(), 0u);
                return 1;
            });
            Add("SetHandleInformation", 3, c => 1);
        }

        private static ulong Create(WindowsCall c, string name, Func<WindowsObject> make)
        {
            if (c.Program.Handles.Named(name) is { } existing)
            {
                c.Fail(WindowsError.AlreadyExists);
                existing.Uses++;
                return c.Program.Handles.Add(existing);
            }

            c.Fail(WindowsError.None);
            WindowsObject made = make();
            made.Name = name;
            return c.Program.Handles.Add(made);
        }

        private static ulong SetEvent(WindowsCall c, bool isSet)
        {
            EventObject item = c.Program.Handles.Get<EventObject>(c.Pointer(), c.Thread);
            if (item == null)
            {
                return c.Fail(WindowsError.BadHandle);
            }

            item.IsSet = isSet;
            return 1;
        }

        private static ulong WaitForMany(WindowsCall c)
        {
            uint count = c.UInt();
            ulong list = c.Pointer();
            bool needsAll = c.Bool();
            int time = c.Int();
            List<WindowsObject> items = new List<WindowsObject>();
            for (uint n = 0; n < Math.Min(count, 64); n++)
            {
                items.Add(c.Program.Handles.Get<WindowsObject>(c.ReadPointer(list + n * (ulong)c.Program.PointerSize), c.Thread));
                if (items[(int)n] == null)
                {
                    c.Fail(WindowsError.BadHandle);
                    return WaitFailed;
                }
            }

            if (needsAll)
            {
                // Taking one while another is not ready would be wrong, so the ones that are done are remembered
                c.Thread.Taken ??= new HashSet<WindowsObject>();
                bool hasAll = true;
                foreach (WindowsObject item in items)
                {
                    hasAll &= c.Thread.Taken.Contains(item) || item.TryTake(c.Thread) && c.Thread.Taken.Add(item);
                }

                if (!hasAll && c.Wait(time))
                {
                    return 0;
                }

                c.Thread.Taken = null;
                return hasAll ? 0 : WaitTimeout;
            }

            for (int n = 0; n < items.Count; n++)
            {
                if (items[n].TryTake(c.Thread))
                {
                    return (ulong)n;
                }
            }

            c.Wait(time);
            return WaitTimeout;
        }

        /// <summary>Lists that many threads can use together. Here each one simply starts with a pointer to the first piece.</summary>
        private static void AddLists()
        {
            WindowsFunction clear = c =>
            {
                ulong list = c.Pointer();
                c.Memory.Fill(list, 0, c.Is64 ? 16 : 8);
                return 0;
            };
            Add("InitializeSListHead", 1, clear);
            Add("InterlockedFlushSList", 1, c =>
            {
                ulong list = c.Pointer(), first = c.ReadPointer(list);
                c.WritePointer(list, 0);
                return first;
            });
            Add("InterlockedPushEntrySList", 2, c =>
            {
                ulong list = c.Pointer(), entry = c.Pointer(), first = c.ReadPointer(list);
                c.WritePointer(entry, first);
                c.WritePointer(list, entry);
                return first;
            });
            Add("InterlockedPopEntrySList", 1, c =>
            {
                ulong list = c.Pointer(), first = c.ReadPointer(list);
                c.WritePointer(list, first == 0 ? 0 : c.ReadPointer(first));
                return first;
            });
        }
    }
}
