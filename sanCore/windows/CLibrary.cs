/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System;
using System.Collections.Generic;
using System.Text;

namespace sanCore.windows
{
    /// <summary>A FILE of the language C: an open file with a few extras.</summary>
    public sealed class CStream
    {
        public WindowsFile File;
        public int Number; // the one of _open and _fileno
        public ulong Address; // of the FILE in the memory of the program
        public bool IsText; // then the two letters at the end of a line are one for the program
        public bool IsAtEnd;
        public bool HasFailed;
        public string Name;

        private readonly Stack<int> returned = new Stack<int>();
        private byte[] buffer = new byte[4096];
        private int used;
        private int filled;

        /// <summary>Reads one byte, or -1 at the end.</summary>
        public int ReadByte()
        {
            if (returned.TryPop(out int again))
            {
                return again;
            }

            int letter = ReadRaw();
            if (IsText && letter == '\r')
            {
                int next = ReadRaw();
                if (next == '\n')
                {
                    return next;
                }

                if (next >= 0)
                {
                    returned.Push(next);
                }
            }
            else if (IsText && letter == 0x1A)
            {
                letter = -1;
            }

            IsAtEnd |= letter < 0;
            return letter;
        }

        public void Return(int letter)
        {
            if (letter >= 0)
            {
                returned.Push(letter);
                IsAtEnd = false;
            }
        }

        public bool Write(ReadOnlySpan<byte> bytes)
        {
            LeaveReading();
            if (IsText && !File.IsConsole && bytes.Contains((byte)'\n'))
            {
                List<byte> longer = new List<byte>(bytes.Length + 64);
                foreach (byte letter in bytes)
                {
                    if (letter == '\n')
                    {
                        longer.Add((byte)'\r');
                    }

                    longer.Add(letter);
                }

                bytes = longer.ToArray();
            }

            bool isDone = File.Write(bytes);
            HasFailed |= !isDone;
            return isDone;
        }

        public long Tell() => File.Position - (filled - used) - returned.Count;

        public bool Seek(long distance, int how)
        {
            distance += how == 1 ? Tell() - File.Position : 0;
            if (File.IsConsole || !FileFunctions.Seek(File, distance, how))
            {
                return false;
            }

            (used, filled, IsAtEnd) = (0, 0, false);
            returned.Clear();
            return true;
        }

        /// <summary>Puts the place in the file where the program thinks it is, without what was read ahead.</summary>
        private void LeaveReading()
        {
            if (filled > used || returned.Count > 0)
            {
                Seek(0, 1);
            }
        }

        private int ReadRaw()
        {
            if (used == filled)
            {
                used = 0;
                filled = File.Read(buffer);
                if (filled == 0)
                {
                    return -1;
                }
            }

            return buffer[used++];
        }
    }

    /// <summary>
    /// What the C library of Windows keeps for a program: its open files, the parts of its command
    /// line, and values that the program reads itself, without calling a function.
    /// </summary>
    public sealed class CLibrary
    {
        private const int MostFiles = 512;
        private const int DataSize = 0x1000;

        private readonly WindowsProgram program;
        private readonly Dictionary<string, ulong> values = new Dictionary<string, ulong>();
        private readonly CStream[] streams = new CStream[MostFiles];
        private ulong data;
        private ulong nextValue;
        private ulong files;

        public CLibrary(WindowsProgram program)
        {
            this.program = program;
        }

        public IReadOnlyList<CStream> Streams => streams;

        /// <summary>What has to run when the program ends, the last one first.</summary>
        public Stack<ulong> AtExit { get; } = new Stack<ulong>();

        /// <summary>The size of a FILE. The first three are the keyboard, the screen and the screen for errors.</summary>
        public int StreamSize => program.Is64 ? 48 : 32;

        public ulong StreamAddress(int number)
        {
            Prepare();
            return files + (ulong)(number * StreamSize);
        }

        public CStream StreamAt(ulong address)
        {
            Prepare();
            ulong number = (address - files) / (ulong)StreamSize;
            return number < MostFiles ? streams[number] : null;
        }

        public CStream StreamOf(int number)
        {
            Prepare();
            return number is >= 0 and < MostFiles ? streams[number] : null;
        }

        /// <summary>Returns null when too many files are open.</summary>
        public CStream Add(WindowsFile file, bool isText, string name)
        {
            Prepare();
            int number = Array.IndexOf(streams, null, 0);
            if (number < 0)
            {
                return null;
            }

            streams[number] = new CStream { File = file, Number = number, Address = StreamAddress(number), IsText = isText, Name = name };
            program.Memory.Fill(streams[number].Address, 0, StreamSize);
            program.Memory.Write(streams[number].Address + (program.Is64 ? 28ul : 16), number); // _file
            return streams[number];
        }

        public void Remove(CStream stream)
        {
            streams[stream.Number] = null;
            if (--stream.File.Uses == 0)
            {
                stream.File.Close();
            }
        }

        public void FlushAll()
        {
            for (int n = 3; n < MostFiles; n++)
            {
                if (streams[n] != null)
                {
                    Remove(streams[n]);
                }
            }
        }

        /// <summary>Where a thread keeps errno.</summary>
        public ulong ErrorPlace(GuestThread thread)
        {
            if (thread.ErrorPlace == 0)
            {
                thread.ErrorPlace = program.Heap.Allocate(16, true);
            }

            return thread.ErrorPlace;
        }

        /// <summary>The address of a value that programs use directly, or 0.</summary>
        public ulong FindValue(string name)
        {
            Prepare();
            return name switch
            {
                "_iob" => files,
                _ => values.TryGetValue(name, out ulong address) ? address : 0,
            };
        }

        public ulong CommandLine(bool isWide) => ReadPointer(FindValue(isWide ? "_wcmdln" : "_acmdln"));

