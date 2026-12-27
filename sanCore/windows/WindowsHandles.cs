/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System.Collections.Generic;

namespace sanCore.windows
{
    /// <summary>The numbers by which a program knows its files, threads and so on.</summary>
    public sealed class WindowsHandles
    {
        public const ulong Heap = 0x0010_0000;
        public const ulong ProcessNumber = 1000;

        private const ulong ThisProcess = uint.MaxValue;
        private const ulong ThisThread = uint.MaxValue - 1;
        private const int Distance = 4;

        private readonly List<WindowsObject> objects = new List<WindowsObject> { null };
        private readonly WindowsProgram program;

        public WindowsHandles(WindowsProgram program)
        {
            this.program = program;
            Input = Add(new KeyboardFile(() => program.ReadLine(Reader)));
            Output = Add(new ScreenFile(program.Screen, false));
            Error = Add(new ScreenFile(program.Screen, true));
        }

        /// <summary>The thread that reads from the keyboard now.</summary>
        public GuestThread Reader { get; set; }

        public ulong Input { get; set; }
        public ulong Output { get; set; }
        public ulong Error { get; set; }

        public ulong Add(WindowsObject item)
        {
            int free = objects.IndexOf(null, 1);
            if (free < 0)
            {
                free = objects.Count;
                objects.Add(null);
            }

            objects[free] = item;
            return (ulong)free * Distance;
        }

        /// <summary>The handle of a file that was opened in another way. It lasts as long as the file is open.</summary>
        public ulong HandleOf(WindowsFile file)
        {
            int place = objects.IndexOf(file);
            return place > 0 ? (ulong)place * Distance : Add(file);
        }

        /// <summary>What a handle stands for, or null when it is not of this kind.</summary>
        public T Get<T>(ulong handle, GuestThread thread) where T : WindowsObject
        {
            handle = (uint)handle;
            if (handle == ThisThread)
            {
                return thread as T;
            }

            if (handle == ThisProcess || handle / Distance >= (ulong)objects.Count)
            {
                return null;
            }

            return objects[(int)handle / Distance] as T;
        }

        public bool Close(ulong handle)
        {
            WindowsObject item = Get<WindowsObject>(handle, null);
            if (item == null)
            {
                return (uint)handle >= ThisThread;
            }

            objects[(int)handle / Distance] = null;
            if (--item.Uses == 0)
            {
                item.Close();
            }

            return true;
        }

        public ulong Copy(ulong handle, GuestThread thread)
        {
            WindowsObject item = Get<WindowsObject>(handle, thread);
            if (item == null)
            {
                return handle;
            }

            item.Uses++;
            return Add(item);
        }

        /// <summary>An object that was given a name earlier, or null.</summary>
        public WindowsObject Named(string name) => name == null ? null : objects.Find(item => item?.Name == name);

        public void CloseAll()
        {
            for (int n = 1; n < objects.Count; n++)
            {
                objects[n]?.Close();
                objects[n] = null;
            }
        }
    }
}
