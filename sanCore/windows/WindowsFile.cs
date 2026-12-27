/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System;
using System.IO;
using System.Text;

namespace sanCore.windows
{
    /// <summary>An open file, or the screen, or the keyboard.</summary>
    public abstract class WindowsFile : WindowsObject
    {
        public virtual bool IsConsole => false;
        public virtual long Length => 0;
        public virtual long Position { get; set; }

        /// <summary>Returns the number of bytes that were read: 0 at the end.</summary>
        public abstract int Read(Span<byte> target);

        /// <summary>Returns false when that is not possible.</summary>
        public abstract bool Write(ReadOnlySpan<byte> source);

        public virtual bool SetLength(long length) => false;

        public virtual void Flush()
        {
        }
    }

    public sealed class NothingFile : WindowsFile
    {
        public override int Read(Span<byte> target) => 0;

        public override bool Write(ReadOnlySpan<byte> source) => true;
    }

    public sealed class ScreenFile : WindowsFile
    {
        private readonly WindowsScreen screen;
        private readonly bool isError;

        public ScreenFile(WindowsScreen screen, bool isError)
        {
            this.screen = screen;
            this.isError = isError;
        }

        public override bool IsConsole => true;

        public override int Read(Span<byte> target) => 0;

        public override bool Write(ReadOnlySpan<byte> source)
        {
            screen.Write(source, isError);
            return true;
        }
    }

    public sealed class KeyboardFile : WindowsFile
    {
        private readonly Func<string> readLine;
        private byte[] line = Array.Empty<byte>();
        private int used;

        /// <param name="readLine">Waits for a line, and gives null when there will not be any more.</param>
        public KeyboardFile(Func<string> readLine)
        {
            this.readLine = readLine;
        }

        public override bool IsConsole => true;

        public bool HasText => used < line.Length;

        public override int Read(Span<byte> target)
        {
            if (!HasText)
            {
                string text = readLine();
                if (text == null)
                {
                    return 0;
                }

                line = Encoding.UTF8.GetBytes(text + "\r\n");
                used = 0;
            }

            int count = Math.Min(target.Length, line.Length - used);
            line.AsSpan(used, count).CopyTo(target);
            used += count;
            return count;
        }

        public override bool Write(ReadOnlySpan<byte> source) => false;
    }

    /// <summary>
    /// A file on a disk. It is in memory while the program has it open, and a change goes to the
    /// disk when the program closes it, so that thousands of small steps do not wait for the disk.
    /// </summary>
    public sealed class DiskFile : WindowsFile
    {
        private const int SmallestRoom = 4096;

        private readonly IWindowsHost host;
        private byte[] data;
        private long length;
        private bool isChanged;

        public DiskFile(IWindowsHost host, string path, byte[] data, bool canWrite)
        {
            this.host = host;
            this.data = data;
            Path = path;
            CanWrite = canWrite;
            length = data.Length;
        }

        public string Path { get; set; }
        public bool CanWrite { get; }
        public bool IsAppending { get; set; }
        public bool IsGoneAfterClose { get; set; }
        public override long Length => length;

        /// <summary>Makes sure that the file is on the disk, also when nothing is written to it.</summary>
        public void MarkChanged() => isChanged = true;

        public override int Read(Span<byte> target)
        {
            int count = (int)Math.Min(target.Length, Math.Max(0, length - Position));
            data.AsSpan((int)Math.Min(Position, length), count).CopyTo(target);
            Position += count;
            return count;
        }

        public override bool Write(ReadOnlySpan<byte> source)
        {
            if (!CanWrite)
            {
                return false;
            }

            Position = IsAppending ? length : Position;
            if (!MakeRoom(Position + source.Length))
            {
                return false;
            }

            source.CopyTo(data.AsSpan((int)Position));
            Position += source.Length;
            length = Math.Max(length, Position);
            isChanged = true;
            return true;
        }

        public override bool SetLength(long length)
        {
            if (!CanWrite || !MakeRoom(length))
            {
                return false;
            }

            if (length < this.length)
            {
                data.AsSpan((int)length, (int)(this.length - length)).Clear();
            }

            this.length = length;
            isChanged = true;
            return true;
        }

        public override void Flush()
        {
            if (!isChanged || IsGoneAfterClose)
            {
                return;
            }

            isChanged = false;
            host.OnFiles(() =>
            {
                using FileStream stream = new FileStream(Path, FileMode.Create, FileAccess.Write);
                stream.Write(data, 0, (int)length);
                return true;
            });
        }

        public override void Close()
        {
            Flush();
            if (IsGoneAfterClose)
            {
                host.OnFiles(() =>
                {
                    File.Delete(Path);
                    return true;
                });
            }
        }

        private bool MakeRoom(long size)
        {
            if (size <= data.Length)
            {
                return true;
            }

            long room = Math.Max(Math.Max(size, SmallestRoom), Math.Min(data.LongLength * 2, data.LongLength + WindowsProgram.LargestStep));
            if (room > int.MaxValue / 2 || !WindowsProgram.HasMemoryFor(room))
            {
                return false;
            }

            Array.Resize(ref data, (int)room);
            return true;
        }
    }
}