        /// <summary>Puts a list of texts in memory, with a 0 behind the last, like the argv of main.</summary>
        public ulong AllocateList(List<string> texts, bool isWide)
        {
            ulong width = (ulong)program.PointerSize, list = program.Heap.Allocate((ulong)(texts.Count + 1) * width, true);
            for (int n = 0; n < texts.Count; n++)
            {
                WritePointer(list + (ulong)n * width, program.AllocateText(texts[n], isWide));
            }

            return list;
        }

        /// <summary>Makes the lists that main gets, and the variables of the environment.</summary>
        public void FillArguments(bool isWide)
        {
            string start = isWide ? "__w" : "__";
            if (ReadPointer(FindValue(start + "argv")) != 0)
            {
                return;
            }

            List<string> parts = SplitCommand(program.CommandLine);
            program.Memory.Write(FindValue("__argc"), parts.Count);
            WritePointer(FindValue(start + "argv"), AllocateList(parts, isWide));
            WritePointer(FindValue(isWide ? "_wenviron" : "_environ"), AllocateList(Variables(), isWide));
            WritePointer(FindValue(isWide ? "__winitenv" : "__initenv"), ReadPointer(FindValue(isWide ? "_wenviron" : "_environ")));
        }

        /// <summary>
        /// Splits a command line like Windows does. Quotes keep words with spaces together, and a
        /// backslash only means something special in front of a quote.
        /// </summary>
        public static List<string> SplitCommand(string line)
        {
            List<string> parts = new List<string>();
            StringBuilder part = new StringBuilder();
            bool isQuoted = false, hasPart = false;
            for (int n = 0; n < line.Length; n++)
            {
                int slashes = 0;
                while (n < line.Length && line[n] == '\\')
                {
                    slashes++;
                    n++;
                }

                bool isQuote = n < line.Length && line[n] == '"';
                part.Append('\\', isQuote && parts.Count > 0 ? slashes / 2 : slashes);
                hasPart |= slashes > 0;
                if (n >= line.Length)
                {
                    break;
                }

                if (isQuote && (slashes % 2 == 0 || parts.Count == 0))
                {
                    if (isQuoted && n + 1 < line.Length && line[n + 1] == '"')
                    {
                        part.Append('"');
                        n++;
                    }
                    else
                    {
                        isQuoted = !isQuoted;
                    }

                    hasPart = true;
                }
                else if (line[n] is ' ' or '\t' && !isQuoted)
                {
                    if (hasPart)
                    {
                        parts.Add(part.ToString());
                        part.Clear();
                        hasPart = false;
                    }
                }
                else
                {
                    part.Append(line[n]);
                    hasPart = true;
                }
            }

            if (hasPart)
            {
                parts.Add(part.ToString());
            }

            return parts;
        }

        private List<string> Variables()
        {
            List<string> variables = new List<string>();
            foreach (KeyValuePair<string, string> variable in program.Environment)
            {
                variables.Add(variable.Key + "=" + variable.Value);
            }

            return variables;
        }

        private void Prepare()
        {
            if (data != 0)
            {
                return;
            }

            data = nextValue = program.Memory.Allocate(DataSize + MostFiles * 48);
            if (data == 0)
            {
                throw new ProgramFault("There is not enough memory for it");
            }

            files = data + DataSize;
            string[] names =
            {
                "__argc", "__argv", "__wargv", "_environ", "_wenviron", "__initenv", "__winitenv", "_acmdln", "_wcmdln", "_pgmptr", "_wpgmptr",
                "_fmode", "_commode", "_osver", "_winver", "_winmajor", "_winminor", "_timezone", "_daylight", "_dstbias", "_HUGE", "_sys_nerr", "_adjust_fdiv",
            };
            foreach (string name in names)
            {
                values[name] = nextValue;
                nextValue += 8;
            }

            values["__mb_cur_max"] = nextValue;
            program.Memory.Write(nextValue, 1);
            values["__badioinfo"] = values["__pioinfo"] = nextValue + 8;
            nextValue += 0x100;
            program.Memory.Write(values["_HUGE"], double.PositiveInfinity);
            WritePointer(values["_acmdln"], program.AllocateText(program.CommandLine, false));
            WritePointer(values["_wcmdln"], program.AllocateText(program.CommandLine, true));
            WritePointer(values["_pgmptr"], program.AllocateText(program.Path, false));
            WritePointer(values["_wpgmptr"], program.AllocateText(program.Path, true));
            FillTypes();
            WindowsHandles handles = program.Handles;
            foreach (ulong handle in new[] { handles.Input, handles.Output, handles.Error })
            {
                WindowsFile file = handles.Get<WindowsFile>(handle, null) ?? new NothingFile();
                file.Uses++;
                Add(file, true, "");
            }
        }

        /// <summary>The table that isalpha and so on look in, when a program does that itself.</summary>
        private void FillTypes()
        {
            ulong table = nextValue;
            for (int n = -1; n < 256; n++)
            {
                program.Memory.Write(table + (ulong)(n + 1) * 2, (ushort)(n is < 0 or > 127 ? 0 : TextFunctions.TypeOf((char)n)));
            }

            nextValue += 0x400;
            values["_pctype"] = nextValue;
            WritePointer(nextValue, table + 2);
            nextValue += 8;
            values["_ctype"] = table;
        }

        private ulong ReadPointer(ulong address) => program.Is64 ? program.Memory.Read<ulong>(address) : program.Memory.Read<uint>(address);

        private void WritePointer(ulong address, ulong value)
        {
            if (program.Is64)
            {
                program.Memory.Write(address, value);
            }
            else
            {
                program.Memory.Write(address, (uint)value);
            }
        }
    }
}
